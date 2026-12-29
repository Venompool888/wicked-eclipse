using Il2CppQuantum;

namespace DarakDualBoss;

internal static unsafe class CombatBinding
{
    // Resolve local copies only. An empty coordinator slot is not proof of
    // death. A populated slot, even if unrelated, belongs to the native system.
    internal static void ResolveMissing(Frame f, ref EntityRef body, ref EntityRef head)
    {
        if (body.IsValid == head.IsValid) return;
        var source = body.IsValid ? body : head;
        var known = Components.CombatState(f, source, EcsAccess.Read);
        if (known == null || known->Partner == 0 || known->Partner == source.Raw) return;
        var missing = new EntityRef { Raw = known->Partner };
        if (!missing.IsValid || !Components.Alive(f, missing)) return;
        var main = body.IsValid ? body : missing;
        var second = head.IsValid ? head : missing;
        if (!Components.TryReadPair(f, main, second, out _, out _, out _) &&
            !AwaitingHead(f, main, second)) return;
        var reverse = Components.CombatState(f, missing, EcsAccess.Read);
        if (reverse != null && reverse->Partner != source.Raw) return;
        body = main;
        head = second;
    }

    // A positive attachment for another NPC always wins over a remembered
    // slot. Only bridge a gap if this frame still contains an owned link.
    internal static bool AwaitingHead(Frame f, EntityRef body, EntityRef head, EntityRef parent = default)
    {
        if (!body.IsValid || !head.IsValid || body == head || !Components.Alive(f, head)) return false;
        var npc = (NpcAttachmentComponent*)Components.Get<NpcAttachmentComponent>(f, head);
        if (npc != null && npc->NpcData.m_index > 0) return false;
        var main = Components.CombatState(f, body, EcsAccess.Read);
        var second = Components.CombatState(f, head, EcsAccess.Read);
        if (main != null || second != null)
            return (main == null || main->Partner == head.Raw) && (second == null || second->Partner == body.Raw);
        // Neither controller was ready at spawn. Require the exact original
        // parent, both proxy flags and the paired private lower body.
        if (!parent.IsValid || !Components.IsDarakCombatant(f, body) || Encounter.IsHead(f, body)) return false;
        var minion = (MinionComponent*)Components.Get<MinionComponent>(f, head);
        return minion != null && minion->Parent == parent &&
            minion->IsMainBossProxy && minion->DisableAutoDespawn;
    }

    // Both native components can arrive separately. Acknowledge only a
    // complete setup in rollback storage, then leave later cleanup alone.
    internal static void AttachHead(Frame f, EntityRef head)
    {
        var state = Components.CombatState(f, head, EcsAccess.Read);
        if (state != null && state->AttachmentsReady) return;
        bool track = state != null;
        var minion = (MinionComponent*)Components.Get<MinionComponent>(f, head);
        if (minion != null && (!minion->IsMainBossProxy || !minion->DisableAutoDespawn))
        {
            minion = (MinionComponent*)Components.Get<MinionComponent>(f, head, EcsAccess.Write);
            if (minion != null) minion->IsMainBossProxy = minion->DisableAutoDespawn = true;
        }
        bool hasMinion = minion != null;
        var npc = (NpcAttachmentComponent*)Components.Get<NpcAttachmentComponent>(f, head);
        if (npc != null && (!npc->PreventLoot || !npc->PreventExperience))
        {
            npc = (NpcAttachmentComponent*)Components.Get<NpcAttachmentComponent>(f, head, EcsAccess.Write);
            if (npc != null) npc->PreventLoot = npc->PreventExperience = true;
        }
        if (!track || !hasMinion || npc == null || npc->NpcData.m_index <= 0) return;
        state = Components.CombatState(f, head, EcsAccess.Write);
        if (state != null) state->MarkAttachmentsReady();
    }

    internal static bool Ensure(Frame f, EntityRef body, EntityRef head, bool? spawningPlague = null)
    {
        if (!body.IsValid || !head.IsValid || body == head) return false;
        var main = Components.CombatState(f, body, EcsAccess.Read);
        var second = Components.CombatState(f, head, EcsAccess.Read);
        if ((main != null && main->Partner != head.Raw) || (second != null && second->Partner != body.Raw))
            return false;
        bool bodyEstimate = main != null && main->EstimatedLaunch;
        bool headEstimate = second != null && second->EstimatedLaunch;
        if (main != null && second != null && !bodyEstimate && !headEstimate) return true;

        // A later update has no spawn scope. Only repair the original private
        // NPC pair, never infer ownership from the shared arena or slot alone.
        long now = f.TimeSinceStart.RawValue, native = -1;
        bool promoted = false, plague = spawningPlague.GetValueOrDefault();
        if (!spawningPlague.HasValue &&
            !Components.TryReadPair(f, body, head, out plague, out native, out promoted)) return false;
        bool landed = second != null ? !second->Airborne : promoted;
        bool hasBody = main != null, hasHead = second != null;
        long launch = hasHead ? second->FlightStart(-1) : hasBody ? main->Senses.LaunchBound(now) : -1;
        bool estimated = hasHead ? headEstimate : bodyEstimate;
        bool validNative = native > 0 && native <= now;
        // A late first bind with neither clock is provisional. Only replace
        // it with an earlier native timestamp, never extend the throw or
        // overwrite a time recorded by the actual spawn callback.
        if (bodyEstimate || headEstimate)
        {
            bool confirmed = validNative && native <= launch;
            if (confirmed || landed || launch < 0 || now - launch >= EncounterPolicy.ThrowDuration)
            {
                if (confirmed) launch = native;
                estimated = false;
                if (bodyEstimate) ConfirmLaunch(f, body, launch, false);
                if (headEstimate) ConfirmLaunch(f, head, launch, true);
            }
        }
        if (launch < 0 || launch > now)
        {
            launch = validNative ? native : now;
            estimated = !validNative && !spawningPlague.HasValue;
        }

        // Each Set can relocate component storage. Publish a fully initialized
        // block in one operation and never dereference an earlier pointer again.
        if (!hasBody && (spawningPlague.HasValue || Components.Alive(f, body)))
        {
            var state = UnboundPolicy.State.Create(body.Raw, head.Raw);
            state.Plague = plague;
            if (landed) state.Senses.FinishWake();
            else if (BattlePolicy.BuiltIn.BlindBody)
            {
                state.Senses.Spawn(launch);
                if (estimated) state.EstimateLaunch();
            }
            hasBody = Components.CombatState(f, body, EcsAccess.Write, &state) != null;
        }
        if (!hasHead && (spawningPlague.HasValue || Components.Alive(f, head)))
        {
            var state = UnboundPolicy.State.Create(head.Raw, body.Raw);
            state.Plague = plague;
            if (!landed)
            {
                state.BeginThrow(launch);
                if (estimated) state.EstimateLaunch();
            }
            hasHead = Components.CombatState(f, head, EcsAccess.Write, &state) != null;
            if (hasHead && !landed && !spawningPlague.HasValue)
                HeadLanding.KeepDormant(f, head);
        }
        return hasBody && hasHead;
    }

    private static void ConfirmLaunch(Frame f, EntityRef actor, long launch, bool head)
    {
        var state = Components.CombatState(f, actor, EcsAccess.Write);
        if (state != null) state->ConfirmLaunch(launch, head);
    }
}
