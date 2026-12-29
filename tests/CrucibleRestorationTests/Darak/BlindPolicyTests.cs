using System;
using System.Collections.Generic;
using DarakDualBoss;
using Xunit;
using static DarakDualBoss.BlindPolicy;
using static DarakDualBoss.UnboundPolicy;
using static DarakDualBoss.ComboPolicy;

namespace DarakDualBossTests;

public class BlindPolicyTests
{
    private static readonly Point Near = new(One, 2 * One, One);
    private static readonly Point Far = new(10 * One, One, -3 * One);

    [Fact]
    public unsafe void BlindStorageFitsTheBodyWithoutChangingOwnershipOrSharedFlags()
    {
        Assert.True(sizeof(Memory) <= 96);
        Assert.Equal(128, sizeof(State));
        var state = State.Create(1, 2);
        state.Plague = state.Enraged = true;
        state.Senses.Hit(0, One, true, 8, Near);
        state.Senses.Plan(1, 1, Far);
        Assert.True(state.OwnedBy(1) && state.Partner == 2 && state.Enraged && state.Plague);
    }

    [Fact]
    public void MemoryHasFiniteBoundsAndExpiresExactlyAtSevenSeconds()
    {
        Assert.Equal(7 * One, Duration(float.NaN));
        Assert.Equal(3 * One, Duration(0));
        Assert.Equal(10 * One, Duration(1000));
        Assert.Equal(7 * One + One / 2, Duration(7.5f));
        Memory m = default;
        Assert.True(m.Hit(One, Duration(7), true, 4, Far));
        Assert.Equal(Signal.None, m.Known(One - 1));
        Assert.Equal(new Attack(BodyLeap, Far, Signal.Relay), m.Plan(One, 1, default));
        // The player's new location is never supplied, even after the body moves.
        Assert.Equal(Far, m.Plan(8 * One - 1, 1, Near).At);
        Assert.Equal(Signal.None, m.Plan(8 * One, 1, Near).Cue);
    }

    [Fact]
    public void NextHitOverwritesThePointButNotAnAttackAlreadyInFlight()
    {
        Memory m = default;
        m.Hit(0, 7 * One, true, 3, Far);
        var leap = m.Plan(0, 2, default);
        m.Launched(0, true, leap.Clip);
        // Launching consumes the clue immediately while keeping the home area.
        Assert.Equal(Signal.None, m.Known(0));
        Assert.True(m.Hit(One, 7 * One, false, 4, Near));
        Assert.False(m.Ready(2 * One, false));
        Assert.Equal(Far, leap.At);
        var follow = m.Plan(7 * One, 2, default);
        Assert.Equal(Near, follow.At);
        Assert.Equal(Signal.Contact, follow.Cue);
        Assert.Contains(follow.Clip, new[] { PotShot, FanSlam, SlamCombo, Thrust, MovesPolicy.Retreat });
        Assert.Equal(Signal.None, m.Known(8 * One));
    }

    [Fact]
    public void WhiffedClueLungeAddsExhaustionDelayWhileContactHitDoesNot()
    {
        Memory whiff = default;
        whiff.Hit(0, 7 * One, true, 3, Far);
        whiff.Launched(0, true, BodyLeap);
        Assert.False(whiff.Ready(5 * One, true));
        // Clue was consumed on launch, so blind base delay (1/4s) + whiff exhaustion (7/20s) = 0.60s.
        long basePlusWhiff = One / 4 + 7 * One / 20;
        Assert.False(whiff.Ready(5 * One + basePlusWhiff - 1, true));
        Assert.True(whiff.Ready(5 * One + basePlusWhiff, true));

        Memory landed = default;
        landed.Hit(0, 7 * One, true, 3, Far);
        landed.Launched(0, true, BodyLeap);
        Assert.True(landed.Hit(2 * One, 7 * One, false, 3, Near));
        Assert.False(landed.Ready(5 * One, true));
        Assert.False(landed.Ready(5 * One + One / 6 - 1, true));
        Assert.True(landed.Ready(5 * One + One / 6, true));
    }

