using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using DarakDualBossTests;
using Xunit;
using Fight = DarakDualBossTests.ThreePeerReplayTests;
using static CrucibleRestorationTests.BossRushJourneyNetworkTests;
using static CrucibleRestorationTests.RushJourney;

namespace CrucibleRestorationTests;

// Use this test assembly as the two remote programs. They have independent
// CLR heaps, static fields and cultures. No game or mod assembly is launched.
public sealed partial class BossRushJourneyProcessTests
{
    private enum Op { Room, Frame, Restore, Stop, Begin, Ticks, Truncate, Stall }
    private readonly record struct StartFight(int Seed, DarakStart Start);
    private readonly record struct Command(Op Op, Step Step = default, Fight.Input Input = default);

    private static ValueTask Send<T>(TcpClient socket, T data, CancellationToken token) where T : unmanaged =>
        socket.GetStream().WriteAsync(Encode(data).AsMemory(), token);

    internal static async Task<int> Main(string[] args)
    {
        if (args.Length > 0 && args[0] != "--rush-test-peer")
            return await RunCommand(args);
        if (args.Length != 3 || args[0] != "--rush-test-peer" ||
            !int.TryParse(args[1], out int port) || port is <= 0 or > 65535 ||
            !int.TryParse(args[2], out int role) || role is not (1 or 2)) return 2;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var token = limit.Token;
        using var socket = new TcpClient { NoDelay = true };
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(role == 1 ? "en-US" : "fr-FR");
            await socket.ConnectAsync(IPAddress.Loopback, port, token);
            await Send(socket, Environment.ProcessId, token);
            var rules = Policy(false, 3);
            Snapshot run = default;
            var fight = new Fight.Peer(role == 1 ? 1 : 7);
            DarakScenario scene = null;
            while (true)
            {
                var request = await Receive<Command>(socket, token);
                switch (request.Op)
                {
                    case Op.Begin:
                        var input = await Receive<StartFight>(socket, token);
                        var plan = new DarakSchedule(input.Seed, input.Start);
                        scene = new DarakScenario(plan, role, await Receive<DarakScenario.Scene>(socket, token));
                        await Send(socket, scene.Current, token);
                        break;
                    case Op.Ticks when scene != null:
                        var frames = scene.Advance(await Receive<int>(socket, token));
                        await socket.GetStream().WriteAsync(frames.AsMemory(), token);
                        break;
                    case Op.Truncate when scene != null:
                        int prefix = await Receive<int>(socket, token);
                        var packet = scene.Advance(1);
                        if (prefix <= 0 || prefix >= packet.Length) return 2;
                        await socket.GetStream().WriteAsync(packet.AsMemory(0, prefix), token);
                        return 0;
                    case Op.Room:
                        run = Advance(run, request.Step, rules, 3, role);
                        await Send(socket, run, token);
                        break;
                    case Op.Frame:
                        fight.Confirm(request.Input);
                        await Send(socket, fight.Current, token);
                        break;
                    case Op.Restore:
                        run = await Receive<Snapshot>(socket, token);
                        fight.Current = await Receive<Fight.Snapshot>(socket, token);
                        await Send(socket, run, token);
                        await Send(socket, fight.Current, token);
                        break;
                    case Op.Stop:
                        return 0;
                    case Op.Stall:
                        // Bounded fallback even when testing a broken cancellation path.
                        await Send(socket, Environment.ProcessId, token);
                        await Task.Delay(TimeSpan.FromSeconds(5), token);
                        return 1;
                    default:
                        return 2;
                }
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private sealed partial class Worker : IAsyncDisposable
    {
        private readonly Process _process;
        private readonly TcpClient _socket;
        private readonly CancellationToken _token;

        private Worker(Process process, TcpClient socket, CancellationToken token) =>
            (_process, _socket, _token) = (process, socket, token);

        internal static async Task<Worker> Start(int role, CancellationToken token)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start(1);
            Process process = null;
            TcpClient socket = null;
            try
            {
                var info = new ProcessStartInfo("dotnet")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    ArgumentList =
                    {
                        typeof(BossRushJourneyProcessTests).Assembly.Location,
                        "--rush-test-peer",
                        ((IPEndPoint)listener.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture),
                        role.ToString(CultureInfo.InvariantCulture)
                    }
                };
                process = Process.Start(info) ?? throw new InvalidOperationException("Replay worker failed to start");
                var connected = listener.AcceptTcpClientAsync(token).AsTask();
                if (await Task.WhenAny(connected, process.WaitForExitAsync(token)) != connected)
                {
                    token.ThrowIfCancellationRequested();
                    throw new InvalidOperationException($"Replay worker {role} exited before connecting.");
                }
                socket = await connected;
                socket.NoDelay = true;
                int pid = await Receive<int>(socket, token);
                Assert.Equal(process.Id, pid);
                Assert.NotEqual(Environment.ProcessId, pid);
                return new Worker(process, socket, token);
            }
            catch
            {
                socket?.Dispose();
                if (process != null)
                {
                    using (process) await StopWorker(process);
                }
                throw;
            }
            finally { listener.Stop(); }
        }

        // This handle belongs only to the child this test created. Disposing
        // the handle alone leaves a stalled child holding the output pipes.
        private static async Task StopWorker(Process process)
        {
            if (process.HasExited) return;
            try { process.Kill(); }
            catch (InvalidOperationException) when (process.HasExited) { return; }
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
        }

        internal async Task Restore(Snapshot run, Fight.Snapshot fight)
        {
            await Send(_socket, new Command(Op.Restore), _token);
            await Send(_socket, run, _token);
            await Send(_socket, fight, _token);
            await CheckRoom(run);
            Fight.CompareSnapshot(fight, await Receive<Fight.Snapshot>(_socket, _token));
        }

        internal async Task Room(Step step, Snapshot expected)
        {
            await Send(_socket, new Command(Op.Room, step), _token);
            await CheckRoom(expected);
        }

        private async Task CheckRoom(Snapshot expected)
        {
            var actual = await Receive<Snapshot>(_socket, _token);
            Assert.True(Encode(expected).AsSpan().SequenceEqual(Encode(actual)),
                $"Cross-process difference in room {expected.Floor}, sequence {expected.Sequence}");
        }

        internal async Task Frame(Fight.Input input, Fight.Snapshot expected)
        {
            await Send(_socket, new Command(Op.Frame, Input: input), _token);
            Fight.CompareSnapshot(expected, await Receive<Fight.Snapshot>(_socket, _token));
        }

        internal async Task<Process> StallForCancellationTest()
        {
            await Send(_socket, new Command(Op.Stall), _token);
            Assert.Equal(_process.Id, await Receive<int>(_socket, _token));
            return Process.GetProcessById(_process.Id);
        }

        public async ValueTask DisposeAsync()
        {
            using (_process)
            using (_socket)
            {
                try
                {
                    // Cancellation of a pending read can already close the
                    // socket. Do not obscure the timeout with a failed Stop.
                    _token.ThrowIfCancellationRequested();
                    if (!_truncated && !_process.HasExited) await Send(_socket, new Command(Op.Stop), _token);
                    await _process.WaitForExitAsync(_token);
                    Assert.Equal(0, _process.ExitCode);
                }
                finally { await StopWorker(_process); }
            }
        }
    }

