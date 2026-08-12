using YoloSafe.Core.Geometry;
using Xunit;

namespace YoloSafe.Core.Tests.Geometry;

public sealed class NormalizedPolygonTests
{
    [Fact]
    public void Contains_ReturnsTrue_ForPointInsideConcavePolygon()
    {
        var polygon = new NormalizedPolygon([
            new NormalizedPoint(0, 0),
            new NormalizedPoint(1, 0),
            new NormalizedPoint(1, .4f),
            new NormalizedPoint(.4f, .4f),
            new NormalizedPoint(.4f, 1),
            new NormalizedPoint(0, 1)
        ]);

        Assert.True(polygon.Contains(new NormalizedPoint(.2f, .8f)));
        Assert.False(polygon.Contains(new NormalizedPoint(.8f, .8f)));
    }

    [Fact]
    public void Contains_ReturnsTrue_ForPointOnPolygonEdge()
    {
        var polygon = new NormalizedPolygon([
            new NormalizedPoint(0, 0),
            new NormalizedPoint(1, 0),
            new NormalizedPoint(1, 1),
            new NormalizedPoint(0, 1)
        ]);

        Assert.True(polygon.Contains(new NormalizedPoint(.5f, 0)));
    }

    [Theory]
    [InlineData(-.01f, .5f)]
    [InlineData(.5f, 1.01f)]
    [InlineData(float.NaN, .5f)]
    [InlineData(float.PositiveInfinity, .5f)]
    public void Point_RejectsNonNormalizedCoordinates(float x, float y)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new NormalizedPoint(x, y));
    }

    [Fact]
    public void Polygon_RejectsFewerThanThreeVertices()
    {
        Assert.Throws<ArgumentException>(() => new NormalizedPolygon([
            new NormalizedPoint(0, 0),
            new NormalizedPoint(1, 0)
        ]));
    }
}
