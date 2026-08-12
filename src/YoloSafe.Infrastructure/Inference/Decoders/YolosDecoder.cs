using YoloSafe.Core.Models;

namespace YoloSafe.Infrastructure.Inference.Decoders;

/// <summary>Decodes a deployment-friendly YOLOS tensor [1, queries, 5 + classes].</summary>
public sealed class YolosDecoder
{
    public IReadOnlyList<Detection> Decode(
        ReadOnlySpan<float> output,
        int rows,
        int columns,
        IReadOnlyList<string> labels,
        LetterboxMap map,
        float confidenceThreshold,
        float nmsThreshold)
    {
        if (rows <= 0 || columns != labels.Count + 5 || output.Length != checked(rows * columns))
        {
            throw new InvalidDataException("The YOLOS output columns do not match the labels or tensor length.");
        }

        var candidates = new List<Detection>();
        for (var row = 0; row < rows; row++)
        {
            var offset = row * columns;
            var objectness = output[offset + 4];
            var classIndex = 0;
            var classConfidence = output[offset + 5];
            for (var index = 1; index < labels.Count; index++)
            {
                if (output[offset + 5 + index] > classConfidence)
                {
                    classIndex = index;
                    classConfidence = output[offset + 5 + index];
                }
            }

            var confidence = objectness * classConfidence;
            if (!float.IsFinite(confidence) || confidence < confidenceThreshold)
            {
                continue;
            }

            var centerX = output[offset] * map.TargetWidth;
            var centerY = output[offset + 1] * map.TargetHeight;
            var width = output[offset + 2] * map.TargetWidth;
            var height = output[offset + 3] * map.TargetHeight;
            if (map.TryToSource(
                    centerX - width / 2,
                    centerY - height / 2,
                    centerX + width / 2,
                    centerY + height / 2,
                    out var bounds))
            {
                candidates.Add(new Detection(labels[classIndex], confidence, bounds));
            }
        }

        var kept = new List<Detection>();
        foreach (var candidate in candidates.OrderByDescending(candidate => candidate.Confidence))
        {
            if (kept.Any(existing =>
                    string.Equals(existing.Label, candidate.Label, StringComparison.OrdinalIgnoreCase) &&
                    existing.Bounds.IntersectionOverUnion(candidate.Bounds) > nmsThreshold))
            {
                continue;
            }

            kept.Add(candidate);
        }

        return kept;
    }
}