    [Fact]
    public async Task CancellationDoesNotLeaveAStalledReplayWorkerBehind()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        Process observed = null;
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            {
                await using var peer = await Worker.Start(1, timeout.Token);
                observed = await peer.StallForCancellationTest();
                timeout.Cancel();
            });
            Assert.NotNull(observed);
            Assert.True(observed.HasExited, "Replay worker outlived the cancelled case.");
        }
        finally { observed?.Dispose(); }
    }

    [Fact]
    public async Task IndependentProcessesAgreeAfterRestartsAtEveryStageAndDuringTheThrow()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var token = timeout.Token;
        await using var second = await Worker.Start(1, token);
        Worker third = await Worker.Start(2, token);
        try
        {
            var rules = Policy(false, 3);
            Snapshot run = default;
            var restarted = new HashSet<Step>();
            foreach (object[] route in Routes())
            foreach (var step in Route((int)route[0], (int)route[1], (int)route[2]))
            {
                run = Advance(run, step, rules, 3, 0);
                if (restarted.Add(step))
                {
                    // The third peer misses this stage entirely. Resume the
                    // next input in a new process from the confirmed bytes.
                    await third.DisposeAsync();
                    third = null;
                    await second.Room(step, run);
                    third = await Worker.Start(2, token);
                    await third.Restore(run, default);
                }
                else await Task.WhenAll(second.Room(step, run), third.Room(step, run));
            }
            Assert.Equal(36, run.Exits);
            Assert.Equal(1146, run.Sequence);
            Assert.Equal(Enum.GetValues<Stage>().Length + 6, restarted.Count); // Cleared on seven floors

            foreach (int order in new[] { 1, 2, 3 })
            {
                var host = new Fight.Peer(0);
                await Task.WhenAll(second.Restore(run, default), third.Restore(run, default));
                int cut = order == 1 ? Fight.Split : order == 2 ? Fight.Airborne : Fight.Land - 2;
                for (int frame = Fight.Split - 3; frame <= Fight.Kill + 3; ++frame)
                {
                    if (frame == cut)
                    {
                        await third.DisposeAsync();
                        third = null;
                    }
                    if (frame == cut + 5)
                    {
                        third = await Worker.Start(2, token);
                        await third.Restore(run, host.Current);
                    }
                    var input = new Fight.Input(frame, third == null ? 2 : 3,
                        frame < Fight.Kill ? 0 : frame == Fight.Kill ? order : 3);
                    host.Confirm(input);
                    await Task.WhenAll(second.Frame(input, host.Current),
                        third?.Frame(input, host.Current) ?? Task.CompletedTask);
                }
                Assert.True(host.Current.Finished);
                Assert.Equal(1, host.Current.Spits);
            }
        }
        finally
        {
            if (third != null) await third.DisposeAsync();
        }
    }
}
