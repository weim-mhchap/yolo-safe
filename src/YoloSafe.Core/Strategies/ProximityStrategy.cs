using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Models;
using YoloSafe.Core.Services;

namespace YoloSafe.Core.Strategies;

/// <summary>
/// Detects phone-use candidates after associating confident phone detections with the current person.
/// </summary>
public sealed class ProximityStrategy : IBehaviorStrategy
{
    private readonly DetectionAssociator _associator;

    public ProximityStrategy(DetectionAssociator? associator = null) =>
        _associator = associator ?? new DetectionAssociator();

    public string StrategyType => "Proximity";

    public BehaviorEvidence Evaluate(BehaviorContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!context.Profile.Enabled || !context.DetectionZone.Contains(context.Person.Person.Bounds.Center))
        {
            return Clear(context);
        }

        var phones = context.Detections
            .Where(detection => IsLabel(detection, "phone") && detection.Confidence >= context.Profile.MinimumConfidence)
            .ToArray();
        var assignment = _associator.AssignPhones(context.TrackedPeople, phones, context.Profile).Assignments
            .Where(candidate => candidate.TrackId == context.Person.TrackId)
            .OrderByDescending(candidate => candidate.Detection.Confidence)
            .FirstOrDefault();

        return assignment is null
            ? Clear(context)
            : new BehaviorEvidence(EvidenceState.Candidate, assignment.Detection.Confidence, context.Profile.StrategyType, "Assigned phone detected.");
    }

    private static BehaviorEvidence Clear(BehaviorContext context) =>
        new(EvidenceState.Clear, 1, context.Profile.StrategyType, "No unambiguous assigned phone detected.");

    internal static bool IsLabel(Detection detection, string expected) =>
        string.Equals(detection.Label, expected, StringComparison.OrdinalIgnoreCase);
}
