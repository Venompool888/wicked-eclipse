using System;
using DarakDualBoss;
using Il2CppQuantum;
using MelonLoader;
using Xunit;

namespace DarakDualBossTests;

public unsafe class PhaseCallbackTests
{
    private const int Split = 44802;
    private struct World
    {
        public AiCoordinatorComponent Coordinator;
        public BindingPair Pair;
        public LandingData Head;
    }

    private static Frame Attach(World* w, bool verified)
    {
        w->Coordinator = Encounter.NewDarak();
        w->Coordinator.Other = new(88);
        w->Head.Child = new(81);
        w->Head.Receiver.CanBeTargetLocked = w->Head.Flags.Enabled = true;
        return new Frame { Data = &w->Head, Pair = &w->Pair, Coordinator = &w->Coordinator,
            Number = Split, Verified = verified };
    }

    private static void SpawnPair(Frame f)
    {
        var c = f.Coordinator;
        var parent = c->_Agents_;
        long selected = Encounter.Spawn(f, f.Plague ? EncounterPolicy.PlaguedBody : EncounterPolicy.Body,
            parent, true, new(11));
        Assert.Equal(f.Plague ? SessionPolicy.PlagueNpc : SessionPolicy.NormalNpc, selected);
        c->Body = new(11);
        Assert.Equal(f.Plague ? SessionPolicy.PlagueHeadNpc : SessionPolicy.HeadNpc,
            Encounter.Spawn(f, EncounterPolicy.Head, parent, false, new(12)));
        c->Phase = 2;
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(30, 317)]
    [InlineData(321, 31)]
    [InlineData(296, 296)]
    public void LateAttachmentsReceiveTheSameFlagsAfterRollbackAndBeforeCleanup(int minion, int npc)
    {
        foreach (bool verified in new[] { true, false })
        {
            World scene = default;
            var f = Attach(&scene, verified);
            f.MinionReady = Split + minion;
            f.NpcReady = Split + npc;
            f.Plague = verified;
            Encounter.Phase(f, SpawnPair);
            Assert.Equal(12UL, scene.Coordinator.Head.Raw);
            Assert.Equal(88UL, scene.Coordinator.Other.Raw);
            Assert.False(scene.Head.Flags.Enabled || scene.Head.Receiver.CanBeTargetLocked);
            World restored = default;
            for (int t = 1; t <= 333; ++t)
            {
                f.Number++;
                if (t == 30)
                {
                    restored = scene;
                    scene = default;
                    f.Coordinator = &restored.Coordinator;
                    f.Pair = &restored.Pair;
                    f.Data = &restored.Head;
                }
                Encounter.Phase(f);
                Assert.False(Encounter.CanDefeat(f, true));
                Assert.Equal(t >= Math.Max(296, npc), f.HeadActive);
            }
            Assert.True(f.Data->Minion.DisableAutoDespawn && f.Data->Minion.IsMainBossProxy);
            Assert.True(f.Data->Npc.PreventLoot && f.Data->Npc.PreventExperience);
            Assert.True(f.Data->Flags.Enabled && f.Data->Receiver.CanBeTargetLocked);
            Assert.Equal(1, f.Data->Physics.Initializations);
            Assert.Equal(1, f.Pair->HeadWrites);
            Assert.Equal(1, f.Pair->MainWrites);
            Assert.True(f.Pair->Second.AttachmentsReady);
            // Native cleanup can begin a tick before health reaches zero.
            f.Data->Minion = default;
            f.Data->Npc = default;
            f.Number++;
            Encounter.Phase(f);
            Assert.False(f.Data->Minion.DisableAutoDespawn || f.Data->Minion.IsMainBossProxy ||
                f.Data->Npc.PreventLoot || f.Data->Npc.PreventExperience);
            f.HeadAlive = false;
            Assert.False(Encounter.CanDefeat(f, true));
            f.BodyAlive = false;
            Assert.True(Encounter.CanDefeat(f, true));
            Assert.False(Encounter.CanDefeat(f, false));
        }
    }

