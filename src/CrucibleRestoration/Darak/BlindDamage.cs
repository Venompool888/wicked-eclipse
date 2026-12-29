using Il2CppInterop.Runtime;
using Il2CppQuantum;

namespace DarakDualBoss;

internal static unsafe class BlindDamage
{
    private static DiagPolicy.ThrottleGate _skipGate;

    internal static void ResetDiagnostics() => _skipGate.Reset();

    private static void CascadeInfo(Frame f, ProxyGroup proxies, out long id, out long dur)
    {
        id = 0;
        dur = 0;
        foreach (var proxy in proxies.GetProxies())
        {
            if (!proxy.Entity.IsValid) continue;
            var area = (CascadeInstanceComponent*)Components.Get<CascadeInstanceComponent>(f, proxy.Entity);
            if (area == null) continue;
            id = area->Data.Id.Value;
            dur = area->Duration.RawValue;
            return;
        }
    }

    private static long ActionOf(Frame f, EntityRef entity)
    {
        var act = (ActionComponent*)Components.Get<ActionComponent>(f, entity);
        if (act == null) return 0;
        long clip = act->ActionLayerData.Id.Value;
        return clip != 0 ? clip : act->BaseLayerData.Id.Value;
    }

    internal static void Resolved(Frame f, Damage damage, DamageResponse response)
    {
        // A partially blocked hit counts only when health actually decreased.
        // Do not require a hit reaction: spikes and repeated area hits can skip it.
        var victim = new EntityRef
        {
            Raw = BlindDamagePolicy.Victim(response.Type is DamagePayloadResponseType.Taken or DamagePayloadResponseType.Blocked,
                response.HealthLost.RawValue, damage.HitEntity.Raw, response.HitEntity.Raw)
        };
        if (!victim.IsValid) return;
        var player = (HeroComponent*)Components.Get<HeroComponent>(f, victim);
        if (player == null)
        {
            // Blind lower body damaged by a hero: sense the attacker's position and wake via pain reflex.
            if (!PrivateNpc(f, victim, out bool victimIsHead)) return;
            if (victimIsHead)
            {
                if (DarakMod.Diagnostics && f.IsVerified)
                    DarakMod.LogDiag($"[Darak/dmg] frame={f.Number} dir=->head hpLost={response.HealthLost.RawValue / 65536f:F1} hHp={Components.HealthPercent(f, victim)}% headAct={DiagPolicy.ActionName(ActionOf(f, victim))} proxies={damage.Proxy.m_typeFlags} anon={damage.Proxy.m_anonymousProxies}");
                return;
            }
            var bodyState = Components.CombatState(f, victim, EcsAccess.Read);
            if (bodyState == null) return;
            var attacker = AttackerHero(f, damage.Proxy);
            if (!attacker.IsValid)
            {
                if (DarakMod.Diagnostics && f.IsVerified)
                {
                    bool dotSkip = (damage.Proxy.m_anonymousProxies & AnonymousProxyTypeFlags.StatusEffect) != 0 &&
                        (damage.Proxy.m_typeFlags & (ProxyTypeFlags.Weapon | ProxyTypeFlags.Projectile | ProxyTypeFlags.Cascade)) == 0;
                    if (_skipGate.ShouldLog(f.Number, dotSkip ? 1 : 2, 15))
                        DarakMod.LogDiag($"[Darak/dmg] frame={f.Number} dir=other->body result={(dotSkip ? "dotSkip" : "noHero")} hpLost={response.HealthLost.RawValue / 65536f:F1} bHp={Components.HealthPercent(f, victim)}% proxies={damage.Proxy.m_typeFlags} anon={damage.Proxy.m_anonymousProxies}");
                }
                return;
            }
            if (!BlindDamagePolicy.CanSenseHurt(true, Components.Alive(f, victim), victim.Raw, bodyState->Partner, attacker.Raw))
                return;
            var attackerHero = (HeroComponent*)Components.Get<HeroComponent>(f, attacker);
            if (attackerHero == null || !attackerHero->CharacterReference.IsValid ||
                !Encounter.CanFight(f, attacker, attackerHero->CharacterReference)) return;
            var attackerTransform = (TransformComponent*)Components.Get<TransformComponent>(f, attacker);
            if (attackerTransform != null)
            {
                if (DarakMod.Diagnostics && f.IsVerified)
                    DarakMod.LogDiag($"[Darak/dmg] frame={f.Number} dir=hero->body result=hurt hpLost={response.HealthLost.RawValue / 65536f:F1} dist={Components.DistanceMeters(f, attacker, victim):F1}m bHp={Components.HealthPercent(f, victim)}% bodyAct={DiagPolicy.ActionName(ActionOf(f, victim))} proxies={damage.Proxy.m_typeFlags} anon={damage.Proxy.m_anonymousProxies}");
                BlindCombat.OnDamagedByHero(f, victim, attacker, attackerTransform->RawPosition);
            }
            return;
        }
        if (!player->CharacterReference.IsValid ||
            !Encounter.CanFight(f, victim, player->CharacterReference)) return;

        var source = Source(f, damage.Proxy, out bool excludedCascade);
        if (excludedCascade)
        {
            if (DarakMod.Diagnostics && f.IsVerified)
            {
                CascadeInfo(f, damage.Proxy, out long cid, out long cdur);
                DarakMod.LogDiag($"[Darak/dmg] frame={f.Number} dir=darak->hero result=poolSkip hpLost={response.HealthLost.RawValue / 65536f:F1} cascadeId={cid} cascadeDur={cdur} proxies={damage.Proxy.m_typeFlags} anon={damage.Proxy.m_anonymousProxies}");
            }
            return;
        }
        if (!PrivateNpc(f, source, out bool fromHead)) return;
        var state = Components.CombatState(f, source, EcsAccess.Read);
        if (state == null || state->Partner == 0) return;
        var body = source;
        if (fromHead)
        {
            body.Raw = state->Partner;
            if (!PrivateNpc(f, body, out bool isHead) || isHead) return;
            state = Components.CombatState(f, body, EcsAccess.Read);
            if (state == null) return;
        }
        if (!BlindDamagePolicy.CanSense(fromHead, source.Raw, body.Raw, state->Partner,
            Components.Alive(f, body), fromHead && Components.Alive(f, source))) return;

        var target = (TransformComponent*)Components.Get<TransformComponent>(f, victim);
        if (target != null)
        {
            if (DarakMod.Diagnostics && f.IsVerified)
            {
                CascadeInfo(f, damage.Proxy, out long cid, out long cdur);
                DarakMod.LogDiag($"[Darak/dmg] frame={f.Number} dir={(fromHead ? "head->hero" : "body->hero")} hpLost={response.HealthLost.RawValue / 65536f:F1} dist={Components.DistanceMeters(f, victim, body):F1}m bHp={Components.HealthPercent(f, body)}% srcAct={DiagPolicy.ActionName(ActionOf(f, source))} proxies={damage.Proxy.m_typeFlags} anon={damage.Proxy.m_anonymousProxies} cascadeId={cid} cascadeDur={cdur}");
            }
            BlindCombat.OnHit(f, body, fromHead, victim, target->RawPosition);
        }
    }

