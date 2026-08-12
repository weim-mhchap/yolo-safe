using System.Threading.Channels;
using YoloSafe.Infrastructure.Video;

namespace YoloSafe.Infrastructure.Tests.Video;

public sealed class OpenCvVideoSourceTests
{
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

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }

    private sealed class FakeCaptureFactory(params FakeCapture[] captures) : IVideoCaptureFactory
    {
        private readonly Queue<FakeCapture> _captures = new(captures);

        public List<VideoCaptureBackend> RequestedBackends { get; } = [];

        public IVideoCaptureSession Open(VideoSourceOptions options, VideoCaptureBackend backend)
        {
            RequestedBackends.Add(backend);
            return _captures.Count > 0 ? _captures.Dequeue() : new FakeCapture(true);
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
}
