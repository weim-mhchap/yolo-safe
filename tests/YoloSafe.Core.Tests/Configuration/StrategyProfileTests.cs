using YoloSafe.Core.Configuration;
using Xunit;

namespace YoloSafe.Core.Tests.Configuration;

public sealed class StrategyProfileTests
{
    [Fact]
    public void Validate_RejectsNegativeTriggerDuration() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => StrategyProfile.PhoneDefaults() with
        {
            TriggerDuration = TimeSpan.FromSeconds(-1)
        });

    [Fact]
    public void PhoneDefaults_UsesProximityWithTwoSecondTrigger()
    {
        var profile = StrategyProfile.PhoneDefaults();

        Assert.Equal("Proximity", profile.StrategyType);
        Assert.Equal(TimeSpan.FromSeconds(2), profile.TriggerDuration);
        Assert.True(profile.MinimumConfidence > 0);
        Assert.True(profile.MissTolerance >= TimeSpan.Zero);
        Assert.True(profile.Cooldown >= TimeSpan.Zero);
        Assert.True(profile.MinimumAssociationScore > 0);
        Assert.True(profile.MinimumAssociationScoreGap > 0);
    }

    [Fact]
    public void HelmetDefaults_UsesHeadCoverageWithOneSecondTrigger()
    {
        var profile = StrategyProfile.HelmetDefaults();

        Assert.Equal("HeadCoverage", profile.StrategyType);
        Assert.Equal(TimeSpan.FromSeconds(1), profile.TriggerDuration);
    }
}
