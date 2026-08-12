using YoloSafe.Infrastructure.Video;

namespace YoloSafe.Infrastructure.Tests.Video;

public sealed class ReconnectPolicyTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 4)]
    [InlineData(8, 5)]
    public void GetDelay_UsesCappedExponentialBackoff(int attempt, int expectedSeconds)
    {
        var policy = new ReconnectPolicy(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));

        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), policy.GetDelay(attempt));
    }
}
