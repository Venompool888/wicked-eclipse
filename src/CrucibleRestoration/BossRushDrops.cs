using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static int _dropWarnings;

        private static void ResetBossRushDrops() => Volatile.Write(ref _dropWarnings, 0);

        internal static void InstallBossRushDrops(PatchOwner harmony)
        {
            ArgumentNullException.ThrowIfNull(harmony);
            RuntimeHelpers.RunClassConstructor(typeof(InfiniteDungeonDirector).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(InfiniteDungeonBalanceData).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(ViewSidePickupIntegerContentsType).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(FP).TypeHandle);

            const string postfix = nameof(PostfixBossRushEnemyDropAmount);
            var method = typeof(EchoTrialHooks).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new MissingMethodException(typeof(EchoTrialHooks).FullName, postfix);
            RuntimeHelpers.PrepareMethod(method.MethodHandle);

            // Enemy deaths use this amount helper; props use GetAmountForDestructible instead.
            PatchRequired(harmony, typeof(InfiniteDungeonDirector), "GetAmountForEnemy",
                new[] { typeof(Frame), typeof(EntityRef), typeof(ViewSidePickupIntegerContentsType), typeof(InfiniteDungeonBalanceData) },
                typeof(FP), postfix: postfix);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixBossRushEnemyDropAmount(Frame __0, EntityRef __1,
            ViewSidePickupIntegerContentsType __2, ref FP __result)
        {
            if (!_installed || __0 == null) return;
            if ((int)__2 != BossRushDropPolicy.CrucibleTraceContentType) return;

            try
            {
                if (!BossRushDropPolicy.ShouldZeroEnemyDrop(IsBossRush(__0), (int)__2)) return;

                // The native amount roll already ran. Change only the result, on
                // predicted frames and replays as well as verified frames.
                long originalRaw = __result.RawValue;
                __result = FP.FromRaw(BossRushDropPolicy.ResolveEnemyDropRawAmount(true, (int)__2, originalRaw));
                if (__0.IsVerified && originalRaw != 0)
                    _logBuffer?.EnqueueInfo($"[boss-drop] frame={__0.Number} entity={__1.Index} originalRaw={originalRaw} -> 0");
            }
            catch (Exception ex) { ReportBossRushDropError(ex); }
        }

        private static void ReportBossRushDropError(Exception ex)
        {
            // Throttle diagnostics only. A peer-local fault must not disable the simulation hook.
            if (Interlocked.Increment(ref _dropWarnings) > 5) return;
            _logBuffer?.Recorder?.Fault("other");
            _logBuffer?.EnqueueWarning($"[boss-drop] enemy drop override failed ({ex.GetType().Name})");
        }
    }
}
