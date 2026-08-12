using YoloSafe.Core.Configuration;
using YoloSafe.Core.Geometry;
using YoloSafe.Core.Models;

namespace YoloSafe.Core.Services;

/// <summary>
/// Deterministically assigns related detections to tracked people using the thresholds of a strategy profile.
/// </summary>
public sealed class DetectionAssociator
{
    public DetectionAssociationResult AssignPhones(
        IReadOnlyList<TrackedPerson> people,
        IReadOnlyList<Detection> phones,
        StrategyProfile profile)
    {
        ArgumentNullException.ThrowIfNull(people);
        ArgumentNullException.ThrowIfNull(phones);
        ArgumentNullException.ThrowIfNull(profile);

        return AssociateToPeople(people, phones, profile);
    }

    public HeadwearAssociationResult AssignHeadwear(
        IReadOnlyList<TrackedPerson> people,
        IReadOnlyList<Detection> heads,
        IReadOnlyList<Detection> helmets,
        StrategyProfile profile)
    {
        ArgumentNullException.ThrowIfNull(people);
        ArgumentNullException.ThrowIfNull(heads);
        ArgumentNullException.ThrowIfNull(helmets);
        ArgumentNullException.ThrowIfNull(profile);

        var headResult = AssociateToPeople(people, heads, profile);
        var assignedHeads = headResult.Assignments
            .Select(assignment => new AssociationTarget(assignment.TrackId, assignment.Detection.Bounds))
            .ToArray();
        var helmetResult = Associate(assignedHeads, helmets, profile);

        return new HeadwearAssociationResult(
            headResult.Assignments,
            helmetResult.Assignments,
            headResult.AmbiguousDetections.Concat(helmetResult.AmbiguousDetections).Distinct().ToArray());
    }

    private static DetectionAssociationResult AssociateToPeople(
        IReadOnlyList<TrackedPerson> people,
        IReadOnlyList<Detection> detections,
        StrategyProfile profile) =>
        Associate(people.Select(person => new AssociationTarget(person.TrackId, person.Person.Bounds)).ToArray(), detections, profile);

    private static DetectionAssociationResult Associate(
        IReadOnlyList<AssociationTarget> targets,
        IReadOnlyList<Detection> detections,
        StrategyProfile profile)
    {
        var assignments = new List<DetectionAssignment>();
        var ambiguousDetections = new List<Detection>();

        foreach (var detection in detections)
        {
            if (detection.Confidence < profile.MinimumConfidence)
            {
                continue;
            }

            var rankedCandidates = targets
                .Select(target => new Candidate(target.TrackId, Score(target.Bounds, detection.Bounds, profile)))
                .Where(candidate => candidate.Score >= profile.MinimumAssociationScore)
                .OrderByDescending(candidate => candidate.Score)
                .ThenBy(candidate => candidate.TrackId)
                .ToArray();

            if (rankedCandidates.Length == 0)
            {
                continue;
            }

            if (rankedCandidates.Length > 1 &&
                rankedCandidates[0].Score - rankedCandidates[1].Score < profile.MinimumAssociationScoreGap)
            {
                ambiguousDetections.Add(detection);
                continue;
            }

            assignments.Add(new DetectionAssignment(rankedCandidates[0].TrackId, detection, rankedCandidates[0].Score));
        }

        return new DetectionAssociationResult(assignments, ambiguousDetections);
    }

    private static float Score(NormalizedRect target, NormalizedRect detection, StrategyProfile profile)
    {
        var detectionCenter = detection.Center;
        var centerContainment = target.Contains(detectionCenter) ? 1f : 0f;
        var expandedContainment = Expand(target, profile.PersonExpansionRatio).Contains(detectionCenter) ? 1f : 0f;
        var upperBodyDistance = DistanceScore(UpperBodyCenter(target), detectionCenter, profile.AssociationDistanceThreshold);
        var overlap = target.IntersectionOverUnion(detection);

        return (.45f * centerContainment) +
               (.20f * expandedContainment) +
               (.25f * upperBodyDistance) +
               (.10f * overlap);
    }

    private static NormalizedRect Expand(NormalizedRect bounds, float ratio)
    {
        var horizontalExpansion = bounds.Width * ratio;
        var verticalExpansion = bounds.Height * ratio;
        var x = Math.Max(0, bounds.X - horizontalExpansion);
        var y = Math.Max(0, bounds.Y - verticalExpansion);
        var right = Math.Min(1, bounds.Right + horizontalExpansion);
        var bottom = Math.Min(1, bounds.Bottom + verticalExpansion);

        return new NormalizedRect(x, y, right - x, bottom - y);
    }

    private static NormalizedPoint UpperBodyCenter(NormalizedRect bounds) =>
        new(bounds.X + (bounds.Width / 2), bounds.Y + (bounds.Height * .30f));

    private static float DistanceScore(NormalizedPoint origin, NormalizedPoint point, float threshold)
    {
        var xDistance = origin.X - point.X;
        var yDistance = origin.Y - point.Y;
        var distance = MathF.Sqrt((xDistance * xDistance) + (yDistance * yDistance));

        return threshold == 0 ? (distance == 0 ? 1 : 0) : Math.Max(0, 1 - (distance / threshold));
    }

    private sealed record AssociationTarget(int TrackId, NormalizedRect Bounds);

    private sealed record Candidate(int TrackId, float Score);
}

public sealed record DetectionAssignment(int TrackId, Detection Detection, float Score);

public sealed record DetectionAssociationResult(
    IReadOnlyList<DetectionAssignment> Assignments,
    IReadOnlyList<Detection> AmbiguousDetections);

public sealed record HeadwearAssociationResult(
    IReadOnlyList<DetectionAssignment> HeadAssignments,
    IReadOnlyList<DetectionAssignment> HelmetAssignments,
    IReadOnlyList<Detection> AmbiguousDetections);
