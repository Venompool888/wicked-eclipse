using System;
using System.Runtime.CompilerServices;
using Il2CppQuantum;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static long SharedRescuePlaylist(Frame frame)
        {
            var policy = Resolve(frame);
            if (!policy.IsCoop) return 0;
            long source = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
            // No generated dungeon means the phase and statue accessors are unsafe.
            if (!CoopTrialPolicy.Supported(policy.Config, source)) return 0;
            return CoopTrialPolicy.AllowBossRescue(policy,
                (TrialPhase)InfiniteDungeonAPI.GetDungeonState(frame),
                InfiniteDungeonAPI.GetSelectedPlaylistKey(frame).Id.Value, source) ? source : 0;
        }

        private static bool IsSharedFirstRun(Frame frame) => SharedRescuePlaylist(frame) == CoopTrialPolicy.FirstPlaylist;

        private static bool TryGetEchoKnightFight(Frame frame, EntityRef hero, out CharacterMask fighters)
        {
            fighters = default;
            if (!hero.IsValid || !BossBattleAPI.IsHeroInBossBattle(frame, hero, out var battle) ||
                battle == null || battle.StrategyData.Id.Value != CoopTrialPolicy.EchoKnightBattle ||
                !BossBattleDirector.IsActiveState(battle.GetBattleState(frame))) return false;
            fighters = battle.GetEngagedCharacters(frame);
            return true;
        }

        private static bool TryGetRescueRoster(Frame frame, EntityRef hero, long source, out CharacterMask fighters)
        {
            if (source == CoopTrialPolicy.FirstPlaylist) return TryGetEchoKnightFight(frame, hero, out fighters);
            // The seven Boss Rush encounters have different directors. Select
            // candidates independently of the boss phase, then require both
            // players to be active in the same logical room.
            fighters = RuntimeCharacterDataAPI.FindAllActiveCharacters(frame);
            return source == BossRushPolicy.Playlist;
        }

        private static bool IsRescueFloor(Frame frame, long source, int completed, int floor, int requiredFloor = 0)
        {
            if (floor <= 0) return false;
            var playlist = InfiniteDungeonAPI.GetRuntimePlaylist(frame);
            var entry = floor < playlist.Count ? playlist[floor] : null;
            if (entry == null) return false;
            if (source == CoopTrialPolicy.FirstPlaylist)
                return CoopTrialPolicy.RescueFloorMatches(floor, entry.FloorData.Id.Value, requiredFloor);
            return source == BossRushPolicy.Playlist && BossRushRoomPolicy.IsRescueRoom(floor, completed,
                entry.FloorData.Id.Value, entry.Chunk.Id.Value, entry.SpawnPoint.Id.Value, requiredFloor);
        }

        private static bool TryReadRescueParticipant(Frame frame, EntityRef hero, RuntimeCharacterReference character,
            long source, out HeroState state, out int floor, int requiredFloor = 0, bool allowTeleporting = false)
        {
            state = default;
            floor = 0;
            // Trial and battle rosters can outlive a disconnected character.
            if (!character.IsValid || !hero.IsValid ||
                !RuntimeCharacterDataAPI.FindAllActiveCharacters(frame).Has(character)) return false;
            var roster = InfiniteDungeonAPI.GetPerCharacterData(frame);
            int slot = FindCharacterSlot(roster, character);
            if (slot < 0 || !roster[slot].IsInActiveRun || !TryReadHero(frame, hero, character, out state) ||
                (!allowTeleporting && TeleportAPI.IsTeleportingOrAboutToTeleport(frame, state.Player))) return false;

            // A battle membership bit alone must not count a peer who has left the room.
            floor = InfiniteDungeonAPI.GetFloorIndexForPosition(frame, character, state.Position, out bool entrance);
            return !entrance && IsRescueFloor(frame, source, roster[slot].CompletedFloors, floor, requiredFloor);
        }

        private static bool HasRescuingPeer(Frame frame, RuntimeCharacterReference target,
            CharacterMask fighters, long source, int floor)
        {
            int count = fighters.Count();
            for (int i = 0; i < count; i++)
            {
                var peer = fighters.GetCharacterRef(i);
                if (!peer.IsValid || peer == target) continue;
                var ally = RuntimeCharacterDataAPI.GetCharacterHero(frame, peer);
                if (TryReadRescueParticipant(frame, ally, peer, source, out var other, out _, floor) && other.Alive)
                    return true;
            }
            return false;
        }

        // HeroData still owns resurrection bans, the interaction trigger and the wipe.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixShouldForceRespawn(Frame __0, RuntimeCharacterReference __1, ref bool __result)
        {
            if (!_installed || !__result) return;
            try
            {
                if (__0 == null || !__1.IsValid) return;
                long source = SharedRescuePlaylist(__0);
                if (source == 0) return;
                var hero = RuntimeCharacterDataAPI.GetCharacterHero(__0, __1);
                if (_activeFallDeath.IsFailedFall(__0.Pointer, hero.Raw)) return;
                bool relocated = _activeFallDeath.IsRelocatedFall(__0.Pointer, hero.Raw);
                if (!TryGetRescueRoster(__0, hero, source, out var fighters) ||
                    !TryReadRescueParticipant(__0, hero, __1, source, out _, out int floor, allowTeleporting: relocated) ||
                    !HasRescuingPeer(__0, __1, fighters, source, floor)) return;
                __result = false;
                if (__0.IsVerified)
                    _logBuffer?.EnqueueInfo($"[coop-rescue] frame={__0.Number} hero={hero.Index} allowDowned=True floor={floor}");
            }
            catch (Exception ex) { RecordHookFailure(_rescueBreaker, ex); }
        }

        // The trial substitutes an experience check for the ordinary HP check.
        // Leave range, interrupt, channel duration and actual HP drain to the game.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixCanRescue(Frame __0, EntityRef __1, EntityRef __2, ref bool __result)
        {
            if (!_installed) return;
            try
            {
                if (__0 == null || !__1.IsValid || !__2.IsValid || __1 == __2) return;
                long source = SharedRescuePlaylist(__0);
                if (source == 0 || !TryGetRescueRoster(__0, __1, source, out var fighters)) return;
                var target = RuntimeCharacterDataAPI.GetCharacterRefOrDefault(__0, __2);
                if (!target.IsValid || !fighters.Has(target) ||
                    !TryReadRescueParticipant(__0, __2, target, source, out var downed, out int floor) ||
                    !downed.Rescuable) return;
                var actor = RuntimeCharacterDataAPI.GetCharacterRefOrDefault(__0, __1);
                if (!TryReadRescueParticipant(__0, __1, actor, source, out var rescuer, out _, floor)) return;
                __result = CoopTrialPolicy.CanPayRescueCost(rescuer.Alive, rescuer.InfiniteHealth, rescuer.HealthRaw);
            }
            catch (Exception ex) { RecordHookFailure(_rescueBreaker, ex); }
        }

        [ThreadStatic]
        private static HeroRespawnScope _activeHeroRespawn;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PrefixDirectorHeroRespawned(
            Frame __0,
            EntityRef __1,
            RespawnInfo __2,
            out HeroRespawnScope __state)
        {
            __state = HeroRespawnScope.Suspend(ref _activeHeroRespawn);
            if (!_installed) return;
            try
            {
                if (__0 == null || !__1.IsValid) return;
                _activeHeroRespawn = HeroRespawnScope.Enter(__0.Pointer, __1.Raw, (int)__2);
            }
            catch (Exception ex) { RecordHookFailure(_rescueBreaker, ex); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Exception FinalizerDirectorHeroRespawned(HeroRespawnScope __state, Exception __exception)
        {
            _activeHeroRespawn = __state;
            return __exception;
        }

        // The trial director normally clears the player on *every* respawn.
        // OnEnterDefeated also revives downed heroes after the active battle ends,
        // so identify the room here without requiring a live boss or a corpse.
        // Hooked on EndRunAndLeaveInstancedRealm (safe 176B body) instead of the 8-byte
        // OnHeroRespawned tail-jump stub, gated strictly to DirectorSystem.OnHeroRespawned.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixTrialEndRunOnRespawn(Frame __0, EntityRef __1)
        {
            if (!_installed || !_activeHeroRespawn.Active) return true;
            var breaker = _rescueBreaker;
            try
            {
                if (__0 == null || !__1.IsValid ||
                    !_activeHeroRespawn.TryMatch(__0.Pointer, __1.Raw, out int infoValue)) return true;
                var info = (RespawnInfo)infoValue;
                if (info != RespawnInfo.ResurrectedInPlace)
                {
                    breaker = _recoveryBreaker;
                    BeforeTrialRespawn(__0, __1, info);
                    return true;
                }
                // ClearPlayerData would remove the revived hero from both the Y
                // channel check and TeleportPlayersTo's active-run roster.
                long source = SharedRescuePlaylist(__0);
                if (source == 0) return true;
                var character = RuntimeCharacterDataAPI.GetCharacterRefOrDefault(__0, __1);
                if (!TryReadRescueParticipant(__0, __1, character, source, out _, out int floor)) return true;
                if (__0.IsVerified)
                    _logBuffer?.EnqueueInfo($"[coop-rescue] frame={__0.Number} hero={__1.Index} keptInRun=True floor={floor}");
                return false;
            }
            catch (Exception ex) { RecordHookFailure(breaker, ex); }
            return true;
        }
    }
}
