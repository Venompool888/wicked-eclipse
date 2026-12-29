using System;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static int _heroComponentIndex = -1;
        private static int _healthComponentIndex = -1;
        private static int _transformComponentIndex = -1;

        private readonly record struct HeroState(PlayerRef Player, bool Alive, long RespawnTicks,
            FPVector3 LastDeath, FPVector3 Position, bool Rescuable = false, bool InfiniteHealth = false, long HealthRaw = 0);

        // All references and indices are local to the current simulation callback.
        private readonly record struct ReentryTarget(PlayerRef Player, int Slot, int Floor, bool Started,
            InfiniteDungeonGeneratedPlaylistEntry Entry, WorldSpawnPointData Spawn,
            InfiniteDungeonBasePlaylistRuleDirector Director, bool FirstArrival, bool RestoreBoons);

        private static bool ComponentSizeMatches(IntPtr klass, int expectedSize)
        {
            uint alignment = 0;
            return klass != IntPtr.Zero && IL2CPP.il2cpp_class_is_valuetype(klass) &&
                IL2CPP.il2cpp_class_value_size(klass, ref alignment) == expectedSize;
        }

        private static bool TryReadHero(Frame frame, EntityRef entity, RuntimeCharacterReference character,
            out HeroState state)
        {
            state = default;
            if (!entity.IsValid || !frame.TryGetPlayerRef(entity, out var player) || !player.IsValid ||
                frame.GetPlayerHero(player) != entity) return false;

            ulong* blocks = stackalloc ulong[8];
            if (!TryGetComponentSetBlocks(frame, entity, blocks)) return false;
            int heroIndex = ResolveComponentIndex<HeroComponent>(ref _heroComponentIndex);
            int healthIndex = ResolveComponentIndex<HealthComponent>(ref _healthComponentIndex);
            int transformIndex = ResolveComponentIndex<TransformComponent>(ref _transformComponentIndex);
            if (!IsComponentBitSet(blocks, heroIndex) || !IsComponentBitSet(blocks, healthIndex) ||
                !IsComponentBitSet(blocks, transformIndex)) return false;

            IntPtr healthClass = Il2CppClassPointerStore<HealthComponent>.NativeClassPtr;
            if (healthClass == IntPtr.Zero || !IL2CPP.il2cpp_class_is_valuetype(healthClass) ||
                !ComponentSizeMatches(Il2CppClassPointerStore<HeroComponent>.NativeClassPtr, sizeof(HeroComponent)) ||
                !ComponentSizeMatches(Il2CppClassPointerStore<TransformComponent>.NativeClassPtr, sizeof(TransformComponent))) return false;
            var hero = (HeroComponent*)frame.GetPointer(entity, heroIndex, EcsAccess.Read);
            var transform = (TransformComponent*)frame.GetPointer(entity, transformIndex, EcsAccess.Read);
            void* healthPtr = frame.GetPointer(entity, healthIndex, EcsAccess.Read);
            if (hero == null || hero->CharacterReference != character || transform == null || healthPtr == null)
                return false;

            // The generated HealthComponent is an IL2CPP value-type wrapper, unlike
            // HeroComponent. Box a read-only copy so the native IsDead rule is used.
            IntPtr boxed = IL2CPP.il2cpp_value_box(healthClass, (IntPtr)healthPtr);
            if (boxed == IntPtr.Zero) return false;
            var health = new HealthComponent(boxed);
            bool dead = health.IsDead;
            state = new HeroState(player, !dead && !hero->IsRespawning && !hero->IsBeingResurrected,
                health.LastSpawnTime.Ticks, hero->LastDeathPosition, transform->Position,
                dead && hero->CanBeResurrected, health.IsInfinite(), health.Amount.RawValue);
            return true;
        }

        // A teammate can still be holding the exit button before a teleport
        // entity exists. A cleared room by itself is safe while people loot.
        private static bool IsChangingFloor(Frame frame, EntityRef hero)
        {
            ulong* blocks = stackalloc ulong[8];
            int index = ResolveComponentIndex<ActionComponent>(ref _actionComponentIndex);
            if (!TryGetComponentSetBlocks(frame, hero, blocks) || !IsComponentBitSet(blocks, index) ||
                !ComponentSizeMatches(Il2CppClassPointerStore<ActionComponent>.NativeClassPtr, sizeof(ActionComponent)))
                return true;
            var actions = (ActionComponent*)frame.GetPointer(hero, index, EcsAccess.Read);
            return actions == null ||
                actions->GetData(frame, ActionComponent.ActionLayer)?.TryCast<CrucibleTeleportActionData>() != null ||
                actions->GetData(frame, ActionComponent.BaseLayer)?.TryCast<CrucibleTeleportActionData>() != null;
        }

        // Cover the reverse ordering as well. The game rejects a second teleport
        // for the same player, so don't start a group exit mid-return.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixBeginFloorChange(Frame __0, EntityRef __1, ref bool __result)
        {
            if (!_installed || __0 == null || (!_config.AllowCoopReentry && !BossRushPolicy.Enabled(_config))) return true;
            bool rush = false;
            try
            {
                var policy = Resolve(__0);
                if (!policy.IsCoop) return true;
                long source = InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value;
                if (!CoopTrialPolicy.Supported(policy.Config, source)) return true;
                if (!CoopReentryPolicy.Enabled(policy, (TrialPhase)InfiniteDungeonAPI.GetDungeonState(__0),
                        InfiniteDungeonAPI.GetSelectedPlaylistKey(__0).Id.Value, source) && !IsBossRush(__0)) return true;
                rush = source == BossRushPolicy.Playlist;
                if (CanTransferParty(__0, __1, source)) return true;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_poolBreaker, ex);
                if (!rush) return true;
            }
            __result = false;
            return false;
        }

        private static ReentryDecision ResolveReentry(Frame frame, EntityRef hero, RuntimeCharacterReference character,
            PolicyDecision policy, out ReentryTarget target, bool fromDive = false)
        {
            target = default;
            var phase = (TrialPhase)InfiniteDungeonAPI.GetDungeonState(frame);
            long key = InfiniteDungeonAPI.GetSelectedPlaylistKey(frame).Id.Value;
            long source = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
            bool allowRespawn = CoopReentryPolicy.Enabled(policy, phase, key, source);
            bool lockedGroup = phase == TrialPhase.Locked &&
                CoopTrialPolicy.UseFirstRoomGroup(policy, source, frame.ActivePlayerCount) &&
                CoopTrialPolicy.Matches(policy.Config, key, source);
            // A queued first dive can outlive the open phase. Even if returns
            // are disabled, a respawn must not be admitted as a new entrant.
            if (!allowRespawn && !lockedGroup) return ReentryDecision.Native;

            // At the rim wait for a stable destination. A dive already in flight
            // uses EnterFirstRoom's roster even before the clock is initialized.
            bool joinAtRim = lockedGroup && !fromDive;
            ulong run = InfiniteDungeonAPI.GetRunId(frame);
            long start = InfiniteDungeonAPI.GetRunStartTime(frame).RawValue;
            if (run == 0 || start <= 0) return joinAtRim ? ReentryDecision.Transition : ReentryDecision.Native;
            if (!character.IsValid) return ReentryDecision.Unavailable;
            if (!TryReadHero(frame, hero, character, out var self)) return ReentryDecision.Unavailable;
            int death = 0;
            if (CoopReentryPolicy.RespawnedDuringRun(run, start, frame.DeltaTime.RawValue,
                    frame.FramesSinceStart, frame.UpdateRate, TimeAPI.GetCurrentRealTime(frame).Ticks, self.RespawnTicks))
            {
                int index = InfiniteDungeonAPI.GetFloorIndexForPosition(frame, character, self.LastDeath, out bool atrium);
                if (!atrium && index > 0) death = index;
            }
            var plan = CoopReentryPolicy.PlanJoin(allowRespawn, joinAtRim, death > 0);
            if (plan != ReentryDecision.Return) return plan;
            if (!self.Alive || TeleportAPI.IsTeleportingOrAboutToTeleport(frame, self.Player))
                return ReentryDecision.Transition;

            var roster = InfiniteDungeonAPI.GetPerCharacterData(frame);
            int slot = FindCharacterSlot(roster, character);
            if (slot < 0) return ReentryDecision.Unavailable;
            if (roster[slot].IsInActiveRun) return ReentryDecision.Transition;

            var decision = FindReturnAnchor(frame, character, roster, death, source, out var anchor,
                out bool changingFloor);
            if (decision != ReentryDecision.Return) return decision;
            if (death == 0 && anchor.Floor != 1) return ReentryDecision.Transition;
            if (!CoopReentryPolicy.CanReenterFloor(source, anchor.Floor)) return ReentryDecision.Unavailable;

            var playlist = InfiniteDungeonAPI.GetRuntimePlaylist(frame);
            if (anchor.Floor >= playlist.Count) return ReentryDecision.MissingDestination;
            var entry = playlist[anchor.Floor];
            if (entry == null || CoopTrialPolicy.CheckDestination(anchor.Floor, entry.FloorData.Id.Value,
                entry.Chunk.Id.Value, entry.SpawnPoint.Id.Value) != TrialCheck.Proceed)
                return ReentryDecision.MissingDestination;
            if (source == BossRushPolicy.Playlist && !BossRushPolicy.ValidDestination(
                anchor.Floor, entry.FloorData.Id.Value, entry.Chunk.Id.Value, entry.SpawnPoint.Id.Value))
                return ReentryDecision.MissingDestination;
            var node = StreamingAPI.FindStreamingNode(frame, entry.Chunk.Id);
            bool chunkIntegrated = node != null && StreamingAPI.IsIntegrated(frame, node);
            ReentryDecision landing;
            if (source == BossRushPolicy.Playlist)
            {
                var bossBucket = StreamingAPI.FindStreamingNode(frame, (AssetGuid)BossRushPolicy.BossBucket);
                StreamingNodeStateSnapshot bucketState = default;
                bool hasBucketState = bossBucket != null &&
                    bossBucket.Kind == StreamingNodeKind.Bucket &&
                    bossBucket.Parent?.Id.Value == BossRushPolicy.BossChunk &&
                    StreamingPayloadBridge.TryReadNodeState(frame, bossBucket, out bucketState);
                landing = hasBucketState
                    ? CoopReentryPolicy.CheckBossRushLanding(
                        changingFloor,
                        chunkIntegrated,
                        anchor.Floor,
                        bucketState.IntegratedNuggetGuid,
                        bucketState.IsActiveAndStable,
                        bucketState.IsBusy)
                    : ReentryDecision.Transition;
            }
            else
            {
                landing = CoopReentryPolicy.CheckLanding(changingFloor, chunkIntegrated);
            }
            if (landing != ReentryDecision.Return) return landing;
            var spawn = frame.Context.ResourceManager?.GetAsset(entry.SpawnPoint.Id)?.TryCast<WorldSpawnPointData>();
            // Repeated room assets are disambiguated using the survivor's progress,
            // not the returning hero's cleared progress or the pool's lobby target.
            var survivor = new RuntimeCharacterReference { Raw = anchor.Character };
            if (spawn == null || InfiniteDungeonAPI.GetFloorIndexForPosition(frame, survivor, spawn.Position,
                    out bool lobby) != anchor.Floor || lobby)
                return ReentryDecision.MissingDestination;
            var director = InfiniteDungeonAPI.GetActiveRunPlaylistRuleDirector(frame);
            bool hasShop = (roster[slot].CurrentShop?.Ptr.Offset ?? 0) != 0;
            if (director == null || !director.IsDirectorActive(frame) ||
                !CoopReentryPolicy.HasRequiredShop(source, death > 0, hasShop))
                return ReentryDecision.Unavailable;
            bool restoreBoons = death > 0 && CoopReentryPolicy.UsesBoonShop(source);
            target = new ReentryTarget(self.Player, slot, anchor.Floor, anchor.Started, entry, spawn, director,
                death == 0, restoreBoons);
            return ReentryDecision.Return;
        }

        // The normal dive reaches its trigger about three seconds later, below
        // the pool. A rejected transfer there strands the actor underground.
        // For returns, consume the interaction at the rim even on a failed check.
        private static bool HandlePoolReturn(Frame frame, EntityRef hero, PolicyDecision policy)
        {
            var character = RuntimeCharacterDataAPI.GetCharacterRefOrDefault(frame, hero);
            var decision = ResolveReentry(frame, hero, character, policy, out var target);
            var action = CoopReentryPolicy.PlanInteraction(decision, frame.IsVerified);
            if (action == PoolAction.Native) return false;
            if (action == PoolAction.Teleport)
            {
                _logBuffer?.EnqueueInfo($"[coop-entry] frame={frame.Number} hero={hero.Index} index={target.Floor} " +
                    $"floor={target.Entry.FloorData.Id.Value} chunk={target.Entry.Chunk.Id.Value} " +
                    $"spawn={target.Entry.SpawnPoint.Id.Value} decision=Proceed");
                decision = ReturnToSurvivor(frame, hero, character, target);
                if (target.FirstArrival)
                {
                    LogArrival(frame, hero, OpenEntryAction.Join, target.Entry, decision == ReentryDecision.Return);
                    return true;
                }
            }
            if (frame.IsVerified) LogReentry(frame, hero, target.Floor > 0 ? target.Floor : -1, decision);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixReenterCrucible(InfiniteDungeonDirector __instance, Frame __0,
            EntityRef __1, RuntimeCharacterReference __2)
        {
            if (!_installed || __0 == null || !_config.AllowMultiplayer) return true;
            bool inCoop = false;
            bool second = false;
            bool verifiedBelowPool = false;
            try
            {
                var policy = Resolve(__0);
                if (!policy.IsCoop) return true;
                inCoop = true;
                verifiedBelowPool = __0.IsVerified;
                long source = InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value;
                if (!CoopTrialPolicy.Supported(policy.Config, source)) return true;
                second = source == BossRushPolicy.Playlist;
                if (CoopTrialPolicy.SkipPredictedPoolTrigger(policy, __0.IsVerified, source)) return false;
                long key = InfiniteDungeonAPI.GetSelectedPlaylistKey(__0).Id.Value;
                if (!CoopTrialPolicy.Matches(policy.Config, key, source))
                {
                    if (verifiedBelowPool) TryRecoverBelowPool(__0, __1, __2, second, "playlist-mismatch");
                    LogReentry(__0, __1, -1, ReentryDecision.Unavailable);
                    return false;
                }
                bool firstGroup = CoopTrialPolicy.UseFirstRoomGroup(policy, source, __0.ActivePlayerCount);
                if (!policy.Config.AllowCoopReentry && !second && !firstGroup) return true;
                if (CheckPoolState(__0) != TrialCheck.Proceed || !__2.IsValid ||
                    RuntimeCharacterDataAPI.GetCharacterRefOrDefault(__0, __1) != __2 ||
                    (second && !RushGenerated(__0)))
                {
                    if (verifiedBelowPool) TryRecoverBelowPool(__0, __1, __2, second, "pool-state");
                    LogReentry(__0, __1, -1, ReentryDecision.Transition);
                    return false;
                }
                var decision = ResolveReentry(__0, __1, __2, policy, out var target, fromDive: true);
                if (decision == ReentryDecision.Native)
                {
                    if (!firstGroup)
                    {
                        if (!second || CanStartBossRushFromPool(__0)) return true;
                        if (verifiedBelowPool) TryRecoverBelowPool(__0, __1, __2, bossRush: true, "rush-pool-blocked");
                        LogReentry(__0, __1, -1, ReentryDecision.Unavailable);
                        return false;
                    }
                    // The leader can land and lock the room during a teammate's dive.
                    EnterFirstRoom(__instance, __0, __1, __2, (TrialPhase)InfiniteDungeonAPI.GetDungeonState(__0), second);
                    return false;
                }
                if (decision == ReentryDecision.Return)
                    decision = ReturnToSurvivor(__0, __1, __2, target);
                if (decision != ReentryDecision.Return && verifiedBelowPool)
                    TryRecoverBelowPool(__0, __1, __2, second, decision.ToString());
                LogReentry(__0, __1, target.Floor > 0 ? target.Floor : -1, decision);
            }
            catch (Exception ex)
            {
                RecordHookFailure(_poolBreaker, ex);
                if (inCoop && verifiedBelowPool) TryRecoverBelowPool(__0, __1, __2, second, "exception");
            }
            // Never fall through to StartRunForCharacter after a rejected or partial return.
            return false;
        }

        private static void TryRecoverBelowPool(Frame frame, EntityRef hero, RuntimeCharacterReference character,
            bool bossRush, string reason)
        {
            try
            {
                if (frame == null || !frame.IsVerified || !hero.IsValid || !character.IsValid) return;
                if (!TryReadHero(frame, hero, character, out var self)) return;
                RecoverBelowPool(frame, hero, character, self, bossRush, reason);
            }
            catch (Exception ex) { RecordHookFailure(_poolBreaker, ex); }
        }

        // StartRunForCharacter guards RunStarted and UpdateStreaming, but calls
        // ForceReIntegrateNodeRecursively and OnCerimCryptFloorStarted for every
        // entrant. Use the verified roster, including heroes still in transit.
        private static void EnterFirstRoom(InfiniteDungeonDirector director, Frame frame, EntityRef hero,
            RuntimeCharacterReference character, TrialPhase phase, bool bossRush)
        {
            var roster = InfiniteDungeonAPI.GetPerCharacterData(frame);
            int slot = FindCharacterSlot(roster, character);
            if (slot < 0 || !TryReadHero(frame, hero, character, out var self) || !self.Alive)
            {
                TryRecoverBelowPool(frame, hero, character, bossRush, slot < 0 ? "missing-slot" : "unavailable");
                LogReentry(frame, hero, 1, ReentryDecision.Unavailable);
                return;
            }
            var active = RuntimeCharacterDataAPI.FindAllActiveCharacters(frame);
            int count = active.Count();
            if (count != frame.ActivePlayerCount || !active.Has(character))
            {
                RecoverBelowPool(frame, hero, character, self, bossRush, "roster");
                LogReentry(frame, hero, 1, ReentryDecision.Transition);
                return;
            }
            var group = new OpenEntryRoster();
            for (int i = 0; i < count; i++)
            {
                var peer = active.GetCharacterRef(i);
                int index = FindCharacterSlot(roster, peer);
                if (!peer.IsValid || index < 0)
                {
                    RecoverBelowPool(frame, hero, character, self, bossRush, "peer");
                    LogReentry(frame, hero, 1, ReentryDecision.Transition);
                    return;
                }
                var member = roster[index];
                bool alive = true, changingFloor = false;
                if (index != slot && member.IsInActiveRun && member.CompletedFloors == 0)
                {
                    var peerHero = RuntimeCharacterDataAPI.GetCharacterHero(frame, peer);
                    if (!TryReadHero(frame, peerHero, peer, out var other))
                    {
                        RecoverBelowPool(frame, hero, character, self, bossRush, "peer-state");
                        LogReentry(frame, hero, 1, ReentryDecision.Transition);
                        return;
                    }
                    alive = other.Alive;
                    // An incoming teleport is normal during overlapping dives.
                    // Only the exit action competes with this first-room transfer.
                    changingFloor = alive && IsChangingFloor(frame, peerHero);
                }
                group.Include(index == slot, member.IsInActiveRun, member.CompletedFloors,
                    member.FloorStartedFlag, alive, changingFloor);
            }
            int floor = group.Participating
                ? InfiniteDungeonAPI.GetFloorIndexForPosition(frame, character, self.Position, out _) : 0;
            bool transferring = TeleportAPI.IsTeleportingOrAboutToTeleport(frame, self.Player);
            var action = group.Plan(transferring, floor, phase);

            // Entry zero is the lobby. Both heroes must use the generated first
            // room even if their dive positions straddle the entrance bounds.
            var playlist = InfiniteDungeonAPI.GetRuntimePlaylist(frame);
            var entry = playlist is not null && playlist.Count > 1 ? playlist[1] : null;
            if (entry == null || CoopTrialPolicy.CheckDestination(1, entry.FloorData.Id.Value,
                entry.Chunk.Id.Value, entry.SpawnPoint.Id.Value) != TrialCheck.Proceed ||
                (bossRush && !BossRushPolicy.ValidDestination(1, entry.FloorData.Id.Value,
                    entry.Chunk.Id.Value, entry.SpawnPoint.Id.Value)))
            {
                RecoverBelowPool(frame, hero, character, self, bossRush, "destination");
                LogReentry(frame, hero, 1, ReentryDecision.MissingDestination);
                return;
            }
            var spawn = frame.Context.ResourceManager?.GetAsset(entry.SpawnPoint.Id)?.TryCast<WorldSpawnPointData>();
            if (spawn == null)
            {
                RecoverBelowPool(frame, hero, character, self, bossRush, "missing-spawn");
                LogReentry(frame, hero, 1, ReentryDecision.MissingDestination);
                return;
            }
            bool accepted = false;
            switch (action)
            {
                case OpenEntryAction.Start:
                    if (bossRush)
                    {
                        long selected = SelectBossRoom(frame, 1);
                        if (selected == 0)
                        {
                            RecoverBelowPool(frame, hero, character, self, bossRush, "boss-room");
                            LogReentry(frame, hero, 1, ReentryDecision.MissingDestination);
                            return;
                        }
                        _logBuffer?.EnqueueInfo($"[boss-room] frame={frame.Number} index=1 nugget={selected}");
                    }
                    try
                    {
                        director.StartRunForCharacter(frame, hero, character, entry, 1, true);
                    }
                    catch (Exception ex)
                    {
                        RecordHookFailure(_poolBreaker, ex);
                    }
                    accepted = TeleportAPI.IsTeleportingOrAboutToTeleport(frame, self.Player);
                    break;
                case OpenEntryAction.Join:
                    var target = new ReentryTarget(self.Player, slot, 1, group.PeerStarted, entry, spawn, null,
                        FirstArrival: true, RestoreBoons: false);
                    accepted = ReturnToSurvivor(frame, hero, character, target) == ReentryDecision.Return;
                    break;
                case OpenEntryAction.Retry:
                    // A stranded participant already received the floor signal and rewards.
                    accepted = TransferHero(frame, hero, self.Player, spawn);
                    break;
            }
            if (!accepted)
                RecoverBelowPool(frame, hero, character, self, bossRush, action == OpenEntryAction.Wait ? "wait" : "transfer");
            LogArrival(frame, hero, action, entry, accepted);
        }

        private static void RecoverBelowPool(Frame frame, EntityRef hero, RuntimeCharacterReference character,
            HeroState self, bool bossRush, string reason)
        {
            if (!frame.IsVerified || !hero.IsValid || !self.Player.IsValid) return;
            bool teleporting = TeleportAPI.IsTeleportingOrAboutToTeleport(frame, self.Player);
            int currentFloor = InfiniteDungeonAPI.GetFloorIndexForPosition(frame, character, self.Position, out bool inLobby);
            if (!BossRushRoomPolicy.ShouldReturnBelowPool(self.Alive, teleporting, currentFloor, inLobby, accepted: false))
                return;

            var playlist = InfiniteDungeonAPI.GetRuntimePlaylist(frame);
            var entrance = playlist is not null && playlist.Count > 0 ? playlist[0] : null;
            var manager = frame.Context.ResourceManager;
            WorldSpawnPointData rim = entrance is not null && entrance.SpawnPoint.Id.Value != 0
                ? manager?.GetAsset(entrance.SpawnPoint.Id)?.TryCast<WorldSpawnPointData>()
                : null;
            if (rim == null && bossRush)
                rim = manager?.GetAsset((AssetGuid)BossRushPolicy.ReturnPoint)?.TryCast<WorldSpawnPointData>();
            if (rim == null)
            {
                _logBuffer?.EnqueueWarning($"[coop-arrival] frame={frame.Number} hero={hero.Index} rimReturn=False reason={reason} missingSpawn=True");
                return;
            }
            InfiniteDungeonAPI.GetFloorIndexForPosition(frame, character, rim.Position, out bool rimInLobby);
            if (!rimInLobby)
            {
                _logBuffer?.EnqueueWarning($"[coop-arrival] frame={frame.Number} hero={hero.Index} rimReturn=False reason={reason} notLobby=True");
                return;
            }
            bool returned = TransferHero(frame, hero, self.Player, rim);
            _logBuffer?.EnqueueInfo($"[coop-arrival] frame={frame.Number} hero={hero.Index} rimReturn={returned} reason={reason}");
        }

        private static void LogArrival(Frame frame, EntityRef hero, OpenEntryAction action,
            InfiniteDungeonGeneratedPlaylistEntry entry, bool accepted) =>
            _logBuffer?.EnqueueInfo($"[coop-arrival] frame={frame.Number} hero={hero.Index} action={action} " +
                $"index=1 chunk={entry.Chunk.Id.Value} spawn={entry.SpawnPoint.Id.Value} accepted={accepted}");

        private static bool TransferHero(Frame frame, EntityRef hero, PlayerRef player, WorldSpawnPointData spawn)
        {
            try
            {
                var action = InfiniteDungeonDirector.GetTeleportAction(frame, hero);
                TeleportAPI.TeleportToPosition(frame, player, spawn.Position, spawn.Rotation, nameof(InfiniteDungeonDirector),
                    false, false, HeroResetFlags.Actions | HeroResetFlags.FallHeight, action, 0, true);
            }
            catch (Exception ex) { RecordHookFailure(_poolBreaker, ex); }
            // A late callback can fail after the native transfer was accepted.
            return TeleportAPI.IsTeleportingOrAboutToTeleport(frame, player);
        }

        private static ReentryDecision ReturnToSurvivor(Frame frame, EntityRef hero,
            RuntimeCharacterReference character, ReentryTarget target)
        {
            // StartRunForCharacter reintegrates the entire chunk and raises the global
            // floor-start signal. Use the single-player part of TeleportPlayersTo instead.
            var roster = InfiniteDungeonAPI.GetPerCharacterData(frame);
            var original = roster[target.Slot];
            if (original.Character != character || original.IsInActiveRun) return ReentryDecision.Transition;
            if (target.FirstArrival)
            {
                // Mirror the per-character initialization in StartRunForCharacter.
                // Neither supported playlist has starting boons or a loadout override.
                InfiniteDungeonAPI.ClearPlayerData(frame, character);
                roster = InfiniteDungeonAPI.GetPerCharacterData(frame);
                original = roster[target.Slot];
                if (original.Character != character || original.IsInActiveRun) return ReentryDecision.Transition;
            }
            var returning = roster[target.Slot];
            returning.CompletedFloors = target.Floor - 1;
            returning.FloorStartedFlag = target.Started;
            returning.IsInActiveRun = true;
            roster[target.Slot] = returning;
            if (!TransferHero(frame, hero, target.Player, target.Spawn))
            {
                roster[target.Slot] = original;
                return ReentryDecision.Unavailable;
            }
            if (!target.FirstArrival)
            {
                try { AcceptRecovery(frame, character, target.Floor); }
                catch (Exception ex) { RecordHookFailure(_recoveryBreaker, ex); }
            }
            var previous = _returningToFirstFloor;
            try
            {
                if (!target.FirstArrival && _config.DropEchoBag && target.Floor == 1)
                    _returningToFirstFloor = (frame.Pointer, character.Raw);
                frame.Signals.OnCerimCryptPlayerStartedFloor(hero, target.Floor);
            }
            catch (Exception ex) { RecordHookFailure(_poolBreaker, ex); }
            finally { _returningToFirstFloor = previous; }
            try { ModifierSystem.DistributeCrucibleHeroScalingModifiers(frame, hero); }
            catch (Exception ex) { RecordHookFailure(_poolBreaker, ex); }
            if (target.RestoreBoons) RestoreBoonOffers(frame, hero, character, target);
            return ReentryDecision.Return;
        }

        private static long[] ReadBoonOffers(Frame frame, RuntimeCharacterReference character)
        {
            var shop = InfiniteDungeonAPI.GetCurrentPlayerShop(frame, character);
            if (shop == null || shop.IsDefault || shop._list == null) return null;
            var offers = new long[shop.Count];
            for (int i = 0; i < offers.Length; i++) offers[i] = shop[i].Id.Value;
            return offers;
        }

        private static void RestoreBoonOffers(Frame frame, EntityRef hero, RuntimeCharacterReference character,
            ReentryTarget target)
        {
            // Respawn clears CurrentShop. The real floor signal only deals on
            // floor one. Use its zero-cost deal, never replay XP or a fake floor.
            var offers = ReadBoonOffers(frame, character);
            bool initialize = CoopReentryPolicy.NeedsBoonSet(target.Floor, offers);
            if (initialize)
            {
                target.Director.InitializePlayerFirstBoonSet(frame, hero);
                offers = ReadBoonOffers(frame, character);
            }
            bool ready = offers != null && !CoopReentryPolicy.NeedsBoonSet(target.Floor, offers);
            _logBuffer?.EnqueueInfo($"[coop-boons] frame={frame.Number} hero={hero.Index} index={target.Floor} " +
                $"initialized={initialize} ready={ready}");
        }

        private static void LogReentry(Frame frame, EntityRef hero, int floor, ReentryDecision decision) =>
            _logBuffer?.EnqueueInfo($"[coop-reentry] frame={frame.Number} hero={hero.Index} index={floor} decision={decision}");
    }
}
