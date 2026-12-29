using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using DarakDualBossTests;
using Xunit;
using static CrucibleRestorationTests.BossRushJourneyNetworkTests;
using static CrucibleRestorationTests.RushJourney;

namespace CrucibleRestorationTests;

public sealed partial class BossRushJourneyProcessTests
{
    private sealed partial class Worker
    {
        private bool _truncated;

        internal async Task Begin(DarakSchedule plan, DarakScenario.Scene state)
        {
            await Send(_socket, new Command(Op.Begin), _token);
            await Send(_socket, new StartFight(plan.Seed, plan.Start), _token);
            await Send(_socket, state, _token);
            CompareFrames(state.Next, Encode(state), Encode(await Receive<DarakScenario.Scene>(_socket, _token)));
        }

        internal async Task Ticks(int first, byte[] expected)
        {
            int count = expected.Length / DarakScenario.Width;
            Assert.InRange(count, 1, 64);
            Assert.Equal(count * DarakScenario.Width, expected.Length);
            await Send(_socket, new Command(Op.Ticks), _token);
            await Send(_socket, count, _token);
            byte[] received = new byte[expected.Length];
            for (int i = 0; i < received.Length;)
            {
                int taken = await _socket.GetStream().ReadAsync(received.AsMemory(i), _token);
                if (taken == 0) throw new EndOfStreamException($"Unexpected EOF at tick {first}");
                i += taken;
            }
            CompareFrames(first, expected, received);
        }

        internal async Task Truncate(int bytes)
        {
            await Send(_socket, new Command(Op.Truncate), _token);
            await Send(_socket, bytes, _token);
            _truncated = true;
            // Drop partway through a real reply. Do not advance the checkpoint
            // unless the test reader has a complete frame.
            await Assert.ThrowsAsync<EndOfStreamException>(async () =>
                await Receive<DarakScenario.Scene>(_socket, _token));
        }
    }

    private static void CompareFrames(int first, byte[] expected, byte[] actual)
    {
        if (actual.Length != expected.Length) throw new InvalidDataException("Incomplete reply");
        if (actual.AsSpan().SequenceEqual(expected)) return;
        int index = 0;
        while (actual[index] == expected[index]) ++index;
        throw new InvalidDataException($"Divergence at tick {first + index / DarakScenario.Width} " +
            $"offset {index % DarakScenario.Width} expected={expected[index]} actual={actual[index]}");
    }

    [Fact]
    public void RejectsOneChangedByteInAnyPositionAndMissingVictory()
    {
        var host = new DarakScenario(new DarakSchedule(44802), 0);
        byte[] batch = host.Advance(2);
        byte[] copy = (byte[])batch.Clone();
        CompareFrames(0, batch, copy);
        foreach (int i in Enumerable.Range(0, batch.Length))
        {
            copy[i] ^= 1;
            Assert.Throws<InvalidDataException>(() => CompareFrames(0, batch, copy));
            copy[i] ^= 1;
        }
        Assert.Throws<InvalidDataException>(() => CompareFrames(0, batch, copy[..^1]));
        Assert.Throws<InvalidOperationException>(() => host.CheckEnd());
    }

    [Theory]
    [InlineData(154)]
    [InlineData(159)]
    [InlineData(44802)]
    [InlineData(45098)]
    public async Task RandomizedJourneyReplaysDroppedFramesWithAFreshThirdProcess(int seed) =>
        await Play(new DarakSchedule(seed));

