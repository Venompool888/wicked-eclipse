using System;
using Il2CppQuantum;

namespace DarakDualBoss;

internal static unsafe partial class Encounter
{
    [ThreadStatic] private static bool _propagatingParry;

    private static void AfterHitReaction(Frame __0, EntityRef __1, Damage __2, DamageResponse __3,
        HitReactionResolverSystem.HitReactionInfo __4)
    {
        if (!_installed || _propagatingParry || !DarakMod.UseUnbound || !DarakMod.ParryLink) return;
        try
        {
            if (!BattleAssets.Ready(__0)) return;
            var state = Components.CombatState(__0, __1, EcsAccess.Read);
            if (state == null) return;
            if (DarakMod.Diagnostics && __0.IsVerified)
                DarakMod.LogDiag($"[Darak/react] frame={__0.Number} entity={__1.Raw} type={__4.ReactionType} respType={__3.Type} parrier={__4.ParryingEntity.Raw} act={DiagPolicy.ActionName(__4.ActionData?.Guid.Value ?? 0)}");
            if (!EncounterPolicy.IsParryReaction(__3.Type == DamagePayloadResponseType.Parried,
                __4.ParryingEntity.IsValid, __4.ReactionType == HitReactionType.Death)) return;
            var partner = new EntityRef { Raw = state->Partner };
            if (!partner.IsValid || partner == __1 || !Components.Alive(__0, __1) ||
                !Components.Alive(__0, partner)) return;

            // An unresolved NPC is not necessarily a body. Verify both
            // identities before touching the overlapping head/body state.
            bool partnerIsHead = IsHead(__0, partner);
            var head = partnerIsHead ? partner : __1;
            var body = partnerIsHead ? __1 : partner;
            if (!Components.TryReadPair(__0, body, head, out _, out _, out bool promoted) || !promoted)
                return;
            var reverse = Components.CombatState(__0, partner, EcsAccess.Read);
            if (reverse != null && reverse->Partner != __1.Raw) return;
            var flight = partnerIsHead ? reverse : state;
            if (flight != null && (flight->Airborne || flight->WakeAi)) return;

            UnboundCombat.OnParryCounter(__0, body, head);
            var partnerActionComp = (ActionComponent*)Components.Get<ActionComponent>(__0, partner);
            if (partnerActionComp == null) return;
            long partnerAct = partnerActionComp->ActionLayerData.Id.Value;
            long partnerBase = partnerActionComp->BaseLayerData.Id.Value;
            if (!EncounterPolicy.CanSympatheticStagger(true, partnerAct, partnerBase))
            {
                if (DarakMod.Diagnostics && __0.IsVerified)
                    DarakMod.LogDiag($"[Darak/parry] frame={__0.Number} src={__1.Raw} partner={partner.Raw} skipped act={DiagPolicy.ActionName(partnerAct)} base={DiagPolicy.ActionName(partnerBase)}");
                return;
            }

            long reactionId = EncounterPolicy.SympatheticStaggerReaction(partnerIsHead);
            // Interop boxes HitReactionInfo, so assigning __4 would modify
            // the original parry, even if the nested reaction fails.
            var partnerInfo = new HitReactionResolverSystem.HitReactionInfo
            {
                ActionData = BattleAssets.Require<ActionData>(__0, reactionId),
                HitDirection = __4.HitDirection,
                ReactionType = HitReactionType.Stagger,
                KickbackScale = default,
                EnforceKickbackScale = true,
                ParryingEntity = default
            };

            var partnerResponse = __3;
            partnerResponse.Type = DamagePayloadResponseType.Taken;

            _propagatingParry = true;
            try
            {
                HitReactionResolverSystem.ExecuteHitReaction(__0, partner, __2, partnerResponse, partnerInfo);
            }
            finally
            {
                _propagatingParry = false;
            }

            if (__0.IsVerified && DarakMod.Diagnostics)
                DarakMod.LogDiag($"[Darak/parry] frame={__0.Number} parried={(partnerIsHead ? "body" : "head")}({__1.Raw}) -> sympathetic={(partnerIsHead ? "head" : "body")}({partner.Raw}) react={DiagPolicy.ActionName(reactionId)} respType={__3.Type} parrier={__4.ParryingEntity.Raw}");
        }
        catch (Exception error) { DarakMod.Report("parry", error); }
    }
}

internal static unsafe partial class UnboundCombat
{
    internal static void OnParryCounter(Frame f, EntityRef body, EntityRef head)
    {
        var headState = Components.CombatState(f, head, EcsAccess.Write);
        if (headState == null) return;
        var cancelled = headState->Duo.CancelByParry(f.Number);
        if (DarakMod.PairRhythm) headState->Rhythm.Parried();
        headState->Ranged = false;
        headState->Eruption = false;
        if (cancelled == ComboPolicy.Kind.None) return;
        unchecked { headState->CounterSeq++; }
        bool bodyBlinded = false;
        if (DarakMod.BlindBody)
        {
            var bodyState = Components.CombatState(f, body, EcsAccess.Write);
            if (bodyState != null)
            {
                bodyState->Senses.BlindOut(f.TimeSinceStart.RawValue);
                bodyBlinded = true;
            }
        }
        if (f.IsVerified && DarakMod.Diagnostics)
            DarakMod.LogDiag($"[Darak/combo] frame={f.Number} COUNTERED kind={cancelled} by parry! respite={ComboPolicy.CounterRespiteFrames}f bodyBlinded={(bodyBlinded ? "4.0s" : "0.0s")}");
    }
}
