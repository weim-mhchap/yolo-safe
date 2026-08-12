namespace YoloSafe.Core.Geometry;

/// <summary>
/// An immutable polygon whose vertices are expressed in normalized frame coordinates.
/// </summary>
public sealed class NormalizedPolygon
{
    private const float EdgeTolerance = 0.000001f;
    private readonly NormalizedPoint[] _vertices;

    public NormalizedPolygon(IEnumerable<NormalizedPoint> vertices)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        _vertices = vertices.ToArray();

        if (_vertices.Length < 3)
        {
            throw new ArgumentException("A polygon must contain at least three vertices.", nameof(vertices));
        }
    }

    public IReadOnlyList<NormalizedPoint> Vertices => Array.AsReadOnly(_vertices);

    public bool Contains(NormalizedPoint point)
    {
        var inside = false;

        for (var current = 0; current < _vertices.Length; current++)
        {
            var next = (current + 1) % _vertices.Length;
            var start = _vertices[current];
            var end = _vertices[next];

            if (IsOnEdge(point, start, end))
            {
                return true;
            }

            var crossesHorizontalRay = (start.Y > point.Y) != (end.Y > point.Y);
            if (!crossesHorizontalRay)
            {
                continue;
            }

            var xAtPointY = start.X + ((point.Y - start.Y) * (end.X - start.X) / (end.Y - start.Y));
            if (xAtPointY > point.X)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private static bool IsOnEdge(NormalizedPoint point, NormalizedPoint start, NormalizedPoint end)
    {
        var crossProduct = ((point.Y - start.Y) * (end.X - start.X)) - ((point.X - start.X) * (end.Y - start.Y));
        if (Math.Abs(crossProduct) > EdgeTolerance)
        {
            return false;
        }

        return point.X >= Math.Min(start.X, end.X) - EdgeTolerance &&
               point.X <= Math.Max(start.X, end.X) + EdgeTolerance &&
               point.Y >= Math.Min(start.Y, end.Y) - EdgeTolerance &&
               point.Y <= Math.Max(start.Y, end.Y) + EdgeTolerance;
    }
}
