using YoloSafe.Infrastructure.Inference;
using YoloSafe.Infrastructure.Inference.Decoders;

namespace YoloSafe.Infrastructure.Tests.Inference;

public sealed class Yolo26DecoderTests
{
    [Fact]
    public void Decode_EndToEndXyxyRows_MapsLabelsAndFiltersConfidence()
    {
        var output = new float[]
        {
            160, 160, 480, 480, .91f, 0,
            100, 100, 200, 200, .20f, 2
        };

        var detections = new Yolo26Decoder().Decode(
            output, 2, 6,
            ["helmet", "mask", "head"],
            LetterboxMap.Create(640, 480, 640, 640), .25f);

        var detection = Assert.Single(detections);
        Assert.Equal("helmet", detection.Label);
        Assert.Equal(.91f, detection.Confidence, 3);
        Assert.InRange(detection.Bounds.X, .249f, .251f);
        Assert.InRange(detection.Bounds.Y, .166f, .168f);
        Assert.InRange(detection.Bounds.Width, .499f, .501f);
        Assert.InRange(detection.Bounds.Height, .666f, .668f);
    }

    [Fact]
    public void Decode_InvalidClassIndex_SkipsRowWithoutThrowing()
    {
        var detections = new Yolo26Decoder().Decode(
            [10, 10, 20, 20, .9f, 99], 1, 6,
            ["helmet"], LetterboxMap.Create(640, 480, 640, 640), .25f);

        Assert.Empty(detections);
    }
}
