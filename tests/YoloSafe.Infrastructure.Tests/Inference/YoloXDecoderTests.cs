using YoloSafe.Infrastructure.Inference;
using YoloSafe.Infrastructure.Inference.Decoders;

namespace YoloSafe.Infrastructure.Tests.Inference;

public sealed class YoloXDecoderTests
{
    [Fact]
    public void Decode_MultipliesObjectnessAndClassConfidenceAndMapsBoxToSource()
    {
        var output = EmptyOutput(rows: 4, columns: 7);
        SetRow(output, 0, 7, .5f, .5f, 0f, 0f, .8f, .25f, .75f);
        var map = LetterboxMap.Create(16, 8, 16, 16);

        var detections = new YoloXDecoder().Decode(
            output, rows: 4, columns: 7, ["person", "phone"], map,
            confidenceThreshold: .5f, nmsThreshold: .5f, strides: [8]);

        var detection = Assert.Single(detections);
        Assert.Equal("phone", detection.Label);
        Assert.Equal(.6f, detection.Confidence, 4);
        Assert.Equal(0f, detection.Bounds.X, 4);
        Assert.Equal(0f, detection.Bounds.Y, 4);
        Assert.Equal(.5f, detection.Bounds.Width, 4);
        Assert.Equal(.5f, detection.Bounds.Height, 4);
    }

    [Fact]
    public void Decode_ClassAwareNms_SuppressesOverlapOnlyWithinSameClass()
    {
        var output = EmptyOutput(rows: 4, columns: 7);
        SetRow(output, 0, 7, .5f, .5f, .7f, .7f, .95f, .90f, .05f);
        SetRow(output, 1, 7, -.5f, .5f, .7f, .7f, .90f, .85f, .05f);
        SetRow(output, 2, 7, .5f, -.5f, .7f, .7f, .92f, .05f, .90f);
        var map = LetterboxMap.Create(16, 16, 16, 16);

        var detections = new YoloXDecoder().Decode(
            output, rows: 4, columns: 7, ["person", "phone"], map,
            confidenceThreshold: .5f, nmsThreshold: .3f, strides: [8]);

        Assert.Equal(2, detections.Count);
        Assert.Single(detections, detection => detection.Label == "person");
        Assert.Single(detections, detection => detection.Label == "phone");
    }

    [Fact]
    public void Decode_RowCountDoesNotMatchYoloXGrid_ThrowsContractError()
    {
        var output = EmptyOutput(rows: 3, columns: 7);

        var exception = Assert.Throws<InvalidDataException>(() => new YoloXDecoder().Decode(
            output, rows: 3, columns: 7, ["person", "phone"],
            LetterboxMap.Create(16, 16, 16, 16), .5f, .5f, [8]));

        Assert.Contains("rows", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static float[] EmptyOutput(int rows, int columns) =>
        Enumerable.Repeat(-20f, rows * columns).ToArray();

    private static void SetRow(float[] output, int row, int columns, params float[] values) =>
        values.CopyTo(output, row * columns);
}
