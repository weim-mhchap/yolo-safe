namespace YoloSafe.Core.Abstractions;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
