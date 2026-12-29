using System;
using System.Runtime.InteropServices;
using DarakDualBoss;
using Il2CppQuantum;
using Xunit;
using static DarakDualBoss.EncounterPolicy;

namespace DarakDualBossTests;

public class HeadLandingTests
{
    private const long Tick = 1092;
    private const long Start = 44802L * Tick;

    [Theory]
    [InlineData(true, 0L)]
    [InlineData(false, Start)]
    public unsafe void LateReceiverIsProtectedWhenControllerAndStorageAreBothMissing(bool throwing, long clock)
    {
        LandingData data = default;
        data.Child = new(81);
        data.Flags.Enabled = data.Receiver.CanBeTargetLocked = true;
        data.Action.ActionLayerData.Id = new(Throw);
        var f = new Frame { Data = &data, Number = 44833, BlockReady = 44840, ControllerReady = 44840,
            ActionReady = throwing ? 0 : 44840, NativeTime = clock };
        Assert.False(HeadLanding.Advance(f, new(12), false, out _));
        Assert.False(data.Flags.Enabled || data.Receiver.CanBeTargetLocked);
        Assert.Equal(1, data.Character[25]);
        Assert.Equal(0, data.Physics.Initializations);
    }

    [Fact]
    public unsafe void OnlyTheMatchingPartnersLaunchCanProtectAnUndatedHeadDuringAnEmptyGap()
    {
        foreach (ulong partner in new ulong[] { 12, 15 })
        {
            BindingPair pair = default;
            pair.Main = UnboundPolicy.State.Create(11, partner);
            pair.Main.Senses.Spawn(Start);
            LandingData data = default;
            data.Child = new(81);
            data.Flags.Enabled = data.Receiver.CanBeTargetLocked = true;
            var f = new Frame { Pair = &pair, Data = &data, Number = 44833, NativeTime = 0,
                HeadReady = 44840, ControllerReady = 44840, ActionReady = 44840 };
            Assert.False(HeadLanding.Advance(f, new(12), false, out _, new(11)));
            Assert.Equal(partner != 12, data.Flags.Enabled);
            Assert.Equal(partner != 12, data.Receiver.CanBeTargetLocked);
        }
    }

    [Fact]
    public unsafe void FailedLandingCannotLeaveAReceiverAttachedOnThatSameFrameEnabled()
    {
        LandingData data = default;
        data.Child = new(81);
        data.State = UnboundPolicy.State.Create(12, 11);
        data.State.BeginThrow(Start);
        data.Controller.Radius = new(1024);
        data.Controller.Interrupt = true;
        data.Flags.Enabled = data.Receiver.CanBeTargetLocked = true;
        var f = new Frame { Data = &data, Number = 45098, ListReady = 45098 };
        Assert.Throws<OperationCanceledException>(() => HeadLanding.Advance(f, new(12), false, out _));
        Assert.True(data.State.Airborne);
        Assert.False(data.Controller.Enabled || data.Flags.Enabled || data.Receiver.CanBeTargetLocked);
        Assert.Equal(1024, data.Controller.Radius.RawValue);
        Assert.Equal(1, data.Character[25]);
        f.Number++;
        Assert.True(HeadLanding.Advance(f, new(12), false, out _));
        Assert.True(data.Controller.Enabled && data.Flags.Enabled && data.Receiver.CanBeTargetLocked);
        Assert.False(data.State.Airborne || data.State.RestoreReceivers || data.State.WakeAi);
    }

    [Fact]
    public unsafe void UntrackedInitializationFailureKeepsReceiversProtectedUntilTheRetrySucceeds()
    {
        LandingData data = default;
        data.Child = new(81);
        data.Character[25] = 1;
        data.AI.Flags = AiFlags.DisableController | AiFlags.DisablePerception;
        data.Controller.Interrupt = true;
        var f = new Frame { Data = &data, Number = 45098, BlockReady = int.MaxValue };
        Assert.Throws<OperationCanceledException>(() => HeadLanding.Advance(f, new(12), false, out _));
        Assert.False(data.Controller.Enabled || data.Flags.Enabled || data.Receiver.CanBeTargetLocked);
        Assert.Equal(1, data.Character[25]);
        Assert.Equal(0, data.Flags.Changes);
        Assert.NotEqual(BattleAssets.CombatController, data.Controller.Data.Id.Value);
        f.Number++;
        Assert.True(HeadLanding.Advance(f, new(12), false, out _));
        Assert.True(data.Controller.Enabled && data.Flags.Enabled && data.Receiver.CanBeTargetLocked);
        Assert.Equal(1, data.Flags.Changes);
        Assert.Equal(default, data.AI.Flags);
    }

