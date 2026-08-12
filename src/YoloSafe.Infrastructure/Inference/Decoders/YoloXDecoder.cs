using YoloSafe.Core.Models;

namespace YoloSafe.Infrastructure.Inference.Decoders;

/// <summary>Decodes a raw YOLOX [1, anchors, 5 + classes] tensor and performs class-aware NMS.</summary>
public sealed class YoloXDecoder
{
    public IReadOnlyList<Detection> Decode(
        ReadOnlySpan<float> output,
        int rows,
        int columns,
        IReadOnlyList<string> labels,
        LetterboxMap map,
        float confidenceThreshold,
        float nmsThreshold,
        IReadOnlyList<int> strides)
    {
        if (rows <= 0 || columns != labels.Count + 5 || output.Length != checked(rows * columns))
        {
            throw new InvalidDataException("The YOLOX output columns do not match the labels or tensor length.");
        }

        var expectedRows = strides.Sum(stride =>
            (map.TargetWidth / stride) * (map.TargetHeight / stride));
        if (expectedRows != rows)
        {
            throw new InvalidDataException($"The YOLOX output rows ({rows}) do not match the configured grids ({expectedRows}).");
        }

        var candidates = new List<Detection>();
        var rowIndex = 0;
        foreach (var stride in strides)
        {
            var gridWidth = map.TargetWidth / stride;
            var gridHeight = map.TargetHeight / stride;
            for (var gridY = 0; gridY < gridHeight; gridY++)
            {
                for (var gridX = 0; gridX < gridWidth; gridX++, rowIndex++)
                {
                    var offset = rowIndex * columns;
                    var objectness = output[offset + 4];
                    if (!float.IsFinite(objectness) || objectness <= 0)
                    {
                        continue;
                    }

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

                    var centerX = (output[offset] + gridX) * stride;
                    var centerY = (output[offset + 1] + gridY) * stride;
                    var width = MathF.Exp(Math.Clamp(output[offset + 2], -20f, 20f)) * stride;
                    var height = MathF.Exp(Math.Clamp(output[offset + 3], -20f, 20f)) * stride;
                    if (!float.IsFinite(centerX) || !float.IsFinite(centerY) ||
                        !float.IsFinite(width) || !float.IsFinite(height) || width <= 0 || height <= 0)
                    {
                        continue;
                    }

                    if (map.TryToSource(
                        centerX - (width / 2),
                        centerY - (height / 2),
                        centerX + (width / 2),
                        centerY + (height / 2),
                        out var bounds))
                    {
                        candidates.Add(new Detection(labels[classIndex], confidence, bounds));
                    }
                }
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
