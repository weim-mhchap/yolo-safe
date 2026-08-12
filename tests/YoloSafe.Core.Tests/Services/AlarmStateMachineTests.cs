using YoloSafe.Core.Configuration;
using YoloSafe.Core.Models;
using YoloSafe.Core.Services;
using Xunit;

namespace YoloSafe.Core.Tests.Services;

public sealed class AlarmStateMachineTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.UnixEpoch;

    [Fact]
    public void Candidate_EmitsExactlyOneAlarm_AfterConfiguredDuration()
    {
        var machine = new AlarmStateMachine();
        var profile = Profile(triggerSeconds: 2);

        Assert.Null(machine.Update(7, "Phone", Candidate(.6f), profile, T0));
        Assert.Null(machine.Update(7, "Phone", Candidate(.7f), profile, T0 + TimeSpan.FromSeconds(1)));
        var started = machine.Update(7, "Phone", Candidate(.9f), profile, T0 + TimeSpan.FromSeconds(2));

        Assert.NotNull(started);
        Assert.Equal(AlarmTransitionKind.Started, started.Kind);
        Assert.Equal(.9f, started.MaximumConfidence);
        Assert.Null(machine.Update(7, "Phone", Candidate(.8f), profile, T0 + TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public void Candidate_ShortClearMiss_DoesNotRestartAccumulation()
    {
        var machine = new AlarmStateMachine();
        var profile = Profile(triggerSeconds: 2, missMilliseconds: 500);

        machine.Update(7, "Phone", Candidate(), profile, T0);
        machine.Update(7, "Phone", Clear(), profile, T0 + TimeSpan.FromMilliseconds(200));
        machine.Update(7, "Phone", Candidate(), profile, T0 + TimeSpan.FromMilliseconds(400));

        Assert.Equal(AlarmTransitionKind.Started,
            machine.Update(7, "Phone", Candidate(), profile, T0 + TimeSpan.FromSeconds(2))!.Kind);
    }

    [Fact]
    public void Candidate_UnknownClearsCandidate_WithoutEmittingAlarm()
    {
        var machine = new AlarmStateMachine();
        var profile = Profile(triggerSeconds: 2);

        machine.Update(7, "Phone", Candidate(), profile, T0);
        Assert.Null(machine.Update(7, "Phone", Unknown(), profile, T0 + TimeSpan.FromMilliseconds(200)));
        Assert.Null(machine.Update(7, "Phone", Candidate(), profile, T0 + TimeSpan.FromSeconds(2)));
        Assert.Equal(AlarmTransitionKind.Started,
            machine.Update(7, "Phone", Candidate(), profile, T0 + TimeSpan.FromSeconds(4))!.Kind);
    }

    [Fact]
    public void ActiveAlarm_EndsOnce_ThenAllowsNewAlarmAfterCooldown()
    {
        var machine = new AlarmStateMachine();
        var profile = Profile(triggerSeconds: 0, missMilliseconds: 100, cooldownSeconds: 3);

        var started = machine.Update(7, "Phone", Candidate(.6f), profile, T0);
        Assert.Equal(AlarmTransitionKind.Started, started!.Kind);
        machine.Update(7, "Phone", Candidate(.9f), profile, T0 + TimeSpan.FromMilliseconds(50));
        var ended = machine.Update(7, "Phone", Clear(), profile, T0 + TimeSpan.FromSeconds(1));

        Assert.NotNull(ended);
        Assert.Equal(AlarmTransitionKind.Ended, ended.Kind);
        Assert.Equal(.9f, ended.MaximumConfidence);
        Assert.Equal(T0 + TimeSpan.FromSeconds(1), ended.EndedAt);
        Assert.Null(machine.Update(7, "Phone", Candidate(), profile, T0 + TimeSpan.FromSeconds(2)));
        Assert.Equal(AlarmTransitionKind.Started,
            machine.Update(7, "Phone", Candidate(), profile, T0 + TimeSpan.FromSeconds(4.1))!.Kind);
    }

    [Fact]
    public void ExpireTrack_RemovesCandidateState()
    {
        var machine = new AlarmStateMachine();
        var profile = Profile(triggerSeconds: 2);

        machine.Update(7, "Phone", Candidate(), profile, T0);
        machine.ExpireTrack(7);

        Assert.Null(machine.Update(7, "Phone", Candidate(), profile, T0 + TimeSpan.FromSeconds(2)));
        Assert.Equal(AlarmTransitionKind.Started,
            machine.Update(7, "Phone", Candidate(), profile, T0 + TimeSpan.FromSeconds(4))!.Kind);
    }

    [Fact]
    public void Candidate_TracksTwoPeopleIndependently()
    {
        var machine = new AlarmStateMachine();
        var profile = Profile(triggerSeconds: 1);

        machine.Update(7, "Phone", Candidate(), profile, T0);
        machine.Update(11, "Phone", Candidate(), profile, T0);

        Assert.Equal(7, machine.Update(7, "Phone", Candidate(), profile, T0 + TimeSpan.FromSeconds(1))!.TrackId);
        Assert.Equal(11, machine.Update(11, "Phone", Candidate(), profile, T0 + TimeSpan.FromSeconds(1))!.TrackId);
    }

    private static StrategyProfile Profile(int triggerSeconds, int missMilliseconds = 500, int cooldownSeconds = 3) =>
        StrategyProfile.PhoneDefaults() with
        {
            TriggerDuration = TimeSpan.FromSeconds(triggerSeconds),
            MissTolerance = TimeSpan.FromMilliseconds(missMilliseconds),
            Cooldown = TimeSpan.FromSeconds(cooldownSeconds)
        };

    private static BehaviorEvidence Candidate(float confidence = .8f) => new(EvidenceState.Candidate, confidence, "Proximity");

    private static BehaviorEvidence Clear() => new(EvidenceState.Clear, 1, "Proximity");

    private static BehaviorEvidence Unknown() => new(EvidenceState.Unknown, 0, "Proximity");
}
