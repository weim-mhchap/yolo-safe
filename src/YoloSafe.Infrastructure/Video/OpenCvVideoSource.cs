using System.Runtime.InteropServices;
using OpenCvSharp;

namespace YoloSafe.Infrastructure.Video;

public enum VideoCaptureBackend
{
    Ffmpeg,
    MediaFoundation,
    DirectShow
}

public sealed record VideoSourceOptions
{
    private VideoSourceOptions(
        string id,
        VideoSourceKind kind,
        string? address,
        int? deviceIndex,
        TimeSpan openTimeout,
        TimeSpan readTimeout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Id = id;
        Kind = kind;
        Address = address;
        DeviceIndex = deviceIndex;
        OpenTimeout = openTimeout;
        ReadTimeout = readTimeout;
    }

    public string Id { get; }

    public VideoSourceKind Kind { get; }

    public string? Address { get; }

    public int? DeviceIndex { get; }

    public TimeSpan OpenTimeout { get; }

    public TimeSpan ReadTimeout { get; }

    public static VideoSourceOptions Rtsp(string id, string address)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        return new VideoSourceOptions(id, VideoSourceKind.Rtsp, address, null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    public static VideoSourceOptions File(string id, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return new VideoSourceOptions(id, VideoSourceKind.File, path, null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    public static VideoSourceOptions Usb(string id, int deviceIndex)
    {
        if (deviceIndex < 0) throw new ArgumentOutOfRangeException(nameof(deviceIndex));
        return new VideoSourceOptions(id, VideoSourceKind.Usb, null, deviceIndex, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }
}

public readonly record struct CapturedFrame(int Width, int Height, byte[] BgrPixels, TimeSpan? MediaTimestamp = null)
{
    public static CapturedFrame Solid(int width, int height, byte value)
    {
        var pixels = new byte[checked(width * height * 3)];
        pixels.AsSpan().Fill(value);
        return new CapturedFrame(width, height, pixels);
    }
}

public interface IVideoCaptureSession : IDisposable
{
    bool IsOpened { get; }

    bool TryRead(out CapturedFrame frame);
}

public interface IVideoCaptureFactory
{
    IVideoCaptureSession Open(VideoSourceOptions options, VideoCaptureBackend backend);
}

public interface IVideoFrameFactory
{
    VideoFrame Create(long id, DateTimeOffset observedAt, CapturedFrame capturedFrame);
}

public sealed class PooledVideoFrameFactory : IVideoFrameFactory
{
    public VideoFrame Create(long id, DateTimeOffset observedAt, CapturedFrame capturedFrame) =>
        VideoFrame.CopyFromBgr(
            id,
            observedAt,
            capturedFrame.Width,
            capturedFrame.Height,
            capturedFrame.BgrPixels,
            observedAt,
            capturedFrame.MediaTimestamp);
}

public sealed class OpenCvVideoCaptureFactory : IVideoCaptureFactory
{
    public IVideoCaptureSession Open(VideoSourceOptions options, VideoCaptureBackend backend) =>
        new OpenCvVideoCaptureSession(options, backend);
}

internal sealed class OpenCvVideoCaptureSession : IVideoCaptureSession
{
    // OpenCV CAP_PROP_* values are stable C API identifiers; OpenCvSharp 4.13 does not expose these two enum names.
    private const int OpenTimeoutMillisecondsProperty = 53;
    private const int ReadTimeoutMillisecondsProperty = 54;
    private readonly VideoCapture _capture;

    public OpenCvVideoCaptureSession(VideoSourceOptions options, VideoCaptureBackend backend)
    {
        var api = backend switch
        {
            VideoCaptureBackend.Ffmpeg => VideoCaptureAPIs.FFMPEG,
            VideoCaptureBackend.MediaFoundation => VideoCaptureAPIs.MSMF,
            VideoCaptureBackend.DirectShow => VideoCaptureAPIs.DSHOW,
            _ => throw new ArgumentOutOfRangeException(nameof(backend))
        };
        _capture = options.Kind == VideoSourceKind.Usb
            ? new VideoCapture(options.DeviceIndex!.Value, api)
            : new VideoCapture(options.Address!, api,
            [
                OpenTimeoutMillisecondsProperty, checked((int)options.OpenTimeout.TotalMilliseconds),
                ReadTimeoutMillisecondsProperty, checked((int)options.ReadTimeout.TotalMilliseconds)
            ]);
    }

    public bool IsOpened => _capture.IsOpened();

    public bool TryRead(out CapturedFrame frame)
    {
        using var input = new Mat();
        if (!_capture.Read(input) || input.Empty())
        {
            frame = default;
            return false;
        }

        using var bgr = ConvertToBgr(input);
        var width = bgr.Width;
        var height = bgr.Height;
        var rowLength = checked(width * 3);
        var pixels = new byte[checked(rowLength * height)];
        for (var row = 0; row < height; row++)
        {
            Marshal.Copy(bgr.Ptr(row), pixels, row * rowLength, rowLength);
        }

        var milliseconds = _capture.Get(VideoCaptureProperties.PosMsec);
        frame = new CapturedFrame(
            width,
            height,
            pixels,
            double.IsFinite(milliseconds) && milliseconds >= 0 ? TimeSpan.FromMilliseconds(milliseconds) : null);
        return true;
    }

    public void Dispose() => _capture.Dispose();

    private static Mat ConvertToBgr(Mat input)
    {
        var output = new Mat();
        switch (input.Channels())
        {
            case 1:
                Cv2.CvtColor(input, output, ColorConversionCodes.GRAY2BGR);
                break;
            case 3:
                input.CopyTo(output);
                break;
            case 4:
                Cv2.CvtColor(input, output, ColorConversionCodes.BGRA2BGR);
                break;
            default:
                output.Dispose();
                throw new InvalidDataException($"Unsupported decoded channel count: {input.Channels()}.");
        }

        return output;
    }
}

/// <summary>Single-source OpenCV reader with source-specific backend and recovery behavior.</summary>
public sealed class OpenCvVideoSource : IVideoSource
{
    private readonly VideoSourceOptions _options;
    private readonly IVideoCaptureFactory _captureFactory;
    private readonly ReconnectPolicy _reconnectPolicy;
    private readonly IVideoFrameFactory _frameFactory;
    private readonly LatestFrameBuffer _frames = new();
    private readonly object _gate = new();
    private CancellationTokenSource? _runCancellation;
    private Task? _readerTask;
    private IVideoCaptureSession? _activeCapture;
    private bool _disposed;
    private long _frameId;

    public OpenCvVideoSource(
        VideoSourceOptions options,
        IVideoCaptureFactory? captureFactory = null,
        ReconnectPolicy? reconnectPolicy = null,
        IVideoFrameFactory? frameFactory = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _captureFactory = captureFactory ?? new OpenCvVideoCaptureFactory();
        _reconnectPolicy = reconnectPolicy ?? ReconnectPolicy.Default;
        _frameFactory = frameFactory ?? new PooledVideoFrameFactory();
    }

    public string Id => _options.Id;

    public event Action<VideoSourceStatus>? StatusChanged;

    public long DroppedFrames => _frames.DroppedFrames;

    public int BufferedFrameDepth => _frames.QueueDepth;

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_readerTask is not null) throw new InvalidOperationException("The video source is already started.");
            _runCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _readerTask = Task.Run(() => ReadLoopAsync(_runCancellation.Token), CancellationToken.None);
        }

        return Task.CompletedTask;
    }

    public async IAsyncEnumerable<VideoFrame> Frames(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        while (true)
        {
            VideoFrame frame;
            try
            {
                frame = await _frames.ReadLatestAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (System.Threading.Channels.ChannelClosedException)
            {
                yield break;
            }

            yield return frame;
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        Task? reader;
        lock (_gate)
        {
            reader = _readerTask;
            _runCancellation?.Cancel();
            DisposeActiveCapture();
        }

        if (reader is not null)
        {
            try
            {
                await reader.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_runCancellation?.IsCancellationRequested == true)
            {
            }
        }

        PublishStatus(VideoSourceState.Stopped, "Video source stopped.");
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        await StopAsync().ConfigureAwait(false);
        await _frames.DisposeAsync().ConfigureAwait(false);
        lock (_gate)
        {
            _disposed = true;
            _runCancellation?.Dispose();
            _runCancellation = null;
        }
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        var attempt = 0;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                PublishStatus(VideoSourceState.Connecting, "Opening video source.", attempt);
                IVideoCaptureSession? capture = null;
                try
                {
                    capture = OpenCapture();
                    SetActiveCapture(capture);
                    if (!capture.IsOpened)
                    {
                        if (_options.Kind == VideoSourceKind.File)
                        {
                            PublishStatus(VideoSourceState.Faulted, "The local video file could not be opened.");
                            break;
                        }

                        await DelayReconnectAsync(++attempt, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    PublishStatus(VideoSourceState.Streaming, "Video is streaming.");
                    while (!cancellationToken.IsCancellationRequested && capture.TryRead(out var decoded))
                    {
                        attempt = 0;
                        var observedAt = DateTimeOffset.UtcNow;
                        var frame = _frameFactory.Create(Interlocked.Increment(ref _frameId), observedAt, decoded);
                        _frames.Publish(frame);
                    }

                    if (cancellationToken.IsCancellationRequested) break;
                    if (_options.Kind == VideoSourceKind.File)
                    {
                        PublishStatus(VideoSourceState.Completed, "Local video playback completed.");
                        break;
                    }

                    await DelayReconnectAsync(++attempt, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    if (_options.Kind == VideoSourceKind.File)
                    {
                        PublishStatus(VideoSourceState.Faulted, $"Local video failed ({exception.GetType().Name}).");
                        break;
                    }

                    await DelayReconnectAsync(++attempt, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    if (capture is not null) ReleaseActiveCapture(capture);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            PublishStatus(VideoSourceState.Faulted, $"Video source failed ({exception.GetType().Name}).");
        }
        finally
        {
            _frames.Complete();
        }
    }

    private IVideoCaptureSession OpenCapture()
    {
        if (_options.Kind != VideoSourceKind.Usb)
        {
            return _captureFactory.Open(_options, VideoCaptureBackend.Ffmpeg);
        }

        IVideoCaptureSession? mediaFoundation = null;
        try
        {
            mediaFoundation = _captureFactory.Open(_options, VideoCaptureBackend.MediaFoundation);
            if (mediaFoundation.IsOpened) return mediaFoundation;
        }
        catch
        {
            // MSMF failures still permit the required DirectShow fallback.
        }
        mediaFoundation?.Dispose();
        return _captureFactory.Open(_options, VideoCaptureBackend.DirectShow);
    }

    private void SetActiveCapture(IVideoCaptureSession capture)
    {
        lock (_gate)
        {
            if (_runCancellation?.IsCancellationRequested == true)
            {
                capture.Dispose();
                throw new OperationCanceledException(_runCancellation.Token);
            }
            _activeCapture = capture;
        }
    }

    private void ReleaseActiveCapture(IVideoCaptureSession capture)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_activeCapture, capture)) _activeCapture = null;
        }
        capture.Dispose();
    }

    private void DisposeActiveCapture()
    {
        var capture = _activeCapture;
        _activeCapture = null;
        capture?.Dispose();
    }

    private async Task DelayReconnectAsync(int attempt, CancellationToken cancellationToken)
    {
        PublishStatus(
            _options.Kind == VideoSourceKind.Usb ? VideoSourceState.Offline : VideoSourceState.Reconnecting,
            _options.Kind == VideoSourceKind.Usb ? "USB camera is offline; retrying." : "Stream interrupted; reconnecting.",
            attempt);
        var delay = _reconnectPolicy.GetDelay(attempt - 1);
        if (delay == TimeSpan.Zero)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
        }
        else
        {
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
    }

    private void PublishStatus(VideoSourceState state, string detail, int attempt = 0) =>
        StatusChanged?.Invoke(new VideoSourceStatus(state, detail, attempt));
}
