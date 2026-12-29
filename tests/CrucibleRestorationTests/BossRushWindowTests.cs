using System;
using System.Collections.Generic;
using System.Linq;
using DarakDualBossTests;
using Xunit;

namespace CrucibleRestorationTests;

public sealed partial class BossRushJourneyProcessTests
{
    // Targeted regressions, kept separate from both random samples. Select a
    // distinct development seed for every (interruption tick, route) pair.
    private static Func<DarakSchedule, int>[] InterruptionTicks()
    {
        var ticks = new List<Func<DarakSchedule, int>> { _ => 0 };
        foreach (int tick in Enumerable.Range(21, 23).Concat(Enumerable.Range(280, 21)))
            ticks.Add(_ => tick);

        foreach (int offset in new[] { -1, 0, 1 }) ticks.Add(p => p.Wake + offset);
        foreach (int offset in new[] { -1, 0, 1 }) ticks.Add(p => p.Vulnerable + offset);
        // Swipe release at 48. The leap starts at 80 and impacts 69 ticks later.
        foreach (int offset in new[] { 0, 47, 48, 49, 149, 151 }) ticks.Add(p => p.Cast + offset);
        ticks.Add(p => p.Contact);
        ticks.Add(p => p.Kill - 1);
        ticks.Add(p => p.Kill);
        return ticks.ToArray();
    }

    private static DarakSchedule[] WindowPlans()
    {
        var ticks = InterruptionTicks();
        var plans = new DarakSchedule[ticks.Length * Routes];
        int filled = 0;
        for (int seed = 65537; seed < 1000000; ++seed)
        {
            var p = new DarakSchedule(seed);
            int route = RouteIndex(p);
            for (int t = 0; t < ticks.Length; ++t)
            {
                int slot = t * Routes + route;
                if (plans[slot] != null || ticks[t](p) != p.Cut) continue;
                plans[slot] = p;
                if (++filled == plans.Length) return plans;
                // Wake and vulnerability may coincide. Use another trial for
                // the second checkpoint even when their numeric ticks agree.
                break;
            }
        }
        throw new InvalidOperationException($"Incomplete interruption coverage: {filled}/{plans.Length}");
    }

    [Fact]
    public void SixtyInterruptionPointsEachCoverAllRoutesWithDistinctSeeds()
    {
        var ticks = InterruptionTicks();
        var plans = WindowPlans();
        Assert.Equal(60, ticks.Length);
        Assert.Equal(2160, plans.Length);
        Assert.Equal(plans.Length, plans.Select(p => p.Seed).Distinct().Count());
        for (int i = 0; i < plans.Length; ++i)
        {
            var p = plans[i];
            Assert.Equal(i % Routes, RouteIndex(p));
            Assert.Equal(ticks[i / Routes](p), p.Cut);
            Assert.InRange(p.Seed, 65537, 999999);
            Assert.InRange(p.Resume, p.Cut + 1, p.End - 1);
        }
    }
}
