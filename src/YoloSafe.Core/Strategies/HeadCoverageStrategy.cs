using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Models;
using YoloSafe.Core.Services;

namespace YoloSafe.Core.Strategies;

/// <summary>
/// Detects missing head coverage only when a reliable head observation is available.
/// </summary>
public sealed class HeadCoverageStrategy : IBehaviorStrategy
{
    private readonly DetectionAssociator _associator;

    public HeadCoverageStrategy(DetectionAssociator? associator = null) =>
        _associator = associator ?? new DetectionAssociator();

    public string StrategyType => "HeadCoverage";

    public BehaviorEvidence Evaluate(BehaviorContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!context.Profile.Enabled || !context.DetectionZone.Contains(context.Person.Person.Bounds.Center))
        {
            return Clear(context);
        }

        var heads = context.Detections
            .Where(detection => ProximityStrategy.IsLabel(detection, "head") && detection.Confidence >= context.Profile.MinimumConfidence)
            .ToArray();
        var helmets = context.Detections
            .Where(detection => ProximityStrategy.IsLabel(detection, "helmet") && detection.Confidence >= context.Profile.MinimumConfidence)
            .ToArray();
        var associations = _associator.AssignHeadwear(context.TrackedPeople, heads, helmets, context.Profile);
        var headAssignments = associations.HeadAssignments
            .Where(assignment => assignment.TrackId == context.Person.TrackId)
            .ToArray();

        if (headAssignments.Length != 1 || associations.AmbiguousDetections.Count > 0)
        {
            return new BehaviorEvidence(EvidenceState.Unknown, 0, context.Profile.StrategyType, "No reliable head-coverage evidence is available.");
        }

        var head = headAssignments[0];
        var helmet = associations.HelmetAssignments
            .FirstOrDefault(assignment => assignment.TrackId == context.Person.TrackId);
        return helmet is null
            ? new BehaviorEvidence(EvidenceState.Candidate, head.Detection.Confidence, context.Profile.StrategyType, "Reliable head has no matching helmet.")
            : Clear(context, helmet.Detection.Confidence);
    }

    private static BehaviorEvidence Clear(BehaviorContext context, float confidence = 1) =>
        new(EvidenceState.Clear, confidence, context.Profile.StrategyType, "Head coverage is clear.");
}
