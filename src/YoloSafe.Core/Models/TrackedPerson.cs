namespace YoloSafe.Core.Models;

/// <summary>
/// A person detection associated with a temporary tracker identifier.
/// </summary>
public sealed record TrackedPerson(int TrackId, Detection Person, DateTimeOffset SeenAt);
