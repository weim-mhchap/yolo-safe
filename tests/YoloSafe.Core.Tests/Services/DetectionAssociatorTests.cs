using YoloSafe.Core.Configuration;
using YoloSafe.Core.Geometry;
using YoloSafe.Core.Models;
using YoloSafe.Core.Services;
using Xunit;

namespace YoloSafe.Core.Tests.Services;

public sealed class DetectionAssociatorTests
{
    private readonly DetectionAssociator _associator = new();

    [Fact]
    public void PhoneBetweenTwoPeople_IsAmbiguous_WhenScoresAreTooClose()
    {
        var people = new[]
        {
            Person(7, .20f, .10f, .30f, .80f),
            Person(11, .50f, .10f, .30f, .80f)
        };
        var phone = Detection("phone", .47f, .45f, .06f, .10f);

        var result = _associator.AssignPhones(people, [phone], StrategyProfile.PhoneDefaults());

        Assert.Empty(result.Assignments);
        Assert.Single(result.AmbiguousDetections);
        Assert.Same(phone, result.AmbiguousDetections[0]);
    }

    [Fact]
    public void PhoneInsideOnePerson_AssignsToThatPerson()
    {
        var person = Person(7, .20f, .10f, .30f, .80f);
        var phone = Detection("phone", .27f, .45f, .06f, .10f);

        var result = _associator.AssignPhones([person], [phone], StrategyProfile.PhoneDefaults());

        var assignment = Assert.Single(result.Assignments);
        Assert.Equal(7, assignment.TrackId);
        Assert.Same(phone, assignment.Detection);
        Assert.Empty(result.AmbiguousDetections);
    }

    [Fact]
    public void PhoneBelowProfileConfidence_IsNotAssociated()
    {
        var person = Person(7, .20f, .10f, .30f, .80f);
        var phone = new Detection("phone", .49f, new NormalizedRect(.27f, .45f, .06f, .10f));

        var result = _associator.AssignPhones([person], [phone], StrategyProfile.PhoneDefaults());

        Assert.Empty(result.Assignments);
        Assert.Empty(result.AmbiguousDetections);
    }

    [Fact]
    public void Headwear_AssignsHelmetToReliableHead()
    {
        var person = Person(7, .20f, .10f, .30f, .80f);
        var head = Detection("head", .28f, .16f, .16f, .16f);
        var helmet = Detection("helmet", .28f, .16f, .16f, .16f);

        var result = _associator.AssignHeadwear([person], [head], [helmet], StrategyProfile.HelmetDefaults());

        Assert.Single(result.HeadAssignments);
        var helmetAssignment = Assert.Single(result.HelmetAssignments);
        Assert.Equal(7, helmetAssignment.TrackId);
        Assert.Same(helmet, helmetAssignment.Detection);
    }

    private static TrackedPerson Person(int trackId, float x, float y, float width, float height) =>
        new(trackId, Detection("person", x, y, width, height), DateTimeOffset.UnixEpoch);

    private static Detection Detection(string label, float x, float y, float width, float height) =>
        new(label, .95f, new NormalizedRect(x, y, width, height));
}
