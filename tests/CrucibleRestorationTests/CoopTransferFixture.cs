// The production roster scans run against the same frame and teleport flags
// as the combat-target tests. Only engine storage and hero reads are replaced.
using System.Collections.Generic;
using Il2CppQuantum;
using Il2CppQuantum.Collections;

namespace Il2CppQuantum.Collections
{
    internal sealed class QList<T> : List<T> { }
}

namespace Il2CppQuantum
{
    internal readonly record struct InfiniteDungeonPerCharacterData(
        RuntimeCharacterReference Character, bool IsInActiveRun, int CompletedFloors, bool FloorStartedFlag);

    internal partial class Frame
    {
        public int ActivePlayerCount = 3;
        public int MissingPlayer, MismatchedPlayer, HoldingExit;
        public readonly QList<InfiniteDungeonPerCharacterData> Roster = new();
    }

    internal static partial class InfiniteDungeonAPI
    {
        public static QList<InfiniteDungeonPerCharacterData> GetPerCharacterData(Frame f) => f.Roster;
        public static int GetFloorIndexForPosition(Frame f, RuntimeCharacterReference peer, int floor, out bool lobby)
        {
            lobby = floor == 0;
            return floor;
        }
    }
}

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private readonly record struct HeroState(PlayerRef Player, bool Alive, int Position);
        private static bool TryReadHero(Frame f, EntityRef hero, RuntimeCharacterReference peer, out HeroState state)
        {
            state = default;
            if (!hero.IsValid || !f.TryGetPlayerRef(hero, out var player) || f.GetPlayerHero(player) != hero) return false;
            state = new(player, f.Actors[peer.Raw].Alive, f.Actors[peer.Raw].Battle);
            return true;
        }

        private static bool IsChangingFloor(Frame f, EntityRef hero) => (int)hero.Raw == f.HoldingExit;
    }
}
