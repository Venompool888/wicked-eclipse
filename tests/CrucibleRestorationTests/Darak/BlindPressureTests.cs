using System;
using DarakDualBoss;
using Xunit;
using static DarakDualBoss.BlindPolicy;
using static DarakDualBoss.ComboPolicy;
using static DarakDualBoss.UnboundPolicy;

namespace DarakDualBossTests;

public class BlindPressureTests
{
    [Fact]
    public void ARunningPlayerGetsARushThenSurfaceFollowUpsAndATargetedDive()
    {
        Memory m = default;
        m.LoseHead(1);
        m.Launched(0, true, BurrowAoE, 3);
        var far = new Point(14 * One, 0, 0);
        var near = new Point(2 * One, 0, 0);
        Assert.True(m.Hear(5 * One, 2, far));
        var rush = m.Plan(6 * One, 1, default);
        Assert.Equal(BodyLeap, rush.Clip);
        m.Launched(6 * One, true, rush.Clip, 4);
        Assert.True(m.Hear(8 * One, 2, near));
        var follow1 = m.Plan(9 * One, 1, default);
        Assert.NotEqual(BurrowAoE, follow1.Clip);
        Assert.NotEqual(rush.Clip, follow1.Clip);
        m.Launched(9 * One, true, follow1.Clip, 5);
        Assert.True(m.Hear(11 * One, 2, near));
        var follow2 = m.Plan(12 * One, 1, default);
        Assert.NotEqual(BurrowAoE, follow2.Clip);
        Assert.NotEqual(follow1.Clip, follow2.Clip);
        m.Launched(12 * One, true, follow2.Clip, 6);
        Assert.True(m.Hear(14 * One, 2, near));
        Assert.Equal(new Attack(BurrowAoE, near, Signal.Noise), m.Plan(15 * One, 1, default));
    }

    [Fact]
    public void AttackTempoStepsUpAtContactAndAgainInFrenzy()
    {
        Assert.Equal(One, Speed(false, Signal.None));
        Assert.Equal(One, Speed(false, Signal.Relay));
        Assert.InRange(Speed(true, Signal.None), Raw(1.06m), Raw(1.10m));
        Assert.InRange(Speed(true, Signal.Noise), Raw(1.10m), Raw(1.14m));
    }

    [Fact]
    public void HeadAttackAndRecoveryAreFasterButDoNotAccelerateReactions()
    {
        Assert.Equal(One, HeadSpeed(EncounterPolicy.HeadStagger, 2 * One, true));
        Assert.True(HeadSpeed(MovesPolicy.Leap, 0, false) > One);
        Assert.True(HeadSpeed(MovesPolicy.Leap, LeapImpactTime, false) >
            HeadSpeed(MovesPolicy.Leap, LeapImpactTime - 1, false));
        Assert.True(HeadSpeed(MovesPolicy.Swipe, SpitReleaseTime, true) >
            HeadSpeed(MovesPolicy.Swipe, SpitReleaseTime, false));
    }

    [Fact]
    public void RejoinThePartnerWithoutAPlayerTargetAndAvoidOvershootingShortJumps()
    {
        Memory m = default;
        var head = new Point(15 * One, 0, 0);
        var attack = m.Plan(0, 2, default, head);
        Assert.Equal(Signal.None, attack.Cue);
        Assert.Equal(BodyLeap, attack.Clip);
        Assert.InRange(attack.At.X, 12 * One, 18 * One);
        Assert.NotEqual(head, attack.At);
        Assert.InRange(Stride(BodyLeap, 6 * One), One * 4 / 10, One / 2);
        Assert.InRange(Stride(MultiSlam, 5 * One), One * 4 / 10, One / 2);
        Assert.Equal(One, Stride(FanSlam, One));
    }

    [Fact]
    public void FirstSpikeCanUseANewSoundButSecondAndThirdCannotRetarget()
    {
        Memory m = default;
        m.LoseHead(10);
        m.Launched(0, true, BurrowAoE, 1);
        var sound = new Point(9 * One, 0, 0);
        m.Hear(One, 7, sound);
        Assert.Equal(1, m.Spike(BurrowAoE, 1, 6 * One, false));
        var frozen = m.WaveOrigin(6 * One, default);
        Assert.Equal(sound, frozen);
        m.Hit(6 * One, 7 * One, false, 7, default);
        Assert.Equal(2, m.Spike(BurrowAoE, 1, 6 * One, false));
        Assert.Equal(sound, m.WaveOrigin(6 * One, frozen));
    }

