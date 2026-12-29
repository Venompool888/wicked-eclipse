using System;
using System.Runtime.InteropServices;
using DarakDualBoss;
using Il2CppQuantum;
using Xunit;

namespace DarakDualBossTests;

// Every possible first lethal strike in the incident window. Hits are inputs,
// not a simulation of Quantum's damage calculation. Read the actual receiver
// and AI flags after the mod's controller binding and throw/landing code runs.
public unsafe class FlightTimelineTests
{
    private const int Split = 44802, LastHit = 366, Cleanup = 376;
    private static readonly EntityRef Body = new(11), Head = new(12);

    private struct Scene
    {
        internal BindingPair Controllers;
        internal LandingData Landing;
        internal int Dead, Frenzies;
    }

    [Theory]
    [InlineData(0, 0, 0, 0, 0)]
    [InlineData(0, 31, 0, 299, 303)]
    [InlineData(31, 303, 0, 0, 0)]
    [InlineData(0, 0, 303, 299, 305)]
    public void StrikeEitherHalfOrBothOnEachFrameAndReplayAcrossTheTransition(
        int body, int head, int storage, int physics, int receiver)
    {
        int wake = Math.Max(296, Math.Max(head, physics));
        int vulnerable = Math.Max(wake, receiver);
        for (int hit = 0; hit <= LastHit; hit++)
        for (int mask = 1; mask <= 3; mask++)
        {
            var f = new Frame
            {
                BodyReady = Split + body, HeadReady = Split + head, BlockReady = Split + storage,
                ListReady = Split + 30, ActionReady = Split + 32, ControllerReady = Split + 34,
                PhysicsReady = Split + physics, ReceiverReady = Split + receiver,
                Plague = (hit & 1) != 0
            };
            Run(f, hit, mask, vulnerable);
        }
    }

    private static void Run(Frame f, int hit, int mask, int vulnerable)
    {
        Scene host = default, replay = default, join = default;
        Span<byte> wire = stackalloc byte[sizeof(Scene)];
        int accepted = hit >= vulnerable ? mask : mask & 1;
        for (int t = 0; t <= Cleanup; ++t)
        {
            // Roll back an incorrect prediction of the kill order, also
            // crossing the throw gap and the attempted landing.
            if (t == hit || t == 30 || t == 295 || t == 303)
            {
                MemoryMarshal.Write(wire, ref replay);
                for (int p = 0; p < 7; ++p)
                    Step(f, &replay, t + p, p == 0 ? 3 : 0);
                replay = MemoryMarshal.Read<Scene>(wire);
            }
            // A third peer joins with no local history and the previous
            // confirmed snapshot, including the frame immediately after a hit.
            if (t == hit + 1 || t == 31 || t == 296 || t == vulnerable)
            {
                MemoryMarshal.Write(wire, ref host);
                join = MemoryMarshal.Read<Scene>(wire);
            }
            int strike = t == hit ? mask : t == Cleanup ? 3 : 0;
            Step(f, &host, t, strike);
            Step(f, &replay, t, strike);
            Step(f, &join, t, strike);
            var bytes = new ReadOnlySpan<byte>(&host, sizeof(Scene));
            if (!bytes.SequenceEqual(new ReadOnlySpan<byte>(&replay, sizeof(Scene))) ||
                !bytes.SequenceEqual(new ReadOnlySpan<byte>(&join, sizeof(Scene))))
                Assert.Fail($"Diverged at {Split + t}, first hit {hit}, mask {mask}, vulnerable {vulnerable}");
            int dead = t == Cleanup ? 3 : t < hit ? 0 : accepted;
            bool finish = EncounterPolicy.CanFinish(true, (host.Dead & 1) == 0, (host.Dead & 2) == 0);
            if (dead != host.Dead || finish != (dead == 3) ||
                EncounterPolicy.CanFinish(false, (host.Dead & 1) == 0, (host.Dead & 2) == 0))
                Assert.Fail($"Premature or missed kill at {Split + t}, first hit {hit}, mask {mask}, expected {dead}, got {host.Dead}");
        }
        Assert.Equal(accepted is 1 or 2 ? 1 : 0, host.Frenzies);
        Assert.Equal(1, host.Landing.Physics.Initializations);
        Assert.Equal(1, host.Controllers.HeadWrites);
        Assert.Equal(default, host.Controllers.Ai.Flags);
    }

    private static void Step(Frame f, Scene* scene, int tick, int strike)
    {
        f.Number = Split + tick;
        f.Pair = &scene->Controllers;
        f.Data = &scene->Landing;
        f.BodyAlive = (scene->Dead & 1) == 0;
        f.HeadAlive = (scene->Dead & 2) == 0;
        f.Promoted = f.Data->Controller.Data.Id.Value == BattleAssets.CombatController;
        if (tick == 0)
        {
            f.Data->Child = new(81);
            if (f.Number >= f.HeadReady) f.Pair->Ai.Flags = AiFlags.DisableController | AiFlags.DisablePerception;
            CombatBinding.Ensure(f, Body, Head, f.Plague);
            HeadLanding.SetHeadDamageReceiversEnabled(f, Head, false);
        }
        else if (f.BodyAlive || f.HeadAlive) CombatBinding.Ensure(f, Body, Head);
        if (tick == 30) f.Data->Flags.Enabled = f.Data->Receiver.CanBeTargetLocked = true;
        bool throwing = tick < 296 && tick is not (>= 30 and <= 39);
        f.Data->Action.ActionLayerData.Id = new(throwing ? EncounterPolicy.Throw : 0);
        bool active = f.HeadAlive && HeadLanding.Advance(f, Head, tick == 0, out _);
        bool targetable = f.Number >= f.ListReady && f.Number >= f.ReceiverReady &&
            f.Data->Character[25] == 0 && f.Data->Flags.Enabled && f.Data->Receiver.CanBeTargetLocked;
        scene->Dead |= targetable ? strike : strike & 1;
        if (scene->Dead == 1 && active && f.Pair->Second.OwnedBy(12))
        {
            f.Pair->Second.SoloHead();
            if (f.Pair->Second.StartEnrage(true, true, false)) ++scene->Frenzies;
        }
        if (scene->Dead == 2 && f.Pair->Main.OwnedBy(11) && f.Pair->Main.StartEnrage(true, true, false))
        {
            f.Pair->Main.Senses.LoseHead(f.Number);
            ++scene->Frenzies;
        }
    }
}
