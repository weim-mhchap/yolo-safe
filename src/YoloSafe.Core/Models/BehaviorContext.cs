using YoloSafe.Core.Configuration;
using YoloSafe.Core.Geometry;

namespace YoloSafe.Core.Models;

/// <summary>
/// Immutable inputs supplied to a behavior strategy for one tracked person and frame.
/// </summary>
public sealed record BehaviorContext
{
    public BehaviorContext(
        TrackedPerson person,
        IReadOnlyList<Detection> detections,
        NormalizedPolygon detectionZone,
        StrategyProfile profile,
        DateTimeOffset observedAt)
    {
        Person = person ?? throw new ArgumentNullException(nameof(person));
        Detections = detections ?? throw new ArgumentNullException(nameof(detections));
        DetectionZone = detectionZone ?? throw new ArgumentNullException(nameof(detectionZone));
        Profile = profile ?? throw new ArgumentNullException(nameof(profile));
        ObservedAt = observedAt;
    }

    public TrackedPerson Person { get; init; }

    public IReadOnlyList<Detection> Detections { get; init; }

    public NormalizedPolygon DetectionZone { get; init; }

    public StrategyProfile Profile { get; init; }

    public DateTimeOffset ObservedAt { get; init; }
}