    private static async Task Play(DarakSchedule plan)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var token = timeout.Token;
        await using var second = await Worker.Start(1, token);
        Worker third = await Worker.Start(2, token);
        try
        {
            var host = new DarakScenario(plan, 0);
            var pacing = new Random(plan.Seed ^ 0x527391);
            var rules = Policy(false, 3);
            Snapshot run = default;
            DarakScenario.Scene checkpoint = default;
            var missed = new List<byte>();
            int restarts = 0, floors = 0;
            await Task.WhenAll(second.Begin(plan, default), third.Begin(plan, default));

            async Task Through(int end)
            {
                while (host.Current.Next < end)
                {
                    int first = host.Current.Next;
                    if (first == plan.Cut)
                    {
                        checkpoint = host.Current;
                        await third.Truncate(pacing.Next(1, DarakScenario.Width));
                        await third.DisposeAsync();
                        third = null;
                    }
                    if (first == plan.Resume)
                    {
                        Assert.Null(third);
                        Assert.Equal((plan.Resume - plan.Cut) * DarakScenario.Width, missed.Count);
                        third = await Worker.Start(2, token);
                        await third.Restore(run, default);
                        await third.Begin(plan, checkpoint);
                        await third.Ticks(checkpoint.Next, missed.ToArray());
                        ++restarts;
                    }
                    int limit = first < plan.Cut ? plan.Cut : first < plan.Resume ? plan.Resume : end;
                    int count = Math.Min(pacing.Next(1, 33), Math.Min(end, limit) - first);
                    byte[] expected = host.Advance(count);
                    var reply = second.Ticks(first, expected);
                    if (third == null)
                    {
                        missed.AddRange(expected);
                        await reply;
                    }
                    else
                    {
                        if (pacing.Next(12) == 0) await Task.Delay(pacing.Next(1, 9), token);
                        await Task.WhenAll(reply, third.Ticks(first, expected));
                    }
                }
            }

            foreach (var step in Route(plan.Order, plan.Caretaker, plan.Shield))
            {
                // Do not allow the route script to clear a room with an incomplete battle.
                if (step.Floor == 3)
                {
                    switch (step.At)
                    {
                        case Stage.Split: await Through(1); break;
                        case Stage.Airborne: await Through(296); break;
                        case Stage.Landed: await Through(plan.Vulnerable + 1); break;
                        case Stage.Half: await Through(plan.Kill); break;
                        case Stage.HeadOnly:
                        case Stage.BodyOnly: await Through(plan.Kill + 1); break;
                        case Stage.Cleared:
                            await Through(plan.End);
                            host.CheckEnd();
                            Assert.Equal(1, restarts);
                            break;
                    }
                }
                run = Advance(run, step, rules, 3, 0);
                if (step.At == Stage.Cleared) ++floors;
                await Task.WhenAll(second.Room(step, run), third?.Room(step, run) ?? Task.CompletedTask);
            }
            Assert.Equal(7, floors);
            Assert.Equal(1, run.Exits);
            Assert.Equal(0, run.Floor);
            Assert.Equal(plan.End, host.Current.Next);
        }
        finally
        {
            if (third != null) await third.DisposeAsync();
        }
    }

    // These switches belong only to the test DLL. No game process or game
    // directory is involved. Exit nonzero on any incomplete or failed case.
    private static async Task<int> RunCommand(string[] args)
    {
        bool single = args.Length == 2 && args[0] is "--rush-case" or "--rush-incident-case";
        try
        {
            if (single && int.TryParse(args[1], out int seed) && seed > 0)
            {
                var plan = new DarakSchedule(seed, args[0] == "--rush-incident-case" ? DarakStart.Observed : DarakStart.Varied);
                await Play(plan);
                Console.WriteLine($"PASS {plan}");
                return 0;
            }
            if (args.Length == 1 && args[0] == "--rush-develop")
            {
                for (int i = 1; i <= 65536; ++i)
                {
                    DarakScenarioTests.Compare(i);
                    if (i % 4096 == 0) Console.WriteLine($"Development {i}/65536");
                }
                return 0;
            }
            if (args.Length == 1 && args[0] == "--rush-sample") return await Sample();
            if (args.Length == 1 && args[0] == "--rush-matrix") return await Sample(byRoute: true);
            if (args.Length == 1 && args[0] == "--rush-trial") return await Sample(byRoute: true, plague: false);
            if (args.Length == 1 && args[0] == "--rush-plague") return await Sample(byRoute: true, plague: true);
            if (args.Length == 1 && args[0] == "--rush-incident") return await Sample(byRoute: true, plague: false, incident: true);
            if (args.Length == 1 && args[0] == "--rush-windows") return await RunTrials(WindowPlans());
            return 2;
        }
        catch (OperationCanceledException) when (single)
        {
            Console.Error.WriteLine($"TIMEOUT seed={args[1]}");
            return CaseTimeout;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private const int CaseTimeout = 124;
    private const int Routes = 3 * 3 * 4;
    private const int TrialsPerRoute = 144;
    private const int TrialsPerVariantRoute = 160;

    private static int RouteIndex(DarakSchedule p) => (p.Order * 3 + p.Caretaker) * 4 + p.Shield;

    // Draw independently within each route. Fill the entire schedule before
    // starting any peer, interleaving all routes in each block of 36 trials.
    private static DarakSchedule[] RouteSample(Func<int> draw, bool? plague = null, bool incident = false)
    {
        int perRoute = plague.HasValue ? TrialsPerVariantRoute : TrialsPerRoute;
        var plans = new DarakSchedule[Routes * perRoute];
        var counts = new int[Routes];
        int filled = 0;
        for (int attempts = 0; filled < plans.Length; ++attempts)
        {
            if (attempts >= plans.Length * 50) throw new InvalidOperationException("Unreachable route");
            var plan = new DarakSchedule(draw(), incident ? DarakStart.Observed : DarakStart.Varied);
            if (plague.HasValue && plan.Plague != plague.Value) continue;
            int route = RouteIndex(plan);
            if (counts[route] == perRoute) continue;
            plans[counts[route]++ * Routes + route] = plan;
            ++filled;
        }
        return plans;
    }

    [Fact]
    public void EveryPreplannedBlockIncludesAllRoutesExactlyOnce()
    {
        // Development-only seeds are disjoint from the random acceptance runs.
        int seed = 0;
        var plans = RouteSample(() => ++seed);
        Assert.Equal(5184, plans.Length);
        Assert.Equal(plans.Length, plans.Select(p => p.Seed).Distinct().Count());
        Assert.True(seed < 1000000);
        for (int i = 0; i < plans.Length; ++i) Assert.Equal(i % 36, RouteIndex(plans[i]));
        // Family-wise confidence, including the route with the lowest chance.
        Assert.True(Math.Pow(0.05 / Routes, 1.0 / TrialsPerRoute) > 0.95);
    }

    [Fact]
    public void VariantSamplesCoverEachCoordinatorAndRouteWithoutMixingTheirObservations()
    {
        var seen = new HashSet<int>();
        foreach (bool plague in new[] { false, true })
        {
            int seed = 0;
            var plans = RouteSample(() => ++seed, plague);
            Assert.Equal(5760, plans.Length);
            for (int i = 0; i < plans.Length; ++i)
            {
                Assert.Equal(plague, plans[i].Plague);
                Assert.Equal(i % Routes, RouteIndex(plans[i]));
                Assert.True(seen.Add(plans[i].Seed));
            }
            Assert.True(seed < 1000000);
        }
        // Simultaneous one-sided bounds for both variants on all 36 routes.
        Assert.True(Math.Pow(0.05 / (2 * Routes), 1.0 / TrialsPerVariantRoute) > 0.95);
    }

    private static Task<int> Sample(bool byRoute = false, bool? plague = null, bool incident = false)
    {
        static int Draw() => RandomNumberGenerator.GetInt32(1000000, int.MaxValue);
        var plans = byRoute ? RouteSample(Draw, plague, incident) :
            Enumerable.Range(0, 256).Select(_ => new DarakSchedule(Draw())).ToArray();
        return RunTrials(plans);
    }

    private static async Task<int> RunTrials(DarakSchedule[] plans)
    {
        // Publish the entire fixed-size sequence before the first trial.
        // Never replace a failure or timeout with a more favorable draw.
        Console.WriteLine("SEEDS " + string.Join(",", plans.Select(p => p.Seed)));
        Console.Out.Flush();
        int failures = 0, completed = 0;
        long passedFrames = 0, replayedFrames = 0;
        foreach (var p in plans)
        {
            var elapsed = Stopwatch.StartNew();
            using var watchdog = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            using var process = Process.Start(new ProcessStartInfo("dotnet")
            {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList = { typeof(BossRushJourneyProcessTests).Assembly.Location,
                    p.Incident ? "--rush-incident-case" : "--rush-case",
                    p.Seed.ToString(CultureInfo.InvariantCulture) }
            }) ?? throw new InvalidOperationException("Unable to start trial");
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            try
            {
                await process.WaitForExitAsync(watchdog.Token);
                // The same deadline covers the pipes. An exited host may
                // still have a child holding an inherited handle open.
                string message = (await output.WaitAsync(watchdog.Token)).Trim();
                string diagnostic = (await error.WaitAsync(watchdog.Token)).Trim();
                if (process.ExitCode == CaseTimeout)
                {
                    Console.WriteLine($"TIMEOUT {p} source=case");
                    ++failures;
                }
                else if (process.ExitCode != 0 || message != $"PASS {p}" || diagnostic.Length != 0)
                {
                    Console.WriteLine($"FAIL {p} exit={process.ExitCode} {diagnostic}");
                    ++failures;
                }
                else
                {
                    passedFrames += p.End;
                    replayedFrames += p.Resume - p.Cut;
                    Console.WriteLine($"PASS {p} frames={p.End} elapsedMs={elapsed.ElapsedMilliseconds}");
                }
            }
            catch (OperationCanceledException) when (watchdog.IsCancellationRequested)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (process.HasExited) { }
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
                Console.WriteLine($"TIMEOUT {p} source=watchdog");
                ++failures;
            }
            if (++completed % 16 == 0)
                Console.WriteLine($"Sample {completed}/{plans.Length} failures={failures}");
        }
        Console.WriteLine($"SUMMARY cases={completed} failures={failures} frames={passedFrames} " +
            $"replayed={replayedFrames} routes={plans.Select(p => (p.Order, p.Caretaker, p.Shield)).Distinct().Count()} " +
            $"orders={string.Join(",", Enumerable.Range(0, 3).Select(i => plans.Count(p => p.Order == i)))} " +
            $"faults={plans.Count(p => p.Interrupt)} clockGaps={plans.Count(p => p.MissingClock)} " +
            $"npcDelays={plans.Count(p => p.Npc > 0)} minionDelays={plans.Count(p => p.Minion > 0)} " +
            $"spawnRetries={plans.Count(p => p.RetrySpawn)} logFaults={plans.Count(p => p.LogFault)} " +
            $"headLocks={plans.Count(p => (p.Seed & 24) != 0)} bodyLocks={plans.Count(p => (p.Seed & 32) != 0)} " +
            $"plague={plans.Count(p => p.Plague)} parry={plans.Count(p => p.Parry)} noTarget={plans.Count(p => p.NoTarget)} " +
            $"volleys={plans.Count(p => p.Ranged && !p.NoTarget)} " +
            $"targetLoss={string.Join(",", Enumerable.Range(0, 6).Select(i => plans.Count(p => p.Seed % 6 == i)))} " +
            $"cuts={plans.Count(p => p.Cut == 0)},{plans.Count(p => p.Cut is > 0 and < 280)}," +
            $"{plans.Count(p => p.Cut >= 280 && p.Cut < p.Cast)},{plans.Count(p => p.Cut >= p.Cast)}");
        return failures == 0 ? 0 : 1;
    }
}
