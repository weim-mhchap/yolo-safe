using System.Runtime.InteropServices;
using OpenCvSharp;
using YoloSafe.Infrastructure.Video;

namespace YoloSafe.Infrastructure.Storage;

public sealed record SnapshotSaveResult(bool Succeeded, string? RelativePath, string? Error)
{
    public static SnapshotSaveResult Success(string relativePath) => new(true, relativePath, null);

    public static SnapshotSaveResult Failure(string error) => new(false, null, error);
}

public interface ISnapshotStore
{
    ValueTask<SnapshotSaveResult> SaveAsync(
        VideoFrame frame,
        Guid eventId,
        DateTimeOffset triggeredAt,
        CancellationToken cancellationToken = default);
}

/// <summary>Writes alarm evidence below Data/Snapshots using dated, relative paths.</summary>
public sealed class SnapshotStore : ISnapshotStore
{
    private readonly string _dataRoot;

    public SnapshotStore(string dataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        _dataRoot = Path.GetFullPath(dataRoot);
        Directory.CreateDirectory(_dataRoot);
    }

    public async ValueTask<SnapshotSaveResult> SaveAsync(
        VideoFrame frame,
        Guid eventId,
        DateTimeOffset triggeredAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var utc = triggeredAt.UtcDateTime;
        var relativePath = Path.Combine(
            "Snapshots",
            utc.ToString("yyyy"),
            utc.ToString("MM"),
            utc.ToString("dd"),
            $"{eventId:D}.jpg");
        var destination = Path.GetFullPath(Path.Combine(_dataRoot, relativePath));
        if (!IsBelowRoot(destination))
        {
            return SnapshotSaveResult.Failure("Snapshot path escaped the configured data directory.");
        }

        var temporary = destination + ".tmp";
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            using var image = new Mat(frame.Height, frame.Width, MatType.CV_8UC3);
            var pixels = frame.BgrPixels.ToArray();
            Marshal.Copy(pixels, 0, image.Data, pixels.Length);
            if (!Cv2.ImEncode(".jpg", image, out var encoded))
            {
                return SnapshotSaveResult.Failure("OpenCV could not encode the snapshot.");
            }

            await File.WriteAllBytesAsync(temporary, encoded, cancellationToken).ConfigureAwait(false);
            File.Move(temporary, destination, overwrite: true);
            return SnapshotSaveResult.Success(relativePath.Replace(Path.DirectorySeparatorChar, '/'));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return SnapshotSaveResult.Failure($"Snapshot save failed ({exception.GetType().Name}).");
        }
        finally
        {
            try
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            catch
            {
                // Best-effort cleanup; the primary save result remains authoritative.
            }
        }
    }

    private bool IsBelowRoot(string path)
    {
        var relative = Path.GetRelativePath(_dataRoot, path);
        return relative != ".." &&
               !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
               !Path.IsPathRooted(relative);
    }
}
