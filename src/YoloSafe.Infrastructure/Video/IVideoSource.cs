namespace YoloSafe.Infrastructure.Video;

public enum VideoSourceKind
{
    Rtsp,
    Usb,
    File
}

public enum VideoSourceState
{
    Stopped,
    Connecting,
    Streaming,
    Reconnecting,
    Offline,
    Completed,
    Faulted
}

public sealed record VideoSourceStatus(VideoSourceState State, string Detail, int Attempt = 0);

public interface IVideoSource : IAsyncDisposable
{
    string Id { get; }

    event Action<VideoSourceStatus>? StatusChanged;

    Task StartAsync(CancellationToken cancellationToken = default);

    IAsyncEnumerable<VideoFrame> Frames(CancellationToken cancellationToken = default);

    Task StopAsync(CancellationToken cancellationToken = default);
}