    [Theory]
    [InlineData(17, true, true, true)]
    [InlineData(17, false, true, false)]
    [InlineData(17, true, false, false)]
    [InlineData(0, true, true, false)]
    [InlineData(18, true, true, false)]
    public void WithoutControllerStorageAProxyMustMatchTheOriginalParentAndBothFlags(
        int parent, bool proxy, bool retained, bool recognized)
    {
        World scene = default;
        var f = Attach(&scene, true);
        f.BlockReady = Split + 294;
        f.NpcReady = Split + 310;
        Encounter.Phase(f, SpawnPair);
        Assert.Equal(0, f.Pair->HeadWrites);
        f.Data->Minion.Parent = new EntityRef((ulong)parent);
        f.Data->Minion.IsMainBossProxy = proxy;
        f.Data->Minion.DisableAutoDespawn = retained;
        f.Data->Flags.Enabled = f.Data->Receiver.CanBeTargetLocked = true;
        f.Number = Split + 296;
        Assert.Equal(recognized, CombatBinding.AwaitingHead(f, new(11), new(12), new(17)));
        Encounter.Phase(f);
        Assert.Equal(!recognized, f.Data->Flags.Enabled);
        Assert.Equal(!recognized, f.Data->Receiver.CanBeTargetLocked);
        Assert.False(f.HeadActive);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void LoggingFailureOnOnlyTheVerifiedPeerCannotInterruptTheFrame(bool failAtSplit, bool halfAtLanding)
    {
        World scene = default;
        var f = Attach(&scene, true);
        f.HeadHealth = halfAtLanding ? 0.5f : 1f;
        MelonLogger.Failures = 0;
        MelonLogger.Fail = failAtSplit;
        try
        {
            Encounter.Phase(f, SpawnPair);
            MelonLogger.Fail = true;
            for (f.Number = Split + 1; f.Number <= Split + 296; ++f.Number) Encounter.Phase(f);
            // Landing always reports. Binding and reaching half health
            // each add one message when enabled for this fault scenario.
            Assert.Equal(1 + (failAtSplit ? 1 : 0) + (halfAtLanding ? 1 : 0), MelonLogger.Failures);
            Assert.Equal(halfAtLanding, (scene.Pair.Main.SynapseFlags & UnboundPolicy.SynapsePhase2B) != 0);
            Assert.Equal(halfAtLanding, (scene.Pair.Second.SynapseFlags & UnboundPolicy.SynapsePhase2B) != 0);
            Assert.True(scene.Head.Controller.Enabled && scene.Head.Flags.Enabled);
            Assert.Equal(default, scene.Pair.Ai.Flags);
            Assert.True(f.HeadActive);
            Assert.Equal(1, scene.Head.Physics.Initializations);
            Assert.False(scene.Pair.Second.Airborne || scene.Pair.Second.RestoreReceivers || scene.Pair.Second.WakeAi);
        }
        finally { MelonLogger.Fail = false; }
    }

    [Fact]
    public void HealthQueriesAndErrorsForDiagnosticsStayOutsideTheCombatDecision()
    {
        World scene = default;
        var f = Attach(&scene, true);
        f.HealthLogFault = true;
        CombatLog.Escalated(f, new(11), new(12));
        CombatLog.Enraged(f, new(11), false);
        CombatLog.Enraged(f, new(12), true);
        CombatLog.Warning("storage");
        CombatLog.Error("phase", new OperationCanceledException());
        Assert.False(f.HeadActive);
        Assert.Equal(0, f.Pair->HeadWrites);
        Encounter.Phase(f, SpawnPair);
        Assert.Equal(1, f.Pair->HeadWrites);
    }

    [Theory]
    [InlineData(306, 311, 306)]
    [InlineData(306, 999, 306)]
    [InlineData(306, 999, 321)]
    [InlineData(297, 0, 297)]
    [InlineData(295, 999, 296)]
    public void BodyFinishingItsWaitBeforeHeadBindingCannotRestartFlight(int head, int minion, int release)
    {
        foreach (bool verified in new[] { true, false })
        {
            World scene = default;
            var f = Attach(&scene, verified);
            f.HeadReady = f.NpcReady = Split + head;
            f.MinionReady = Split + minion;
            f.NativeTime = minion == 999 ? 0 : Split * 1092L;
            Encounter.Phase(f, SpawnPair);
            for (int t = 1; t <= 620; ++t)
            {
                f.Number = Split + t;
                if (t == 301)
                {
                    Assert.Equal(-1, scene.Pair.Main.Senses.SpawnTime);
                    // The body can spend its movement timer before head binding.
                    scene.Pair.Main.Senses.Launched(f.TimeSinceStart.RawValue, false);
                }
                scene.Head.Action.BaseLayerData.Id = new(t >= head && t < release ? EncounterPolicy.Throw : 0);
                Encounter.Phase(f);
                Assert.Equal(t >= release, f.HeadActive);
                Assert.Equal(t >= release, scene.Head.Flags.Enabled);
                Assert.Equal(t >= release, scene.Head.Receiver.CanBeTargetLocked);
                Assert.Equal(t >= release ? 1 : 0, scene.Head.Physics.Initializations);
            }
            Assert.False(scene.Pair.Second.EstimatedLaunch);
        }
    }

    [Fact]
    public void OriginalLaunchReplacesTheFallbackWhenBothControllersWereLate()
    {
        World scene = default;
        var f = Attach(&scene, true);
        f.BodyReady = Split + 31;
        f.HeadReady = Split + 72;
        f.MinionReady = Split + 170;
        Encounter.Phase(f, SpawnPair);
        for (int t = 1; t <= 300; ++t)
        {
            f.Number++;
            if (t == 96)
                f.Pair->Main.SenseHit(f.TimeSinceStart.RawValue, 7 * 65536, false, 3, new(42, 0, 24), true, out _);
            Encounter.Phase(f);
            Assert.Equal(t >= 296, f.HeadActive);
            if (t == 170)
            {
                Assert.Equal(Split * 1092L, f.Pair->Second.FlightStart(-1));
                Assert.Equal(Split * 1092L, f.Pair->Main.Senses.SpawnTime);
                Assert.Equal(1, f.Pair->Main.NoiseSeq);
                Assert.Equal(BlindPolicy.Signal.Contact, f.Pair->Main.Senses.Known(f.TimeSinceStart.RawValue));
            }
        }
    }

    [Fact]
    public void LateAiCannotPreemptTheThrowEvenWhileBothOtherAttachmentsAreMissing()
    {
        World scene = default;
        var f = Attach(&scene, false);
        f.HeadReady = Split + 3;
        f.BlockReady = Split + 118;
        f.NpcReady = Split + 37;
        f.ControllerReady = Split + 48;
        f.PhysicsReady = Split + 301;
        scene.Pair.Ai.Flags = AiFlags.Other;
        Encounter.Phase(f, SpawnPair);
        for (int t = 1; t <= 304; ++t)
        {
            f.Number++;
            // Simulate a native AI reset during component integration.
            if (t == 119) scene.Pair.Ai.Flags = AiFlags.Other;
            Encounter.Phase(f);
            var expected = t is >= 3 and < 301
                ? AiFlags.Other | AiFlags.DisablePerception | AiFlags.DisableController : AiFlags.Other;
            Assert.Equal(expected, scene.Pair.Ai.Flags);
            Assert.Equal(t >= 301, f.HeadActive);
        }
        scene.Pair.Ai.Flags |= AiFlags.DisableController;
        Encounter.Phase(f);
        Assert.Equal(AiFlags.Other | AiFlags.DisableController, scene.Pair.Ai.Flags);
    }

    [Fact]
    public void NativeVictoryMustWaitForThePairedSurvivorEvenBeforeNpcAttachmentIsPublished()
    {
        World scene = default;
        var f = Attach(&scene, true);
        f.NpcReady = Split + 31;
        Encounter.Phase(f, SpawnPair);
        f.BodyAlive = false;
        for (int t = 1; t <= 320; ++t)
        {
            f.Number++;
            Encounter.Phase(f);
            Assert.False(Encounter.CanDefeat(f, true));
        }
        Assert.True(f.HeadActive);
        f.HeadAlive = false;
        Assert.True(Encounter.CanDefeat(f, true));
    }

    [Fact]
    public void AFailedOrNestedSpawnDoesNotSurviveTheFinalizer()
    {
        World scene = default, other = default;
        var f = Attach(&scene, true);
        var nested = Attach(&other, false);
        nested.Pointer = new IntPtr(2);
        nested.OwnAssets = false;
        nested.Connected = 2;
        Assert.Throws<OperationCanceledException>(() => Encounter.Phase(f, outer =>
        {
            Assert.Equal(SessionPolicy.PlagueNpc, Encounter.Spawn(outer, EncounterPolicy.PlaguedBody, new(17), true, new(11)));
            Encounter.Phase(nested, inner =>
                Assert.Equal(EncounterPolicy.Body, Encounter.Spawn(inner, EncounterPolicy.Body, new(17), true, new(11))));
            Assert.Equal(SessionPolicy.PlagueHeadNpc, Encounter.Spawn(outer, EncounterPolicy.Head, new(17), false, new(12)));
            throw new OperationCanceledException();
        }));
        Assert.Equal(EncounterPolicy.Body, Encounter.Spawn(f, EncounterPolicy.Body, new(17), true, new(11)));
        Assert.Equal(0UL, scene.Coordinator.Head.Raw);
        Assert.Equal(0, scene.Pair.HeadWrites);
        Encounter.Phase(f, SpawnPair);
        Assert.False(scene.Pair.Main.Plague || scene.Pair.Second.Plague);
        Assert.Equal(1, scene.Pair.HeadWrites);
    }
}
