namespace YoloSafe.Core.Configuration;

/// <summary>
/// Validated, persisted thresholds for one behavior strategy.
/// </summary>
public sealed record StrategyProfile
{
    private string _violationType = string.Empty;
    private string _strategyType = string.Empty;
    private float _minimumConfidence;
    private TimeSpan _triggerDuration;
    private TimeSpan _missTolerance;
    private TimeSpan _cooldown;
    private float _minimumAssociationScore;
    private float _minimumAssociationScoreGap;
    private float _associationDistanceThreshold;
    private float _personExpansionRatio;

    public string ViolationType
    {
        get => _violationType;
        init => _violationType = RequireName(value, nameof(ViolationType));
    }

    public string StrategyType
    {
        get => _strategyType;
        init => _strategyType = RequireName(value, nameof(StrategyType));
    }

    public bool Enabled { get; init; } = true;

    public float MinimumConfidence
    {
        get => _minimumConfidence;
        init => _minimumConfidence = ValidateRatio(value, nameof(MinimumConfidence));
    }

    public TimeSpan TriggerDuration
    {
        get => _triggerDuration;
        init => _triggerDuration = ValidateDuration(value, nameof(TriggerDuration));
    }

    public TimeSpan MissTolerance
    {
        get => _missTolerance;
        init => _missTolerance = ValidateDuration(value, nameof(MissTolerance));
    }

    public TimeSpan Cooldown
    {
        get => _cooldown;
        init => _cooldown = ValidateDuration(value, nameof(Cooldown));
    }

    public float MinimumAssociationScore
    {
        get => _minimumAssociationScore;
        init => _minimumAssociationScore = ValidateRatio(value, nameof(MinimumAssociationScore));
    }

    public float MinimumAssociationScoreGap
    {
        get => _minimumAssociationScoreGap;
        init => _minimumAssociationScoreGap = ValidateRatio(value, nameof(MinimumAssociationScoreGap));
    }

    public float AssociationDistanceThreshold
    {
        get => _associationDistanceThreshold;
        init => _associationDistanceThreshold = ValidateRatio(value, nameof(AssociationDistanceThreshold));
    }

    public float PersonExpansionRatio
    {
        get => _personExpansionRatio;
        init => _personExpansionRatio = ValidateNonNegativeFinite(value, nameof(PersonExpansionRatio));
    }

    public static StrategyProfile PhoneDefaults() => new()
    {
        ViolationType = "Phone",
        StrategyType = "Proximity",
        MinimumConfidence = .5f,
        TriggerDuration = TimeSpan.FromSeconds(2),
        MissTolerance = TimeSpan.FromMilliseconds(500),
        Cooldown = TimeSpan.FromSeconds(5),
        MinimumAssociationScore = .5f,
        MinimumAssociationScoreGap = .15f,
        AssociationDistanceThreshold = .35f,
        PersonExpansionRatio = .15f
    };

    public static StrategyProfile HelmetDefaults() => new()
    {
        ViolationType = "Helmet",
        StrategyType = "HeadCoverage",
        MinimumConfidence = .5f,
        TriggerDuration = TimeSpan.FromSeconds(1),
        MissTolerance = TimeSpan.FromMilliseconds(500),
        Cooldown = TimeSpan.FromSeconds(5),
        MinimumAssociationScore = .5f,
        MinimumAssociationScoreGap = .15f,
        AssociationDistanceThreshold = .35f,
        PersonExpansionRatio = .1f
    };

    private static string RequireName(string? value, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("A non-empty value is required.", propertyName);
        }

        return value;
    }

    private static TimeSpan ValidateDuration(TimeSpan value, string propertyName)
    {
        if (value < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(propertyName, value, "Durations cannot be negative.");
        }

        return value;
    }

    private static float ValidateRatio(float value, string propertyName)
    {
        if (float.IsNaN(value) || float.IsInfinity(value) || value is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(propertyName, value, "The value must be finite and in the range [0, 1].");
        }

        return value;
    }

    private static float ValidateNonNegativeFinite(float value, string propertyName)
    {
        if (float.IsNaN(value) || float.IsInfinity(value) || value < 0)
        {
            throw new ArgumentOutOfRangeException(propertyName, value, "The value must be finite and non-negative.");
        }

        return value;
    }
}
