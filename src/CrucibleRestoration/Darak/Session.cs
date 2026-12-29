using Il2CppQuantum;

namespace DarakDualBoss;

internal static class Session
{
    private static bool Multiplayer => BattlePolicy.BuiltIn.Multiplayer;

    private static bool Excluded(RuntimeConfigUserData user) =>
        (user.InitialGameFlags & (MoonGameFlags.IsMatchmaking | MoonGameFlags.IsInstancedSession |
            MoonGameFlags.IsCrucibleSession | MoonGameFlags.IsEncounterSession |
            MoonGameFlags.IsCinematicRewatchSession | MoonGameFlags.PlayPrologue)) != 0 ||
        user.IsInInstancedRealm();

    internal static bool Prepare(Frame f)
    {
        var user = f.RuntimeConfig?.User;
        return SessionPolicy.Prepare(f.Game?.IsOffline, Multiplayer, user != null && Excluded(user));
    }

    internal static bool CanTransform(Frame f)
    {
        var user = f.RuntimeConfig?.User;
        return user != null && SessionPolicy.CanTransform(f.Game?.IsOffline, Multiplayer, Excluded(user),
            f.ActivePlayerCount, f.PlayerConnectedCount);
    }

    internal static string Describe(Frame f)
    {
        var user = f?.RuntimeConfig?.User;
        return $"offline={f?.Game?.IsOffline} mp={Multiplayer} flags={user?.InitialGameFlags} " +
            $"instanced={user?.IsInInstancedRealm()} active={f?.ActivePlayerCount} conn={f?.PlayerConnectedCount}";
    }
}
