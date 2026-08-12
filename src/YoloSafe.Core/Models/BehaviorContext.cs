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
        : this(person, detections, detectionZone, profile, observedAt, [person])
    {
    }

    public BehaviorContext(
        TrackedPerson person,
        IReadOnlyList<Detection> detections,
        NormalizedPolygon detectionZone,
        StrategyProfile profile,
        DateTimeOffset observedAt,
        IReadOnlyList<TrackedPerson> trackedPeople)
    {
        Person = person ?? throw new ArgumentNullException(nameof(person));
        Detections = detections ?? throw new ArgumentNullException(nameof(detections));
        DetectionZone = detectionZone ?? throw new ArgumentNullException(nameof(detectionZone));
        Profile = profile ?? throw new ArgumentNullException(nameof(profile));
        ArgumentNullException.ThrowIfNull(trackedPeople);

        if (trackedPeople.Count == 0)
        {
            throw new ArgumentException("At least one tracked person is required.", nameof(trackedPeople));
        }

        if (trackedPeople.Any(trackedPerson => trackedPerson is null))
        {
            throw new ArgumentException("Tracked people cannot contain null values.", nameof(trackedPeople));
        }

        if (!trackedPeople.Any(trackedPerson => trackedPerson.TrackId == person.TrackId))
        {
            throw new ArgumentException("Tracked people must include the person being evaluated.", nameof(trackedPeople));
        }

        TrackedPeople = Array.AsReadOnly(trackedPeople.ToArray());
        ObservedAt = observedAt;
    }

    public TrackedPerson Person { get; init; }

    public IReadOnlyList<Detection> Detections { get; init; }

    public NormalizedPolygon DetectionZone { get; init; }

    public StrategyProfile Profile { get; init; }

    /// <summary>
    /// Immutable set of people tracked in the same source frame, used to preserve cross-person association ambiguity.
    /// </summary>
    public IReadOnlyList<TrackedPerson> TrackedPeople { get; init; }

    public DateTimeOffset ObservedAt { get; init; }
}
