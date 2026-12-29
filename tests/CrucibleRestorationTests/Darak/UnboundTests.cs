using System;
using System.Linq;
using DarakDualBoss;
using Xunit;
using static DarakDualBoss.UnboundPolicy;
using static DarakDualBoss.MovesPolicy;

namespace DarakDualBossTests;

public class UnboundTests
{
    [Fact]
    public void KitCoversArenaEvenWithoutReactiveConditions()
    {
        Assert.Equal(9, Kit.Length);
        Assert.Equal(9, Kit.Select(m => m.Name).Distinct().Count());
        Assert.Equal(4, Kit.Count(m => m.Clip == Swipe));
        Assert.Equal(5, Kit.Count(m => m.Clip == Leap));
        Assert.Equal(6, Kit.Count(m => m.Combo > 0));
        Assert.Equal(3, Kit.Count(m => m.Retaliate));
        for (int dm = 0; dm <= 600; ++dm)
            Assert.Contains(Kit, m => m.When == Reaction.None && m.From <= dm / 10m && dm / 10m <= m.To);
        foreach (var reaction in Enum.GetValues<Reaction>().Skip(1))
            Assert.Single(Kit, m => m.When == reaction);
        foreach (var move in Kit)
        {
            Assert.True(TempoPolicy.Attacking(move.Clip));
            Assert.Equal(move.From == 0 ? 2 : 3, Move.DistanceBits(Raw(move.From)));
            Assert.InRange(move.Combo, 0m, .75m);
            if (move.Combo == 0) continue;
            Assert.Equal(move.Clip == Swipe ? One / 4 : 0, move.FollowDelay);
            Assert.InRange(move.FollowRange, Raw(4.4m), Raw(4.6m));
        }
    }

    [Fact]
    public unsafe void SnapshotIsTaggedAndOwnedByOneGenerationOfOneAgent()
    {
        Assert.Equal(128, sizeof(State));
        Assert.False(default(State).OwnedBy(17));
        var state = State.Create(17, 21);
        Assert.False(state.OwnedBy(17 + (1UL << 32)));
        Assert.True(state.OwnedBy(17));
        Assert.Equal(21UL, state.Partner);

        // Verify shared header bytes 27..31 do not alias neighboring fields.
        state.RelaySeq = 0x11;
        state.NoiseSeq = 0x22;
        state.CounterSeq = 0x33;
        state.SynapseFlags = SynapsePhase2B;
        state.ExtraFlags = 0x55;
        state.BodyCue = BlindPolicy.Signal.Relay;
        state.Clip = Swipe;
        Assert.Equal(0x11, state.RelaySeq);
        Assert.Equal(0x22, state.NoiseSeq);
        Assert.Equal(0x33, state.CounterSeq);
        Assert.Equal(SynapsePhase2B, state.SynapseFlags);
        Assert.Equal(0x55, state.ExtraFlags);
        Assert.Equal(BlindPolicy.Signal.Relay, state.BodyCue);
        Assert.Equal(Swipe, state.Clip);
        Assert.Equal(21UL, state.Partner);
        Assert.True(state.OwnedBy(17));
    }

