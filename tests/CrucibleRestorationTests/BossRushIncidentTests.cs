using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DarakDualBoss;
using DarakDualBossTests;
using Xunit;

namespace CrucibleRestorationTests;

public sealed partial class BossRushJourneyProcessTests
{
    [Fact]
    public async Task UninterruptedSplitWithEveryAttackerCountAndNoInjectedLandingFault()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await using var near = await Worker.Start(1, timeout.Token);
        await using var far = await Worker.Start(2, timeout.Token);
        var covered = new HashSet<(int Route, int Attacks)>();
        for (int seed = 1; seed <= 10000 && covered.Count < Routes * 4; ++seed)
        {
            var p = new DarakSchedule(seed, DarakStart.Continuous);
            int attackers = (seed >> 6) & 3;
            if (!covered.Add((RouteIndex(p), attackers))) continue;
            Assert.True(p.Cut >= p.End && p.Resume >= p.End && p.Gap > p.ThrowEnd && !p.Interrupt);
            var host = new DarakScenario(p, 0);
            await Task.WhenAll(near.Begin(p, default), far.Begin(p, default));
            while (host.Current.Next < p.End)
            {
                int first = host.Current.Next;
                byte[] expected = host.Advance(first == 0 ? 32 : Math.Min(64, p.End - first));
                await Task.WhenAll(near.Ticks(first, expected), far.Ticks(first, expected));
                if (first == 0) Assert.Equal(attackers, host.Current.Pair.Main.NoiseSeq);
            }
            host.CheckEnd();
        }
        Assert.Equal(Routes * 4, covered.Count);
    }

    [Fact]
    public void EveryIncidentSeedStartsWithTheObservedOrdinaryThreePlayerThrow()
    {
        int seed = 0;
        var plans = RouteSample(() => ++seed, plague: false, incident: true);
        Assert.Equal(5760, plans.Length);
        var cuts = new HashSet<int>();
        var seen = new HashSet<int>();
        for (int i = 0; i < plans.Length; ++i)
        {
            var p = plans[i];
            Assert.True(seen.Add(p.Seed));
            Assert.Equal(i % 36, RouteIndex(p));
            Assert.True(p.Incident && !p.RetrySpawn && !p.LogFault);
            Assert.False(p.Plague || p.LowerLayer || p.MissingClock);
            Assert.Equal(0, p.Body | p.Head | p.Block | p.Character | p.List | p.Flags | p.Receiver);
            Assert.Equal(0, p.Action | p.Controller | p.Physics | p.Npc | p.Minion);
            Assert.True(p.Gap > 31 && p.Cut > 31);
            Assert.Equal(3, p.AirHits);
            cuts.Add(p.Cut);
        }
        Assert.Contains(32, cuts);
        Assert.Contains(43, cuts);
        Assert.Contains(296, cuts);
    }

    [Theory]
    [InlineData(154)]
    [InlineData(159)]
    [InlineData(44802)]
    [InlineData(44833)]
    public async Task ReplayFromTheObservedThrowThroughAColdRejoin(int seed)
    {
        var p = new DarakSchedule(seed, DarakStart.Observed);
        var host = new DarakScenario(p, 0);
        host.Advance(32);
        var snapshot = host.Current;
        Assert.Equal(3, snapshot.Pair.Main.NoiseSeq);
        Assert.Equal(1, snapshot.Data.Flags.Changes);
        Assert.Equal(EncounterPolicy.Throw, snapshot.Data.Action.ActionLayerData.Id.Value);
        Assert.Equal(0L, snapshot.Data.Action.BaseLayerData.Id.Value);
        Assert.True(snapshot.Pair.Second.Airborne);
        Assert.False(snapshot.Data.Flags.Enabled || snapshot.Data.Receiver.CanBeTargetLocked);
        await Play(p);
    }
}