    [Fact]
    public void WhiffExhaustionCannotBeCancelledByFollowUpClue()
    {
        Memory whiff = default;
        whiff.Hit(0, 7 * One, true, 3, Far);
        whiff.Launched(0, true, BodyLeap);
        long basePlusWhiff = One / 4 + 7 * One / 20;
        Assert.False(whiff.Ready(5 * One, true));
        // Follow-up Relay, Contact, or Noise during exhaustion must not pull _nextAction earlier.
        Assert.True(whiff.Hit(5 * One + 1, 7 * One, true, 3, Far));
        Assert.False(whiff.Ready(5 * One + basePlusWhiff - 1, true));
        Assert.True(whiff.Ready(5 * One + basePlusWhiff, true));
    }

    [Fact]
    public void BlindOutClearsCueSuppressesRelaysAndPreservesHomeAndContact()
    {
        Memory m = default;
        m.Hit(One, 7 * One, true, 3, Far);
        m.BlindOut(2 * One);
        Assert.True(m.IsBlinded(2 * One));
        Assert.True(m.IsBlinded(6 * One - 1));
        Assert.False(m.IsBlinded(6 * One));
        Assert.Equal(Signal.None, m.Known(2 * One));
        // Relay writes are suppressed during BlindOut.
        Assert.False(m.Hit(3 * One, 7 * One, true, 3, Near));
        // Home area is preserved so blind search orbits Far.
        var search = m.Plan(3 * One, 5, Far);
        Assert.Equal(Signal.None, search.Cue);
        Assert.InRange(new Plane(search.At.X - Far.X, search.At.Z - Far.Z).Length, One, 5 * One);
        // Body's own Contact wounds still register during BlindOut.
        Assert.True(m.Hit(4 * One, 7 * One, false, 3, Near));
        Assert.Equal(Signal.Contact, m.Known(4 * One));
        // Relays work again after BlindOut expires.
        Assert.True(m.Hit(6 * One, 7 * One, true, 3, Far));
    }

    [Fact]
    public void RelaySoundThrottleEnforcesTwoSecondCooldownAndRollbackSafety()
    {
        Memory m = default;
        Assert.True(m.AllowRelaySound(0));
        var saved = m;
        Assert.False(m.AllowRelaySound(2 * One - 256));
        Assert.True(m.AllowRelaySound(2 * One));
        Assert.False(saved.AllowRelaySound(One));
        Assert.True(saved.AllowRelaySound(2 * One));
    }

    [Fact]
    public void DistanceTieredClueHuntingAlternatesFarAndAvoidsBackToBackRepeats()
    {
        Memory m = default;
        // Far (>= 10m): alternates BodyLeap and BurrowAoE.
        m.Hit(0, 7 * One, true, 3, Far);
        var first = m.Plan(0, 7, default);
        Assert.Equal(BodyLeap, first.Clip);
        m.Launched(0, true, first.Clip);
        m.Hit(One, 7 * One, true, 3, Far);
        var second = m.Plan(One, 7, default);
        Assert.Equal(BurrowAoE, second.Clip);
        m.Launched(One, true, second.Clip);
        m.Hit(2 * One, 7 * One, true, 3, Far);
        Assert.Equal(BodyLeap, m.Plan(2 * One, 7, default).Clip);

        // Mid (5.5m <= d < 10m) and Close (< 5.5m): never repeats last launched clip.
        var midPoint = new Point(7 * One, 0, 0);
        var midSet = new HashSet<long>();
        long prev = 0;
        for (int i = 0; i < 64; i++)
        {
            long t = (10 + i) * One;
            m.Hit(t, 7 * One, true, 3, midPoint);
            var move = m.Plan(t, 7, default);
            if (prev != 0) Assert.NotEqual(prev, move.Clip);
            prev = move.Clip;
            midSet.Add(move.Clip);
            m.Launched(t, true, move.Clip);
        }
        Assert.Contains(BodyLeap, midSet);
        Assert.Contains(Thrust, midSet);
        Assert.Contains(SlamCombo, midSet);

        var closeSet = new HashSet<long>();
        prev = 0;
        for (int i = 0; i < 96; i++)
        {
            long t = (100 + i) * One;
            m.Hit(t, 7 * One, true, 3, Near);
            var move = m.Plan(t, 7, default);
            if (prev != 0) Assert.NotEqual(prev, move.Clip);
            prev = move.Clip;
            closeSet.Add(move.Clip);
            m.Launched(t, true, move.Clip);
        }
        Assert.Contains(PotShot, closeSet);
        Assert.Contains(FanSlam, closeSet);
        Assert.Contains(MovesPolicy.Retreat, closeSet);
    }

