using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Geometry;
using YoloSafe.Core.Models;

namespace YoloSafe.Core.Services;

/// <summary>
/// Deterministically associates person boxes over a short uninterrupted stream.
/// It deliberately has no re-identification behavior after a track expires.
/// </summary>
public sealed class IouObjectTracker : IObjectTracker
{
    private const float IouWeight = .65f;
    private const float CenterDistanceWeight = 1 - IouWeight;
    private readonly Dictionary<int, Track> _tracks = [];
    private readonly TimeSpan _maximumTrackAge;
    private readonly float _minimumMatchScore;
    private int _nextTrackId = 1;

    public IouObjectTracker(TimeSpan maximumTrackAge, float minimumMatchScore = .2f)
    {
        if (maximumTrackAge <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumTrackAge), maximumTrackAge, "The maximum track age must be greater than zero.");
        }

        if (float.IsNaN(minimumMatchScore) || float.IsInfinity(minimumMatchScore) || minimumMatchScore is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumMatchScore), minimumMatchScore, "The minimum match score must be finite and in the range [0, 1].");
        }

        _maximumTrackAge = maximumTrackAge;
        _minimumMatchScore = minimumMatchScore;
    }

    /// <summary>
    /// Track IDs that stopped being live during the most recent <see cref="Update"/> call.
    /// Consumers can pass these IDs to <see cref="AlarmStateMachine.ExpireTrack"/>.
    /// </summary>
    public IReadOnlyList<int> ExpiredTrackIds { get; private set; } = Array.Empty<int>();

    public IReadOnlyList<TrackedPerson> Update(IReadOnlyList<Detection> people, DateTimeOffset observedAt)
    {
        ArgumentNullException.ThrowIfNull(people);

        ExpiredTrackIds = _tracks.Values
            .Where(track => observedAt - track.LastSeenAt > _maximumTrackAge)
            .Select(track => track.TrackId)
            .OrderBy(trackId => trackId)
            .ToArray();

        foreach (var expiredTrackId in ExpiredTrackIds)
        {
            _tracks.Remove(expiredTrackId);
        }

        var matches = FindMatches(people, observedAt);
        var matchedDetections = new HashSet<int>(matches.Select(match => match.DetectionIndex));
        var trackedPeople = new TrackedPerson[people.Count];

        foreach (var match in matches)
        {
            var track = _tracks[match.TrackId];
            track.Observe(people[match.DetectionIndex], observedAt);
            trackedPeople[match.DetectionIndex] = new TrackedPerson(track.TrackId, people[match.DetectionIndex], observedAt);
        }

        for (var index = 0; index < people.Count; index++)
        {
            if (matchedDetections.Contains(index))
            {
                continue;
            }

            var track = new Track(_nextTrackId++, people[index], observedAt);
            _tracks.Add(track.TrackId, track);
            trackedPeople[index] = new TrackedPerson(track.TrackId, people[index], observedAt);
        }

        return Array.AsReadOnly(trackedPeople);
    }

    private IReadOnlyList<Match> FindMatches(IReadOnlyList<Detection> people, DateTimeOffset observedAt)
    {
        var candidates = new List<Match>();

        foreach (var track in _tracks.Values)
        {
            foreach (var (person, detectionIndex) in people.Select((person, index) => (person, index)))
            {
                var score = MatchScore(track, person, observedAt);
                if (score >= _minimumMatchScore)
                {
                    candidates.Add(new Match(track.TrackId, detectionIndex, score));
                }
            }
        }

        var matchedTracks = new HashSet<int>();
        var matchedDetections = new HashSet<int>();

        return candidates
            .OrderByDescending(candidate => candidate.Score)
            .ThenBy(candidate => candidate.TrackId)
            .ThenBy(candidate => candidate.DetectionIndex)
            .Where(candidate => matchedTracks.Add(candidate.TrackId) && matchedDetections.Add(candidate.DetectionIndex))
            .ToArray();
    }

    private static float MatchScore(Track track, Detection person, DateTimeOffset observedAt)
    {
        var iou = track.Person.Bounds.IntersectionOverUnion(person.Bounds);
        var predictedCenter = track.PredictCenter(observedAt);
        var centerDistance = Distance(predictedCenter, person.Bounds.Center) / MathF.Sqrt(2);
        return (IouWeight * iou) + (CenterDistanceWeight * (1 - Math.Clamp(centerDistance, 0, 1)));
    }

    private static float Distance(NormalizedPoint left, NormalizedPoint right)
    {
        var x = left.X - right.X;
        var y = left.Y - right.Y;
        return MathF.Sqrt((x * x) + (y * y));
    }

    private sealed class Track
    {
        private NormalizedPoint? _previousCenter;
        private DateTimeOffset? _previousSeenAt;

        public Track(int trackId, Detection person, DateTimeOffset observedAt)
        {
            TrackId = trackId;
            Person = person;
            LastSeenAt = observedAt;
        }

        public int TrackId { get; }

        public Detection Person { get; private set; }

        public DateTimeOffset LastSeenAt { get; private set; }

        public void Observe(Detection person, DateTimeOffset observedAt)
        {
            _previousCenter = Person.Bounds.Center;
            _previousSeenAt = LastSeenAt;
            Person = person;
            LastSeenAt = observedAt;
        }

        public NormalizedPoint PredictCenter(DateTimeOffset observedAt)
        {
            if (_previousCenter is not { } previousCenter || _previousSeenAt is not { } previousSeenAt)
            {
                return Person.Bounds.Center;
            }

            var previousInterval = LastSeenAt - previousSeenAt;
            if (previousInterval <= TimeSpan.Zero)
            {
                return Person.Bounds.Center;
            }

            var multiplier = (float)((observedAt - LastSeenAt).TotalSeconds / previousInterval.TotalSeconds);
            var center = Person.Bounds.Center;
            var x = Math.Clamp(center.X + ((center.X - previousCenter.X) * multiplier), 0, 1);
            var y = Math.Clamp(center.Y + ((center.Y - previousCenter.Y) * multiplier), 0, 1);
            return new NormalizedPoint(x, y);
        }
    }

    private sealed record Match(int TrackId, int DetectionIndex, float Score);
}
