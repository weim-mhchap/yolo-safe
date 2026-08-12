using System.Runtime.InteropServices;
using System.Threading.Channels;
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
    private VideoSourceOptions(string id, VideoSourceKind kind, string? address, int? deviceIndex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Id = id;
        Kind = kind;
        Address = address;
        DeviceIndex = deviceIndex;
    }

    public string Id { get; }

    public VideoSourceKind Kind { get; }

    public string? Address { get; }

    public int? DeviceIndex { get; }

    public static VideoSourceOptions Rtsp(string id, string address)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        return new VideoSourceOptions(id, VideoSourceKind.Rtsp, address, null);
    }

    public static VideoSourceOptions File(string id, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return new VideoSourceOptions(id, VideoSourceKind.File, path, null);
    }

    public static VideoSourceOptions Usb(string id, int deviceIndex)
    {
        if (deviceIndex < 0) throw new ArgumentOutOfRangeException(nameof(deviceIndex));
        return new VideoSourceOptions(id, VideoSourceKind.Usb, null, deviceIndex);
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

public sealed class OpenCvVideoCaptureFactory : IVideoCaptureFactory
{
    public IVideoCaptureSession Open(VideoSourceOptions options, VideoCaptureBackend backend) =>
        new OpenCvVideoCaptureSession(options, backend);
}

internal sealed class OpenCvVideoCaptureSession : IVideoCaptureSession
{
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
            : new VideoCapture(options.Address!, api);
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
    private readonly Channel<VideoFrame> _frames = Channel.CreateUnbounded<VideoFrame>(new UnboundedChannelOptions
    {
        SingleReader = true,
        SingleWriter = true
    });
    private readonly object _gate = new();
    private CancellationTokenSource? _runCancellation;
    private Task? _readerTask;
    private bool _disposed;
    private long _frameId;

    public OpenCvVideoSource(
        VideoSourceOptions options,
        IVideoCaptureFactory? captureFactory = null,
        ReconnectPolicy? reconnectPolicy = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _captureFactory = captureFactory ?? new OpenCvVideoCaptureFactory();
        _reconnectPolicy = reconnectPolicy ?? ReconnectPolicy.Default;
    }

    public string Id => _options.Id;

    public event Action<VideoSourceStatus>? StatusChanged;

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

    public IAsyncEnumerable<VideoFrame> Frames(CancellationToken cancellationToken = default) =>
        _frames.Reader.ReadAllAsync(cancellationToken);

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        Task? reader;
        lock (_gate)
        {
            reader = _readerTask;
            _runCancellation?.Cancel();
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
                using var capture = OpenCapture();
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

                attempt = 0;
                PublishStatus(VideoSourceState.Streaming, "Video is streaming.");
                while (!cancellationToken.IsCancellationRequested && capture.TryRead(out var decoded))
                {
                    var capturedAt = DateTimeOffset.UtcNow;
                    var sourceTimestamp = _options.Kind == VideoSourceKind.File && decoded.MediaTimestamp is { } mediaTimestamp
                        ? DateTimeOffset.UnixEpoch + mediaTimestamp
                        : capturedAt;
                    var frame = VideoFrame.CopyFromBgr(
                        Interlocked.Increment(ref _frameId),
                        sourceTimestamp,
                        decoded.Width,
                        decoded.Height,
                        decoded.BgrPixels,
                        capturedAt);
                    try
                    {
                        await _frames.Writer.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
                    }
                    catch
                    {
                        frame.Dispose();
                        throw;
                    }
                }

                if (cancellationToken.IsCancellationRequested) break;
                if (_options.Kind == VideoSourceKind.File)
                {
                    PublishStatus(VideoSourceState.Completed, "Local video playback completed.");
                    break;
                }

                await DelayReconnectAsync(++attempt, cancellationToken).ConfigureAwait(false);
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
            _frames.Writer.TryComplete();
        }
    }

    private IVideoCaptureSession OpenCapture()
    {
        if (_options.Kind != VideoSourceKind.Usb)
        {
            return _captureFactory.Open(_options, VideoCaptureBackend.Ffmpeg);
        }

        var mediaFoundation = _captureFactory.Open(_options, VideoCaptureBackend.MediaFoundation);
        if (mediaFoundation.IsOpened) return mediaFoundation;
        mediaFoundation.Dispose();
        return _captureFactory.Open(_options, VideoCaptureBackend.DirectShow);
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