    [Fact]
    public unsafe void CharacterOrFirstChildCanArriveAfterAnimationBeforeEitherController()
    {
        // Development cases 154 and 159. At t=297 the action has ended,
        // but neither the head controller nor the movement data exist.
        foreach (bool characterFirst in new[] { true, false })
        {
            BindingPair pair = default;
            LandingData data = default;
            data.Child = new(81);
            data.Flags.Enabled = data.Receiver.CanBeTargetLocked = true;
            var f = new Frame { Pair = &pair, Data = &data, BodyAlive = true, HeadAlive = true,
                Number = 44802, HeadReady = 45105, ControllerReady = 45101, ActionReady = 45100,
                ListReady = characterFirst ? 45100 : 44802, CharacterReady = characterFirst ? 44802 : 45099 };
            var head = new EntityRef(12);
            var body = new EntityRef(11);
            CombatBinding.Ensure(f, body, head, false);
            HeadLanding.SetHeadDamageReceiversEnabled(f, head, false);
            for (f.Number = 45099; f.Number < 45106; ++f.Number)
            {
                CombatBinding.Ensure(f, body, head);
                bool active = HeadLanding.Advance(f, head, false, out _, body);
                Assert.Equal(f.Number == 45105, active);
                if (f.Number < f.ListReady) continue;
                Assert.Equal(active, data.Flags.Enabled);
                Assert.Equal(active, data.Receiver.CanBeTargetLocked);
            }
        }
    }

    [Fact]
    public unsafe void NativeProtectionAfterLandingDoesNotDisableTheBrainDuringControllerLookupFailure()
    {
        BindingPair pair = default;
        LandingData data = default;
        data.Child = new(81);
        data.Controller.Data.Id = new(BattleAssets.CombatController);
        data.Physics.ColliderType = PhysicsColliderType.Cylinder;
        data.Character[25] = 1;
        pair.Ai.Flags = AiFlags.Other;
        var f = new Frame { Data = &data, Pair = &pair, Number = 45600, ControllerReady = 45602,
            BlockReady = 45602, Promoted = true };
        Assert.False(HeadLanding.Advance(f, new(12), false, out _, new(11)));
        Assert.Equal(AiFlags.Other, pair.Ai.Flags);
        Assert.Equal(1, data.Character[25]);
    }

    [Fact]
    public unsafe void LosingBothControllersAfterCombatPhysicsNeverRestartsTheThrow()
    {
        BindingPair pair = default;
        pair.Main = UnboundPolicy.State.Create(11, 12);
        LandingData data = default;
        data.Child = new(81);
        data.Physics.ColliderType = PhysicsColliderType.Cylinder;
        data.Flags.Enabled = data.Receiver.CanBeTargetLocked = true;
        var f = new Frame { Data = &data, Pair = &pair, Number = 45600, BodyAlive = true, HeadAlive = true,
            HeadReady = 45602, ControllerReady = 45602, ActionReady = 45602 };
        Assert.False(HeadLanding.Advance(f, new(12), false, out _, new(11)));
        Assert.True(data.Flags.Enabled && data.Receiver.CanBeTargetLocked);
        Assert.Equal(0, data.Character[25]);
        Assert.Equal(0, data.Flags.Changes);
    }

    [Fact]
    public unsafe void MissingControllerDoesNotReapplyProtectionToAnOlderCombatant()
    {
        LandingData data = default;
        data.Child = new(81);
        data.Flags.Enabled = data.Receiver.CanBeTargetLocked = true;
        var f = new Frame { Data = &data, Number = 45600, BlockReady = int.MaxValue,
            ControllerReady = int.MaxValue, ActionReady = int.MaxValue };
        Assert.False(HeadLanding.Advance(f, new(12), false, out _));
        Assert.True(data.Flags.Enabled && data.Receiver.CanBeTargetLocked);
        Assert.Equal(0, data.Character[25]);
        Assert.Equal(0, data.Flags.Changes);
    }