    [Theory]
    [InlineData(500, 1000, false, true)]
    [InlineData(501, 1000, false, false)]
    [InlineData(499, 1001, false, true)]
    [InlineData(500, 1001, false, true)]
    [InlineData(501, 1001, false, false)]
    [InlineData(0, 1000, false, false)]
    [InlineData(100, 0, false, false)]
    [InlineData(100, 1000, true, false)]
    [InlineData(long.MaxValue / 2, long.MaxValue, false, true)]
    [InlineData(long.MaxValue / 2 + 1, long.MaxValue, false, false)]
    public void HalfHealthCheckUsesOverflowSafeIntegerMath(long amount, long max, bool infinite, bool expected) =>
        Assert.Equal(expected, IsHalfHealthOrBelow(amount, max, infinite));

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(43, 39, false)]
    [InlineData(43, 40, true)]
    [InlineData(44, 10, true)]
    [InlineData(100, -1, false)]
    public void SwipeReleasesAtMostOnceAndNeedsLiveTarget(int start, int release, bool spit)
    {
        var state = State.Create(1, 2);
        Assert.Equal(Effect.None, state.Advance(Swipe, 5, 50244, 1, start * One / 10, false));
        Assert.Equal(Effect.None, state.Advance(Swipe, 5, SpitReleaseTime - 1, 1, start * One / 10, false));
        var expected = spit ? Effect.Spit : Effect.None;
        Assert.Equal(expected, state.Advance(Swipe, 5, SpitReleaseTime, 2, release * One / 10, false));
        Assert.Equal(Effect.None, state.Advance(Swipe, 5, One, 3, release * One / 10, false));
        Assert.Equal(Effect.Spit, state.Advance(Swipe, 6, One, 4, 10 * One, false));
    }

    [Fact]
    public void ACompletedMeleeSwipeCannotBecomeAVolleyDuringRecovery()
    {
        var state = State.Create(1, 2);
        Assert.Equal(Effect.None, state.Advance(Swipe, 5, 0, 1, 2 * One, false));
        Assert.Equal(Effect.None, state.Advance(Swipe, 5, SpitReleaseTime, 49, 2 * One, false));
        Assert.Equal(Effect.None, state.Advance(Swipe, 5, One, 61, 8 * One, false));
        Assert.Equal(Effect.Spit, state.Advance(Swipe, 6, SpitReleaseTime, 148, 8 * One, false));
    }

    [Fact]
    public void LeapLandingTimingAndRollbackAreIndependentOfPredictionCount()
    {
        var state = State.Create(1, 2);
        Assert.Equal(Effect.None, state.Advance(Leap, 1, 73181, 1, 9 * One, false));
        Assert.Equal(Effect.None, state.Advance(Leap, 1, LeapImpactTime - 1, 1, 9 * One, false));
        Assert.Equal(Effect.Pool, state.Advance(Leap, 1, LeapPoolTime, 5, 9 * One, false));
        var before = state;
        for (int i = 0; i < 20; ++i)
        {
            var replay = before;
            Assert.Equal(Effect.Ring | Effect.Spike, replay.Advance(Leap, 2, LeapImpactTime, 150, 9 * One, false));
            Assert.Equal(Effect.Pool, replay.Advance(Leap, 2, LeapPoolTime, 153, 9 * One, false));
            Assert.Equal(Effect.None, replay.Advance(Leap, 2, 90000, 170, 9 * One, false));
            Assert.Equal(2, replay.Landings);
        }
        Assert.Equal(1, before.Landings);
        Assert.Equal(Effect.Ring | Effect.Pool, state.Advance(Leap, 2, 80000, 160, 3 * One, false));
    }

    [Fact]
    public void AmbushRequiresDistanceEvenLandingAndCooldownUntilEnrage()
    {
        var state = State.Create(1, 2);
        Effect Land(int cast, int frame, bool enraged = false) =>
            state.Advance(Leap, cast, 99999, frame, 8 * One, enraged);
        const Effect all = Effect.Pool | Effect.Ring | Effect.Spike;
        Assert.Equal(Effect.Pool, Land(1, 100));
        Assert.Equal(all, Land(2, 260));
        Assert.Equal(Effect.Pool, Land(3, 420));
        Assert.Equal(Effect.Pool | Effect.Ring, Land(4, 580));
        Assert.Equal(Effect.Pool, Land(5, 740));
        Assert.Equal(all, Land(6, 900));
        Assert.Equal(all, Land(7, 1060, true));
        Assert.Equal(Effect.Pool | Effect.Ring, state.Advance(Leap, 8, 99999, 1220, -1, true));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(3, -4, 5)]
    [InlineData(-300000, 400000, 500000)]
    [InlineData(2, 2, 2)]
    public void PlanarLengthIsFixedPoint(int x, int z, int length) =>
        Assert.Equal(length, new Plane(x, z).Length);

    [Fact]
    public void PredictionAndSpreadAreBounded()
    {
        Assert.Equal(default, new Plane(1, 1).Lead(One, One, false));
        Assert.Equal(default, new Plane(1, 1).Lead(One, 0, false));
        Assert.Equal(157286, new Plane(10 * One, 0).Lead(20 * One, One / 60, false).X);
        Assert.Equal(-104858, new Plane(0, -10 * One).Lead(20 * One, One / 60, true).Z);
        Assert.Equal(3, Normal.Length);
        Assert.Equal(5, Furious.Length);
        foreach (var fan in new[] { Normal, Furious })
        {
            Assert.Equal(0, fan.Sum(v => v.X));
            Assert.All(fan, v => Assert.InRange(v.Length, One - 2, One + 2));
        }
    }

    [Theory]
    [InlineData(SessionPolicy.Ring, SessionPolicy.TentacleCascade)]
    [InlineData(SessionPolicy.Pool, SessionPolicy.SludgeCascade)]
    [InlineData(SessionPolicy.Orb, SessionPolicy.SludgeProjectile)]
    public void ViewUsesOpenBetaDonor(long asset, long donor) => Assert.Equal(donor, SessionPolicy.Prefab(asset));
}
