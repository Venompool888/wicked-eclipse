using System;
using Il2CppQuantum;

namespace DarakDualBoss;

internal static unsafe partial class Encounter
{
    internal static bool CanFight(Frame f, EntityRef hero, RuntimeCharacterReference character)
    {
        if (!hero.IsValid || !Components.Alive(f, hero) || !f.TryGetPlayerRef(hero, out var player) ||
            !player.IsValid || f.GetPlayerHero(player) != hero || TeleportAPI.IsTeleportingOrAboutToTeleport(f, player))
            return false;
        var state = (HeroComponent*)Components.Get<HeroComponent>(f, hero);
        return state != null && state->CharacterReference == character && !state->IsRespawning &&
            !state->IsBeingResurrected;
    }

    // The native body can die or lose its target first. Don't depend on a
    // camera, a locally controlled hero, or the order of character references.
    private static EntityRef TryRecoverTarget(Frame f, EntityRef fighter, EntityRef body, EntityRef head, bool search = true)
    {
        try { return RecoverTarget(f, fighter, body, head, search); }
        catch (Exception error) { DarakMod.Report("retarget", error); return default; }
    }

    // An action request can change native aggro during this same tick. Do not
    // aim a second effect at a different, unvalidated entity or an old lock.
    internal static TransformComponent* AimTarget(Frame f, EntityRef approved, EntityRef current) =>
        approved.IsValid && approved == current && Components.Alive(f, approved)
            ? (TransformComponent*)Components.Get<TransformComponent>(f, approved) : null;

    private static bool TryCandidate(Frame f, EntityRef fighter, bool isBody, long x, long z,
        EntityRef candidate, RuntimeCharacterReference character, bool known, out long squared)
    {
        squared = -1;
        if (!CanFight(f, candidate, character)) return false;
        var dest = (TransformComponent*)Components.Get<TransformComponent>(f, candidate);
        if (dest == null) return false;
        squared = EncounterPolicy.TargetDistanceSquared(x, z, dest->RawPosition.X.RawValue, dest->RawPosition.Z.RawValue);
        if (squared < 0) return false;
        // The trial can publish its roster after the native target. Only an
        // existing lock from this pair may bridge that gap. A published battle
        // always takes precedence, including an inactive or unrelated one.
        if (!BossBattleAPI.IsHeroInBossBattle(f, candidate, out var battle)) return known;
        return battle != null && BossBattleDirector.IsActiveState(battle.GetBattleState(f)) &&
            battle.GetEngagedCharacters(f).Has(character) &&
            TryPair(f, battle, out var main, out var second) && fighter == (isBody ? main : second);
    }

    internal static EntityRef RecoverTarget(Frame f, EntityRef fighter, EntityRef body, EntityRef head, bool search = true)
    {
        var ai = Components.Ai(f, fighter, EcsAccess.Read);
        if (ai == null) return default;
        var current = ai->AttackTargetRef;
        if (!search && !current.IsValid) return default;
        var source = (TransformComponent*)Components.Get<TransformComponent>(f, fighter);
        if (source == null) return default;
        var origin = source->RawPosition;
        long x = origin.X.RawValue, z = origin.Z.RawValue;
        var roster = RuntimeCharacterDataAPI.FindAllActiveCharacters(f);
        if (Components.Alive(f, current))
        {
            var hero = (HeroComponent*)Components.Get<HeroComponent>(f, current);
            if (hero == null) return current; // preserve native non-player aggro
            var owner = hero->CharacterReference;
            if (owner.IsValid && roster.Has(owner) && RuntimeCharacterDataAPI.GetCharacterHero(f, owner) == current &&
                TryCandidate(f, fighter, fighter == body, x, z, current, owner, true, out _)) return current;
        }
        var other = fighter == body ? head : body;
        var partner = Components.Alive(f, other) ? Components.Ai(f, other, EcsAccess.Read) : null;
        var sharedTarget = partner == null ? default : partner->AttackTargetRef;
        EntityRef best = default;
        long nearest = 0;
        int count = roster.Count();
        for (int i = 0; i < count; i++)
        {
            var character = roster.GetCharacterRef(i);
            if (!character.IsValid) continue;
            var candidate = RuntimeCharacterDataAPI.GetCharacterHero(f, character);
            if (candidate == current || !TryCandidate(f, fighter, fighter == body, x, z,
                candidate, character, candidate == sharedTarget, out long squared)) continue;
            if (EncounterPolicy.PreferTarget(candidate.Raw, squared, best.Raw, nearest))
                (best, nearest) = (candidate, squared);
        }
        if (current == best) return best;
        ai = Components.Ai(f, fighter, EcsAccess.Write);
        if (ai == null) return default;
        if (best.IsValid) ai->SetAttackTarget(f, best);
        else ai->UnsetAttackTarget(f);
        if (DarakMod.Diagnostics && f.IsVerified)
            DarakMod.LogDiag($"[Darak/target] frame={f.Number} who={(fighter == body ? "body" : "head")} old={current.Raw} new={best.Raw} distSq={nearest}");
        return best;
    }
}
