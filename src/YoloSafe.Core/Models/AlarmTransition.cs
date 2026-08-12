namespace YoloSafe.Core.Models;

public enum AlarmTransitionKind
{
    Started,
    Ended
}

/// <summary>
/// A single state-machine boundary for one tracked person's violation episode.
/// </summary>
public sealed record AlarmTransition(
    AlarmTransitionKind Kind,
    int TrackId,
    string ViolationType,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset TriggeredAt,
    DateTimeOffset? EndedAt,
    float MaximumConfidence);
