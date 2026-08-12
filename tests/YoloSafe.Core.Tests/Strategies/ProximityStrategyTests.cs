using YoloSafe.Core.Configuration;
using YoloSafe.Core.Geometry;
using YoloSafe.Core.Models;
using YoloSafe.Core.Strategies;
using Xunit;

namespace YoloSafe.Core.Tests.Strategies;

public sealed class ProximityStrategyTests
{
    private readonly ProximityStrategy _strategy = new();

    [Fact]
    public void AssignedPhoneInsideDetectionZone_ReturnsCandidate()
    {
        var evidence = _strategy.Evaluate(Context(
            Person(7, .20f, .10f, .30f, .80f),
            [Detection("phone", .27f, .45f, .06f, .10f)]));

        Assert.Equal(EvidenceState.Candidate, evidence.State);
        Assert.Equal("Proximity", evidence.StrategyType);
    }

    [Fact]
    public void MultipleUnambiguousAssignedPhones_ReturnsCandidate()
    {
        var evidence = _strategy.Evaluate(Context(
            Person(7, .20f, .10f, .30f, .80f),
            [
                Detection("phone", .27f, .45f, .06f, .10f),
                Detection("phone", .34f, .45f, .06f, .10f)
            ]));

        Assert.Equal(EvidenceState.Candidate, evidence.State);
    }

    [Fact]
    public void PhoneAmbiguousBetweenTwoTrackedPeople_ReturnsClear()
    {
        var firstPerson = Person(7, .20f, .10f, .30f, .80f);
        var secondPerson = Person(11, .50f, .10f, .30f, .80f);

        var evidence = _strategy.Evaluate(Context(
            firstPerson,
            [Detection("phone", .47f, .45f, .06f, .10f)],
            trackedPeople: [firstPerson, secondPerson]));

        Assert.Equal(EvidenceState.Clear, evidence.State);
    }

    [Fact]
    public void PersonOutsideDetectionZone_ReturnsClear()
    {
        var context = Context(
            Person(7, .60f, .10f, .30f, .80f),
            [Detection("phone", .67f, .45f, .06f, .10f)],
            detectionZone: new NormalizedPolygon([
                new NormalizedPoint(0, 0),
                new NormalizedPoint(.50f, 0),
                new NormalizedPoint(.50f, 1),
                new NormalizedPoint(0, 1)]));

        var evidence = _strategy.Evaluate(context);

        Assert.Equal(EvidenceState.Clear, evidence.State);
    }

    [Fact]
    public void DisabledStrategy_ReturnsClearWithProfileStrategyMetadata()
    {
        var profile = StrategyProfile.PhoneDefaults() with { Enabled = false, StrategyType = "Disabled" };
        var evidence = new DisabledStrategy().Evaluate(Context(Person(7, .20f, .10f, .30f, .80f), [], profile: profile));

        Assert.Equal(EvidenceState.Clear, evidence.State);
        Assert.Equal("Disabled", evidence.StrategyType);
    }

    private static BehaviorContext Context(
        TrackedPerson person,
        IReadOnlyList<Detection> detections,
        StrategyProfile? profile = null,
        NormalizedPolygon? detectionZone = null,
        IReadOnlyList<TrackedPerson>? trackedPeople = null) =>
        new(person, detections, detectionZone ?? FullFrameZone, profile ?? StrategyProfile.PhoneDefaults(), DateTimeOffset.UnixEpoch, trackedPeople ?? [person]);

    private static TrackedPerson Person(int trackId, float x, float y, float width, float height) =>
        new(trackId, Detection("person", x, y, width, height), DateTimeOffset.UnixEpoch);

    private static Detection Detection(string label, float x, float y, float width, float height) =>
        new(label, .95f, new NormalizedRect(x, y, width, height));

    private static readonly NormalizedPolygon FullFrameZone = new([
        new NormalizedPoint(0, 0), new NormalizedPoint(1, 0), new NormalizedPoint(1, 1), new NormalizedPoint(0, 1)]);
}
