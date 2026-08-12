using System.Runtime.InteropServices;
using OpenCvSharp;
using YoloSafe.Core.Geometry;
using YoloSafe.Infrastructure.Video;

namespace YoloSafe.Infrastructure.Storage;

public sealed record SnapshotSaveResult(bool Succeeded, string? RelativePath, string? Error, string? InferenceRelativePath = null)
{
    public static SnapshotSaveResult Success(string relativePath, string? inferenceRelativePath = null) =>
        new(true, relativePath, null, inferenceRelativePath);

    public static SnapshotSaveResult Failure(string error) => new(false, null, error);
}

public sealed record SnapshotAnnotation(string Label, float Confidence, NormalizedRect Bounds);

public sealed record SnapshotEvidence(
    string ViolationType,
    int TrackId,
    float AlarmConfidence,
    IReadOnlyList<SnapshotAnnotation> Annotations);

public static class SnapshotPathConvention
{
    public static string GetInferencePath(string originalPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(originalPath);
        var extension = Path.GetExtension(originalPath);
        return Path.Combine(
            Path.GetDirectoryName(originalPath) ?? string.Empty,
            $"{Path.GetFileNameWithoutExtension(originalPath)}.inference{extension}");
    }
}

public interface ISnapshotStore
{
    ValueTask<SnapshotSaveResult> SaveAsync(
        VideoFrame frame,
        Guid eventId,
        DateTimeOffset triggeredAt,
        CancellationToken cancellationToken = default);

