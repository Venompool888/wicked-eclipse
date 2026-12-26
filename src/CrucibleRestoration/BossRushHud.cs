using System;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static int _hudControllerIndex = -1;
        private static int _hudFaults;

        private static void ResetBossRushHud()
        {
            Volatile.Write(ref _hudControllerIndex, -1);
            Volatile.Write(ref _hudFaults, 0);
        }

        private static void* ReadHudComponent<T>(Frame frame, EntityRef entity, ref int cache)
        {
            if (!entity.IsValid) return null;
            RuntimeHelpers.RunClassConstructor(typeof(T).TypeHandle);
            int index = ResolveComponentIndex<T>(ref cache);
            ulong* blocks = stackalloc ulong[8];
            if (!TryGetComponentSetBlocks(frame, entity, blocks) || !IsComponentBitSet(blocks, index)) return null;
            var klass = Il2CppClassPointerStore<T>.NativeClassPtr;
            if (klass == IntPtr.Zero || !IL2CPP.il2cpp_class_is_valuetype(klass) ||
                (typeof(T).IsValueType && !ComponentSizeMatches(klass, Unsafe.SizeOf<T>()))) return null;
            return frame.GetPointer(entity, index, EcsAccess.Read);
        }

        // The HUD receives a controller, not the hero. Only inspect this viewer's
        // actual battle. No changes to NPC flags, hp, shared assets or simulation.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixBrokenVowHud(BossStatsView __instance, Frame __0, EntityRef __2)
        {
            if (!_installed || _hudFaults >= 3 || __instance == null || __0 == null || !__2.IsValid) return;
            try
            {
                var previous = __instance.m_currentViewStrategy;
                if (previous != null && previous.BossBattleZoneId != BossRushHudPolicy.Zone) return;
                if (!IsBossRush(__0)) return;
                var controller = (PlayerControllerComponent*)ReadHudComponent<PlayerControllerComponent>(
                    __0, __2, ref _hudControllerIndex);
                if (controller == null) return;
                var hero = (HeroComponent*)ReadHudComponent<HeroComponent>(__0, controller->Hero, ref _heroComponentIndex);
                if (hero == null) return;
                var battle = hero->BossBattleInfo;
                var bounty = hero->BountyId;
                if (!BossRushHudPolicy.Matches(battle.DirectorZoneId, bounty.Value, __instance.IsDuelOverride,
                        previous?.BossBattleZoneId)) return;
                var npc = __0.GetNpcEntity(new PureId(BossRushPolicy.BossInstance(BossRushHudPolicy.Room)));
                if (!npc.IsValid) return;
                if (previous == null || previous.TryCast<NoBossHealthBarStrategy>() != null)
                {
                    // HealthComponent is emitted as a class. Box a copy of the
                    // native value rather than passing a managed out parameter.
                    void* pointer = ReadHudComponent<HealthComponent>(__0, npc, ref _healthComponentIndex);
                    if (pointer == null) return;
                    var boxed = IL2CPP.il2cpp_value_box(Il2CppClassPointerStore<HealthComponent>.NativeClassPtr, (IntPtr)pointer);
                    if (boxed == IntPtr.Zero) return;
                    var health = new HealthComponent(boxed);
                    if (health.IsDead || health.Amount.RawValue <= 0) return;
                    var replacement = new SingleBossHealthBarStrategy();
                    replacement.Initialize(__instance, battle.DirectorZoneId, battle.AiCoordinator, bounty);
                    // Initialize's default lookup can miss a non-boss or select a
                    // shield. Seed the actual NPC, then let UpdateHud own both bars.
                    replacement.UpdateTrackedEntity(npc, health.Ratio.AsFloat, 0f, 0);
                    if (previous != null) __instance.ReleaseViewStrategy();
                    __instance.m_currentViewStrategy = replacement;
                    _logBuffer?.EnqueueInfo($"[boss-hud] frame={__0.Number} index={BossRushHudPolicy.Room} tracked=True");
                }
                else if (previous.TryCast<SingleBossHealthBarStrategy>() == null) return;

                var groups = __instance.ViewElementGroups;
                if (groups == null || groups.Count != 1) return;
                var label = groups[0]?.BossName;
                if (label == null) return;
                var original = label.text;
                var corrected = BossRushHudPolicy.ResolveName(battle.DirectorZoneId, original);
                if (corrected != original) label.text = corrected;
            }
            catch (Exception ex)
            {
                ++_hudFaults;
                _logBuffer?.EnqueueWarning($"[boss-hud] View update failed ({ex.GetType().Name})");
            }
        }
    }
}