    [Theory]
    [InlineData(44840, 0)]
    [InlineData(0, 44840)]
    [InlineData(44840, 44840)]
    public unsafe void ChildrenArrivingDuringAnActionOrControllerGapAreStillProtected(int action, int controller)
    {
        LandingData data = default;
        data.Child = new(81);
        data.Action.BaseLayerData.Id = new(Throw);
        data.State = UnboundPolicy.State.Create(12, 11);
        data.State.BeginThrow(Start);
        var f = new Frame { Data = &data, Number = 44802, ActionReady = action, ControllerReady = controller,
            ListReady = 44833 };
        var head = new EntityRef(12);
        HeadLanding.SetHeadDamageReceiversEnabled(f, head, false);
        f.Number = 44833;
        data.Flags.Enabled = data.Receiver.CanBeTargetLocked = true;
        Assert.False(HeadLanding.Advance(f, head, false, out _));
        Assert.False(data.Flags.Enabled || data.Receiver.CanBeTargetLocked);
        Assert.True(data.State.Airborne);
        Assert.Equal(0, data.Physics.Initializations);
    }

    [Fact]
    public unsafe void MatchingControllerIdAloneCannotCompleteThePendingLanding()
    {
        LandingData data = default;
        data.Child = new(81);
        data.State = UnboundPolicy.State.Create(12, 11);
        data.State.BeginThrow(Start);
        data.AI.Flags = AiFlags.DisableController;
        data.Flags.Enabled = data.Receiver.CanBeTargetLocked = true;
        data.Controller.Data.Id = new(BattleAssets.CombatController);
        var f = new Frame { Data = &data, Number = 45098, PhysicsReady = 45099 };
        Assert.False(HeadLanding.Advance(f, new(12), false, out _));
        Assert.True(data.State.Airborne);
        Assert.False(data.Flags.Enabled || data.Receiver.CanBeTargetLocked);
        Assert.Equal(AiFlags.DisableController | AiFlags.DisablePerception, data.AI.Flags);
        data.Physics.ColliderType = PhysicsColliderType.Cylinder;
        f.Number++;
        Assert.True(HeadLanding.Advance(f, new(12), false, out _));
        Assert.True(data.Controller.Enabled && data.Flags.Enabled && data.Receiver.CanBeTargetLocked);
        Assert.Equal(default, data.AI.Flags);
        Assert.False(data.State.Airborne);
    }

    [Fact]
    public unsafe void UnsetNativeClockAndMissingPrivateBlockCannotEndFlightInAnEmptyActionGap()
    {
        LandingData data = default;
        data.Child = new(81);
        data.AI.Flags = AiFlags.DisableController;
        var f = new Frame { Number = 44833, NativeTime = 0, Data = &data, BlockReady = 44840 };
        Assert.False(HeadLanding.Advance(f, new(12), false, out _));
        Assert.False(data.Controller.Enabled || data.Receiver.CanBeTargetLocked);
        Assert.Equal(AiFlags.DisableController | AiFlags.DisablePerception, data.AI.Flags);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(7)]
    public unsafe void ReceiverArrivingAfterLandingWithoutPrivateStorageIsStillRestored(int delay)
    {
        LandingData data = default;
        data.Child = new(81);
        data.Character[25] = 1;
        data.AI.Flags = AiFlags.DisableController | AiFlags.DisablePerception;
        var f = new Frame { Data = &data, BlockReady = int.MaxValue, ReceiverReady = 45098 + delay };
        var head = new EntityRef(12);
        for (f.Number = 45098; f.Number < 45108; f.Number++)
        {
            HeadLanding.Advance(f, head, false, out _);
            if (f.Number < f.ReceiverReady)
            {
                Assert.False(data.Flags.Enabled || data.Controller.Enabled);
                Assert.Equal(1, data.Character[25]);
            }
        }
        Assert.True(data.Receiver.CanBeTargetLocked);
        Assert.True(data.Flags.Enabled && data.Controller.Enabled);
        Assert.Equal(1, data.Flags.Changes);
        Assert.Equal(1, data.Physics.Initializations);
        Assert.Equal(default, data.AI.Flags);
        data.Flags.Enabled = data.Receiver.CanBeTargetLocked = false;
        data.AI.Flags = AiFlags.DisableController;
        HeadLanding.Advance(f, head, false, out _);
        Assert.False(data.Flags.Enabled || data.Receiver.CanBeTargetLocked);
        Assert.Equal(AiFlags.DisableController, data.AI.Flags);
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(Start + 80 * Tick)]
    public void EmptyActionLayersWithMissingOrFutureTimeDoNotEndTheThrow(long timestamp)
    {
        Assert.False(FlightFinished(0, 0, false, false, Start + 31 * Tick, timestamp, Tick));
    }

