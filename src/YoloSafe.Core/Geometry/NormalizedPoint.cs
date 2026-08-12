namespace YoloSafe.Core.Geometry;

/// <summary>
/// A point expressed as a fraction of its source frame dimensions.
/// </summary>
public readonly record struct NormalizedPoint
{
    public NormalizedPoint(float x, float y)
    {
        X = ValidateCoordinate(x, nameof(x));
        Y = ValidateCoordinate(y, nameof(y));
    }

    public float X { get; }

    public float Y { get; }

    public void Deconstruct(out float x, out float y)
    {
        x = X;
        y = Y;
    }

    internal static float ValidateCoordinate(float value, string parameterName)
    {
        if (float.IsNaN(value) || float.IsInfinity(value) || value is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(parameterName, value, "Normalized coordinates must be finite values in the range [0, 1].");
        }

        return value;
    }
}
