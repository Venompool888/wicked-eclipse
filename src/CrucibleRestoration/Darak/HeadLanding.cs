using System;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace DarakDualBoss;

internal static unsafe class HeadLanding
{
    private const AiFlags Dormant = AiFlags.DisableController | AiFlags.DisablePerception;
    private static DiagPolicy.ThrottleGate _flightGate;
    internal static void ResetDiagnostics() => _flightGate.Reset();

    internal static void KeepDormant(Frame f, EntityRef head)
    {
        var ai = Components.Ai(f, head, EcsAccess.Read);
        if (ai == null || (ai->Flags & Dormant) == Dormant) return;
        ai = Components.Ai(f, head, EcsAccess.Write);
        if (ai != null) ai->Flags |= Dormant;
    }

    internal static void ProtectFlight(Frame f, EntityRef head)
    {
        KeepDormant(f, head);
        SetHeadDamageReceiversEnabled(f, head, false);
    }

    internal static bool Advance(Frame f, EntityRef head, bool justSpawned, out bool promoted,
        EntityRef body = default)
    {
        promoted = false;
        if (justSpawned) return false;
        var action = (ActionComponent*)Components.Get<ActionComponent>(f, head);
        var cc = (CharacterControllerComponent*)Components.Get<CharacterControllerComponent>(f, head);
        var landing = Components.CombatState(f, head, EcsAccess.Read);
        promoted = cc != null && cc->Data.Id.Value == BattleAssets.CombatController &&
            (landing == null || !landing->Airborne);
        if (action == null || cc == null)
        {
            // Children may be attached during the gap. Only apply protection
            // when the actor is still known to be in the throw.
            bool flying = landing != null ? landing->Airborne :
                cc != null ? !promoted : HasThrowEvidence(f, head, body, action);
            if (flying) ProtectFlight(f, head);
            return false;
        }
        long spawnTime = -1;
        if (!promoted)
        {
            var minionState = (MinionComponent*)Components.Get<MinionComponent>(f, head);
            long native = minionState == null ? -1 : minionState->SpawnTimestamp.RawValue;
            // A zero-initialized native component does not date this throw
            // back to the beginning of the realm. A recorded launch may be zero.
            if (native == 0) native = -1;
            spawnTime = landing == null ? native : landing->FlightStart(native);
            if (landing == null && body.IsValid && body != head &&
                (native < 0 || native > f.TimeSinceStart.RawValue))
            {
                // An occupied head slot can prevent private storage. Only
                // borrow time from the confirmed body for this exact head.
                var main = Components.CombatState(f, body, EcsAccess.Read);
                if (main != null && main->Partner == head.Raw &&
                    Components.TryReadPair(f, body, head, out _, out _, out _))
                    spawnTime = main->Senses.LaunchBound(f.TimeSinceStart.RawValue);
            }
        }
        long baseId = action->BaseLayerData.Id.Value;
        long actId = action->ActionLayerData.Id.Value;
        if (!EncounterPolicy.FlightFinished(baseId, actId,
            justSpawned, promoted, f.TimeSinceStart.RawValue,
            spawnTime, f.DeltaTime.RawValue))
        {
            if (EncounterPolicy.ShouldProtectAirborneHead(justSpawned, promoted, false))
                ProtectFlight(f, head);
            if (DarakMod.Diagnostics && f.IsVerified && _flightGate.ShouldLog(f.Number, unchecked((long)head.Raw), 30))
            {
                long elapsed = spawnTime >= 0 ? f.TimeSinceStart.RawValue - spawnTime : -1;
                DarakMod.LogDiag($"[Darak/phase] Head airborne frame={f.Number} elapsed={elapsed / 65536f:F2}s base={DiagPolicy.ActionName(baseId)} act={DiagPolicy.ActionName(actId)} promoted={promoted}");
            }
            return false;
        }
        return Wake(f, head, landing);
    }

