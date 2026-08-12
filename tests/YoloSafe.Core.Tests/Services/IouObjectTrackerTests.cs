using YoloSafe.Core.Models;
using YoloSafe.Core.Services;
using YoloSafe.Core.Geometry;
using Xunit;

namespace YoloSafe.Core.Tests.Services;

public sealed class IouObjectTrackerTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.UnixEpoch;

    [Fact]
    public void Update_UsesPredictedCenterToKeepId_WhenConsecutiveBoxesDoNotOverlap()
    {
        var tracker = new IouObjectTracker(TimeSpan.FromSeconds(1), .3f);

        var first = Assert.Single(tracker.Update([Person(.10f)], T0));
        var second = Assert.Single(tracker.Update([Person(.20f)], T0 + TimeSpan.FromSeconds(1)));
        var third = Assert.Single(tracker.Update([Person(.41f)], T0 + TimeSpan.FromSeconds(2)));

        Assert.Equal(first.TrackId, second.TrackId);
        Assert.Equal(first.TrackId, third.TrackId);
    }

    [Fact]
    public void Update_ExpiresMissingTrack_AndNeverReusesItsLiveId()
    {
        var tracker = new IouObjectTracker(TimeSpan.FromMilliseconds(500));

        var first = Assert.Single(tracker.Update([Person(.10f)], T0));
        tracker.Update([], T0 + TimeSpan.FromSeconds(1));
        Assert.Contains(first.TrackId, tracker.ExpiredTrackIds);
        var replacement = Assert.Single(tracker.Update([Person(.10f)], T0 + TimeSpan.FromSeconds(1.1)));

        Assert.NotEqual(first.TrackId, replacement.TrackId);
    }

    [Fact]
    public void Update_KeepsTwoPeopleAsIndependentTracks()
    {
        var tracker = new IouObjectTracker(TimeSpan.FromSeconds(1));

        var firstFrame = tracker.Update([Person(.10f), Person(.60f)], T0).OrderBy(person => person.Person.Bounds.X).ToArray();
        var secondFrame = tracker.Update([Person(.12f), Person(.58f)], T0 + TimeSpan.FromMilliseconds(100)).OrderBy(person => person.Person.Bounds.X).ToArray();

        Assert.Equal(firstFrame.Select(person => person.TrackId), secondFrame.Select(person => person.TrackId));
    }

    private static Detection Person(float x) => new("person", .9f, new NormalizedRect(x, .10f, .20f, .60f));
}
