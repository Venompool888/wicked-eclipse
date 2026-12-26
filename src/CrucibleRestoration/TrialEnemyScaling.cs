using System;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static HookCircuitBreaker _enemyBreaker;

        private static void InstallEnemyScaling(PatchOwner harmony)
        {
            RuntimeHelpers.RunClassConstructor(typeof(StatsComponent).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(Damage).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(DamageResponse).TypeHandle);
            if (!ComponentSizeMatches(Il2CppClassPointerStore<StatsComponent>.NativeClassPtr, sizeof(StatsComponent)) ||
                !ComponentSizeMatches(Il2CppClassPointerStore<Damage>.NativeClassPtr, sizeof(Damage)) ||
                !ComponentSizeMatches(Il2CppClassPointerStore<DamageResponse>.NativeClassPtr, sizeof(DamageResponse)))
                throw new InvalidOperationException("Unexpected native trial enemy stat or damage layout.");

            // Unique bodies on both 27653031 and 27657695. Target the single
            // damage pass, never the per-entity helper called on both parties.
            PatchRequired(harmony, typeof(StatsSystem), "ExtractStats",
                new[] { typeof(Frame), typeof(EntityRef), typeof(SpecialStateComponent*), typeof(LevelComponent*),
                    typeof(StatsComponent*), typeof(AnonymousProxyTypeFlags) },
                typeof(void), postfix: nameof(PostfixEnemyHealth));
            PatchRequired(harmony, typeof(DamageResolverSystem), "ApplyCustomDamageModifiers",
                new[] { typeof(Frame), typeof(Damage).MakeByRefType(), typeof(DamageResponse).MakeByRefType() },
                typeof(void), postfix: nameof(PostfixEnemyDamage));
        }

        private static bool IsTrialEnemy(Frame frame, EntityRef entity, bool observeOnly)
        {
            if (!entity.IsValid || !frame.Exists(entity) || !NpcComponentExtension.IsNpc(entity, frame)) return false;
            var policy = SessionSafetyGate.ResolveFrame(frame, _config);
            if (policy.IsCoop != observeOnly || !policy.CanApplyCore(_enemyBreaker.CanExecute)) return false;
            long source = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
            if (source != CoopTrialPolicy.FirstPlaylist) return false;
            var phase = (TrialPhase)InfiniteDungeonAPI.GetDungeonState(frame);
            long statue = InfiniteDungeonAPI.GetSelectedPlaylistKey(frame).Id.Value;
            bool eligible = observeOnly
                ? TrialEnemyPolicy.InFirstTrial(policy, phase, statue, source)
                : TrialEnemyPolicy.Enabled(policy, phase, statue, source);
            if (!eligible) return false;

            // Follow the native OnNpcSpawned parent walk, including nested boss
            // arenas. The same realm can have unrelated hostile NPCs loaded.
            var chunk = IntegrationAPI.TryResolveContainingNode(frame, entity, StreamingNodeKind.Chunk);
            return chunk != null && InfiniteDungeonAPI.TryGetFloorIndexForNodeId(frame, chunk.Id, out int floor) &&
                floor > 0 && AiUtils.CheckTeams(frame, StaticAssets.PlayerTeamData, entity) == AiUtils.TeamCheckResult.Enemies;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixEnemyHealth(Frame __0, EntityRef __1, StatsComponent* __4, AnonymousProxyTypeFlags __5)
        {
            if (!_installed || __0 == null || __4 == null) return;
            try
            {
                // The host may be alone when the first NPCs spawn, or when a
                // teammate reconnects. A shared realm never becomes an offline one.
                if (__0.Game?.IsOffline != true)
                {
                    if (__5 == 0 && _config.AllowMultiplayer && __0.IsVerified)
                        ObserveNativeEnemyHealth(__0, __1, __4);
                    return;
                }
                if (!_config.ReduceTrialEnemyStats || !IsTrialEnemy(__0, __1, observeOnly: false)) return;
                // ExtractStats just rebuilt this buffer from scratch, including
                // the native player count, offering and floor modifiers.
                __4->Add(__0, StatType.MaxHealth, StatModificationType.CompoundingPercentage,
                    FP.FromRaw(TrialEnemyPolicy.HealthDeltaRaw));
            }
            catch (Exception ex) { RecordHookFailure(_enemyBreaker, ex); }
        }

        // No refresh, no write, and no effect on the offline circuit breaker.
        private static void ObserveNativeEnemyHealth(Frame frame, EntityRef entity, StatsComponent* stats)
        {
            try
            {
                if (!IsTrialEnemy(frame, entity, observeOnly: true)) return;
                var hp = stats->GetStoredValue(entity, StatType.MaxHealth);
                int number = frame.Number;
                long baseline = hp.baseValue.RawValue, percent = hp.percentage.RawValue,
                    compound = hp.compoundingPercentage.RawValue;
                if (_sessionTracker.TryReportEnemyStats(number, entity.Index, baseline, percent, compound))
                    _logBuffer?.EnqueueInfo($"[coop-stats] frame={number} hero={entity.Index} base={baseline} percent={percent} compound={compound}");
            }
            catch (Exception) { _logBuffer?.Recorder?.Fault("other"); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixEnemyDamage(Frame __0, in Damage __1, ref DamageResponse __2)
        {
            if (!_installed || __0 == null || __2.AmountTaken.RawValue <= 0) return;
            try
            {
                if (__0.Game?.IsOffline != true || !_config.ReduceTrialEnemyStats) return;
                const AnonymousProxyTypeFlags hazards = AnonymousProxyTypeFlags.Environment |
                    AnonymousProxyTypeFlags.Fall | AnonymousProxyTypeFlags.Drown | AnonymousProxyTypeFlags.KillZone;
                if ((__1.Flags & DamageFlags.InstaKill) != 0 || !__1.Proxy.HasProxyOfType(ProxyTypeFlags.Enemy) ||
                    __1.Proxy.HasAnyAnonymousProxy(hazards) || !__1.Proxy.TryGetStatsProxy(out var source) ||
                    source == __1.HitEntity || !IsTrialEnemy(__0, source, observeOnly: false)) return;
                // Leave the input, stagger, interrupts and scripted kills intact.
                // Native shield handling and final rounding still follow this pass.
                __2.AmountTaken = FP.FromRaw(TrialEnemyPolicy.DamageRaw(__2.AmountTaken.RawValue));
            }
            catch (Exception ex) { RecordHookFailure(_enemyBreaker, ex); }
        }
    }
}
