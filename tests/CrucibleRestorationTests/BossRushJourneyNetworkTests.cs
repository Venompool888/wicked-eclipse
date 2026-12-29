using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using CrucibleRestoration;
using Xunit;
using static CrucibleRestorationTests.RushJourney;

namespace CrucibleRestorationTests;

public sealed class BossRushJourneyNetworkTests
{
    // These are test packets exchanged on one runtime, not Quantum wire data.
    // Deliberately split every payload and read to completion across TCP segments.
    private static async Task<T> Transfer<T>(TcpClient sender, TcpClient receiver, T value, CancellationToken token)
        where T : unmanaged
    {
        var packet = Encode(value);
        await sender.GetStream().WriteAsync(packet.AsMemory(0, 1), token);
        await sender.GetStream().WriteAsync(packet.AsMemory(1), token);
        return await Receive<T>(receiver, token);
    }

    internal static async Task<T> Receive<T>(TcpClient receiver, CancellationToken token) where T : unmanaged
    {
        var input = new byte[Unsafe.SizeOf<T>()];
        for (int received = 0; received < input.Length;)
        {
            int n = await receiver.GetStream().ReadAsync(input.AsMemory(received, Math.Min(79, input.Length - received)), token);
            if (n == 0) throw new EndOfStreamException();
            received += n;
        }
        return MemoryMarshal.Read<T>(input);
    }

    private sealed class Peer : IDisposable
    {
        private readonly int _first;
        private readonly PolicyDecision _policy = Policy(false, 3);
        private readonly BossRushAudioPolicy _audio = new();
        private readonly TcpClient _incoming = new() { NoDelay = true };
        private TcpClient _outgoing;
        private Snapshot _state;

        internal Peer(int first) => _first = first;
        internal async Task Connect(TcpListener listener, Snapshot saved, CancellationToken token)
        {
            await _incoming.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, token);
            _outgoing = await listener.AcceptTcpClientAsync(token);
            _outgoing.NoDelay = true;
            _state = await Transfer(_outgoing, _incoming, saved, token);
            Assert.True(Encode(saved).AsSpan().SequenceEqual(Encode(_state)));
        }

        internal async Task Interrupt(Snapshot pending, int prefix, CancellationToken token)
        {
            var confirmed = Encode(_state);
            await _outgoing.GetStream().WriteAsync(Encode(pending).AsMemory(0, prefix), token);
            _outgoing.Client.Shutdown(SocketShutdown.Send);
            await Assert.ThrowsAsync<EndOfStreamException>(async () =>
            {
                _state = await Receive<Snapshot>(_incoming, token);
            });
            Assert.True(confirmed.AsSpan().SequenceEqual(Encode(_state)));
        }

        internal async Task Check(Step source, Snapshot host, CancellationToken token)
        {
            var step = await Transfer(_outgoing, _incoming, source, token);
            Assert.Equal(source, step);
            // Try the pool and shared writes on speculation. Combat state belongs
            // to the speculative copy and must replay from the preceding snapshot.
            for (int i = 0; i < _first; ++i)
            {
                if (step.At == Stage.Pool)
                    Assert.True(CoopTrialPolicy.SkipPredictedPoolTrigger(_policy, false, BossRushPolicy.Playlist));
                else if (step.At == Stage.Cleared)
                {
                    Assert.True(CoopTrialPolicy.SkipPredictedRushTransfer(_policy, false, BossRushPolicy.Playlist));
                    Assert.True(CoopTrialPolicy.SkipPredictedStreaming(_policy, false, true, BossRushPolicy.Playlist));
                }
                else if (step.Floor == 3)
                {
                    var predicted = Advance(_state, step, _policy, 3, _first);
                    predicted.Body.StartEnrage(true, true, false);
                }
            }

            _state = Advance(_state, step, _policy, 3, _first);
            var phase = step.At == Stage.Return ? TrialPhase.Finished :
                step.At == Stage.Pool ? TrialPhase.Open : TrialPhase.Locked;
            Assert.True(_audio.Observe(1, _state.Sequence, BossRushPolicy.Playlist, phase));
            Assert.False(_audio.Observe(1, _state.Sequence - 1, BossRushPolicy.Playlist, TrialPhase.Open));
            Assert.Equal(step.At != Stage.Return, _audio.Current != null);
            var actual = await Transfer(_incoming, _outgoing, _state, token);
            Assert.True(Encode(host).AsSpan().SequenceEqual(Encode(actual)),
                $"Peer {_first} diverged at {step} sequence {host.Sequence}");
        }

        public void Dispose()
        {
            _outgoing?.Dispose();
            _incoming.Dispose();
        }
    }

    public static IEnumerable<object[]> Routes()
    {
        for (int darak = 0; darak < 3; darak++)
        for (int caretaker = 0; caretaker < 3; caretaker++)
        for (int vow = 0; vow < 4; vow++)
            yield return new object[] { darak, caretaker, vow };
    }

    private static int Cut(int darak, int caretaker, int vow, int sequence) =>
        1 + (((darak * 3 + caretaker) * 4 + vow) * 24 + sequence - 1) % (Unsafe.SizeOf<Snapshot>() - 1);

    [Fact]
    public void TruncationMatrixCoversEveryByteBoundaryAndStage()
    {
        var cuts = new HashSet<int>();
        var stages = new HashSet<Stage>();
        int attempts = 0;
        foreach (object[] row in Routes())
        {
            int d = (int)row[0], c = (int)row[1], v = (int)row[2], sequence = 0;
            foreach (var step in Route(d, c, v))
            {
                stages.Add(step.At);
                cuts.Add(Cut(d, c, v, ++sequence));
                attempts++;
            }
        }
        Assert.Equal(Enum.GetValues<Stage>().Length, stages.Count);
        Assert.Equal(Unsafe.SizeOf<Snapshot>() - 1, cuts.Count);
        Assert.Equal(1146, attempts);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task ThreePeersResumeAcrossEveryArenaAndReward(int darak, int caretaker, int vow)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        using var second = new Peer(1);
        Peer third = new(2);
        try
        {
            listener.Start();
            var policy = Policy(false, 3);
            Snapshot host = default;
            await second.Connect(listener, host, token);
            await third.Connect(listener, host, token);
            int replacements = 0;
            foreach (var step in Route(darak, caretaker, vow))
            {
                // Peer 2 runs without interruption. Peer 3 loses a different
                // incomplete snapshot on each transition, rejoins from the
                // previous complete one and independently replays the input.
                var next = Advance(host, step, policy, 3, 0);
                await third.Interrupt(next, Cut(darak, caretaker, vow, next.Sequence), token);
                third.Dispose();
                third = new Peer(2);
                await third.Connect(listener, host, token);
                replacements++;
                host = next;
                await Task.WhenAll(second.Check(step, host, token), third.Check(step, host, token));
            }
            Assert.Equal(host.Sequence, replacements);
            Assert.Equal(1, host.Exits);
        }
        finally
        {
            third.Dispose();
            listener.Stop();
        }
    }
}