    [Fact]
    public void ReceiversThatArriveOneTickAfterPhysicsCanStillBeEnabled()
    {
        var state = UnboundPolicy.State.Create(102, 101);
        state.BeginThrow(Start);
        bool enabled = false;
        for (int i = 0; i < 3; ++i)
        {
            bool physicsPromotedNow = i == 0, receiverAvailable = i >= 1;
            if (physicsPromotedNow) state.MarkLanded();
            if (ShouldRestoreHeadDamageReceivers(physicsPromotedNow, state.RestoreReceivers) && receiverAvailable)
            {
                Assert.False(enabled);
                enabled = true;
                state.ReceiversRestored();
            }
        }
        Assert.True(enabled);
    }

    [Fact]
    public void ControllerThatArrivesOneTickAfterPhysicsCanStillWake()
    {
        var state = UnboundPolicy.State.Create(102, 101);
        state.BeginThrow(Start);
        bool dormant = true;
        for (int i = 0; i < 3; ++i)
        {
            bool physicsPromotedNow = i == 0, aiAvailable = i >= 1;
            if (physicsPromotedNow) state.MarkLanded();
            if (aiAvailable && ShouldClearDormantFlags(physicsPromotedNow, state.WakeAi))
            {
                Assert.True(dormant);
                dormant = false;
                state.AiWoken();
            }
        }
        Assert.False(dormant);
    }

