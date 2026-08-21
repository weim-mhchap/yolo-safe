using System.Threading.Channels;
using YoloSafe.Server.Contracts;

namespace YoloSafe.Server.Runtime;

public sealed record CameraRuntimeSnapshot(
    string State,
    string Detail,
    double PreviewFps,
    double InferenceFps,
    double LatencyMs,
    long DroppedFrames,
    int QueueDepth,
    IReadOnlyList<DetectionBoxDto> Boxes)
{
    public static CameraRuntimeSnapshot Offline(string detail) =>
        new("offline", detail, 0, 0, 0, 0, 0, Array.Empty<DetectionBoxDto>());
}

public sealed record CameraStreamPacket(StreamFrameMetadataDto Metadata, byte[] JpegBytes);

public sealed class CameraStreamSubscription(
    ChannelReader<CameraStreamPacket> frames,
    Func<ValueTask> release) : IAsyncDisposable
{
    private int _released;
    public ChannelReader<CameraStreamPacket> Frames { get; } = frames;

    public ValueTask DisposeAsync() => Interlocked.Exchange(ref _released, 1) == 0 ? release() : ValueTask.CompletedTask;
}
