using System.Globalization;
using YoloSafe.App.Converters;

namespace YoloSafe.App.Tests.Converters;

public sealed class MirroredNormalizedLeftConverterTests
{
    [Theory]
    [InlineData(false, 100, 200)]
    [InlineData(true, 700, 200)]
    public void Convert_MirrorsBoxPositionWithoutTransformingItsContent(
        bool mirrored,
        double expectedLeft,
        double expectedWidth)
    {
        var converter = new MirroredNormalizedLeftConverter();

        var left = converter.Convert(
            [.1d, .2d, 1000d, mirrored],
            typeof(double),
            null!,
            CultureInfo.InvariantCulture);
        var width = new NormalizedCoordinateConverter().Convert(
            [.2d, 1000d],
            typeof(double),
            null!,
            CultureInfo.InvariantCulture);

        Assert.Equal(expectedLeft, left);
        Assert.Equal(expectedWidth, width);
    }
}
