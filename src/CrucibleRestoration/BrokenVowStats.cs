using System;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;
using Role = CrucibleRestoration.BrokenVowPolicy.EncounterCombatantRole;
using static CrucibleRestoration.BrokenVowPolicy;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static int _brokenVowNpcIndex = -1;
        private static int _brokenVowEntityIndex = -1;
        private static int _brokenVowMinionIndex = -1;
        private static int _brokenVowStatsWarnings;

        private static void InstallBrokenVowStats(PatchOwner harmony)
        {
            VerifyBrokenVowSize<NpcComponent>();
            VerifyBrokenVowSize<EntityComponent>();
            VerifyBrokenVowSize<MinionComponent>();
            VerifyBrokenVowSize<StatsComponent>();
            VerifyBrokenVowSize<Damage>();
            VerifyBrokenVowSize<DamageResponse>();

            // OpenBeta 27544212 KB unique bodies: 0x85242C, 0xAD78D8, 0x147E628,
            // 0x39123D4, 0x39122D0 and 0x3A3C634 respectively (resolved by reflection).
            PatchRequired(harmony, typeof(StatsSystem), nameof(StatsSystem.ExtractStats),
                new[] { typeof(Frame), typeof(EntityRef), typeof(SpecialStateComponent*), typeof(LevelComponent*),
                    typeof(StatsComponent*), typeof(AnonymousProxyTypeFlags) }, typeof(void), postfix: nameof(PostfixBrokenVowStats));
            PatchRequired(harmony, typeof(NpcAPI), nameof(NpcAPI.IsBoss), new[] { typeof(Frame), typeof(EntityRef) },
                typeof(bool), postfix: nameof(PostfixBossRushIsBoss));
            PatchRequired(harmony, typeof(NpcEntityData), nameof(NpcEntityData.ShouldShowHealthBar),
                new[] { typeof(Frame), typeof(EntityRef) }, typeof(bool), postfix: nameof(PostfixBossRushOverheadBar));
            PatchRequired(harmony, typeof(ExecutionerData), nameof(ExecutionerData.OnMinionSpawnedByAction),
                new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef) }, typeof(void), postfix: nameof(PostfixExecutionerMinionSpawned));
            PatchRequired(harmony, typeof(ExecutionerData), nameof(ExecutionerData.OnCharacterDied),
                new[] { typeof(Frame), typeof(EntityRef), typeof(Damage).MakeByRefType(), typeof(DamageResponse).MakeByRefType() },
                typeof(void), prefix: nameof(PrefixExecutionerDied));
            // Hook UpdateActiveRun (void) rather than UpdateCheckFloorClear's ValueTuple<FP,int,int> sret return.
            PatchRequired(harmony, typeof(InfiniteDungeonBossRushPlaylistRuleDirector),
                nameof(InfiniteDungeonBossRushPlaylistRuleDirector.UpdateActiveRun),
                new[] { typeof(Frame) }, typeof(void),
                prefix: nameof(PrefixFloorClearHoldForShield), postfix: nameof(PostfixFloorClearHoldForShield));
        }

        private static void ResetBrokenVowStats()
        {
            Volatile.Write(ref _brokenVowNpcIndex, -1);
            Volatile.Write(ref _brokenVowEntityIndex, -1);
            Volatile.Write(ref _brokenVowMinionIndex, -1);
            Volatile.Write(ref _brokenVowStatsWarnings, 0);
        }

        private static void VerifyBrokenVowSize<T>() where T : struct
        {
            RuntimeHelpers.RunClassConstructor(typeof(T).TypeHandle);
            if (!ComponentSizeMatches(Il2CppClassPointerStore<T>.NativeClassPtr, Unsafe.SizeOf<T>()))
                throw new InvalidOperationException($"Unexpected Broken Vow layout for {typeof(T).Name}.");
        }

        private static void* ReadStructComponent<T>(Frame frame, EntityRef entity, ref int cache, EcsAccess access = EcsAccess.Read)
            where T : struct
        {
            if (!entity.IsValid) return null;
            RuntimeHelpers.RunClassConstructor(typeof(T).TypeHandle);
            int index = ResolveComponentIndex<T>(ref cache);
            ulong* blocks = stackalloc ulong[8];
            if (!TryGetComponentSetBlocks(frame, entity, blocks) || !IsComponentBitSet(blocks, index) ||
                !ComponentSizeMatches(Il2CppClassPointerStore<T>.NativeClassPtr, Unsafe.SizeOf<T>())) return null;
            return frame.GetPointer(entity, index, access);
        }

        // The callers have already checked the Boss Rush frame. The common path
        // does not box attachments (and never treats a minion's parent as its NPC data).
        private static Role ResolveBossRushRole(Frame frame, EntityRef entity)
        {
            if (!entity.IsValid) return Role.None;
            RuntimeHelpers.RunClassConstructor(typeof(NpcComponent).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(EntityComponent).TypeHandle);
            int npc = ResolveComponentIndex<NpcComponent>(ref _brokenVowNpcIndex);
            int data = ResolveComponentIndex<EntityComponent>(ref _brokenVowEntityIndex);
            ulong* blocks = stackalloc ulong[8];
            if (!TryGetComponentSetBlocks(frame, entity, blocks) || !IsComponentBitSet(blocks, npc) ||
                !IsComponentBitSet(blocks, data) ||
                !ComponentSizeMatches(Il2CppClassPointerStore<EntityComponent>.NativeClassPtr, sizeof(EntityComponent))) return Role.None;
            var component = (EntityComponent*)frame.GetPointer(entity, data, EcsAccess.Read);
            if (component == null) return Role.None;
            // OpenBeta EntityDataRef stores an index. Resolve it before reading the asset GUID.
            var entityData = component->Data;
            long entityGuid = entityData.IsDefault ? 0 : entityData.Get(frame)?.Guid.Value ?? 0;
            if (entityGuid == BossRushPolicy.HuskEntityDataGuid)
            {
                // Read this NPC's attachment, never the simulation-only spawner lookup.
                var husk = AttachmentAPI.NpcData.GetNpcInstanceData(frame, entity);
                return ResolveCombatantRole(true, entityGuid, 0, husk?.Guid ?? 0);
            }
            var direct = ResolveCombatantRole(true, entityGuid, 0, 0);
            if (direct != Role.None) return direct;

            var npcData = AttachmentAPI.NpcData.TryResolveDataForNpc(frame, entity);
            var byNpc = ResolveCombatantRole(true, entityGuid, npcData?.Guid.Value ?? 0, 0);
            if (byNpc != Role.None) return byNpc;
            var instance = AttachmentAPI.NpcData.GetNpcInstanceData(frame, entity);
            return ResolveCombatantRole(true, entityGuid, instance?.NpcData.Id.Value ?? 0, instance?.Guid ?? 0);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixBrokenVowStats(Frame __0, EntityRef __1, StatsComponent* __4, AnonymousProxyTypeFlags __5)
        {
            if (!_installed || __0 == null || __4 == null || __5 != 0 || !__1.IsValid) return;
            try
            {
                if (!IsBossRush(__0)) return;
                var role = ResolveBossRushRole(__0, __1);
                if (role == Role.BulwarkShield)
                {
                    const StatModificationType compound = StatModificationType.CompoundingPercentage;
                    __4->Add(__0, StatType.MaxHealth, compound, FP.FromRaw(ShieldHealthDeltaRaw));
                    __4->Add(__0, StatType.Damage, compound, FP.FromRaw(ShieldDamageDeltaRaw));
                    __4->Add(__0, StatType.BuildupThresholdCoefficient, compound, FP.FromRaw(ShieldBuildupDeltaRaw));
                    __4->Add(__0, StatType.PoiseDefense, StatModificationType.Base, FP.FromRaw(ShieldPoiseDefenseBonusRaw));
                    __4->Add(__0, StatType.PoiseDamage, StatModificationType.Base, FP.FromRaw(ShieldPoiseDamageBonusRaw));
                    return;
                }
                if (role != Role.Executioner) return;

                bool hard = RealmDifficultyAPI.GetRealmDifficulty(__0) == RealmDifficulty.HardPathOfTorment;
                Adjust(StatType.MaxHealth, BodyHealth);
                Adjust(StatType.Damage, BodyDamage);
                Adjust(StatType.PoiseDamage, BodyPoiseDamage);
                Adjust(StatType.PoiseDefense, BodyPoiseDefense);
                Adjust(StatType.BuildupThresholdCoefficient, BodyBuildup);
                Adjust(StatType.Armor, BodyResistance);
                Adjust(StatType.BlockResistance, BodyResistance);
                Adjust(StatType.KickbackResistance, BodyResistance);
                Adjust(StatType.InfectionBuildupResistance, BodyInfection);
                Adjust(StatType.StaggerTaken, BodyStaggerTaken(hard));

                void Adjust(StatType stat, StatAdjustment change)
                {
                    if (change.BaseRaw != 0)
                        __4->Add(__0, stat, StatModificationType.Base, FP.FromRaw(change.BaseRaw));
                    if (change.PercentageRaw != 0)
                        __4->Add(__0, stat, StatModificationType.Percentage, FP.FromRaw(change.PercentageRaw));
                    if (change.CompoundRaw != 0)
                        __4->Add(__0, stat, StatModificationType.CompoundingPercentage, FP.FromRaw(change.CompoundRaw));
                }
            }
            catch (Exception ex) { ReportBrokenVowStatsError("stats", ex); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixBossRushIsBoss(Frame __0, EntityRef __1, ref bool __result)
        {
            if (__result) return;
            try
            {
                if (IsBossRush(__0) && ShouldTreatAsBoss(true, ResolveBossRushRole(__0, __1))) __result = true;
            }
            catch (Exception ex) { ReportBrokenVowStatsError("boss identity", ex); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixBossRushOverheadBar(NpcEntityData __instance, Frame __0, EntityRef __1, ref bool __result)
        {
            if (!_installed || !__result || !__1.IsValid) return;
            try
            {
                // The Husk already has a native boss bar. Only Broken Vow needs
                // the overhead fallback until its replacement bar is drawn.
                bool replacement = __1.Raw == Volatile.Read(ref _shownBody) || __1.Raw == Volatile.Read(ref _shownShield);
                if (!replacement && __instance.Guid.Value != BossRushPolicy.HuskEntityDataGuid) return;
                if (IsBossRush(__0) && ShouldSuppressOverheadHealthBar(true, ResolveBossRushRole(__0, __1), replacement))
                    __result = false;
            }
            catch (Exception ex) { ReportBrokenVowStatsError("overhead bar", ex); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixExecutionerMinionSpawned(Frame __0, EntityRef __2)
        {
            try
            {
                if (!IsBossRush(__0) || !ShouldPromoteMinionAsBossProxy(true, ResolveBossRushRole(__0, __2))) return;
                var minion = (MinionComponent*)ReadStructComponent<MinionComponent>(__0, __2, ref _brokenVowMinionIndex, EcsAccess.Write);
                if (minion == null) return;
                minion->IsMainBossProxy = true;
                minion->DisableAutoDespawn = true;
            }
            catch (Exception ex) { ReportBrokenVowStatsError("shield spawn", ex); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixExecutionerDied(Frame __0, EntityRef __1)
        {
            try
            {
                return !IsBossRush(__0) || !ShouldSuppressExecutionerDeathKill(true, ResolveBossRushRole(__0, __1));
            }
            catch (Exception ex) { ReportBrokenVowStatsError("executioner death", ex); return true; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PrefixFloorClearHoldForShield(InfiniteDungeonBossRushPlaylistRuleDirector __instance, Frame __0)
        {
            try { UpdateBrokenVowFloorClear(__0, __instance, postfix: false); }
            catch (Exception ex) { ReportBrokenVowStatsError("floor clear prefix", ex); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixFloorClearHoldForShield(InfiniteDungeonBossRushPlaylistRuleDirector __instance, Frame __0)
        {
            try { UpdateBrokenVowFloorClear(__0, __instance, postfix: true); }
            catch (Exception ex) { ReportBrokenVowStatsError("floor clear postfix", ex); }
        }

        private static void UpdateBrokenVowFloorClear(Frame frame, InfiniteDungeonBasePlaylistRuleDirector director, bool postfix)
        {
            if (!_installed || director == null || frame == null || !frame.IsVerified ||
                !IsBossRush(frame) || !director.IsDirectorActive(frame)) return;
            var collection = frame.m_qtnVerifiedData?.CrucibleFloorClearDirectorState;
            var ids = collection?.DirectorIds;
            var states = collection?.States;
            if (ids == null || states == null || ids.Count != states.Count) return;
            long directorId = director.Id.Value;
            for (int i = 0; i < ids.Count; i++)
            {
                if (ids[i].Value != directorId) continue;
                var state = states[i];
                long chunk = state.CurrentFloorChunkId.Value;
                if (chunk != BossRushPolicy.BossChunk || (!postfix && state.FloorClearDelayTimer.RawValue < 0)) return;
                // All seven fights reuse BossChunk. Don't inspect the final spawner in earlier fights.
                int room = CurrentBossRoom(frame);
                bool shieldAlive = room == BossRushHudPolicy.Room && TryFindAliveRoom7BulwarkShield(frame, out _, trace: postfix);
                if (!ShouldHoldRoomClearForShield(true, room, chunk, shieldAlive)) return;

                state.FloorClearDelayTimer = FP.FromRaw(-65536);
                if (postfix)
                {
                    state.LivingEnemies = Math.Max(1, state.LivingEnemies);
                    state.PeakRelevantEnemies = Math.Max(state.PeakRelevantEnemies, state.LivingEnemies);
                }
                states[i] = state;
                return;
            }
        }

        private static void ReportBrokenVowStatsError(string operation, Exception error)
        {
            // Throttle diagnostics only; a peer-local count cannot gate simulation.
            if (Interlocked.Increment(ref _brokenVowStatsWarnings) > 5) return;
            _logBuffer?.Recorder?.Fault("other");
            _logBuffer?.EnqueueWarning($"[broken-vow] {operation} failed ({error.GetType().Name})");
        }
    }
}