    ValueTask<SnapshotSaveResult> SaveEvidenceAsync(
        VideoFrame frame,
        Guid eventId,
        DateTimeOffset triggeredAt,
        SnapshotEvidence evidence,
        CancellationToken cancellationToken = default) =>
        SaveAsync(frame, eventId, triggeredAt, cancellationToken);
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
        return await SaveCoreAsync(frame, relativePath, null, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<SnapshotSaveResult> SaveEvidenceAsync(
        VideoFrame frame,
        Guid eventId,
        DateTimeOffset triggeredAt,
        SnapshotEvidence evidence,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        var utc = triggeredAt.UtcDateTime;
        var relativePath = Path.Combine(
            "Snapshots", utc.ToString("yyyy"), utc.ToString("MM"), utc.ToString("dd"), $"{eventId:D}.jpg");
        return await SaveCoreAsync(frame, relativePath, evidence, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<SnapshotSaveResult> SaveCoreAsync(
        VideoFrame frame,
        string relativePath,
        SnapshotEvidence? evidence,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var destination = Path.GetFullPath(Path.Combine(_dataRoot, relativePath));
        var inferenceDestination = evidence is null ? null : SnapshotPathConvention.GetInferencePath(destination);
        if (!IsBelowRoot(destination))
        {
            return SnapshotSaveResult.Failure("Snapshot path escaped the configured data directory.");
        }

        if (inferenceDestination is not null && !IsBelowRoot(inferenceDestination))
        {
            return SnapshotSaveResult.Failure("Inference snapshot path escaped the configured data directory.");
        }

        var temporary = destination + ".tmp";
        var inferenceTemporary = inferenceDestination is null ? null : inferenceDestination + ".tmp";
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

            byte[]? inferenceEncoded = null;
            if (evidence is not null)
            {
                using var annotated = image.Clone();
                DrawEvidence(annotated, evidence);
                if (!Cv2.ImEncode(".jpg", annotated, out inferenceEncoded))
                {
                    return SnapshotSaveResult.Failure("OpenCV could not encode the inference snapshot.");
                }
            }

            await File.WriteAllBytesAsync(temporary, encoded, cancellationToken).ConfigureAwait(false);
            if (inferenceEncoded is not null && inferenceTemporary is not null)
            {
                await File.WriteAllBytesAsync(inferenceTemporary, inferenceEncoded, cancellationToken).ConfigureAwait(false);
            }
            File.Move(temporary, destination, overwrite: true);
            if (inferenceDestination is not null)
            {
                File.Move(inferenceTemporary!, inferenceDestination, overwrite: true);
            }
            return SnapshotSaveResult.Success(
                relativePath.Replace(Path.DirectorySeparatorChar, '/'),
                inferenceDestination is null
                    ? null
                    : Path.GetRelativePath(_dataRoot, inferenceDestination).Replace(Path.DirectorySeparatorChar, '/'));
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
                if (inferenceTemporary is not null && File.Exists(inferenceTemporary)) File.Delete(inferenceTemporary);
            }
            catch
            {
                // Best-effort cleanup; the primary save result remains authoritative.
            }
        }
    }

    private static void DrawEvidence(Mat image, SnapshotEvidence evidence)
    {
        var scale = Math.Max(1d, image.Width / 960d);
        var lineThickness = Math.Max(2, (int)Math.Round(2 * scale));
        foreach (var annotation in evidence.Annotations)
        {
            var bounds = annotation.Bounds;
            var left = Math.Clamp((int)Math.Round(bounds.X * image.Width), 0, image.Width - 1);
            var top = Math.Clamp((int)Math.Round(bounds.Y * image.Height), 0, image.Height - 1);
            var right = Math.Clamp((int)Math.Round(bounds.Right * image.Width), left + 1, image.Width);
            var bottom = Math.Clamp((int)Math.Round(bounds.Bottom * image.Height), top + 1, image.Height);
            var color = GetColor(annotation.Label);
            Cv2.Rectangle(image, new Rect(left, top, right - left, bottom - top), color, lineThickness, LineTypes.AntiAlias);

            var text = $"{annotation.Label} {annotation.Confidence:P0}";
            var fontScale = .55 * scale;
            var textThickness = Math.Max(1, (int)Math.Round(scale));
            var textSize = Cv2.GetTextSize(text, HersheyFonts.HersheySimplex, fontScale, textThickness, out var baseline);
            var textTop = Math.Max(0, top - textSize.Height - baseline - 8);
            var textRight = Math.Min(image.Width, left + textSize.Width + 10);
            Cv2.Rectangle(image, new Rect(left, textTop, Math.Max(1, textRight - left), textSize.Height + baseline + 8), color, -1);
            Cv2.PutText(image, text, new Point(left + 5, textTop + textSize.Height + 2),
                HersheyFonts.HersheySimplex, fontScale, Scalar.White, textThickness, LineTypes.AntiAlias);
        }

        var banner = $"ALARM {evidence.ViolationType}  T{evidence.TrackId}  {evidence.AlarmConfidence:P0}";
        var bannerScale = .75 * scale;
        var bannerThickness = Math.Max(1, (int)Math.Round(2 * scale));
        var bannerSize = Cv2.GetTextSize(banner, HersheyFonts.HersheySimplex, bannerScale, bannerThickness, out var bannerBaseline);
        Cv2.Rectangle(image, new Rect(0, 0, Math.Min(image.Width, bannerSize.Width + 24), bannerSize.Height + bannerBaseline + 16),
            new Scalar(45, 45, 210), -1);
        Cv2.PutText(image, banner, new Point(12, bannerSize.Height + 6), HersheyFonts.HersheySimplex,
            bannerScale, Scalar.White, bannerThickness, LineTypes.AntiAlias);
    }

    private static Scalar GetColor(string label)
    {
        var normalized = label.ToLowerInvariant();
        if (normalized.StartsWith("person", StringComparison.Ordinal)) return new Scalar(235, 190, 40);
        return normalized switch
        {
            "helmet" => new Scalar(80, 210, 90),
            "head" or "no-mask" or "no-vest" => new Scalar(70, 70, 235),
            "phone" => new Scalar(30, 180, 245),
            _ => new Scalar(230, 150, 70)
        };
    }

    private bool IsBelowRoot(string path)
    {
        var relative = Path.GetRelativePath(_dataRoot, path);
        return relative != ".." &&
               !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
               !Path.IsPathRooted(relative);
    }
}
