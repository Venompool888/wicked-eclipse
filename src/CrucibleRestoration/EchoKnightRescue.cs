using System;
using System.Runtime.CompilerServices;
using Il2CppQuantum;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static bool IsSharedFirstRun(Frame frame)
        {
            var policy = Resolve(frame);
            if (!policy.IsCoop) return false;
            long source = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
            // No generated dungeon means the phase and statue accessors are unsafe.
            return source == CoopTrialPolicy.FirstPlaylist && CoopTrialPolicy.AllowBossRescue(policy,
                (TrialPhase)InfiniteDungeonAPI.GetDungeonState(frame),
                InfiniteDungeonAPI.GetSelectedPlaylistKey(frame).Id.Value, source);
        }

        private static bool TryGetEchoKnightFight(Frame frame, EntityRef hero, out CharacterMask fighters)
        {
            fighters = default;
            if (!hero.IsValid || !BossBattleAPI.IsHeroInBossBattle(frame, hero, out var battle) ||
                battle == null || battle.StrategyData.Id.Value != CoopTrialPolicy.EchoKnightBattle ||
                !BossBattleDirector.IsActiveState(battle.GetBattleState(frame))) return false;
            fighters = battle.GetEngagedCharacters(frame);
            return true;
        }

        private static bool IsEchoKnightFloor(Frame frame, int floor, int requiredFloor = 0)
        {
            if (floor <= 0) return false;
            var playlist = InfiniteDungeonAPI.GetRuntimePlaylist(frame);
            return floor < playlist.Count && CoopTrialPolicy.RescueFloorMatches(floor,
                playlist[floor]?.FloorData.Id.Value ?? 0, requiredFloor);
        }

        private static bool TryReadEchoKnightParticipant(Frame frame, EntityRef hero, RuntimeCharacterReference character,
            out HeroState state, int requiredFloor = 0)
        {
            state = default;
            // Trial and battle rosters can outlive a disconnected character.
            if (!character.IsValid || !hero.IsValid ||
                !RuntimeCharacterDataAPI.FindAllActiveCharacters(frame).Has(character)) return false;
            var roster = InfiniteDungeonAPI.GetPerCharacterData(frame);
            int slot = FindCharacterSlot(roster, character);
            if (slot < 0 || !roster[slot].IsInActiveRun || !TryReadHero(frame, hero, character, out state) ||
                TeleportAPI.IsTeleportingOrAboutToTeleport(frame, state.Player)) return false;

            // A battle membership bit alone must not count a peer who has left the room.
            int floor = InfiniteDungeonAPI.GetFloorIndexForPosition(frame, character, state.Position, out bool entrance);
            return !entrance && IsEchoKnightFloor(frame, floor, requiredFloor);
        }

        private static bool HasRescuingPeer(Frame frame, RuntimeCharacterReference target,
            CharacterMask fighters, int requiredFloor = 0)
        {
            int count = fighters.Count();
            for (int i = 0; i < count; i++)
            {
                var peer = fighters.GetCharacterRef(i);
                if (!peer.IsValid || peer == target) continue;
                var ally = RuntimeCharacterDataAPI.GetCharacterHero(frame, peer);
                if (TryReadEchoKnightParticipant(frame, ally, peer, out var other, requiredFloor) && other.Alive)
                    return true;
            }
            return false;
        }

        // HeroData still owns resurrection bans, the interaction trigger and the wipe.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixShouldForceRespawn(Frame __0, RuntimeCharacterReference __1, ref bool __result)
        {
            if (!_installed || !__result || __0 == null || !__1.IsValid) return;
            try
            {
                if (!IsSharedFirstRun(__0)) return;
                var hero = RuntimeCharacterDataAPI.GetCharacterHero(__0, __1);
                if (!TryGetEchoKnightFight(__0, hero, out var fighters) ||
                    !TryReadEchoKnightParticipant(__0, hero, __1, out _)) return;

                if (!HasRescuingPeer(__0, __1, fighters)) return;
                __result = false;
                if (__0.IsVerified)
                    _logBuffer?.EnqueueInfo($"[coop-rescue] frame={__0.Number} hero={hero.Index} allowDowned=True");
            }
            catch (Exception ex) { RecordHookFailure(_rescueBreaker, ex); }
        }

        // The trial substitutes an experience check for the ordinary HP check.
        // Leave range, interrupt, channel duration and actual HP drain to the game.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixCanRescue(Frame __0, EntityRef __1, EntityRef __2, ref bool __result)
        {
            if (!_installed || __0 == null || !__1.IsValid || !__2.IsValid || __1 == __2) return;
            try
            {
                if (!IsSharedFirstRun(__0) || !TryGetEchoKnightFight(__0, __1, out var fighters)) return;
                var target = RuntimeCharacterDataAPI.GetCharacterRefOrDefault(__0, __2);
                if (!target.IsValid || !fighters.Has(target) ||
                    !TryReadEchoKnightParticipant(__0, __2, target, out var downed) || !downed.Rescuable) return;
                var actor = RuntimeCharacterDataAPI.GetCharacterRefOrDefault(__0, __1);
                if (!TryReadEchoKnightParticipant(__0, __1, actor, out var rescuer)) return;
                __result = CoopTrialPolicy.CanPayRescueCost(rescuer.Alive, rescuer.InfiniteHealth, rescuer.HealthRaw);
            }
            catch (Exception ex) { RecordHookFailure(_rescueBreaker, ex); }
        }

        // The trial director normally clears the player on *every* respawn.
        // OnEnterDefeated also revives downed heroes after the active battle ends,
        // so identify the room here without requiring a live boss or a corpse.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixTrialHeroRespawned(Frame __0, EntityRef __1, RespawnInfo __2)
        {
            if (!_installed || __0 == null || !__1.IsValid) return true;
            if (__2 != RespawnInfo.ResurrectedInPlace)
            {
                try { BeforeTrialRespawn(__0, __1, __2); }
                catch (Exception ex) { RecordHookFailure(_recoveryBreaker, ex); }
                return true;
            }
            try
            {
                if (!IsSharedFirstRun(__0)) return true;
                var character = RuntimeCharacterDataAPI.GetCharacterRefOrDefault(__0, __1);
                if (!TryReadEchoKnightParticipant(__0, __1, character, out _)) return true;
                if (__0.IsVerified)
                    _logBuffer?.EnqueueInfo($"[coop-rescue] frame={__0.Number} hero={__1.Index} keptInRun=True");
                return false;
            }
            catch (Exception ex) { RecordHookFailure(_rescueBreaker, ex); }
            return true;
        }
    }
}