    [Fact]
    public void HeadClosesAfterTheNativeGateOpensAndDoesNotOverwriteStaggerOrDuoActions()
    {
        var state = State.Create(1, 2);
        long Pick(int frame, long distance, long clip = 0, bool reserved = false) =>
            state.Chase.Step(frame * 1092L, 1834594309650242252L, clip, reserved, frame >= 34048, distance);
        Assert.Equal(0, Pick(34032, 10 * One));
        Assert.Equal(0, Pick(34048, 10 * One));
        Assert.Equal(MovesPolicy.Leap, Pick(34055, 10 * One));
        Assert.Equal(0, Pick(34056, 10 * One));
        Assert.Equal(0, Pick(34090, One, EncounterPolicy.HeadStagger));
        Assert.Equal(0, Pick(34130, One, reserved: true));
        Assert.Equal(0, Pick(34131, One));
        Assert.Equal(MovesPolicy.Swipe, Pick(34155, One));
        Assert.Equal(0, Pick(34220, -1));
        Assert.Equal(0, Pick(34280, 61 * One));
        Assert.InRange(Stride(MovesPolicy.Leap, 12 * One), One * 13 / 10, One * 15 / 10);
    }
    [Fact]
    public void HearingEarlyInBurrowSurvivesTheFirstFreeAction()
    {
        Memory m = default;
        m.LoseHead(38209);
        m.Launched(0, true, BurrowAoE, 1);
        var heard = new Point(12 * One, 0, One);
        Assert.True(m.Hear(65 * 1092, 3, heard));
        Assert.False(m.Ready(371 * 1092, true));
        Assert.True(m.Ready(379 * 1092, true));
        Assert.Equal(new Attack(BodyLeap, heard, Signal.Noise), m.Plan(379 * 1092, 5, default));
        m.Launched(379 * 1092, true, BodyLeap);
        Assert.Equal(Signal.None, m.Known(380 * 1092));
    }

    [Fact]
    public void AQuietSearchReturnsToLastFightNotSpawnAfterLosingTheHead()
    {
        Memory m = default;
        m.Plan(0, 5, default);
        var site = new Point(26 * One, 0, One);
        m.Hit(One, 7 * One, true, 3, site);
        m.LoseHead(70);
        var plan = m.Plan(9 * One, 5, site);
        Assert.Equal(Signal.None, plan.Cue);
        Assert.InRange(plan.At.X, 22 * One, 30 * One);
        Assert.NotEqual(BodyLeap, plan.Clip);
    }

    [Fact]
    public void NewSprintCanReplaceAnOldContactWithoutTrackingEveryTick()
    {
        Memory m = default;
        m.LoseHead(20);
        m.Hit(0, 7 * One, false, 6, default);
        Assert.False(m.Hear(One, 5, default));
        Assert.True(m.Hear(3 * One, 5, new Point(15 * One, 0, 0)));
        Assert.False(m.Hear(3 * One + 1, 5, default));
        Assert.Equal(BodyLeap, m.Plan(3 * One + 10, 2, default).Clip);
    }

    [Fact]
    public void HeadChaseUsesPairedDelayForPairRhythmAndFastDelayWhenSoloEnraged()
    {
        var paired = new HeadChase();
        Assert.Equal(0, paired.Step(0, 0, 0, false, true, 10 * One, paired: true, enraged: false));
        Assert.Equal(0, paired.Step(3 * One / 20 - 1, 0, 0, false, true, 10 * One, paired: true, enraged: false));
        Assert.Equal(MovesPolicy.Leap, paired.Step(3 * One / 20, 0, 0, false, true, 10 * One, paired: true, enraged: false));

        var solo = new HeadChase();
        Assert.Equal(0, solo.Step(0, 0, 0, false, true, 10 * One, paired: false, enraged: true));
        Assert.Equal(0, solo.Step(3 * One / 20 - 1, 0, 0, false, true, 10 * One, paired: false, enraged: true));
        Assert.Equal(MovesPolicy.Leap, solo.Step(3 * One / 20, 0, 0, false, true, 10 * One, paired: false, enraged: true));
    }

    [Fact]
    public void SprintCanDrawADistantBodyBackAfterOneFullLeap()
    {
        Assert.True(Audible(true, false, 18 * 18 * One * One));
        Assert.False(Audible(false, false, 18 * 18 * One * One));
    }
}
