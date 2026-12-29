using System;
using System.Runtime.CompilerServices;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static void InstallFloorHudGuard(PatchOwner harmony)
        {
            try
            {
                // OpenBeta 37081, unique instance method. No changes to the parent HUD tick.
                PatchRequired(harmony, typeof(RogueliteCrucibleHUD), "UpdateCurrentRogueliteFloorUI",
                    new[] { typeof(Frame) }, typeof(void), prefix: nameof(PrefixTrialFloorHud));
            }
            catch (Exception ex)
            {
                _logBuffer?.EnqueueWarning($"[floor-hud] Guard unavailable ({ex.GetType().Name}).");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PrefixTrialFloorHud(RogueliteCrucibleHUD __instance, Frame __0)
        {
            if (!_installed || __instance == null || __0 == null || !_floorHudBreaker.CanExecute) return;
            try
            {
                if (SessionSafetyGate.ResolveTrialFrame(__0, _config, true) == null) return;

                // Match the bound player's position on the frame passed to this HUD. During a
                // transfer, the global room can already be ahead of this particular player.
                var players = ViewFrame.ActiveNoAssertMaybeNull?.Players;
                if (players == null || !players.TryGetBoundHeroView(out _) ||
                    !players.TryGetBoundHeroEntity(out var hero) || !__0.Exists(hero) ||
                    !RuntimeCharacterDataAPI.TryGetCharacterRef(__0, hero, out var character)) return;
                var transform = (TransformComponent*)ReadHudComponent<TransformComponent>(
                    __0, hero, ref _transformComponentIndex, sizeof(TransformComponent));
                if (transform == null) return;
                int floor = InfiniteDungeonAPI.GetFloorIndexForPosition(__0, character, transform->Position, out _);
                int index = EchoTrialPolicy.FloorLabelIndex(floor, InfiniteDungeonAPI.GetSkippedFloors(__0));
                if (__instance.m_lastDisplayedFloor == index) return;
                var labels = __instance.floorMessages;
                if (labels == null || !EchoTrialPolicy.MissingFloorLabel(index, labels.Length)) return;

                // Native writes this same index just before reading floorMessages[index].
                // Take its unchanged-label branch for a missing entry. UpdateFloorImage has
                // separate bounds checks and the next real floor still refreshes its label.
                __instance.m_lastDisplayedFloor = index;
                LogDiagnosticRateLimited(_config, $"[floor-hud] Missing label index={index} count={labels.Length}");
            }
            catch (Exception ex) { RecordHookFailure(_floorHudBreaker, ex); }
        }
    }
}