    [Fact]
    public void SimultaneousHitsPreferContactThenLowerEntityAcrossRosterOrders()
    {
        Memory a = default, b = default;
        a.Hit(0, One, true, 1, Far);
        a.Hit(0, One, false, 8, Far);
        a.Hit(0, One, false, 3, Near);
        b.Hit(0, One, false, 3, Near);
        Assert.False(b.Hit(0, One, false, 8, Far));
        Assert.False(b.Hit(0, One, true, 1, Far));
        Assert.Equal(a.Plan(0, 5, default), b.Plan(0, 5, default));
        Assert.Equal(Near, a.Plan(0, 5, default).At);
        Assert.Equal(a.RelayEventSeq, b.RelayEventSeq);
        Assert.Equal(0, a.RelayEventSeq);

        // Simultaneous Relay hits bump RelayEventSeq once regardless of roster order.
        Memory r1 = default, r2 = default;
        Assert.True(r1.Hit(One, 7 * One, true, 9, Far));
        Assert.True(r1.Hit(One, 7 * One, true, 3, Near));
        Assert.True(r2.Hit(One, 7 * One, true, 3, Near));
        Assert.False(r2.Hit(One, 7 * One, true, 9, Far));
        Assert.Equal(1, r1.RelayEventSeq);
        Assert.Equal(r1.RelayEventSeq, r2.RelayEventSeq);
    }

    [Fact]
    public void SearchVariesAcrossCastsAndReplaysFromFrameCopy()
    {
        Memory m = default;
        var observed = new HashSet<long>();
        long prev = 0;
        for (int i = 0; i < 128; ++i)
        {
            var replay = m;
            var move = m.Plan(i * One, 0x100000002UL, Near);
            Assert.Equal(move, replay.Plan(i * One, 0x100000002UL, Near));
            Assert.Equal(Signal.None, move.Cue);
            Assert.True(TempoPolicy.Attacking(move.Clip));
            Assert.False(MovesPolicy.IsBarrel(move.Clip));
            Assert.NotEqual(BurrowTentacles, move.Clip);
            if (prev != 0) Assert.NotEqual(prev, move.Clip);
            prev = move.Clip;
            observed.Add(move.Clip);
            m.Launched(i * One, true, move.Clip);
        }
        // Blind flailing avoids 6s MultiSlam and short-range BodyLeap.
        Assert.DoesNotContain(MultiSlam, observed);
        Assert.DoesNotContain(BodyLeap, observed);
        Assert.Contains(FanSlam, observed);
        Assert.Contains(PotShot, observed);
        Assert.Contains(SlamCombo, observed);
        Assert.Contains(observed, clip => Array.Exists(MovesPolicy.Turns, t => t.Id == clip));
        var edge = new Point(20 * One, Near.Y, One);
        var back = m.Plan(130 * One, 5, edge);
        Assert.Equal(BodyLeap, back.Clip);
        Assert.Equal(Signal.None, back.Cue);
        Assert.InRange(new Plane(back.At.X - Near.X, back.At.Z - Near.Z).Length, One, 3 * One);
    }

    [Fact]
    public void RecoveryStartsOnlyWhenTheActionEndsAndCanBeCutShortByAHit()
    {
        Memory m = default;
        m.Launched(0, false);
        Assert.False(m.Ready(1, true));
        Assert.True(m.Ready(One, true));
        m.Launched(One, true);
        Assert.False(m.Ready(6 * One, false));
        Assert.False(m.Ready(7 * One, true));
        Assert.False(m.Ready(7 * One + 1, true));
        m.Hit(7 * One + 2, One, false, 12, Near);
        Assert.True(m.Ready(7 * One + 2, true));
    }

    [Fact]
    public void NoBlindCastOverTransformationParryStaggerDeathOrExclusiveActions()
    {
        Assert.True(Idle(Ground, 0, false, false));
        Assert.True(Idle(0, 0, false, false));
        Assert.False(Idle(0, 0, true, false));
        Assert.False(Idle(Ground, 0, false, true));
        foreach (long clip in new[] { MovesPolicy.TransformAttack, EncounterPolicy.Throw,
            EncounterPolicy.BodyDeath, EncounterPolicy.BodyStagger, BodyLeap, MultiSlam, 123L })
        {
            Assert.False(Idle(Ground, clip, false, false));
            Assert.False(Idle(clip, 0, false, false));
        }
    }
}