    private static EntityRef AttackerHero(Frame f, ProxyGroup proxies)
    {
        // Exclude pure StatusEffect DoT ticks (burn/plague ticking after the player left)
        // when there is no weapon, projectile, or cascade proxy accompanying the hit.
        if ((proxies.m_anonymousProxies & AnonymousProxyTypeFlags.StatusEffect) != 0 &&
            (proxies.m_typeFlags & (ProxyTypeFlags.Weapon | ProxyTypeFlags.Projectile | ProxyTypeFlags.Cascade)) == 0)
            return default;

        if (proxies.TryGetProxyOfType(ProxyTypeFlags.Hero, out var hero, out _) &&
            Components.Get<HeroComponent>(f, hero) != null)
            return hero;

        foreach (var proxy in proxies.GetProxies())
        {
            var entity = proxy.Entity;
            if (!entity.IsValid) continue;
            if ((proxy.Type & ProxyTypeFlags.Projectile) != 0)
            {
                var shot = (ProjectileComponent*)Components.Get<ProjectileComponent>(f, entity);
                if (shot != null && shot->Proxy.TryGetProxyOfType(ProxyTypeFlags.Hero, out hero, out _) &&
                    Components.Get<HeroComponent>(f, hero) != null)
                    return hero;
            }
            if ((proxy.Type & ProxyTypeFlags.Cascade) != 0)
            {
                var area = (CascadeInstanceComponent*)Components.Get<CascadeInstanceComponent>(f, entity);
                if (area != null && area->Caster.IsValid && Components.Get<HeroComponent>(f, area->Caster) != null)
                    return area->Caster;
            }
            var type = (EntityInstanceDataTypeComponent*)Components.Get<EntityInstanceDataTypeComponent>(f, entity);
            if (type == null || EntityInstanceDataHelper.GetTypeFromId(type->TypeId)?.Pointer !=
                Il2CppType.Of<DamageTotemEntityInstanceData>().Pointer) continue;
            var spike = (DamageTotemEntityInstanceData*)Components.Get<EntityInstanceData128Component>(f, entity);
            if (spike != null && spike->SpawnerRef.IsValid && Components.Get<HeroComponent>(f, spike->SpawnerRef) != null)
                return spike->SpawnerRef;
        }
        return default;
    }

