using System.Threading.Channels;
using System.Buffers;
using YoloSafe.Infrastructure.Video;

namespace YoloSafe.Infrastructure.Tests.Video;

public sealed class OpenCvVideoSourceTests
{
    [Fact]
    public async Task SlowConsumer_SourceRetainsOnlyLatestOwnedFrameAndDisposesDisplacedFrames()
    {
        var decoded = Enumerable.Range(1, 10)
            .Select(value => CapturedFrame.Solid(1, 1, (byte)value))
            .ToArray();
        var frameFactory = new TrackingVideoFrameFactory();
        var factory = new FakeCaptureFactory(new FakeCapture(true, decoded));
        await using var source = new OpenCvVideoSource(
            VideoSourceOptions.File("line-1", "sample.mp4"),
            factory,
            new ReconnectPolicy(TimeSpan.Zero, TimeSpan.Zero),
            frameFactory);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.StatusChanged += status =>
        {
            if (status.State == VideoSourceState.Completed) completed.TrySetResult();
        };

        await source.StartAsync();
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(1, source.BufferedFrameDepth);
        Assert.Equal(9, source.DroppedFrames);
        Assert.All(frameFactory.Owners.Take(9), owner => Assert.True(owner.IsDisposed));
        await foreach (var frame in source.Frames())
        {
            Assert.Equal(10, frame.Id);
            frame.Dispose();
        }
    }

    [Fact]
    public async Task DisposeAsync_DisposesLatestFrameThatWasNeverConsumed()
    {
        var frameFactory = new TrackingVideoFrameFactory();
        var factory = new FakeCaptureFactory(new FakeCapture(true, CapturedFrame.Solid(1, 1, 1)));
        var source = new OpenCvVideoSource(
            VideoSourceOptions.File("line-1", "sample.mp4"),
            factory,
            new ReconnectPolicy(TimeSpan.Zero, TimeSpan.Zero),
            frameFactory);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.StatusChanged += status =>
        {
            if (status.State == VideoSourceState.Completed) completed.TrySetResult();
        };
        await source.StartAsync();
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(2));

        await source.DisposeAsync();

