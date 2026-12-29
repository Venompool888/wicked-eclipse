using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using CrucibleRestoration;
using DarakDualBoss;
using Xunit;
using static DarakDualBoss.EncounterPolicy;
using static DarakDualBoss.UnboundPolicy;

namespace DarakDualBossTests;

public class ThreePeerReplayTests
{
    internal const int Split = 44802, Airborne = 44833, Land = Split + 296, Kill = Land + 70;
    private const long Tick = 1092;

    // Test-only, fixed-size packets on the same runtime. Inputs go to each peer;
    // snapshots (including both 128-byte controller blocks) travel back for comparison.
    internal readonly record struct Input(int Frame, int Connected, int Defeated);
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct Snapshot
    {
        public int Frame, Spits, HeadActions;
        public bool Bound, Protected, Promoted, Finished;
        public long HeadHp;
        public State Main, Second;

        public override string ToString() =>
            $"f={Frame} actions={HeadActions} hp={HeadHp / One} partners={Main.Partner}/{Second.Partner} noise={Main.NoiseSeq} protected={Protected} landed={Promoted} spits={Spits} finished={Finished}";
    }

    internal sealed class Peer
    {
        private readonly BattlePolicy _rules = BattlePolicy.BuiltIn;
        private readonly int _predictionDepth;
        public Snapshot Current;

        internal Peer(int predictionDepth) => _predictionDepth = predictionDepth;

        public void Confirm(Input input)
        {
            // Speculate beyond the split, landing and deaths, then rewind all frame data.
            var saved = Current;
            for (int i = 0; i < _predictionDepth; ++i)
                Step(new Input(input.Frame + i, 2, input.Frame + i >= Land ? 2 : 0));
            Current = saved;
            Step(input);
        }

        private void Step(Input input)
        {
            ref var s = ref Current;
            int frame = s.Frame = input.Frame;
            if (frame == Split && SessionPolicy.CanTransform(false, _rules.Multiplayer, false, 3, input.Connected))
            {
                var pair = new Transformation { Parent = 17 };
                pair.Accept(pair.Select(Body, 17, true), 17, 101);
                pair.Accept(pair.Select(Head, 17, false), 17, 102);
                s.Bound = CanBind(2, pair.BodyEntity, pair.HeadEntity, 0);
                s.HeadActions = _rules.HeadActions;
                s.HeadHp = _rules.Scale(SurvivorPolicy.Stat.Health, 100 * One, true, false, false);
                if (s.Bound && _rules.UseUnbound)
                {
                    s.Main = State.Create(pair.BodyEntity, pair.HeadEntity);
                    s.Second = State.Create(pair.HeadEntity, pair.BodyEntity);
                    s.Second.BeginThrow(frame * Tick);
                    if (_rules.BlindBody) s.Main.Senses.Spawn(frame * Tick);
                }
            }
            if (!s.Bound) return;
            if (frame == Split + 1)
            {
                // Identical hits in different roster orders while the body is waking.
                for (int i = 0; i < 3; i++)
                {
                    ulong hero = (ulong)(_predictionDepth == 0 ? i + 1 : 3 - i);
                    s.Main.SenseHit(frame * Tick, _rules.MemoryDuration, false, hero,
                        new BlindPolicy.Point((long)hero * One, 0, 0), true, out _);
                }
            }
            bool empty = frame >= Airborne - 1 && frame <= Airborne + 7;
            long native = _predictionDepth == 0 ? Split * Tick : -1;
            bool landed = FlightFinished(0, frame < Land && !empty ? Throw : 0, frame == Split, s.Promoted,
                frame * Tick, s.Second.FlightStart(native), Tick);
            if (ShouldProtectAirborneHead(frame == Split, s.Promoted, landed)) s.Protected = true;
            if (landed && !s.Promoted)
            {
                s.Second.MarkLanded();
                if (ShouldRestoreHeadDamageReceivers(true, s.Second.RestoreReceivers))
                {
                    s.Protected = false;
                    s.Second.ReceiversRestored();
                }
                if (ShouldClearDormantFlags(true, s.Second.WakeAi)) s.Second.AiWoken();
                s.Promoted = true;
            }
            if (!s.Promoted || !_rules.UseUnbound) return;
            if (frame == Land + 12)
            {
                // The same hero hits the body and receives a hit across a
                // one-unit displacement. A second hero takes relay damage
                // while the third interrupts the combo. Reorder all callbacks.
                long now = frame * Tick;
                foreach (char key in _predictionDepth switch { 0 => "ABRP", 1 => "PRBA", _ => "RAPB" })
                {
                    if (key == 'P') { s.Main.Senses.BlindOut(now); continue; }
                    s.Main.SenseHit(now, _rules.MemoryDuration, key == 'R', key == 'R' ? 2ul : 1ul,
                        new(5 * One - (key == 'B' ? 1 : 0), 0, One), key == 'B', out bool sound);
                    if (sound) s.Second.RelaySeq++;
                }
            }
            bool body = (input.Defeated & 1) == 0, head = (input.Defeated & 2) == 0;
            if (frame == Kill - 1)
                s.Second.Duo.Step(frame, ComboPolicy.BodyLeap, 33, false, false, 8 * One, true, 100);
            if (!body && head) s.Second.SoloHead();
            if (body && head && s.Second.Advance(MovesPolicy.Swipe, 1, (frame - Land) * Tick,
                frame, 5 * One, false, _rules.Balanced) == Effect.Spit) ++s.Spits;
            s.Main.StartEnrage(_rules.SurvivorEnrage, body, head);
            s.Second.StartEnrage(_rules.SurvivorEnrage, head, body);
            s.Finished = CanFinish(true, body, head);
        }
    }

