using System;
using System.Runtime.CompilerServices;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.StreamingGraph;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static void InstallBossRushRooms(PatchOwner harmony)
        {
            StreamingPayloadBridge.InitializeDirectors();
            RuntimeHelpers.RunClassConstructor(typeof(InfiniteDungeonBossRushPlaylistRuleDirector).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(InfiniteDungeonFloorEnemiesKilledClearConditionAPI).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(InfiniteDungeonPerCharacterData).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(IntegrationAPI).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(HeroComponent).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(HealthComponent).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(TransformComponent).TypeHandle);

            // 27653031: unique 0x3B93C00 and 0x3B901A8. The boss director already
            // calls SetFloor on the global start signal in this build.
            PatchRequired(harmony, typeof(InfiniteDungeonDirector), "TeleportPlayersTo",
                new[] { typeof(Frame), typeof(FPVector3), typeof(FP), typeof(EntityRef), typeof(int) },
                typeof(void), prefix: nameof(PrefixBossRushTeleport));
            PatchRequired(harmony, typeof(InfiniteDungeonBossRushPlaylistRuleDirector), "UpdateActiveRun",
                new[] { typeof(Frame) }, typeof(void), prefix: nameof(PrefixBossRushClear));
        }

        // UpdateStreaming(true) has just run using one engaged character. Other
        // participants may still have the previous progress. __4 is the exact
        // next boss entry in the consecutive BossChunk sequence.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PrefixBossRushTeleport(Frame __0, int __4)
        {
            if (!_installed || __0 == null) return;
            try
            {
                if (!__0.IsVerified) return;
                if (!IsBossRush(__0) || BossRushPolicy.BossNugget(__4) == 0) return;
                long selected = SelectBossRoom(__0, __4);
                if (selected == 0)
                    _logBuffer?.EnqueueWarning($"[boss-room] frame={__0.Number} index={__4} target unavailable");
                else
                    _logBuffer?.EnqueueInfo($"[boss-room] frame={__0.Number} index={__4} nugget={selected}");
            }
            catch (Exception ex) { ReportRoomError("teleport", ex); }
        }

        // A snapshot contains the roster but no history of local hook calls.
        // Reconstruct the floor on each verified refresh, even on a late join.
        private static int CurrentBossRoom(Frame frame)
        {
            if (InfiniteDungeonAPI.GetRunStartTime(frame).RawValue <= 0) return -1;
            var active = RuntimeCharacterDataAPI.FindAllActiveCharacters(frame);
            int count = active.Count();
            if (count <= 0 || count > 16) return -1;
            var roster = InfiniteDungeonAPI.GetPerCharacterData(frame);
            Span<BossRushMember> members = stackalloc BossRushMember[count];
            members.Clear();
            for (int i = 0; i < count; i++)
            {
                var character = active.GetCharacterRef(i);
                if (!character.IsValid) return -1;
                int slot = FindCharacterSlot(roster, character);
                // Missing progress is unknown. A known non-participant still
                // occupies a slot in the active roster but casts no floor vote.
                if (slot < 0) return -1;
                var progress = roster[slot];
                if (!progress.IsInActiveRun) continue;
                var heroEntity = RuntimeCharacterDataAPI.GetCharacterHero(frame, character);
                var life = !TryReadHero(frame, heroEntity, character, out var hero)
                    ? BossRushMemberLifeState.Unknown
                    : hero.Alive ? BossRushMemberLifeState.Alive : BossRushMemberLifeState.Dead;
                members[i] = new BossRushMember(true, life == BossRushMemberLifeState.Alive, progress.CompletedFloors, life);
            }
            return BossRushRoomPolicy.CurrentFloor(members, frame.ActivePlayerCount);
        }

        private static void MaintainBossRushRoom(Frame frame)
        {
            if (!_installed || frame == null) return;
            try
            {
                if (!frame.IsVerified) return;
                if (!IsBossRush(frame)) return;
                int index = CurrentBossRoom(frame);
                if (BossRushPolicy.BossNugget(index) != 0) SelectBossRoom(frame, index);
            }
            catch (Exception ex) { ReportRoomError("stream", ex); }
        }

        private static long SelectBossRoom(Frame frame, int index)
        {
            long selected = ResolveBossRoom(frame, index, out var bucket, out ulong mask);
            if (selected != 0) StreamingPayloadBridge.SelectDirectorNugget(frame, bucket, selected, mask);
            return selected;
        }

        // Read-only. SetFloor must not reset kill counters for a room that
        // the streaming selector cannot identify in the same rollback frame.
        private static long ResolveBossRoom(Frame frame, int index, out RuntimeStreamingNode bossBucket, out ulong mask)
        {
            bossBucket = null;
            mask = 0;
            var playlist = InfiniteDungeonAPI.GetRuntimePlaylist(frame);
            if (playlist == null || index <= 0 || index >= playlist.Count) return 0;
            var entry = playlist[index];
            if (entry == null || !BossRushPolicy.ValidDestination(index, entry.FloorData.Id.Value,
                    entry.Chunk.Id.Value, entry.SpawnPoint.Id.Value)) return 0;

            // ResolveList returns a boxed QList. The generated TryResolveList
            // out wrapper cannot hold that native value on this build.
            var list = entry.Nuggets;
            // QListPtr.op_Equality unboxes both operands, including null.
            if (list is null || list.Ptr.Offset == 0) return 0;
            var nuggets = frame.ResolveList(list);
            if (nuggets == null || nuggets.IsDefault) return 0;
            int count = nuggets.Count;
            if (count < 1 || count > 64) return 0;
            Span<RoomNugget> candidates = stackalloc RoomNugget[count];
            for (int i = 0; i < count; i++)
            {
                var nugget = nuggets[i];
                var bucket = StreamingAPI.FindNodeForNugget(frame, nugget);
                if (bucket == null || bucket.Kind != StreamingNodeKind.Bucket) return 0;
                candidates[i] = new RoomNugget(bucket.Id.Value, nugget.Id.Value);
                if (bucket.Id.Value == BossRushPolicy.BossBucket) bossBucket = bucket;
            }

            long selected = BossRushRoomPolicy.SelectBossNugget(index, entry.Chunk.Id.Value, candidates);
            if (selected == 0 || bossBucket?.Parent?.Id.Value != BossRushPolicy.BossChunk ||
                !StreamingPayloadBridge.TryGetContentMask(frame, bossBucket.Id, (AssetGuid)selected, out mask) ||
                mask == 0) return 0;
            return selected;
        }

        // Native ResolveCurrentFloorIntegrationId only resolves an unbound (-1)
        // entry. A later asynchronous reintegration can invalidate an earlier
        // binding. Repair it once, leaving the native update to count and clear.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PrefixBossRushClear(InfiniteDungeonBossRushPlaylistRuleDirector __instance, Frame __0)
        {
            if (!_installed || __instance == null || __0 == null) return;
            try
            {
                if (!__0.IsVerified || !IsBossRush(__0) || !__instance.IsDirectorActive(__0) ||
                    InfiniteDungeonAPI.IsCurrentRoomFinished(__0)) return;
                var collection = __0.m_qtnVerifiedData?.CrucibleFloorClearDirectorState;
                var ids = collection?.DirectorIds;
                var states = collection?.States;
                if (ids == null || states == null || ids.Count != states.Count) return;
                long director = __instance.Id.Value;
                for (int i = 0; i < ids.Count; i++)
                {
                    if (ids[i].Value != director) continue;
                    var state = states[i];
                    if (state.CurrentFloorChunkId.Value != BossRushPolicy.BossChunk || state.ChunkIntegrationId < 0) return;
                    var node = StreamingAPI.FindStreamingNode(__0, state.CurrentFloorChunkId);
                    if (node == null) return;
                    int actual = IntegrationAPI.GetIntegrationIdForNode(__0, node);
                    if (!BossRushRoomPolicy.ShouldRebind(state.CurrentFloorChunkId.Value, state.ChunkIntegrationId,
                            actual, StreamingAPI.IsIntegrated(__0, node))) return;

                    int index = CurrentBossRoom(__0);
                    if (BossRushPolicy.BossNugget(index) == 0) return;
                    if (ResolveBossRoom(__0, index, out var bossBucket, out _) == 0) return;
                    if (!IsBossBucketReadyForRebind(__0, bossBucket, index)) return;
                    InfiniteDungeonFloorEnemiesKilledClearConditionAPI.SetFloor(__0, index, __instance);
                    InfiniteDungeonFloorEnemiesKilledClearConditionAPI.ResolveCurrentFloorIntegrationId(__0, __instance);
                    _logBuffer?.EnqueueInfo($"[boss-rebind] frame={__0.Number} index={index} prior={state.ChunkIntegrationId} actual={actual}");
                    return;
                }
            }
            catch (Exception ex) { ReportRoomError("clear", ex); }
        }

        private static bool IsBossBucketReadyForRebind(Frame frame, RuntimeStreamingNode bossBucket, int index)
        {
            if (bossBucket == null || bossBucket.Kind != StreamingNodeKind.Bucket ||
                bossBucket.Parent?.Id.Value != BossRushPolicy.BossChunk) return false;
            try
            {
                if (!StreamingPayloadBridge.TryReadNodeState(frame, bossBucket, out var snapshot)) return false;
                return BossRushRoomPolicy.IsBucketReadyForRebind(
                    index,
                    snapshot.IntegratedNuggetGuid,
                    snapshot.IsActiveAndStable,
                    snapshot.IsBusy);
            }
            catch (Exception ex)
            {
                ReportRoomError("rebind-node-state", ex);
                return false;
            }
        }

        // The local counter throttles diagnostics only. Every simulation callback
        // retries from its own frame, independently of prior exceptions.
        private static int _roomWarnings;
        private static void ReportRoomError(string operation, Exception error)
        {
            if (System.Threading.Interlocked.Increment(ref _roomWarnings) > 5) return;
            _logBuffer?.Recorder?.Fault("other");
            _logBuffer?.EnqueueWarning($"[boss-room] {operation} failed ({error.GetType().Name})");
        }
    }
}
