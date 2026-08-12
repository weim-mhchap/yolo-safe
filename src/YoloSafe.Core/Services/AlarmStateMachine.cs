using YoloSafe.Core.Configuration;
using YoloSafe.Core.Models;

namespace YoloSafe.Core.Services;

/// <summary>
/// Timestamp-driven violation lifecycle manager. It owns no timer and makes no background calls.
/// </summary>
public sealed class AlarmStateMachine
{
    private readonly Dictionary<AlarmKey, StateEntry> _entries = [];

    public AlarmTransition? Update(
        int trackId,
        string violationType,
        BehaviorEvidence evidence,
        StrategyProfile profile,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(violationType);
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(profile);

        var key = new AlarmKey(trackId, violationType);
        _entries.TryGetValue(key, out var entry);

        if (entry?.State == AlarmState.Cooling)
        {
            if (now - entry.CoolingStartedAt < profile.Cooldown)
            {
                return null;
            }

            _entries.Remove(key);
            entry = null;
        }

        if (evidence.State == EvidenceState.Unknown)
        {
            if (entry?.State == AlarmState.Candidate)
            {
                _entries.Remove(key);
                return null;
            }

            return HandleAbsence(key, entry, now, profile);
        }

        var candidate = profile.Enabled && evidence.State == EvidenceState.Candidate && evidence.Confidence >= profile.MinimumConfidence;
        if (!candidate)
        {
            return HandleAbsence(key, entry, now, profile);
        }

        return HandleCandidate(key, entry, evidence.Confidence, now, profile);
    }

    /// <summary>
    /// Removes every violation lifecycle belonging to an expired temporary object track.
    /// </summary>
    public void ExpireTrack(int trackId)
    {
        foreach (var key in _entries.Keys.Where(key => key.TrackId == trackId).ToArray())
        {
            _entries.Remove(key);
        }
    }

    public void ExpireTracks(IEnumerable<int> trackIds)
    {
        ArgumentNullException.ThrowIfNull(trackIds);

        foreach (var trackId in trackIds.Distinct())
        {
            ExpireTrack(trackId);
        }
    }

    private AlarmTransition? HandleCandidate(
        AlarmKey key,
        StateEntry? entry,
        float confidence,
        DateTimeOffset now,
        StrategyProfile profile)
    {
        if (entry is null || entry.State == AlarmState.Normal)
        {
            entry = StateEntry.CreateCandidate(now, confidence);
            _entries[key] = entry;
        }
        else if (entry.State == AlarmState.Candidate)
        {
            entry.ObserveCandidate(now, confidence);
        }
        else if (entry.State == AlarmState.ActiveAlarm)
        {
            entry.ObserveCandidate(now, confidence);
            return null;
        }

        if (now - entry.CandidateStartedAt < profile.TriggerDuration)
        {
            return null;
        }

        entry.StartAlarm(now);
        return new AlarmTransition(
            AlarmTransitionKind.Started,
            key.TrackId,
            key.ViolationType,
            entry.CandidateStartedAt,
            entry.TriggeredAt!.Value,
            null,
            entry.MaximumConfidence);
    }

    private AlarmTransition? HandleAbsence(AlarmKey key, StateEntry? entry, DateTimeOffset now, StrategyProfile profile)
    {
        if (entry is null)
        {
            return null;
        }

        if (entry.State == AlarmState.Candidate)
        {
            if (now - entry.LastCandidateAt > profile.MissTolerance)
            {
                _entries.Remove(key);
            }

            return null;
        }

        if (entry.State != AlarmState.ActiveAlarm || now - entry.LastCandidateAt <= profile.MissTolerance)
        {
            return null;
        }

        entry.StartCooling(now);
        return new AlarmTransition(
            AlarmTransitionKind.Ended,
            key.TrackId,
            key.ViolationType,
            entry.CandidateStartedAt,
            entry.TriggeredAt!.Value,
            now,
            entry.MaximumConfidence);
    }

    private sealed record AlarmKey(int TrackId, string ViolationType);

    private enum AlarmState
    {
        Normal,
        Candidate,
        ActiveAlarm,
        Cooling
    }

    private sealed class StateEntry
    {
        private StateEntry(DateTimeOffset now, float confidence)
        {
            StartCandidate(now, confidence);
        }

        public AlarmState State { get; private set; }

        public DateTimeOffset CandidateStartedAt { get; private set; }

        public DateTimeOffset LastCandidateAt { get; private set; }

        public DateTimeOffset? TriggeredAt { get; private set; }

        public DateTimeOffset CoolingStartedAt { get; private set; }

        public float MaximumConfidence { get; private set; }

        public static StateEntry CreateCandidate(DateTimeOffset now, float confidence) => new(now, confidence);

        public void StartCandidate(DateTimeOffset now, float confidence)
        {
            State = AlarmState.Candidate;
            CandidateStartedAt = now;
            LastCandidateAt = now;
            TriggeredAt = null;
            MaximumConfidence = confidence;
            CoolingStartedAt = default;
        }

        public void ObserveCandidate(DateTimeOffset now, float confidence)
        {
            LastCandidateAt = now;
            MaximumConfidence = Math.Max(MaximumConfidence, confidence);
        }

        public void StartAlarm(DateTimeOffset now)
        {
            State = AlarmState.ActiveAlarm;
            TriggeredAt = now;
        }

        public void StartCooling(DateTimeOffset now)
        {
            State = AlarmState.Cooling;
            CoolingStartedAt = now;
        }
    }
}
