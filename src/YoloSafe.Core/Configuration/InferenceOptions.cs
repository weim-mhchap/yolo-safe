namespace YoloSafe.Core.Configuration;

public enum InferenceDevice
{
    Auto,
    Cuda,
    Cpu
}

/// <summary>
/// Validated runtime options shared by model adapters.
/// </summary>
public sealed record InferenceOptions
{
    private int _inputWidth = 640;
    private int _inputHeight = 640;
    private float _confidenceThreshold = .5f;
    private float _nonMaximumSuppressionThreshold = .45f;
    private TimeSpan _maximumResultAge = TimeSpan.FromSeconds(1);

    public InferenceDevice Device { get; init; } = InferenceDevice.Auto;

    public bool AllowCpuFallback { get; init; } = true;

    public int InputWidth
    {
        get => _inputWidth;
        init => _inputWidth = ValidateDimension(value, nameof(InputWidth));
    }

    public int InputHeight
    {
        get => _inputHeight;
        init => _inputHeight = ValidateDimension(value, nameof(InputHeight));
    }

    public float ConfidenceThreshold
    {
        get => _confidenceThreshold;
        init => _confidenceThreshold = ValidateRatio(value, nameof(ConfidenceThreshold));
    }

    public float NonMaximumSuppressionThreshold
    {
        get => _nonMaximumSuppressionThreshold;
        init => _nonMaximumSuppressionThreshold = ValidateRatio(value, nameof(NonMaximumSuppressionThreshold));
    }

    public TimeSpan MaximumResultAge
    {
        get => _maximumResultAge;
        init => _maximumResultAge = value >= TimeSpan.Zero
            ? value
            : throw new ArgumentOutOfRangeException(nameof(MaximumResultAge), value, "The maximum result age cannot be negative.");
    }

    private static int ValidateDimension(int value, string propertyName) => value > 0
        ? value
        : throw new ArgumentOutOfRangeException(propertyName, value, "Model input dimensions must be greater than zero.");

    private static float ValidateRatio(float value, string propertyName) =>
        !float.IsNaN(value) && !float.IsInfinity(value) && value is >= 0 and <= 1
            ? value
            : throw new ArgumentOutOfRangeException(propertyName, value, "The value must be finite and in the range [0, 1].");
}
