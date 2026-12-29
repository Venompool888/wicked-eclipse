using System;
using System.Runtime.InteropServices;
using DarakDualBoss;
using Xunit;
using static DarakDualBoss.UnboundPolicy;

namespace DarakDualBossTests;

public class LongReplayTests
{
    private const int Start = 45098;
    private struct Pair { internal State Body, Head; }

    // Replay identical events in three different callback orders. The sequence
    // is generated once per frame and is independent of speculative work.
    [Theory]
    [InlineData(30, 44802)]
    [InlineData(60, 44833)]
    [InlineData(120, 45098)]
    public void ThirtyMinuteFightSurvivesParriesCounterWrapAndSnapshotRestores(int hz, int seed)
    {
        var input = new Random(seed);
        var host = new Pair { Body = State.Create(101, 102), Head = State.Create(102, 101) };
        var predicted = host;
        var rejoined = host;
        Span<byte> packet = stackalloc byte[256];
        long dt = One / hz;
        int noise = 0, relays = 0, sounds = 0, attacks = 0;
        for (int tick = 0; tick < 1800 * hz; tick++)
        {
            int frame = Start + tick;
            long now = frame * dt;
            // Six damage callbacks: two relays, two contacts, two wounds.
            // Include standalone counters and contact during a counter.
            int events = tick % (hz / 5) == 0 ? input.Next(64) : 0;
            if ((tick / (hz * 30) % 3 == 0 && tick % 311 == 0) || tick % (hz * 29) == 0) events |= 64;
            if (tick % 233 == 0)
            {
                MemoryMarshal.Write(packet, ref predicted);
                for (int d = 0; d < 9; ++d)
                    Advance(ref predicted, frame + d, dt, 127, 1, hz);
                predicted = MemoryMarshal.Read<Pair>(packet);
            }
            if (tick % 421 == 0)
            {
                MemoryMarshal.Write(packet, ref host);
                rejoined = MemoryMarshal.Read<Pair>(packet);
            }
            bool blocked = host.Body.Senses.IsBlinded(now);
            bool counter = (events & 64) != 0;
            bool contact = (events & 60) != 0;
            if ((events & 16) != 0) noise++;
            if ((events & 32) != 0) noise++;
            if (!blocked && !counter && !contact && (events & 3) != 0) relays++;
            byte oldSound = host.Head.RelaySeq;
            long choice = Advance(ref host, frame, dt, events, 0, hz);
            long other = Advance(ref predicted, frame, dt, events, 1, hz);
            long third = Advance(ref rejoined, frame, dt, events, 2, hz);
            if (host.Head.RelaySeq != oldSound) ++sounds;
            if (choice != 0) ++attacks;
            if (host.Body.NoiseSeq != unchecked((byte)noise) || host.Body.Senses.RelayEventSeq != (relays & 15) ||
                host.Head.RelaySeq != unchecked((byte)sounds) || (blocked && host.Head.RelaySeq != oldSound))
                Assert.Fail($"Counter mismatch at {frame}, rate {hz}, inputs {events}");
            MemoryMarshal.Write(packet, ref host);
            if (choice != other || choice != third || !Same(packet, ref predicted) || !Same(packet, ref rejoined))
                Assert.Fail($"Replay mismatch at {frame}, rate {hz}, inputs {events}");
        }
        Assert.True(noise > 256 && relays > 16 && sounds > 256 && attacks > 100,
            $"Insufficient coverage at {hz} Hz, wounds {noise}, relays {relays}, sounds {sounds}, attacks {attacks}");
    }

    private static bool Same(ReadOnlySpan<byte> expected, ref Pair pair) =>
        expected.SequenceEqual(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref pair, 1)));

    private static long Advance(ref Pair pair, int frame, long dt, int events, int peer, int hz)
    {
        long now = frame * dt;
        for (int i = 0; i < 7 && events != 0; ++i)
        {
            int n = peer == 0 ? i : peer == 1 ? 6 - i : (frame + i) % 7;
            if ((events & 1 << n) == 0) continue;
            if (n == 6)
            {
                pair.Body.Senses.BlindOut(now);
                pair.Head.Rhythm.Parried();
                continue;
            }
            ulong hero = (ulong)(1 + (n + frame) % 3);
            var point = new BlindPolicy.Point((long)hero * One - n, n % 2, -One);
            pair.Body.SenseHit(now, 7 * One, n < 2, hero, point, n >= 4, out bool sound);
            if (sound) unchecked { pair.Head.RelaySeq++; }
        }
        ref var senses = ref pair.Body.Senses;
        int cast = frame / (hz * 2);
        long clip = frame % (hz * 2) >= hz ? 0 : cast % 2 == 0 ? MovesPolicy.Leap : MovesPolicy.Swipe;
        var gates = pair.Head.Rhythm.Step(frame, dt, clip, cast, 0, senses.Known(now) != BlindPolicy.Signal.None,
            false, false, senses.HasFreshClue(now), frame - Start > 900 * hz, senses.RelayEventSeq);
        if (!senses.Ready(now, frame % hz == 0) || gates.HoldBody) return 0;
        var attack = senses.Plan(now, 101, default);
        senses.Launched(now, true, attack.Clip, frame);
        return attack.Clip;
    }
}
