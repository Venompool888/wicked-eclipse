using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using DarakDualBossTests;
using Xunit;
using static CrucibleRestorationTests.RushJourney;

namespace CrucibleRestorationTests;

public sealed partial class BossRushJourneyProcessTests
{
    [Fact]
    public void BothPeersCanResumeFromEverySingleDarakCheckpoint()
    {
        int seed = 0;
        var plans = RouteSample(() => ++seed).Take(Routes).ToArray();
        Assert.Equal(Routes, plans.Select(RouteIndex).Distinct().Count());
        foreach (var plan in plans)
        {
            var host = new DarakScenario(plan, 0);
            for (int tick = 0; tick < plan.End; ++tick)
            {
                var snapshot = Encode(host.Current);
                var expected = host.Advance(1);
                for (int role = 1; role <= 2; ++role)
                {
                    var restored = MemoryMarshal.Read<DarakScenario.Scene>(snapshot);
                    var peer = new DarakScenario(plan, role, restored);
                    CompareFrames(tick, expected, peer.Advance(1));
                }
            }
            host.CheckEnd();
        }
    }

    // These are transport interruptions. The three simulations keep the
    // same roster inputs even if neither test socket can return a reply.
    [Theory]
    [InlineData(16, 0, false)]
    [InlineData(1, 0, true)]
    [InlineData(13, 1, false)]
    [InlineData(19, 1, true)]
    [InlineData(8, 2, false)]
    [InlineData(2, 2, true)]
    public async Task OverlappingPeerRestartsReplayFromSeparateCheckpoints(int seed, int order, bool plague)
    {
        var plan = new DarakSchedule(seed);
        Assert.Equal(order, plan.Order);
        Assert.Equal(plague, plan.Plague);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var host = new DarakScenario(plan, 0);
        int width = DarakScenario.Width;
        var history = new byte[plan.End * width];
        var peers = new Worker[2];
        var checkpoints = new DarakScenario.Scene[2];
        int restarts = 0;

        async Task Connect(int slot)
        {
            Assert.Null(peers[slot]);
            var peer = peers[slot] = await Worker.Start(slot + 1, timeout.Token);
            var saved = checkpoints[slot];
            await peer.Begin(plan, saved);
            // Ticks sends a count only. Expected bytes never go to the worker.
            for (int tick = saved.Next; tick < host.Current.Next;)
            {
                int count = Math.Min(64, host.Current.Next - tick);
                await peer.Ticks(tick, history.AsSpan(tick * width, count * width).ToArray());
                tick += count;
            }
        }

        async Task AdvanceTo(int end)
        {
            Assert.InRange(end, host.Current.Next, plan.End);
            while (host.Current.Next < end)
            {
                int first = host.Current.Next;
                byte[] frames = host.Advance(Math.Min(64, end - first));
                frames.CopyTo(history, first * width);
                foreach (var peer in peers)
                    if (peer != null) await peer.Ticks(first, frames);
            }
        }

        async Task Drop(int slot, int prefix)
        {
            // Every earlier reply has already matched. The next one must
            // fail partway through, without overwriting this last good state.
            checkpoints[slot] = host.Current;
            var peer = peers[slot];
            await peer.Truncate(prefix);
            peers[slot] = null;
            await peer.DisposeAsync();
        }

        async Task Interrupt(int slot, int start, int second, int resume, int last)
        {
            await AdvanceTo(start);
            await Drop(slot, 1);
            await AdvanceTo(second);
            await Drop(1 - slot, width - 1);
            await AdvanceTo(resume);
            await Connect(1 - slot);
            await AdvanceTo(last);
            await Connect(slot);
            restarts += 2;
        }

        try
        {
            await Task.WhenAll(Connect(0), Connect(1));
            await Interrupt(0, 0, 31, 44, 139);
            await Interrupt(1, 280, 295, plan.Wake, plan.Vulnerable + 1);
            await Interrupt(0, plan.Cast + 47, plan.Cast + 48, plan.Cast + 80, plan.Cast + 152);
            await Interrupt(1, plan.Kill - 1, plan.Kill, plan.Last + 1, plan.Last + 2);
            await AdvanceTo(plan.End);
            Assert.Equal(8, restarts);
            Assert.All(peers, peer => Assert.NotNull(peer));
            host.CheckEnd();
        }
        finally
        {
            foreach (var peer in peers)
                if (peer != null) await peer.DisposeAsync();
        }
    }
}
