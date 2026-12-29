namespace DarakDualBoss;

internal static class BlindDamagePolicy
{
    internal static ulong Victim(bool takenOrBlocked, long healthLost, ulong hit, ulong resolvedHit)
    {
        if (!takenOrBlocked || healthLost <= 0 || (hit != 0 && resolvedHit != 0 && hit != resolvedHit)) return 0;
        return resolvedHit != 0 ? resolvedHit : hit;
    }

    internal const long PoolCascadeDuration = 162726L;

    // Exclude residual poison puddle DoT ticks from granting Head->Body relay cues.
    // Ring eruptions, Orb projectiles, TentaclePopup spikes, and direct melee still relay.
    // Also catch spawn-frame Pool cascades where Data.Id may still be 0 by matching configured duration.
    internal static bool IsExcludedCascade(long cascadeDataId) =>
        cascadeDataId is SessionPolicy.Pool or SessionPolicy.SludgeCascade;

    internal static bool IsExcludedPoolCascade(long cascadeDataId, long duration) =>
        IsExcludedCascade(cascadeDataId) || (cascadeDataId == 0 && duration == PoolCascadeDuration);

    // A living body can still find players after losing its partner. A delayed
    // head attack cannot relay after death or across two different pairs.
    internal static bool CanSense(bool fromHead, ulong source, ulong body, ulong partner, bool bodyAlive, bool headAlive) =>
        bodyAlive && body != 0 && partner != 0 && partner != body &&
        (fromHead ? headAlive && source == partner : source == body);

    // When the blind lower body takes direct damage from a player hero, it can sense
    // where the attacker struck from (works both while paired and in solo frenzy).
    internal static bool CanSenseHurt(bool isBody, bool bodyAlive, ulong body, ulong partner, ulong attackerHero) =>
        isBody && bodyAlive && body != 0 && partner != 0 && attackerHero != 0 && attackerHero != body;
}