    private static byte[] Bytes(UnboundPolicy.State value) =>
        MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref value, 1)).ToArray();

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(120)]
    public void RejoiningDuringAnEmptyThrowGapUsesTheOriginalClockAndBlocksLinkedParry(int hz)
    {
        long delta = (1L << 16) / hz;
        var state = UnboundPolicy.State.Create(102, 101);
        state.BeginThrow(Start);
        byte[] saved = Bytes(state);
        Assert.Equal(128, saved.Length);
        var rejoined = MemoryMarshal.Read<UnboundPolicy.State>(saved);
        for (int tick = 0; tick < 6 * hz; tick++)
        {
            long now = Start + tick * delta;
            long native = tick % 3 == 0 ? -1 : tick % 3 == 1 ? now + delta : 0;
            Assert.Equal(Start, rejoined.FlightStart(native));
            Assert.Equal((tick + 1) * delta >= ThrowDuration, FlightFinished(0, 0, tick == 0,
                false, now, rejoined.FlightStart(native), delta));
            Assert.False(CanSympatheticStagger(true, 0, 0, rejoined.Airborne));
            Assert.False(FlightFinished(Throw, 0, false, false, now, Start, delta));
        }
        rejoined.MarkLanded();
        Assert.True(CanSympatheticStagger(true, 0, 0, rejoined.Airborne));
        Assert.Equal(73L, rejoined.FlightStart(73));
        Assert.Equal(0, rejoined.Chase.Step(Start + 6 * 65536, 0, 0, false, true, 65536));
        var chase = Bytes(rejoined);
        rejoined.MarkLanded();
        Assert.Equal(chase, Bytes(rejoined));
    }

    [Fact]
    public void RecoverOnlyUnfinishedLandingStepsAcrossAllDelayedComponentOrders()
    {
        for (int aiDelay = 0; aiDelay <= 8; aiDelay++)
        for (int receiverDelay = 0; receiverDelay <= 8; receiverDelay++)
        {
            var initial = UnboundPolicy.State.Create(102, 101);
            initial.Plague = true;
            initial.NoiseSeq = 8;
            initial.SynapseFlags = UnboundPolicy.SynapsePhase2B;
            var head = initial;
            head.BeginThrow(Start);
            int receivers = 0, ai = 0;
            for (int tick = 0; tick < 12; ++tick)
            {
                head = MemoryMarshal.Read<UnboundPolicy.State>(Bytes(head));
                if (tick == 0) head.MarkLanded();
                if (ShouldClearDormantFlags(tick == 0, head.WakeAi) && tick >= aiDelay)
                {
                    head.AiWoken();
                    ai++;
                }
                if (ShouldRestoreHeadDamageReceivers(tick == 0, head.RestoreReceivers) && tick >= receiverDelay)
                {
                    head.ReceiversRestored();
                    receivers++;
                }
            }
            Assert.Equal((1, 1), (receivers, ai));
            Assert.Equal(Bytes(initial), Bytes(head));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RuntimeLandingHandlesEveryDelayedDependencyAndInterruptedInitialization(bool interrupt)
    {
        int[] delays = { 0, 1, 3, 7 };
        foreach (int ai in delays)
        foreach (int list in delays)
        foreach (int character in delays)
        foreach (int flags in delays)
        foreach (int receiver in delays)
        foreach (int physics in delays)
            RunLanding(ai, list, character, flags, receiver, physics, interrupt);
    }

    private static unsafe void RunLanding(int ai, int list, int character, int flags, int receiver, int physics, bool interrupt)
    {
        LandingData initial = default, restored = default;
        var f = new Frame { Data = &initial, Number = 0 };
        var head = new EntityRef(102);
        initial.State = UnboundPolicy.State.Create(head.Raw, 101);
        initial.State.BeginThrow(Start);
        initial.AI.Flags = AiFlags.DisableController | AiFlags.DisablePerception | AiFlags.Other;
        initial.Child = new EntityRef(301);
        initial.Flags.Enabled = initial.Receiver.CanBeTargetLocked = true;
        for (int i = 0; i < 6; i++) HeadLanding.SetHeadDamageReceiversEnabled(f, head, false);
        Assert.Equal(1, initial.Character[25]);
        Assert.False(initial.Flags.Enabled || initial.Receiver.CanBeTargetLocked);
        Assert.Equal(1, initial.Flags.Changes);
        (f.AiReady, f.ListReady, f.CharacterReady, f.FlagsReady, f.ReceiverReady, f.PhysicsReady) =
            (ai, list, character, flags, receiver, physics);
        initial.Controller.Interrupt = interrupt;
        int failures = 0;
        for (f.Number = 0; f.Number < 11; f.Number++)
        {
            if (f.Number == 3)
            {
                restored = initial;
                f.Data = &restored;
                initial = default;
            }
            try
            {
                HeadLanding.Wake(f, head, Components.CombatState(f, head, EcsAccess.Read));
            }
            catch (OperationCanceledException) when (interrupt)
            {
                failures++;
                Assert.NotEqual(BattleAssets.CombatController, f.Data->Controller.Data.Id.Value);
            }
        }
        Assert.Equal(interrupt ? 1 : 0, failures);
        Assert.True(restored.Character[25] == 0 && restored.Receiver.CanBeTargetLocked &&
            restored.Flags.Enabled && restored.AI.Flags == AiFlags.Other && restored.Controller.Enabled &&
            restored.State.ExtraFlags == 0 && restored.Flags.Changes == 2 &&
            restored.Physics.Initializations == (interrupt ? 2 : 1),
            $"Landing incomplete: ai={ai} list={list} character={character} flags={flags} receiver={receiver} physics={physics}");
        // Native cleanup disables the actor again. Ordinary updates must leave it alone.
        restored.AI.Flags |= AiFlags.DisableController;
        restored.Receiver.CanBeTargetLocked = restored.Flags.Enabled = false;
        for (int i = 0; i < 4; ++i) HeadLanding.Wake(f, head, &restored.State);
        Assert.False(restored.Receiver.CanBeTargetLocked || restored.Flags.Enabled);
        Assert.True((restored.AI.Flags & AiFlags.DisableController) != 0);
    }
}
