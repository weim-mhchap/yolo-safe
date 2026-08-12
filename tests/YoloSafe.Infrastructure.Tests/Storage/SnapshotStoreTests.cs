using YoloSafe.Infrastructure.Storage;
using YoloSafe.Infrastructure.Video;

namespace YoloSafe.Infrastructure.Tests.Storage;

public sealed class SnapshotStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "YoloSafeTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SaveAsync_WritesJpegUnderDatedSnapshotsDirectory()
    {
        var store = new SnapshotStore(_directory);
        using var frame = VideoFrame.CopyFromBgr(7, DateTimeOffset.UnixEpoch, 2, 2,
        [
            0, 0, 255, 0, 255, 0,
            255, 0, 0, 255, 255, 255
        ]);
        var eventId = Guid.Parse("11111111-2222-3333-4444-555555555555");

        var result = await store.SaveAsync(frame, eventId, new DateTimeOffset(2026, 8, 12, 1, 2, 3, TimeSpan.Zero));

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("Snapshots/2026/08/12/11111111-2222-3333-4444-555555555555.jpg", result.RelativePath);
        var bytes = await File.ReadAllBytesAsync(Path.Combine(_directory, result.RelativePath!.Replace('/', Path.DirectorySeparatorChar)));
        Assert.Equal(0xff, bytes[0]);
        Assert.Equal(0xd8, bytes[1]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }
}
