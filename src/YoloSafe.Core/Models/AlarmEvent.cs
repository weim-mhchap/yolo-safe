namespace YoloSafe.Core.Models;

public enum AlarmDisposition
{
    Unhandled,
    Confirmed,
    FalsePositive
}

/// <summary>
/// Persistable alarm history record. Automated evidence and human disposition remain separate.
/// </summary>
public sealed record AlarmEvent(
    Guid EventId,
    string VideoSourceId,
    int TrackId,
    string ViolationType,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset TriggeredAt,
    DateTimeOffset? EndedAt,
    float MaximumConfidence,
    string StrategyProfileSnapshot,
    string ModelManifestSnapshot,
    string? SnapshotRelativePath,
    bool EvidenceSaved,
    AlarmDisposition Disposition = AlarmDisposition.Unhandled,
    string? DispositionBy = null,
    DateTimeOffset? DisposedAt = null);