        Assert.True(Assert.Single(frameFactory.Owners).IsDisposed);
    }

    [Fact]
    public async Task StopAsync_DisposesActiveCaptureToReleaseBlockingRead()
    {
        var capture = new BlockingCapture();
        var factory = new FakeCaptureFactory(capture);
        var source = new OpenCvVideoSource(
            VideoSourceOptions.Rtsp("gate", "rtsp://camera/stream"),
            factory,
            new ReconnectPolicy(TimeSpan.Zero, TimeSpan.Zero));

        await source.StartAsync();
        await capture.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var stop = source.StopAsync();
        try
        {
            await stop.WaitAsync(TimeSpan.FromMilliseconds(500));
        }
        finally
        {
            capture.Dispose();
            await stop.WaitAsync(TimeSpan.FromSeconds(2));
            await source.DisposeAsync();
        }

        Assert.True(capture.IsDisposed);
    }

    [Fact]
    public async Task LocalFile_EndOfFileCompletesWithoutReconnect()
    {
        var factory = new FakeCaptureFactory(
            new FakeCapture(true, CapturedFrame.Solid(1, 1, 7)),
            new FakeCapture(true));
        await using var source = new OpenCvVideoSource(
            VideoSourceOptions.File("line-1", "sample.mp4"), factory, new ReconnectPolicy(TimeSpan.Zero, TimeSpan.Zero));
        var statuses = new List<VideoSourceStatus>();
        source.StatusChanged += statuses.Add;

        await source.StartAsync();
        var frames = new List<VideoFrame>();
        await foreach (var frame in source.Frames())
        {
            frames.Add(frame);
        }

        Assert.Single(frames);
        frames[0].Dispose();
        Assert.Equal([VideoCaptureBackend.Ffmpeg], factory.RequestedBackends);
        Assert.Equal(VideoSourceState.Completed, statuses[^1].State);
        Assert.DoesNotContain(statuses, status => status.State == VideoSourceState.Reconnecting);
    }

    [Fact]
    public async Task LocalFile_UsesObservationUtcAndKeepsMediaPositionSeparate()
    {
        var factory = new FakeCaptureFactory(
            new FakeCapture(true, new CapturedFrame(1, 1, [0, 0, 0], TimeSpan.FromSeconds(5))));
        await using var source = new OpenCvVideoSource(
            VideoSourceOptions.File("line-1", "sample.mp4"), factory, new ReconnectPolicy(TimeSpan.Zero, TimeSpan.Zero));
        var before = DateTimeOffset.UtcNow;

        await source.StartAsync();
        VideoFrame? actual = null;
        await foreach (var frame in source.Frames())
        {
            actual = frame;
        }
        var after = DateTimeOffset.UtcNow;

        Assert.NotNull(actual);
        using (actual)
        {
            Assert.InRange(actual.SourceTimestamp, before, after);
            Assert.InRange(actual.CapturedAt, before, after);
            Assert.Equal(TimeSpan.FromSeconds(5), actual.MediaPosition);
        }
    }

    [Fact]
    public async Task Usb_TriesMediaFoundationBeforeDirectShowFallback()
    {
        var factory = new FakeCaptureFactory(new FakeCapture(false), new FakeCapture(true));
        await using var source = new OpenCvVideoSource(
            VideoSourceOptions.Usb("usb-1", 0), factory, new ReconnectPolicy(TimeSpan.Zero, TimeSpan.Zero));

        await source.StartAsync();
        await WaitUntilAsync(() => factory.RequestedBackends.Count >= 2);
        await source.StopAsync();

        Assert.Equal([VideoCaptureBackend.MediaFoundation, VideoCaptureBackend.DirectShow], factory.RequestedBackends.Take(2));
    }

    [Fact]
    public async Task Rtsp_ReadFailureUsesReconnectPolicyAndOpensAgain()
    {
        var factory = new FakeCaptureFactory(new FakeCapture(true), new FakeCapture(true));
        await using var source = new OpenCvVideoSource(
            VideoSourceOptions.Rtsp("gate", "rtsp://camera/stream"), factory, new ReconnectPolicy(TimeSpan.Zero, TimeSpan.Zero));
        await source.StartAsync();
        await WaitUntilAsync(() => factory.RequestedBackends.Count >= 2);
        await source.StopAsync();

        Assert.True(factory.RequestedBackends.Count >= 2);
        Assert.All(factory.RequestedBackends, backend => Assert.Equal(VideoCaptureBackend.Ffmpeg, backend));
    }

    [Fact]
    public async Task Rtsp_OpenExceptionReconnectsInsteadOfTerminating()
    {
        var factory = new ThrowOnceCaptureFactory(throwOnOpen: true);
        await using var source = new OpenCvVideoSource(
            VideoSourceOptions.Rtsp("gate", "rtsp://camera/stream"), factory, new ReconnectPolicy(TimeSpan.Zero, TimeSpan.Zero));

        await source.StartAsync();
        await WaitUntilAsync(() => factory.OpenCount >= 2);
        await source.StopAsync();

        Assert.True(factory.OpenCount >= 2);
    }

    [Fact]
    public async Task Rtsp_ReadExceptionReconnectsInsteadOfTerminating()
    {
        var factory = new ThrowOnceCaptureFactory(throwOnOpen: false);
        await using var source = new OpenCvVideoSource(
            VideoSourceOptions.Rtsp("gate", "rtsp://camera/stream"), factory, new ReconnectPolicy(TimeSpan.Zero, TimeSpan.Zero));
        var reconnectAttempts = new List<int>();
        source.StatusChanged += status =>
        {
            if (status.State == VideoSourceState.Reconnecting) reconnectAttempts.Add(status.Attempt);
        };

        await source.StartAsync();
        await WaitUntilAsync(() => reconnectAttempts.Count >= 2);
        await source.StopAsync();

        Assert.True(factory.OpenCount >= 2);
        Assert.Equal([1, 2], reconnectAttempts.Take(2));
    }

    [Fact]
    public async Task Usb_MediaFoundationExceptionStillFallsBackToDirectShow()
    {
        var factory = new ThrowingMediaFoundationFactory();
        await using var source = new OpenCvVideoSource(
            VideoSourceOptions.Usb("usb-1", 0), factory, new ReconnectPolicy(TimeSpan.Zero, TimeSpan.Zero));

        await source.StartAsync();
        await WaitUntilAsync(() => factory.RequestedBackends.Contains(VideoCaptureBackend.DirectShow));
        await source.StopAsync();

        Assert.Equal(VideoCaptureBackend.MediaFoundation, factory.RequestedBackends[0]);
        Assert.Equal(VideoCaptureBackend.DirectShow, factory.RequestedBackends[1]);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }

    private sealed class FakeCaptureFactory(params IVideoCaptureSession[] captures) : IVideoCaptureFactory
    {
        private readonly Queue<IVideoCaptureSession> _captures = new(captures);

        public List<VideoCaptureBackend> RequestedBackends { get; } = [];

        public IVideoCaptureSession Open(VideoSourceOptions options, VideoCaptureBackend backend)
        {
            RequestedBackends.Add(backend);
            return _captures.Count > 0 ? _captures.Dequeue() : new FakeCapture(true);
        }
    }

    private sealed class BlockingCapture : IVideoCaptureSession
    {
        private readonly ManualResetEventSlim _released = new();

        public bool IsOpened => true;

        public bool IsDisposed { get; private set; }

        public TaskCompletionSource ReadEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool TryRead(out CapturedFrame frame)
        {
            ReadEntered.TrySetResult();
            _released.Wait();
            frame = default;
            return false;
        }

        public void Dispose()
        {
            IsDisposed = true;
            _released.Set();
        }
    }

    private sealed class ThrowOnceCaptureFactory(bool throwOnOpen) : IVideoCaptureFactory
    {
        public int OpenCount { get; private set; }

        public IVideoCaptureSession Open(VideoSourceOptions options, VideoCaptureBackend backend)
        {
            OpenCount++;
            if (OpenCount == 1 && throwOnOpen) throw new IOException("open failed");
            return OpenCount == 1 ? new ThrowingReadCapture() : new FakeCapture(true);
        }
    }

    private sealed class ThrowingReadCapture : IVideoCaptureSession
    {
        public bool IsOpened => true;

        public bool TryRead(out CapturedFrame frame) => throw new IOException("read failed");

        public void Dispose()
        {
        }
    }

    private sealed class ThrowingMediaFoundationFactory : IVideoCaptureFactory
    {
        public List<VideoCaptureBackend> RequestedBackends { get; } = [];

        public IVideoCaptureSession Open(VideoSourceOptions options, VideoCaptureBackend backend)
        {
            RequestedBackends.Add(backend);
            if (backend == VideoCaptureBackend.MediaFoundation) throw new IOException("MSMF failed");
            return new FakeCapture(true);
        }
    }

    private sealed class FakeCapture(bool isOpened, params CapturedFrame[] frames) : IVideoCaptureSession
    {
        private readonly Queue<CapturedFrame> _frames = new(frames);

        public bool IsOpened { get; } = isOpened;

        public bool TryRead(out CapturedFrame frame)
        {
            if (_frames.TryDequeue(out var value))
            {
                frame = value;
                return true;
            }

            frame = default;
            return false;
        }

        public void Dispose()
        {
        }
    }

    private sealed class TrackingVideoFrameFactory : IVideoFrameFactory
    {
        public List<TrackingMemoryOwner> Owners { get; } = [];

        public VideoFrame Create(
            long id,
            DateTimeOffset observedAt,
            CapturedFrame capturedFrame)
        {
            var owner = new TrackingMemoryOwner(capturedFrame.BgrPixels.Length);
            capturedFrame.BgrPixels.CopyTo(owner.Memory);
            Owners.Add(owner);
            return new VideoFrame(id, observedAt, capturedFrame.Width, capturedFrame.Height, owner, observedAt, capturedFrame.MediaTimestamp);
        }
    }

    private sealed class TrackingMemoryOwner(int length) : IMemoryOwner<byte>
    {
        public Memory<byte> Memory { get; } = new byte[length];

        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }
}
