namespace YoloSafe.Core.Geometry;

/// <summary>
/// An axis-aligned rectangle expressed as fractions of its source frame dimensions.
/// </summary>
public readonly record struct NormalizedRect
{
    public NormalizedRect(float x, float y, float width, float height)
    {
        X = NormalizedPoint.ValidateCoordinate(x, nameof(x));
        Y = NormalizedPoint.ValidateCoordinate(y, nameof(y));

        if (float.IsNaN(width) || float.IsInfinity(width) || width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "Normalized rectangle width must be finite and greater than zero.");
        }

        if (float.IsNaN(height) || float.IsInfinity(height) || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "Normalized rectangle height must be finite and greater than zero.");
        }

        if (width > 1 - x)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "The rectangle must remain within the normalized horizontal range.");
        }

        if (height > 1 - y)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "The rectangle must remain within the normalized vertical range.");
        }

        Width = width;
        Height = height;
    }

    public float X { get; }

    public float Y { get; }

    public float Width { get; }

    public float Height { get; }

    public float Right => X + Width;

    public float Bottom => Y + Height;

    public NormalizedPoint Center => new(X + (Width / 2), Y + (Height / 2));

    public bool Contains(NormalizedPoint point) =>
        point.X >= X && point.X <= Right && point.Y >= Y && point.Y <= Bottom;

    public float IntersectionOverUnion(NormalizedRect other)
    {
        var intersectionWidth = Math.Max(0, Math.Min(Right, other.Right) - Math.Max(X, other.X));
        var intersectionHeight = Math.Max(0, Math.Min(Bottom, other.Bottom) - Math.Max(Y, other.Y));
        var intersectionArea = intersectionWidth * intersectionHeight;
        var unionArea = (Width * Height) + (other.Width * other.Height) - intersectionArea;

        return unionArea <= 0 ? 0 : intersectionArea / unionArea;
    }
}