    // Both the private block and the controller can be unavailable while
    // receivers enter the frame. An older actor can lose both during cleanup.
    private static bool HasThrowEvidence(Frame f, EntityRef head, EntityRef body, ActionComponent* action)
    {
        if (action != null && (action->ActionLayerData.Id.Value == EncounterPolicy.Throw ||
            action->BaseLayerData.Id.Value == EncounterPolicy.Throw)) return true;
        // A combatant can become invulnerable again for unrelated reasons.
        // Never put a promoted actor back to sleep on that flag alone.
        var physics = (PhysicsComponent*)Components.Get<PhysicsComponent>(f, head);
        if (physics != null && physics->ColliderType == PhysicsColliderType.Cylinder) return false;
        var minion = (MinionComponent*)Components.Get<MinionComponent>(f, head);
        long start = minion == null ? 0 : minion->SpawnTimestamp.RawValue;
        long now = f.TimeSinceStart.RawValue;
        if (start > 0 && now >= start && now - start < EncounterPolicy.ThrowDuration) return true;
        // The throw timer may have expired before the controller arrived.
        // Mirror an existing protection flag to newly integrated children.
        var character = Components.Character(f, head, EcsAccess.Read);
        if (character != null && character[25] == 1) return true;
        if (!body.IsValid || body == head) return false;
        var partner = Components.CombatState(f, body, EcsAccess.Read);
        if (partner != null)
        {
            if (partner->Partner != head.Raw) return false;
            long launch = partner->Senses.SpawnTime;
            if (launch >= 0 && now >= launch && now - launch < EncounterPolicy.ThrowDuration) return true;
        }
        // The character itself may first appear *after* the animation ends.
        // Require the original live pair and no sign of completed combat
        // physics. A later loss of both controllers must not restart flight.
        return Components.Alive(f, head) &&
            Components.TryReadPair(f, body, head, out _, out _, out bool promoted) && !promoted;
    }

    internal static bool Wake(Frame f, EntityRef head, UnboundPolicy.State* landing)
    {
        bool flight = landing != null && landing->Airborne;
        bool restoreReceivers = landing != null && landing->RestoreReceivers;
        bool wakeAi = landing != null && landing->WakeAi;
        var cc = (CharacterControllerComponent*)Components.Get<CharacterControllerComponent>(f, head);
        if (cc == null) return false;
        var current = (PhysicsComponent*)Components.Get<PhysicsComponent>(f, head);
        bool needsPromotion = cc->Data.Id.Value != BattleAssets.CombatController;
        bool untracked = needsPromotion && landing == null;
        if (needsPromotion || flight || (current != null && current->ColliderType != PhysicsColliderType.Cylinder))
        {
            // A receiver may have been attached on this very tick. Protect
            // it even if native physics or controller initialization aborts.
            if (needsPromotion || flight) ProtectFlight(f, head);
            // The AI owns the rollback block. If absent, keep the original
            // controller until we can complete or record the remaining work.
            if (current == null || Components.Ai(f, head, EcsAccess.Read) == null ||
                (untracked && !ReceiversAvailable(f, head))) return false;
            var data = BattleAssets.Require<CharacterControllerData>(f, BattleAssets.CombatController);
            var physics = (PhysicsComponent*)Components.Get<PhysicsComponent>(f, head, EcsAccess.Write);
            if (physics == null) return false;
            var cylinder = new PhysicsShapeConfig
            {
                ColliderType = PhysicsColliderType.Cylinder, PlaceBottomOnGround = true,
                Radius = FP.FromRaw(49152), CylinderHeight = FP.FromRaw(104858)
            };
            var scale = EntityHelper.GetEntityScale(head, f);
            physics->Init(f, ref cylinder, 9, scale.RawValue > 0 ? scale : FP.FromRaw(65536), false, false);
            physics = (PhysicsComponent*)Components.Get<PhysicsComponent>(f, head);
            if (physics == null) return false;
            var radius = physics->GetBroadRadius2D(f);
            cc = (CharacterControllerComponent*)Components.Get<CharacterControllerComponent>(f, head, EcsAccess.Write);
            if (cc == null) return false;
            var previous = cc->Data.Id;
            var oldRadius = cc->Radius;
            var oldEnabled = cc->Enabled;
            bool complete = false;
            cc->Data.Id = data.Guid;
            try
            {
                cc->Radius = radius;
                cc->InitCachedValues(data);
                cc->Enabled = true;
                // Without a private block the controller ID is the only
                // retry marker. Release damage protection only after init.
                if (untracked && !SetHeadDamageReceiversEnabled(f, head, true)) return false;
                complete = true;
            }
            finally
            {
                if (!complete)
                {
                    cc = (CharacterControllerComponent*)Components.Get<CharacterControllerComponent>(f, head, EcsAccess.Write);
                    if (cc != null && cc->Data.Id.Value == data.Guid.Value)
                    {
                        cc->Data.Id = previous;
                        cc->Radius = oldRadius;
                        cc->Enabled = oldEnabled;
                    }
                    if (untracked) SetHeadDamageReceiversEnabled(f, head, false);
                }
            }
            if (needsPromotion && f.IsVerified) CombatLog.Landed(f, head);
        }
        // Physics initialization and receiver activation can invalidate component
        // pointers. Reacquire the writable block before acknowledging each step.
        if (flight)
        {
            var state = Components.CombatState(f, head, EcsAccess.Write);
            if (state == null) return false;
            state->MarkLanded();
        }
        if (!untracked && EncounterPolicy.ShouldRestoreHeadDamageReceivers(needsPromotion, restoreReceivers) &&
            SetHeadDamageReceiversEnabled(f, head, true) && restoreReceivers)
        {
            var state = Components.CombatState(f, head, EcsAccess.Write);
            if (state != null) state->ReceiversRestored();
        }
        var ai = Components.Ai(f, head, EcsAccess.Read);
        if (ai == null) return false;
        if (EncounterPolicy.ShouldClearDormantFlags(needsPromotion, wakeAi))
        {
            if ((ai->Flags & Dormant) != 0)
            {
                ai = Components.Ai(f, head, EcsAccess.Write);
                if (ai == null) return false;
                ai->Flags &= ~Dormant;
                if (DarakMod.Diagnostics && f.IsVerified)
                    DarakMod.LogDiag($"[Darak/phase] Head AI woken frame={f.Number} head={head.Raw}");
            }
            if (wakeAi)
            {
                var state = Components.CombatState(f, head, EcsAccess.Write);
                if (state == null) return false;
                state->AiWoken();
            }
        }
        return true;
    }

