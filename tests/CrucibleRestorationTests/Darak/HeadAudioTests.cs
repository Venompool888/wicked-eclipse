using System;
using System.Linq;
using DarakDualBoss;
using Xunit;
using static DarakDualBoss.DarakHeadAudioCatalog;

namespace DarakDualBossTests;

public class HeadAudioTests
{
    [Fact]
    public void EnrageRoarCatchesUpOnceAcrossBodyViewRebinds()
    {
        var gate = new DarakBodyRoarGate();
        Assert.False(gate.TryTake(0, 100, 101));
        Assert.False(gate.TryTake(11, 0, 10));
        Assert.False(gate.TryTake(11, 100, 99));
        Assert.True(gate.TryTake(11, 100, 103));
        Assert.False(gate.TryTake(11, 100, 103));
        Assert.True(gate.TryTake(12, 100, 104));
        Assert.False(gate.TryTake(11, 100, 120));
        Assert.False(gate.TryTake(15, 100, 161));
        Assert.True(gate.TryTake(11, 400, 400));
        gate.Reset();
        Assert.True(gate.TryTake(11, 100, 100));
    }

    [Fact]
    public void CatalogContainsAllCharacterEventsAndNoDuplicates()
    {
        var used = new[] { SpawnCues, LeapNormalCues, LeapEruptionCues, SwipeMeleeCues, SwipeRangedSpitCues,
            HitLightCues, HitMediumCues, HitHeavyCues, DeathCues }.SelectMany(c => c).Select(c => c.EventId)
            .Concat(EnrageOneShotEvents).Concat(EruptionRingOneShotEvents).Distinct().OrderBy(x => x);
        Assert.Equal(21, AllCuratedEventIds.Length);
        Assert.Equal(AllCuratedEventIds.OrderBy(x => x), used);
        Assert.DoesNotContain(0u, used);
    }

    [Theory]
    [InlineData(EncounterPolicy.Throw, false, false, 3)]
    [InlineData(MovesPolicy.Leap, false, false, 4)]
    [InlineData(MovesPolicy.Leap, false, true, 5)]
    [InlineData(MovesPolicy.Swipe, false, false, 3)]
    [InlineData(MovesPolicy.Swipe, true, false, 2)]
    [InlineData(Light, false, false, 1)]
    [InlineData(Medium, false, false, 1)]
    [InlineData(Heavy, false, false, 1)]
    [InlineData(Death, false, false, 2)]
    [InlineData(0, false, false, 0)]
    [InlineData(1111, false, false, 0)]
    public void CatchUpFiresOncePerCast(long clip, bool ranged, bool ring, int expected)
    {
        var scheduler = new DarakHeadAudioScheduler();
        var buffer = new uint[8];
        int Pump(ulong head, int cast, float time) =>
            scheduler.EvaluateDueCues(head, clip, cast, time, ranged, ring, buffer);
        Assert.Equal(0, Pump(0, 1, 9));
        Assert.Equal(0, Pump(2, 1, -1));
        Assert.Equal(expected, Pump(2, 1, 9));
        Assert.Equal(ResolveCues(clip, ranged, ring).Select(c => c.EventId), buffer.Take(expected));
        Assert.Equal(0, Pump(2, 1, .2f));
        Assert.Equal(0, Pump(2, 1, 9));
        Assert.Equal(expected, Pump(2, 2, 9));
        Assert.Equal(expected, Pump(3, 2, 9));
        scheduler.Reset();
        Assert.False(scheduler.SawDeathReaction);
        Assert.Equal(expected, Pump(3, 2, 9));
    }

    [Fact]
    public void DeathDropIsDelayedAndCannotBeLostToShortBuffer()
    {
        var scheduler = new DarakHeadAudioScheduler();
        Span<uint> cue = stackalloc uint[1];
        Assert.Equal(1, scheduler.EvaluateDueCues(1, Death, 10, 0, false, false, cue));
        Assert.True(scheduler.SawDeathReaction);
        Assert.Equal(EvtDeathScreech, cue[0]);
        Assert.Equal(0, scheduler.EvaluateDueCues(1, Death, 10, .6f, false, false, cue));
        Assert.Equal(0, scheduler.EvaluateDueCues(1, Death, 10, .7f, false, false, Span<uint>.Empty));
        Assert.Equal(1, scheduler.EvaluateDueCues(1, Death, 10, .7f, false, false, cue));
        Assert.Equal(EvtDeathHeadDrop, cue[0]);
    }

    [Fact]
    public void SynapseRoarGateRequiresObservedTransitionAndDeduplicatesPerEntity()
    {
        var gate = new DarakSynapseRoarGate();
        Assert.False(gate.Observe(0, true));
        // Normal fight: false baseline then true fires once.
        Assert.False(gate.Observe(11, false));
        Assert.True(gate.Observe(11, true));
        Assert.False(gate.Observe(11, true));
        // Late join / view rebind already in Phase 2B stays silent.
        Assert.False(gate.Observe(12, true));
        Assert.False(gate.Observe(12, true));
        gate.Reset();
        Assert.False(gate.Observe(11, false));
        Assert.True(gate.Observe(11, true));
    }

    [Fact]
    public void SeqObserverAndRelayAudioGateBaselineWraparoundAndThrottle()
    {
        var obs = new DarakSeqObserver();
        // First observed value baselines silently (no stale replay).
        Assert.False(obs.Observe(254));
        Assert.False(obs.Observe(254));
        Assert.True(obs.Observe(255));
        Assert.False(obs.Observe(255));
        // Byte wraparound 255 -> 0 triggers once.
        Assert.True(obs.Observe(0));
        obs.Reset();
        Assert.False(obs.Observe(5));
        Assert.True(obs.Observe(6));

        var relay = new DarakRelayAudioGate();
        long one = UnboundPolicy.One;
        Assert.False(relay.Observe(3, 10 * one));
        Assert.True(relay.Observe(4, 10 * one + one / 2));
        // Rapid change < 2.0s throttled.
        Assert.False(relay.Observe(5, 12 * one));
        // Change >= 2.0s fires.
        Assert.True(relay.Observe(6, 12 * one + one / 2));
        relay.Reset();
        Assert.False(relay.Observe(6, 13 * one));
    }

    [Fact]
    public void HeadEnrageRoarGateSuppressesLateJoinAndRebindReplay()
    {
        var headEnrageGate = new DarakSynapseRoarGate();
        // Normal transition false -> true fires once.
        Assert.False(headEnrageGate.Observe(21, false));
        Assert.True(headEnrageGate.Observe(21, true));
        Assert.False(headEnrageGate.Observe(21, true));
        // View rebind / late join on already-enraged head stays silent.
        Assert.False(headEnrageGate.Observe(22, true));
        Assert.False(headEnrageGate.Observe(22, true));
        // Menu reset allows a fresh fight to transition and roar again.
        headEnrageGate.Reset();
        Assert.False(headEnrageGate.Observe(22, false));
        Assert.True(headEnrageGate.Observe(22, true));
    }
}
