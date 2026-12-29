using System;
using Il2CppQuantum;
using Il2CppQuantum.Collections;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static int FindCharacterSlot(QList<InfiniteDungeonPerCharacterData> characters, RuntimeCharacterReference character)
        {
            int count = characters.Count;
            for (int i = 0; i < count; i++)
                if (characters[i].Character == character) return i;
            return -1;
        }

        internal static bool CanTransferParty(Frame frame, EntityRef initiator, long source)
        {
            var roster = InfiniteDungeonAPI.GetPerCharacterData(frame);
            var active = RuntimeCharacterDataAPI.FindAllActiveCharacters(frame);
            int count = active.Count();
            bool rush = source == BossRushPolicy.Playlist;
            if (rush && (!initiator.IsValid || count <= 0 || count != frame.ActivePlayerCount)) return false;
            bool foundInitiator = false;
            for (int i = 0; i < count; i++)
            {
                var peer = active.GetCharacterRef(i);
                int slot = peer.IsValid ? FindCharacterSlot(roster, peer) : -1;
                if (slot < 0)
                {
                    if (rush) return false;
                    continue;
                }
                var hero = RuntimeCharacterDataAPI.GetCharacterHero(frame, peer);
                bool self = hero == initiator;
                if (self && !rush) continue;
                bool participating = roster[slot].IsInActiveRun;
                if (!participating && !self) continue;
                if (!hero.IsValid || !frame.TryGetPlayerRef(hero, out var player) || !player.IsValid)
                {
                    if (rush) return false;
                    continue;
                }
                if (rush && frame.GetPlayerHero(player) != hero) return false;
                if (self) foundInitiator = true;
                else if (!CoopReentryPolicy.CanBeginFloorChange(participating,
                    TeleportAPI.IsTeleportingOrAboutToTeleport(frame, player))) return false;
            }
            return !rush || foundInitiator;
        }

        internal static ReentryDecision FindReturnAnchor(Frame frame, RuntimeCharacterReference character,
            QList<InfiniteDungeonPerCharacterData> roster, int death, long source, out ReentryMember anchor,
            out bool changingFloor)
        {
            anchor = default;
            changingFloor = false;
            var active = RuntimeCharacterDataAPI.FindAllActiveCharacters(frame);
            int count = active.Count();
            if (count != frame.ActivePlayerCount) return ReentryDecision.Transition;
            Span<ReentryMember> members = count <= 16 ? stackalloc ReentryMember[count] : new ReentryMember[count];
            members.Clear();
            bool foundSelf = false;
            for (int i = 0; i < count; i++)
            {
                var peer = active.GetCharacterRef(i);
                if (peer == character) { foundSelf = true; continue; }
                int peerSlot = peer.IsValid ? FindCharacterSlot(roster, peer) : -1;
                if (peerSlot < 0)
                {
                    // A missing progress record can conceal the teammate
                    // already leaving this visit to the shared arena.
                    if (source == BossRushPolicy.Playlist) return ReentryDecision.Transition;
                    continue;
                }
                var progress = roster[peerSlot];
                if (!progress.IsInActiveRun) continue;
                var peerHero = RuntimeCharacterDataAPI.GetCharacterHero(frame, peer);
                if (!TryReadHero(frame, peerHero, peer, out var other)) return ReentryDecision.Unavailable;
                if (!other.Alive) continue;
                int index = InfiniteDungeonAPI.GetFloorIndexForPosition(frame, peer, other.Position, out bool entrance);
                bool moving = entrance || TeleportAPI.IsTeleportingOrAboutToTeleport(frame, other.Player);
                if (!moving && IsChangingFloor(frame, peerHero)) changingFloor = true;
                members[i] = new ReentryMember(peer.Raw, true, true, moving, index, progress.CompletedFloors, progress.FloorStartedFlag);
            }

            if (!foundSelf) return ReentryDecision.Transition;
            return CoopReentryPolicy.FindSurvivor(character.Raw, Math.Max(1, death), members, out anchor);
        }
    }
}
