namespace YoloSafe.Core.Models;

/// <summary>
/// User-selected alarm history criteria. All populated fields are combined with AND semantics.
/// </summary>
public sealed record AlarmFilter(
    string? VideoSourceId = null,
    string? ViolationType = null,
    AlarmDisposition? Disposition = null,
    DateTimeOffset? TriggeredFrom = null,
    DateTimeOffset? TriggeredTo = null);
