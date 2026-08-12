namespace YoloSafe.Core.Models;

public enum EvidenceState
{
    Clear,
    Candidate,
    Unknown
}

/// <summary>
/// The current, explainable result of evaluating one behavior strategy for one tracked person.
/// </summary>
public sealed record BehaviorEvidence
{
    public BehaviorEvidence(EvidenceState state, float confidence, string strategyType, string? detail = null)
    {
        if (float.IsNaN(confidence) || float.IsInfinity(confidence) || confidence is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(confidence), confidence, "Evidence confidence must be finite and in the range [0, 1].");
        }

        if (string.IsNullOrWhiteSpace(strategyType))
        {
            throw new ArgumentException("A strategy type is required.", nameof(strategyType));
        }

        State = state;
        Confidence = confidence;
        StrategyType = strategyType;
        Detail = detail;
    }

    public EvidenceState State { get; init; }

    public float Confidence { get; init; }

    public string StrategyType { get; init; }

    public string? Detail { get; init; }
}