    private static bool ReceiversAvailable(Frame f, EntityRef head)
    {
        var character = Components.Character(f, head, EcsAccess.Read);
        if (character == null || !Components.TryReadDamageReceiverList(f, character, out var items, out int count) ||
            count == 0) return false;
        for (int i = 0; i < count; ++i)
            if (!items[i].IsValid || Components.Get<PhysicsFlagsComponent>(f, items[i]) == null ||
                Components.Get<DamageReceiverComponent>(f, items[i]) == null) return false;
        return true;
    }

    internal static bool SetHeadDamageReceiversEnabled(Frame f, EntityRef head, bool enabled)
    {
        byte* character = Components.Character(f, head, EcsAccess.Read);
        if (character == null) return false;
        byte targetDisabled = enabled ? (byte)0 : (byte)1;
        bool hasList = Components.TryReadDamageReceiverList(f, character, out EntityRef* items, out int count);
        Span<EntityRef> children = stackalloc EntityRef[count];
        if (hasList && count > 0) new ReadOnlySpan<EntityRef>(items, count).CopyTo(children);
        if (character[25] != targetDisabled)
        {
            character = Components.Character(f, head, EcsAccess.Write);
            if (character == null) return false;
            character[25] = targetDisabled;
        }
        // Success means a receiver is actually present and ready, including
        // when no write was needed. A delayed child must remain retryable.
        bool complete = hasList && count > 0;
        for (int i = 0; i < count; i++)
        {
            var child = children[i];
            if (!child.IsValid) { complete = false; continue; }
            var pf = (PhysicsFlagsComponent*)Components.Get<PhysicsFlagsComponent>(f, child, EcsAccess.Read);
            if (pf == null) complete = false;
            else if (pf->Enabled != enabled)
            {
                pf = (PhysicsFlagsComponent*)Components.Get<PhysicsFlagsComponent>(f, child, EcsAccess.Write);
                if (pf == null) { complete = false; continue; }
                if (enabled) pf->Enable(f);
                else pf->Disable(f);
            }
            var dr = (DamageReceiverComponent*)Components.Get<DamageReceiverComponent>(f, child, EcsAccess.Read);
            if (dr == null) { complete = false; continue; }
            if ((bool)dr->CanBeTargetLocked != enabled)
            {
                dr = (DamageReceiverComponent*)Components.Get<DamageReceiverComponent>(f, child, EcsAccess.Write);
                if (dr == null) { complete = false; continue; }
                dr->CanBeTargetLocked = enabled;
            }
        }
        if (DarakMod.Diagnostics && f.IsVerified)
            DarakMod.LogDiag($"[Darak/phase] Head damage receivers {(enabled ? "enabled" : "disabled")} frame={f.Number} head={head.Raw} count={count}");
        return complete;
    }
}
