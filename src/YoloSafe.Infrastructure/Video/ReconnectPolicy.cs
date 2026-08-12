namespace YoloSafe.Infrastructure.Video;

public sealed record ReconnectPolicy
{
    public ReconnectPolicy(TimeSpan initialDelay, TimeSpan maximumDelay)
    {
        if (initialDelay < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(initialDelay));
        if (maximumDelay < initialDelay) throw new ArgumentOutOfRangeException(nameof(maximumDelay));
        InitialDelay = initialDelay;
        MaximumDelay = maximumDelay;
    }

    public TimeSpan InitialDelay { get; }

    public TimeSpan MaximumDelay { get; }

    public TimeSpan GetDelay(int attempt)
    {
        if (attempt < 0) throw new ArgumentOutOfRangeException(nameof(attempt));
        var multiplier = Math.Pow(2, Math.Min(attempt, 30));
        return TimeSpan.FromTicks(Math.Min(MaximumDelay.Ticks, (long)Math.Min(long.MaxValue, InitialDelay.Ticks * multiplier)));
    }

    public static ReconnectPolicy Default { get; } = new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30));
}