    private static bool PrivateNpc(Frame f, EntityRef entity, out bool head)
    {
        head = false;
        var npc = (NpcAttachmentComponent*)Components.Get<NpcAttachmentComponent>(f, entity);
        return npc != null && BattleAssets.IsPrivateNpc(npc->NpcData.m_index, out head);
    }

    private static EntityRef Source(Frame f, ProxyGroup proxies, out bool excludedCascade)
    {
        excludedCascade = false;
        // Check CascadeInstanceComponent across ALL proxies first (some spawn-frame Pool
        // payloads may omit the Cascade flag or Data.Id while still carrying the component).
        foreach (var proxy in proxies.GetProxies())
        {
            if (!proxy.Entity.IsValid) continue;
            var area = (CascadeInstanceComponent*)Components.Get<CascadeInstanceComponent>(f, proxy.Entity);
            if (area != null && BlindDamagePolicy.IsExcludedPoolCascade(area->Data.Id.Value, area->Duration.RawValue))
            {
                excludedCascade = true;
                return default;
            }
        }

        if (proxies.TryGetProxyOfType(ProxyTypeFlags.Enemy, out var enemy, out _) &&
            Components.Get<NpcAttachmentComponent>(f, enemy) != null)
            return enemy;
        if (proxies.TryGetStatsProxy(out var stats) && PrivateNpc(f, stats, out _)) return stats;

        // Some payloads carry only the device. Follow its native owner in this
        // frame, never a cached projectile ID or the nearest Darak.
        foreach (var proxy in proxies.GetProxies())
        {
            var entity = proxy.Entity;
            if (!entity.IsValid) continue;
            if ((proxy.Type & ProxyTypeFlags.Projectile) != 0)
            {
                var shot = (ProjectileComponent*)Components.Get<ProjectileComponent>(f, entity);
                if (shot != null && shot->Proxy.TryGetProxyOfType(ProxyTypeFlags.Enemy, out enemy, out _))
                    return enemy;
            }
            if ((proxy.Type & ProxyTypeFlags.Cascade) != 0)
            {
                var area = (CascadeInstanceComponent*)Components.Get<CascadeInstanceComponent>(f, entity);
                if (area != null && area->Caster.IsValid) return area->Caster;
            }

            // The tentacle's 24-byte instance shares a block type with other
            // devices. Check the native type tag before reading SpawnerRef.
            var type = (EntityInstanceDataTypeComponent*)Components.Get<EntityInstanceDataTypeComponent>(f, entity);
            if (type == null || EntityInstanceDataHelper.GetTypeFromId(type->TypeId)?.Pointer !=
                Il2CppType.Of<DamageTotemEntityInstanceData>().Pointer) continue;
            var spike = (DamageTotemEntityInstanceData*)Components.Get<EntityInstanceData128Component>(f, entity);
            if (spike != null && spike->SpawnerRef.IsValid) return spike->SpawnerRef;
        }
        return default;
    }
}
