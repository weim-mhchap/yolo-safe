using YoloSafe.Core.Configuration;
using YoloSafe.Core.Geometry;
using YoloSafe.Core.Models;
using YoloSafe.Core.Strategies;
using Xunit;

namespace YoloSafe.Core.Tests.Strategies;

public sealed class HeadCoverageStrategyTests
{
    private readonly HeadCoverageStrategy _strategy = new();

    [Fact]
    public void MissingHeadEvidence_ReturnsUnknown_NotViolation()
    {
        var evidence = _strategy.Evaluate(Context(Person(7), []));

        Assert.Equal(EvidenceState.Unknown, evidence.State);
    }

    [Fact]
    public void ReliableHeadWithoutHelmet_ReturnsCandidate()
    {
        var evidence = _strategy.Evaluate(Context(Person(7), [Detection("head", .28f, .15f, .16f, .16f)]));

        Assert.Equal(EvidenceState.Candidate, evidence.State);
        Assert.Equal("HeadCoverage", evidence.StrategyType);
    }

    [Fact]
    public void MultipleAssignedHeads_ReturnsUnknown()
    {
        var evidence = _strategy.Evaluate(Context(Person(7), [
            Detection("head", .28f, .15f, .16f, .16f),
            Detection("head", .30f, .15f, .16f, .16f)]));

        Assert.Equal(EvidenceState.Unknown, evidence.State);
    }

    [Fact]
    public void HeadwearAmbiguousBetweenTwoTrackedPeople_ReturnsUnknown()
    {
        var firstPerson = Person(7);
        var secondPerson = new TrackedPerson(11, Detection("person", .50f, .10f, .30f, .80f), DateTimeOffset.UnixEpoch);

        var evidence = _strategy.Evaluate(Context(firstPerson, [
            Detection("head", .30f, .15f, .20f, .16f),
            Detection("head", .50f, .15f, .20f, .16f),
            Detection("helmet", .47f, .15f, .06f, .16f)
        ], trackedPeople: [firstPerson, secondPerson]));

        Assert.Equal(EvidenceState.Unknown, evidence.State);
    }

    [Fact]
    public void OtherTrackedPersonsHelmet_DoesNotClearCurrentPersonsUncoveredHead()
    {
        var firstPerson = Person(7);
        var secondPerson = new TrackedPerson(11, Detection("person", .50f, .10f, .30f, .80f), DateTimeOffset.UnixEpoch);

        var evidence = _strategy.Evaluate(Context(firstPerson, [
            Detection("head", .28f, .15f, .16f, .16f),
            Detection("head", .58f, .15f, .16f, .16f),
            Detection("helmet", .58f, .15f, .16f, .16f)
        ], trackedPeople: [firstPerson, secondPerson]));

        Assert.Equal(EvidenceState.Candidate, evidence.State);
    }

    [Fact]
    public void ReliableHeadWithAssignedHelmet_ReturnsClear()
    {
        var evidence = _strategy.Evaluate(Context(Person(7), [
            Detection("head", .28f, .15f, .16f, .16f),
            Detection("helmet", .28f, .15f, .16f, .16f)]));

        Assert.Equal(EvidenceState.Clear, evidence.State);
    }

    private static BehaviorContext Context(
        TrackedPerson person,
        IReadOnlyList<Detection> detections,
        IReadOnlyList<TrackedPerson>? trackedPeople = null) =>
        new(person, detections, FullFrameZone, StrategyProfile.HelmetDefaults(), DateTimeOffset.UnixEpoch, trackedPeople ?? [person]);

    private static TrackedPerson Person(int trackId) =>
        new(trackId, Detection("person", .20f, .10f, .30f, .80f), DateTimeOffset.UnixEpoch);

    private static Detection Detection(string label, float x, float y, float width, float height) =>
        new(label, .95f, new NormalizedRect(x, y, width, height));

    private static readonly NormalizedPolygon FullFrameZone = new([
        new NormalizedPoint(0, 0), new NormalizedPoint(1, 0), new NormalizedPoint(1, 1), new NormalizedPoint(0, 1)]);
}