    [Theory]
    [InlineData(1)] // body first
    [InlineData(2)] // head first
    [InlineData(3)] // simultaneous
    public async Task RushFloorThreeSurvivesRollbackAndReconnectWithBuiltInUnbound(int firstKill)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        try
        {
            int port = ((IPEndPoint)server.LocalEndpoint).Port;
            using var a = new TcpClient { NoDelay = true };
            using var firstConnection = new TcpClient { NoDelay = true };
            using var rejoined = new TcpClient { NoDelay = true };
            var b = firstConnection;
            await a.ConnectAsync(IPAddress.Loopback, port, token);
            using var toA = await server.AcceptTcpClientAsync(token);
            await b.ConnectAsync(IPAddress.Loopback, port, token);
            using var original = await server.AcceptTcpClientAsync(token);
            var toB = original;
            toA.NoDelay = toB.NoDelay = true;
            var host = new Peer(0);
            var second = new Peer(1);
            var third = new Peer(7);
            async Task CompareFrame(int f)
            {
                var input = new Input(f, 3, f < Kill ? 0 : f == Kill ? firstKill : 3);
                host.Confirm(input);
                second.Confirm(await Send(toA, a, input, token));
                third.Confirm(await Send(toB, b, input, token));
                var s = host.Current;
                CompareSnapshot(s, await Send(a, toA, second.Current, token));
                CompareSnapshot(s, await Send(b, toB, third.Current, token));
                Assert.Equal(f >= Split, s.Bound);
                Assert.Equal(f >= Split && f < Land, s.Protected);
                Assert.Equal(f >= Land, s.Promoted);
                Assert.Equal(input.Defeated == 3, s.Finished);
                if (f == Airborne)
                {
                    Assert.True(s.Main.OwnedBy(101) && s.Second.OwnedBy(102));
                    Assert.True(s.Main.Senses.IsWaking(f * Tick));
                    Assert.Equal(ExtraBodyPainReflex, s.Main.ExtraFlags);
                    Assert.Equal(3, s.Main.NoiseSeq);
                    Assert.Equal(9, s.HeadActions);
                    Assert.Equal(340 * One, s.HeadHp);
                }
                if (f == Kill)
                {
                    Assert.Equal(1, s.Spits);
                    Assert.Equal(BlindPolicy.Signal.Contact, s.Main.Senses.Known(f * Tick));
                    Assert.True(s.Main.Senses.IsBlinded(f * Tick));
                    Assert.Equal(0, s.Main.Senses.RelayEventSeq);
                    Assert.Equal(4, s.Main.NoiseSeq);
                    Assert.Equal(firstKill == 2, s.Main.Enraged);
                    Assert.Equal(firstKill == 1, s.Second.Enraged);
                    if (firstKill == 1) Assert.Equal(default, s.Second.Duo);
                }
                if (f == Kill - 1) Assert.True(s.Second.Duo.IsArmedOrActive);
            }
            for (int f = Split - 3; f <= Airborne; ++f) await CompareFrame(f);
            firstConnection.Dispose();
            original.Dispose();
            for (int f = Airborne + 1; f <= Airborne + 5; ++f)
            {
                var input = new Input(f, 2, 0);
                host.Confirm(input);
                second.Confirm(await Send(toA, a, input, token));
                CompareSnapshot(host.Current, await Send(a, toA, second.Current, token));
            }
            // Rejoin from one fresh snapshot, without the discarded prediction history.
            await rejoined.ConnectAsync(IPAddress.Loopback, port, token);
            using var replacement = await server.AcceptTcpClientAsync(token);
            replacement.NoDelay = true;
            (b, toB) = (rejoined, replacement);
            third = new Peer(7) { Current = await Send(toB, b, host.Current, token) };
            CompareSnapshot(host.Current, third.Current);
            for (int f = Airborne + 6; f <= Kill + 3; ++f) await CompareFrame(f);
            int[] completed = { host.Current.Finished ? 3 : 2, second.Current.Finished ? 3 : 2,
                third.Current.Finished ? 3 : 2 };
            Assert.Equal(4, BossRushRoomPolicy.CurrentFloor(completed));
        }
        finally { server.Stop(); }
    }

    internal static void CompareSnapshot(Snapshot expected, Snapshot actual)
    {
        Assert.Equal(expected, actual);
        var left = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref expected, 1));
        var right = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref actual, 1));
        Assert.True(left.SequenceEqual(right), $"Controller bytes differ at frame {expected.Frame}");
    }

    [Fact]
    public void SameTickRelayHurtAndOutgoingHitGiveTheSameControllerBytesInAllOrders()
    {
        static (State Body, State Head) Resolve(string order)
        {
            var main = State.Create(101, 102);
            var head = State.Create(102, 101);
            main.Senses.Hit(One, 7 * One, false, 1, default);
            main.Senses.Launched(One, true, ComboPolicy.BodyLeap);
            foreach (char hit in order)
            {
                ulong actor = hit == 'P' ? 1UL : hit == 'B' ? 2UL : 3UL;
                main.SenseHit(2 * One, 7 * One, hit == 'H', actor, new((long)actor, 0, 0),
                    hit == 'P', out bool relaySound);
                if (relaySound) ++head.RelaySeq;
            }
            return (main, head);
        }

        var expected = Resolve("HBP");
        Assert.Equal(1, expected.Head.RelaySeq);
        Assert.Equal(1, expected.Body.NoiseSeq);
        Assert.Equal(0, expected.Body.Senses.RelayEventSeq);
        Assert.Equal(ExtraBodyPainReflex, expected.Body.ExtraFlags);
        foreach (var order in new[] { "HPB", "PHB", "PBH", "BPH", "BHP" })
            Assert.Equal(expected, Resolve(order));
    }

    private static async Task<T> Send<T>(TcpClient from, TcpClient to, T packet, CancellationToken token)
        where T : unmanaged
    {
        var bytes = new byte[Unsafe.SizeOf<T>()];
        MemoryMarshal.Write(bytes, ref packet);
        await from.GetStream().WriteAsync(bytes, token);
        int offset = 0;
        while (offset < bytes.Length)
        {
            int read = await to.GetStream().ReadAsync(bytes.AsMemory(offset), token);
            if (read == 0) throw new EndOfStreamException();
            offset += read;
        }
        return MemoryMarshal.Read<T>(bytes);
    }
}
