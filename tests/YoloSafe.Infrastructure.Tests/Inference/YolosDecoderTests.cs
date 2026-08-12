using YoloSafe.Infrastructure.Inference.Decoders;
using YoloSafe.Infrastructure.Inference;

namespace YoloSafe.Infrastructure.Tests.Inference;

public sealed class YolosDecoderTests
{
    [Fact]
    public void Decode_DirectNormalizedBoxes_ReturnsMappedDetectionAndAppliesNms()
    {
        var output = new float[]
        {
            .50f, .50f, .40f, .40f, 1f, .90f, .10f,
            .51f, .50f, .40f, .40f, 1f, .80f, .20f,
            .20f, .20f, .10f, .10f, 1f, .10f, .30f
        };

        var detections = new YolosDecoder().Decode(
            output, 3, 7, ["helmet", "no-helmet"],
            LetterboxMap.Create(640, 480, 640, 640), .5f, .45f);

        var detection = Assert.Single(detections);
        Assert.Equal("helmet", detection.Label);
        Assert.Equal(.9f, detection.Confidence, 3);
        Assert.InRange(detection.Bounds.X, .29f, .31f);
        Assert.InRange(detection.Bounds.Y, .23f, .24f);
    }

    [Fact]
    public void Decode_BoxCrossingFrameEdge_ClipsWithoutThrowing()
    {
        var output = new float[]
        {
            .98f, .50f, .20f, .20f, 1f, .90f
        };

        var detection = Assert.Single(new YolosDecoder().Decode(
            output, 1, 6, ["helmet"],
            LetterboxMap.Create(640, 480, 1333, 800), .5f, .45f));

        Assert.Equal("helmet", detection.Label);
        Assert.InRange(detection.Bounds.Right, .9999f, 1f);
    }
}
