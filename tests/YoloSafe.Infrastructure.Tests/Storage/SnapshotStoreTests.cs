using YoloSafe.Infrastructure.Storage;
using YoloSafe.Infrastructure.Video;
using YoloSafe.Core.Geometry;
using OpenCvSharp;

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

    [Fact]
    public async Task SaveEvidenceAsync_WritesOriginalAndDifferentInferenceImageWithBoxes()
    {
        var store = new SnapshotStore(_directory);
        using var frame = VideoFrame.CopyFromBgr(8, DateTimeOffset.UnixEpoch, 320, 240, new byte[320 * 240 * 3]);
        var eventId = Guid.Parse("22222222-3333-4444-5555-666666666666");
        var evidence = new SnapshotEvidence("Helmet", 7, .87f,
        [
            new SnapshotAnnotation("person T7", .92f, new NormalizedRect(.1f, .1f, .7f, .8f)),
            new SnapshotAnnotation("head", .87f, new NormalizedRect(.35f, .15f, .2f, .2f))
        ]);

        var result = await store.SaveEvidenceAsync(
            frame, eventId, new DateTimeOffset(2026, 8, 12, 1, 2, 3, TimeSpan.Zero), evidence);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("Snapshots/2026/08/12/22222222-3333-4444-5555-666666666666.jpg", result.RelativePath);
        Assert.Equal("Snapshots/2026/08/12/22222222-3333-4444-5555-666666666666.inference.jpg", result.InferenceRelativePath);
        var originalPath = Path.Combine(_directory, result.RelativePath!.Replace('/', Path.DirectorySeparatorChar));
        var inferencePath = Path.Combine(_directory, result.InferenceRelativePath!.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(originalPath));
        Assert.True(File.Exists(inferencePath));
        Assert.False((await File.ReadAllBytesAsync(originalPath)).SequenceEqual(await File.ReadAllBytesAsync(inferencePath)));
        using var inference = Cv2.ImRead(inferencePath);
        Assert.False(inference.Empty());
        Assert.True(Cv2.CountNonZero(inference.Reshape(1)) > 0);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, true);
        }
    }
}
