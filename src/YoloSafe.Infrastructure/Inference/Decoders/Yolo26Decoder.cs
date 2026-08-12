using YoloSafe.Core.Models;

namespace YoloSafe.Infrastructure.Inference.Decoders;

/// <summary>Decodes the YOLO26 end-to-end tensor [1, 300, 6] in xyxy/confidence/class format.</summary>
public sealed class Yolo26Decoder
{
    public IReadOnlyList<Detection> Decode(
        ReadOnlySpan<float> output,
        int rows,
        int columns,
        IReadOnlyList<string> labels,
        LetterboxMap map,
        float confidenceThreshold)
    {
        if (rows <= 0 || columns != 6 || output.Length != checked(rows * columns))
        {
            throw new InvalidDataException("The YOLO26 output must contain six values per detection row.");
        }

        var detections = new List<Detection>();
        for (var row = 0; row < rows; row++)
        {
            var offset = row * columns;
            var confidence = output[offset + 4];
            var classValue = output[offset + 5];
            if (!float.IsFinite(confidence) || confidence < confidenceThreshold ||
                !float.IsFinite(classValue))
            {
                continue;
            }

            var classIndex = (int)MathF.Round(classValue);
            if (classIndex < 0 || classIndex >= labels.Count || MathF.Abs(classValue - classIndex) > .01f)
            {
                continue;
            }

            if (map.TryToSource(
                    output[offset], output[offset + 1], output[offset + 2], output[offset + 3],
                    out var bounds))
            {
                detections.Add(new Detection(labels[classIndex], confidence, bounds));
            }
        }

        return detections;
    }
}
