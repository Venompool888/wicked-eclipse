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
        private static int _brokenVowStatsWarnings;

        private static void InstallBrokenVowStats(PatchOwner harmony)
        {
            VerifyBrokenVowSize<NpcComponent>();
            VerifyBrokenVowSize<EntityComponent>();
            VerifyBrokenVowSize<StatsComponent>();

            // OpenBeta 27544212 KB unique bodies: 0x85242C, 0xAD78D8, and 0x147E628 (resolved by reflection).
            // Executioner death kills Bulwark and clears Room 7 natively per maintainer design decision.
            PatchRequired(harmony, typeof(StatsSystem), nameof(StatsSystem.ExtractStats),
                new[] { typeof(Frame), typeof(EntityRef), typeof(SpecialStateComponent*), typeof(LevelComponent*),
                    typeof(StatsComponent*), typeof(AnonymousProxyTypeFlags) }, typeof(void), postfix: nameof(PostfixBrokenVowStats));
            PatchRequired(harmony, typeof(NpcAPI), nameof(NpcAPI.IsBoss), new[] { typeof(Frame), typeof(EntityRef) },
                typeof(bool), postfix: nameof(PostfixBossRushIsBoss));
            PatchRequired(harmony, typeof(NpcEntityData), nameof(NpcEntityData.ShouldShowHealthBar),
                new[] { typeof(Frame), typeof(EntityRef) }, typeof(bool), postfix: nameof(PostfixBossRushOverheadBar));
        }

        private static void ResetBrokenVowStats()
        {
            Volatile.Write(ref _brokenVowNpcIndex, -1);
            Volatile.Write(ref _brokenVowEntityIndex, -1);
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
            if (entityGuid == BossRushDonorPolicy.CaretakerEntityDataGuid ||
                entityGuid == BossRushDonorPolicy.TuskEntityDataGuid)
            {
                // Read this NPC's attachment so overworld Caretaker/Tusk are never matched.
                var donor = AttachmentAPI.NpcData.GetNpcInstanceData(frame, entity);
                return ResolveCombatantRole(true, entityGuid, 0, donor?.Guid ?? 0);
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
                if (BossRushDonorPolicy.TryGetFloor5HealthCompoundRaw(true, role, out long hpCompoundRaw))
                {
                    __4->Add(__0, StatType.MaxHealth, StatModificationType.CompoundingPercentage, FP.FromRaw(hpCompoundRaw));
                    return;
                }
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
            if (!_installed || !__1.IsValid || __0 == null) return;
            try
            {
                bool replacement = IsBrokenVowBarShown(__1.Raw);
                long assetGuid = __instance != null ? __instance.Guid.Value : 0L;
                // Executioner has IsBoss = true so native ShouldShowHealthBar returns false.
                // Inspect false results strictly for Executioner assets when no replacement bar is shown.
                if (!__result)
                {
                    if (assetGuid != EntityDataGuid || replacement) return;
                }
                else if (!replacement)
                {
                    return;
                }
                if (!IsBossRush(__0)) return;
                var role = ResolveBossRushRole(__0, __1);
                bool alive = !__result && role == Role.Executioner && ReadBrokenVowLiveHealth(__0, __1) is not null;
                bool watchingCinematic = !__result && role == Role.Executioner && Volatile.Read(ref _hudWatchingCinematic);
                __result = ResolveOverheadHealthBar(true, role, __result, replacement, watchingCinematic, alive);
            }
            catch (Exception ex) { ReportBrokenVowStatsError("overhead bar", ex); }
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
