using YoloSafe.Core.Geometry;
using YoloSafe.Infrastructure.Inference;

namespace YoloSafe.Infrastructure.Tests.Inference;

public sealed class ImageTensorPreprocessorTests
{
    [Fact]
    public void Letterbox_RoundTripsNormalizedBoxToOriginalCoordinates()
    {
        var map = LetterboxMap.Create(1920, 1080, 640, 640);
        var expected = new NormalizedRect(.25f, .2f, .1f, .3f);

        var actual = map.ToSource(map.ToModel(expected));

        AssertRectClose(expected, actual);
    }

    [Fact]
    public void Preprocess_RgbPixelToNchw_AppliesChannelOrderScaleMeanAndStd()
    {
        var frame = new RgbImageFrame(1, 1, new byte[] { 10, 20, 30 });
        var contract = new FixedModelInput
        {
            Width = 1,
            Height = 1,
            ColorOrder = "BGR",
            Scale = .1f,
            Mean = [1f, 1f, 1f],
            Std = [1f, 2f, 4f]
        };

        using var image = new ImageTensorPreprocessor().Preprocess(frame, contract);

        Assert.Equal([2f, .5f, 0f], image.Tensor.Span.ToArray());
        Assert.Equal([1, 3, 1, 1], image.Dimensions);
    }

    private static void AssertRectClose(NormalizedRect expected, NormalizedRect actual)
    {
        Assert.Equal(expected.X, actual.X, 4);
        Assert.Equal(expected.Y, actual.Y, 4);
        Assert.Equal(expected.Width, actual.Width, 4);
        Assert.Equal(expected.Height, actual.Height, 4);
    }
}
