using YoloSafe.Core.Models;

namespace YoloSafe.Core.Abstractions;

public interface IObjectTracker
{
    IReadOnlyList<int> ExpiredTrackIds { get; }

    IReadOnlyList<TrackedPerson> Update(IReadOnlyList<Detection> people, DateTimeOffset observedAt);
}
