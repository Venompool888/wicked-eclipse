using System.Runtime.InteropServices;
using DarakDualBoss;
using Xunit;
using static DarakDualBoss.ComboPolicy;

namespace DarakDualBossTests;

public sealed class ComboPolicyTests
{
    [Fact]
    public void StateStructFitsInside128ByteQuantumBlock()
    {
        Assert.Equal(128, Marshal.SizeOf<UnboundPolicy.State>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnActiveBonusCanOnlyBelongToOneMatchingHeadRequest(bool leap)
    {
        const long near = 2 * UnboundPolicy.One;
        long body = leap ? BodyLeap : MovesPolicy.Throws[0];
        long clip = leap ? MovesPolicy.Leap : MovesPolicy.Swipe;
        long other = leap ? MovesPolicy.Swipe : MovesPolicy.Leap;
        var s = new DuoState();
        s.Step(1, body, 41, false, false, near, true, 100);
        s.Step(31, body, 41, false, false, near, true, 100);
        var wrong = s;
        wrong.ObserveHead(other, false);
        Assert.False(wrong.IsArmedOrActive);
        s.ObserveHead(clip, false);
        var checkpoint = s;
        s.Rest(body, 41, true);
        s.ObserveHead(clip, true);
        Assert.Equal(checkpoint, s);
        s.ObserveHead(clip, false);
        Assert.False(s.IsArmedOrActive || s.BonusRing || s.ForcedRanged);
        Assert.Equal(31, s.LastComboFrame);
        Assert.Equal(41, s.BodyCast);
        checkpoint.ObserveHead(other, false);
        Assert.Equal(s, checkpoint);
        Assert.Equal(20, Marshal.SizeOf<DuoState>());
    }

    [Fact]
    public void ClassifyBodyMoveCoversAllFiveComboFamilies()
    {
        Assert.Equal(Kind.BurrowPinch, ClassifyBodyMove(BurrowTentacles));
        Assert.Equal(Kind.BurrowPinch, ClassifyBodyMove(BurrowAoE));
        Assert.Equal(Kind.BurrowPinch, ClassifyBodyMove(BurrowAoEMulti));

        Assert.Equal(Kind.CrossLeap, ClassifyBodyMove(BodyLeap));
        Assert.Equal(Kind.CrossLeap, ClassifyBodyMove(LeapMulti));

        foreach (long barrel in MovesPolicy.Throws)
            Assert.Equal(Kind.BarrelVolley, ClassifyBodyMove(barrel));

        Assert.Equal(Kind.SlamSupport, ClassifyBodyMove(MultiSlam));
        Assert.Equal(Kind.SlamSupport, ClassifyBodyMove(SlamCombo));

        Assert.Equal(Kind.EvadeRelay, ClassifyBodyMove(MovesPolicy.Retreat));

        Assert.Equal(Kind.None, ClassifyBodyMove(0));
        Assert.Equal(Kind.None, ClassifyBodyMove(MovesPolicy.Swipe));
        Assert.Equal(Kind.None, ClassifyBodyMove(MovesPolicy.Turns[0].Id));
    }

    [Fact]
    public void AllFiveCombosLaunchAtExpectedStaggerDelayAndDistance()
    {
        var s = new DuoState();
        // BurrowPinch <= 12m -> Leap after 24 frames
        Assert.Equal(default, s.Step(100, BurrowTentacles, 1, false, false, 10 * UnboundPolicy.One, true, 100));
        Assert.True(s.IsArmedOrActive);
        Assert.Equal(default, s.Step(123, BurrowTentacles, 1, false, false, 10 * UnboundPolicy.One, true, 100));
        Assert.Equal(new Launch(Kind.BurrowPinch, HeadResponse.Leap, false, false),
            s.Step(124, BurrowTentacles, 1, false, false, 10 * UnboundPolicy.One, true, 100));
        Assert.Equal(default, s.Step(130, 0, 1, false, false, 10 * UnboundPolicy.One, true, 100)); // finishes phase 2

        // BurrowPinch > 12m -> RangedSwipe
        Assert.Equal(new Launch(Kind.BurrowPinch, HeadResponse.RangedSwipe, false, false),
            ResolveLaunch(Kind.BurrowPinch, 13 * UnboundPolicy.One));

        // CrossLeap -> Leap + BonusRing after 30 frames
        s = new DuoState();
        Assert.Equal(default, s.Step(200, BodyLeap, 2, false, false, 5 * UnboundPolicy.One, true, 100));
        Assert.Equal(new Launch(Kind.CrossLeap, HeadResponse.Leap, true, false),
            s.Step(230, BodyLeap, 2, false, false, 5 * UnboundPolicy.One, true, 100));
        Assert.True(s.BonusRing);
        Assert.False(s.ForcedRanged);

        // BarrelVolley -> RangedSwipe after 27 frames
        s = new DuoState();
        Assert.Equal(default, s.Step(300, MovesPolicy.Throws[0], 3, false, false, 8 * UnboundPolicy.One, true, 100));
        Assert.Equal(new Launch(Kind.BarrelVolley, HeadResponse.RangedSwipe, false, false),
            s.Step(327, MovesPolicy.Throws[0], 3, false, false, 8 * UnboundPolicy.One, true, 100));
        Assert.True(s.ForcedRanged);

        // SlamSupport far (>=3.5m) -> RangedSwipe + BonusSpike after 36 frames; close -> SpikeOnly
        Assert.Equal(new Launch(Kind.SlamSupport, HeadResponse.RangedSwipe, false, true),
            ResolveLaunch(Kind.SlamSupport, 4 * UnboundPolicy.One));
        s = new DuoState();
        Assert.Equal(default, s.Step(400, MultiSlam, 4, false, false, 2 * UnboundPolicy.One, true, 100));
        Assert.Equal(new Launch(Kind.SlamSupport, HeadResponse.SpikeOnly, false, true),
            s.Step(436, MultiSlam, 4, false, false, 2 * UnboundPolicy.One, true, 100));
        Assert.False(s.IsArmedOrActive); // SpikeOnly returns immediately to idle

        // EvadeRelay -> Leap after 15 frames
        s = new DuoState();
        Assert.Equal(default, s.Step(500, MovesPolicy.Retreat, 5, false, false, 6 * UnboundPolicy.One, true, 100));
        Assert.Equal(new Launch(Kind.EvadeRelay, HeadResponse.Leap, false, false),
            s.Step(515, MovesPolicy.Retreat, 5, false, false, 6 * UnboundPolicy.One, true, 100));
    }

    [Fact]
    public void CooldownDeduplicationAndBusyExpirationWorkDeterministically()
    {
        var s = new DuoState();
        // Arm & launch at frame 100 -> 115 (EvadeRelay)
        Assert.Equal(default, s.Step(100, MovesPolicy.Retreat, 1, false, false, 5 * UnboundPolicy.One, true, 100));
        Assert.Equal(Kind.EvadeRelay, s.Step(115, MovesPolicy.Retreat, 1, false, false, 5 * UnboundPolicy.One, true, 100).Kind);
        // End phase 2
        s.Step(120, 0, 1, false, false, 5 * UnboundPolicy.One, true, 100);
        // Same bodyCast does not re-trigger even after cooldown
        Assert.Equal(default, s.Step(600, MovesPolicy.Retreat, 1, false, false, 5 * UnboundPolicy.One, true, 100));
        Assert.False(s.IsArmedOrActive);

        // New bodyCast blocked before cooldown (480 balanced)
        Assert.Equal(default, s.Step(594, BodyLeap, 2, false, false, 5 * UnboundPolicy.One, true, 100));
        Assert.False(s.IsArmedOrActive);
        // Allowed on aggressive (270) at frame 385
        Assert.Equal(default, s.Step(385, BodyLeap, 2, false, false, 5 * UnboundPolicy.One, false, 100));
        Assert.True(s.IsArmedOrActive);

        // Busy head waits until LaunchWindowFrames expires without firing
        int due = 385 + DelayFrames(Kind.CrossLeap);
        Assert.Equal(default, s.Step(due + 30, BodyLeap, 2, true, false, 5 * UnboundPolicy.One, false, 100));
        Assert.True(s.IsArmedOrActive);
        Assert.Equal(default, s.Step(due + LaunchWindowFrames + 1, BodyLeap, 2, true, false, 5 * UnboundPolicy.One, false, 100));
        Assert.False(s.IsArmedOrActive);

        Assert.Equal(480, CooldownFrames(true, 100));
        Assert.Equal(270, CooldownFrames(false, 100));
        Assert.Equal(720, CooldownFrames(true, 150));
        Assert.Equal(384, CooldownFrames(true, 100, phase2B: true));
        Assert.Equal(216, CooldownFrames(false, 100, phase2B: true));
        Assert.Equal(576, CooldownFrames(true, 150, phase2B: true));
    }

    [Fact]
    public void Phase2BGrantsSynapsePincerSpikesAndLateralOffset()
    {
        Assert.Equal(new Launch(Kind.BurrowPinch, HeadResponse.Leap, false, true),
            ResolveLaunch(Kind.BurrowPinch, 10 * UnboundPolicy.One, phase2B: true));
        Assert.Equal(new Launch(Kind.BurrowPinch, HeadResponse.RangedSwipe, false, true),
            ResolveLaunch(Kind.BurrowPinch, 13 * UnboundPolicy.One, phase2B: true));
        Assert.Equal(new Launch(Kind.CrossLeap, HeadResponse.Leap, true, true),
            ResolveLaunch(Kind.CrossLeap, 5 * UnboundPolicy.One, phase2B: true));
        Assert.False(ResolveLaunch(Kind.BurrowPinch, 10 * UnboundPolicy.One, phase2B: false).BonusSpike);
        Assert.False(ResolveLaunch(Kind.CrossLeap, 5 * UnboundPolicy.One, phase2B: false).BonusSpike);
        Assert.False(ResolveLaunch(Kind.EvadeRelay, 5 * UnboundPolicy.One, phase2B: true).BonusSpike);

        var right = LateralSpikeOffset(new UnboundPolicy.Plane(10 * UnboundPolicy.One, 0), default, 1);
        var left = LateralSpikeOffset(new UnboundPolicy.Plane(10 * UnboundPolicy.One, 0), default, -1);
        Assert.Equal(0, right.X);
        Assert.Equal(3 * UnboundPolicy.One / 2, right.Z);
        Assert.Equal(-3 * UnboundPolicy.One / 2, left.Z);

        // Near-zero aim falls back to facing direction.
        var fallback = LateralSpikeOffset(default, new UnboundPolicy.Plane(0, 10 * UnboundPolicy.One), 1);
        Assert.Equal(-3 * UnboundPolicy.One / 2, fallback.X);
        Assert.Equal(0, fallback.Z);
    }

    [Fact]
    public void RestPreservesBurrowPinchAndEvadeRelayAcrossRhythmHolds()
    {
        var s = new DuoState();
        // Armed BurrowPinch survives Rest.
        s.Step(100, BurrowAoE, 10, false, false, 8 * UnboundPolicy.One, true, 100, phase2B: true);
        Assert.True(s.IsArmedOrActive);
        s.Rest(BurrowAoE, 10, false);
        Assert.True(s.IsArmedOrActive);
        Assert.Equal(new Launch(Kind.BurrowPinch, HeadResponse.Leap, false, true),
            s.Step(124, BurrowAoE, 10, false, false, 8 * UnboundPolicy.One, true, 100, phase2B: true));

        // New EvadeRelay during Rest is not prematurely consumed.
        s = new DuoState();
        s.Rest(MovesPolicy.Retreat, 11, false);
        s.Step(200, MovesPolicy.Retreat, 11, false, false, 6 * UnboundPolicy.One, true, 100);
        Assert.True(s.IsArmedOrActive);
        Assert.Equal(Kind.EvadeRelay,
            s.Step(215, MovesPolicy.Retreat, 11, false, false, 6 * UnboundPolicy.One, true, 100).Kind);
    }

    [Fact]
    public void CancelByParryDisarmsComboAndGrantsRespite()
    {
        var s = new DuoState();
        s.Step(100, BodyLeap, 1, false, false, 5 * UnboundPolicy.One, true, 100);
        Assert.Equal(Kind.CrossLeap, s.CancelByParry(110));
        Assert.False(s.IsArmedOrActive);
        Assert.Equal(Kind.None, s.CancelByParry(111));

        // Blocked during respite window (until 411)
        s.Step(400, MovesPolicy.Retreat, 2, false, false, 5 * UnboundPolicy.One, true, 100);
        Assert.False(s.IsArmedOrActive);
        // Re-enabled after respite
        s.Step(411, MovesPolicy.Retreat, 2, false, false, 5 * UnboundPolicy.One, true, 100);
        Assert.True(s.IsArmedOrActive);
    }

    [Fact]
    public void UnboundStateHonorsForcedRangedAndBonusRingFlags()
    {
        var state = UnboundPolicy.State.Create(10, 20);
        // No spit during active parry window (Swipe RecoveryStartTime = 50244)
        Assert.Equal(UnboundPolicy.Effect.None,
            state.Advance(MovesPolicy.Swipe, 1, 50244, 100, 2 * UnboundPolicy.One, false, true, forcedRanged: true));
        // Forced ranged spit fires past parry window even at 2.0m (< 4.4m)
        Assert.Equal(UnboundPolicy.Effect.Spit,
            state.Advance(MovesPolicy.Swipe, 1, UnboundPolicy.SpitReleaseTime, 100, 2 * UnboundPolicy.One, false, true, forcedRanged: true));

        // No ring/pool during active parry window (Leap RecoveryStartTime = 73181)
        Assert.Equal(UnboundPolicy.Effect.None,
            state.Advance(MovesPolicy.Leap, 2, 73181, 150, 3 * UnboundPolicy.One, false, true, bonusRing: true));
        // BonusRing triggers Effect.Ring past parry window even on odd landing #1
        Assert.Equal(UnboundPolicy.Effect.Ring,
            state.Advance(MovesPolicy.Leap, 2, UnboundPolicy.LeapImpactTime, 150, 3 * UnboundPolicy.One, false, true, bonusRing: true));
    }
}
