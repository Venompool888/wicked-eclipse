using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DarakDualBossTests;
using Xunit;

namespace CrucibleRestorationTests;

public sealed partial class BossRushJourneyProcessTests
{
    // Leave one worker alive but withhold its updates before/after the three
    // impacts. It must catch up from its own state, without a supplied save.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task BackloggedPeerCanCrossTheThrowAndLandingWithoutAReplacementSnapshot(int delayed)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        await using var live = await Worker.Start(3 - delayed, timeout.Token);
        await using var held = await Worker.Start(delayed, timeout.Token);
        var seen = new HashSet<int>();
        var cuts = new HashSet<int>();
        int replayed = 0, expectedReplay = 0;
        for (int seed = 1; seed <= 10000 && seen.Count < Routes; ++seed)
        {
            var p = new DarakSchedule(seed, DarakStart.Continuous);
            int route = RouteIndex(p);
            if (p.AirHits != 3 || !seen.Add(route)) continue;
            var host = new DarakScenario(p, 0);
            await Task.WhenAll(live.Begin(p, default), held.Begin(p, default));

            int cut = 31 + route % 13;
            cuts.Add(cut);
            int resume = (route % 3) switch
            {
                0 => p.Wake + 1,
                1 => p.Cast + 49,
                _ => p.Kill + 1
            };
            expectedReplay += resume - cut;
            byte[] prefix = host.Advance(cut);
            await Task.WhenAll(live.Ticks(0, prefix), held.Ticks(0, prefix));

            var backlog = new List<(int First, byte[] Expected)>();
            for (int first = cut; first < resume; first = host.Current.Next)
            {
                var frames = host.Advance(Math.Min(37, resume - first));
                await live.Ticks(first, frames);
                backlog.Add((first, frames));
            }
            // Worker.Ticks puts only the requested tick count on the wire.
            foreach (var (first, expected) in backlog)
            {
                await held.Ticks(first, expected);
                replayed += expected.Length / DarakScenario.Width;
            }
            while (host.Current.Next < p.End)
            {
                int first = host.Current.Next;
                byte[] frames = host.Advance(Math.Min(64, p.End - first));
                await Task.WhenAll(live.Ticks(first, frames), held.Ticks(first, frames));
            }
            host.CheckEnd();
        }
        Assert.Equal(Routes, seen.Count);
        Assert.Equal(13, cuts.Count);
        Assert.Equal(expectedReplay, replayed);
        Assert.True(replayed >= Routes * (296 - 43));
    }
}
