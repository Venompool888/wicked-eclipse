using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using MelonLoader;
using BossList = Il2CppSystem.Collections.Generic.List<Il2CppQuantum.EntityRef>;
using Multi = Il2CppMoon.Forsaken.MultipleHealthBarsForMultipleBossesStrategy;

namespace DarakDualBoss
{
    // Presentation only. Keep native strategy ownership with the game. Both UI
    // paths consume the same snapshot, never a retained Frame or component.
    internal static class DualHud
    {
        private readonly record struct Bar(float Health, float Stagger, string Name);
        private static readonly Bar[] Bars = new Bar[2];
        private static BossList _buffer;
        private static BossStatsView _owner;
        private static IntPtr _strategy;
        private static ulong _coordinator;
        private static int _zone;
        private static int _headSlot = -1;
        private static string _originalLabel, _writtenLabel;
        private static int _count, _loggedCount;
        private static int _loggedHeadSlot = -2;
        private static bool _loggedVisible;
        private static IntPtr _loggedStrategy;
        private static bool _visible, _stagger, _publish, _warned;

        internal static void Reset()
        {
            Leave();
            _buffer = null;
            _warned = false;
        }

        internal static void Install(HarmonyLib.Harmony owner)
        {
            // Unique in the OpenBeta KB. OnReturnedToPool is an ICF stub.
            var view = typeof(BossStatsView);
            Patch(view, nameof(BossStatsView.ReleaseViewStrategy), Type.EmptyTypes, nameof(BeforeRelease), null);
            Patch(view, nameof(BossStatsView.PublishBars), new[] { typeof(BossBarsState) }, null, nameof(AfterPublish));
            Patch(view, nameof(BossStatsView.UpdateHudCore), new[] { typeof(Frame), typeof(float), typeof(EntityRef) },
                null, nameof(AfterCore));
            Patch(typeof(Multi), nameof(Multi.UpdateTrackedEntities), new[] { typeof(BossList), typeof(Frame) },
                nameof(BeforeTrack), null);

            void Patch(Type type, string name, Type[] args, string prefix, string postfix)
            {
                var target = type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public |
                    BindingFlags.NonPublic, null, args, null);
                if (target == null || target.ReturnType != typeof(void))
                    throw new MissingMethodException(type.Name, name);
                owner.Patch(target, prefix: Handler(prefix), postfix: Handler(postfix));
            }
        }

        private static HarmonyMethod Handler(string name)
        {
            if (name == null) return null;
            var method = typeof(DualHud).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);
            RuntimeHelpers.PrepareMethod(method.MethodHandle);
            return new HarmonyMethod(method);
        }

        private static bool Owns(BossStatsView view) =>
            _owner is { WasCollected: false } && view is { WasCollected: false } && view.Pointer == _owner.Pointer;

        private static bool Matches(ABossHealthBarStrategy current) =>
            current != null && current.Pointer == _strategy && current.AiCoordinatorRef.Raw == _coordinator &&
            current.BossBattleZoneId == _zone && current.BountyId.Value == 0;

        private static void RestoreLabel()
        {
            try
            {
                if (_writtenLabel == null || _owner is not { WasCollected: false } || _owner == null) return;
                var groups = _owner.ViewElementGroups;
                if (groups == null || _headSlot < 0 || _headSlot >= groups.Count) return;
                var label = groups[_headSlot]?.BossName;
                // A reused group may already carry the next encounter's label.
                if (label != null && label.text == _writtenLabel) label.text = _originalLabel;
            }
            catch (Exception ex) { Warn(ex); }
            finally { _writtenLabel = _originalLabel = null; }
        }

        private static void Leave()
        {
            if (DarakMod.Diagnostics && _owner != null)
                MelonLogger.Msg($"[Darak/hud] leave prevCount={_count} prevHeadSlot={_headSlot} zone={_zone} coord={_coordinator}.");
            RestoreLabel();
            _publish = false;
            _headSlot = -1;
            _count = _loggedCount = 0;
            _loggedHeadSlot = -2;
            _loggedVisible = false;
            _loggedStrategy = IntPtr.Zero;
            _owner = null;
            Array.Clear(Bars);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeRelease(BossStatsView __instance)
        {
            if (Owns(__instance)) Leave();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeTrack(Multi __instance, BossList __0, Frame __1)
        {
            // A live coordinator bypasses GetValidBossesInZone. The native
            // list may still contain the first phase corpse in slot zero.
            try
            {
                if (__0 == null || __1 == null || __instance.BountyId.Value != 0 ||
                    __instance.StatsView == null || __instance.StatsView.IsDuelOverride) return;
                var coordinator = __instance.AiCoordinatorRef;
                if (coordinator.Raw != 0 && __1.Exists(coordinator))
                    Encounter.CollectFromCoordinator(__1, coordinator, __0);
            }
            catch (Exception ex) { Warn(ex); }
        }

        // Run after native strategy selection. Avoid releasing/reinitializing a
        // pooled strategy or calling UpdateHud twice during the handoff.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterCore(BossStatsView __instance, Frame __0)
        {
            try
            {
                var current = __instance.m_currentViewStrategy;
                bool owned = Owns(__instance);
                if (owned) _publish = false;
                if (current == null || __0 == null || current.BountyId.Value != 0 || __instance.IsDuelOverride)
                {
                    if (owned) Leave();
                    return;
                }

                var bosses = _buffer ??= new BossList();
                bosses.Clear();
                var coordinator = current.AiCoordinatorRef;
                if (coordinator.Raw != 0 && __0.Exists(coordinator))
                    Encounter.CollectFromCoordinator(__0, coordinator, bosses);
                else if (current.BossBattleZoneId != 0)
                    BossBattleAPI.GetValidBossesInZone(__0, current.BossBattleZoneId, bosses);

                if (bosses.Count is < 1 or > 2 || !Components.IsDarakCombatant(__0, bosses[0]) ||
                    (bosses.Count == 2 && !Encounter.IsHead(__0, bosses[1])))
                {
                    if (owned)
                    {
                        bool ended = bosses.Count == 0 && Matches(current);
                        Leave();
                        if (ended) __instance.SetElementsCount(0);
                    }
                    return;
                }

                int headSlot = Encounter.IsHead(__0, bosses[0]) ? 0 : bosses.Count == 2 ? 1 : -1;
                if (!owned || !Matches(current)) Leave();
                if (headSlot != _headSlot) RestoreLabel();
                _publish = false;
                _owner = __instance;
                _strategy = current.Pointer;
                _zone = current.BossBattleZoneId;
                _coordinator = coordinator.Raw;
                _count = bosses.Count;
                _headSlot = headSlot;
                _visible = __instance.isActiveAndEnabled && !__instance.IsPlayerWatchingCinematic;
                _stagger = false;
                try { _stagger = Core.SettingsData?.ShowEnemiesStaggerBars?.GetValue() ?? false; }
                catch (Exception ex) { Warn(ex); }

                // Read each occupant every tick. A two-slot pool can stay active
                // across an entity swap, rollback, or a late-joining peer's bind.
                for (int i = 0; i < _count; i++)
                {
                    float health = Components.HealthFraction(__0, bosses[i]);
                    if (health < 0 || !float.IsFinite(health)) return;
                    float stagger = 0;
                    try { if (_stagger) stagger = Components.StaggerFraction(__0, bosses[i]); }
                    catch (Exception ex) { Warn(ex); }
                    Bars[i] = new Bar(health, stagger, Name(i == headSlot));
                }
                _publish = true;
                __instance.BossStatsViewBlend(_visible, 1f, 1f, 1f);
                if (_visible) RefreshGroups(__instance);
            }
            catch (Exception ex) { Warn(ex); }
        }

        private static void RefreshGroups(BossStatsView view)
        {
            var groups = view.ViewElementGroups;
            if (groups == null) return;
            bool resize = groups.Count < _count;
            for (int i = 0; !resize && i < groups.Count; i++)
                resize = (groups[i]?.gameObject?.activeSelf == true) != (i < _count);
            if (resize)
            {
                view.SetElementsCount(_count);
                groups = view.ViewElementGroups;
            }
            for (int i = 0; i < _count && i < groups.Count; i++)
            {
                try
                {
                    var group = groups[i];
                    if (group == null) continue;
                    var bar = Bars[i];
                    if (group.HealthbarFill is { WasCollected: false } fill) fill.fillAmount = bar.Health;
                    if (group.StaggerBarFill is { WasCollected: false } poise) poise.fillAmount = bar.Stagger;
                    if (group.StaggerBarRoot is { WasCollected: false } root && root.activeSelf != _stagger)
                        root.SetActive(_stagger);
                    var label = group.BossName;
                    if (label == null) continue;
                    string native = label.text;
                    if (i == _headSlot)
                    {
                        if (native != _writtenLabel) _originalLabel = native;
                        _writtenLabel = bar.Name;
                        if (native != bar.Name) label.text = bar.Name;
                    }
                    else if (!string.IsNullOrWhiteSpace(native) && native != Name(true))
                        Bars[i] = bar with { Name = native };
                    else label.text = bar.Name;
                }
                catch (Exception ex) { Warn(ex); }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterPublish(BossStatsView __instance, BossBarsState __0)
        {
            if (!_publish || !Owns(__instance)) return;
            _publish = false;
            try
            {
                if (__0 == null || __instance.IsDuelOverride || !Matches(__instance.m_currentViewStrategy)) return;
                int count = _visible ? _count : 0;
                if (__0.Count != count || (__0.Alpha > 0f) != _visible)
                    __0.Begin(count, _visible ? 1f : 0f);
                for (int i = 0; i < count; i++)
                {
                    var bar = Bars[i];
                    __0.SetBar(i, true, bar.Health, bar.Stagger, _stagger, LocStr.Literal(bar.Name));
                }
                if (DarakMod.Diagnostics)
                {
                    if (_loggedCount != count || _loggedHeadSlot != _headSlot ||
                        _loggedVisible != _visible || _loggedStrategy != _strategy)
                    {
                        string b0 = count > 0 ? $"{Bars[0].Health:P0}" : "-";
                        string b1 = count > 1 ? $"{Bars[1].Health:P0}" : "-";
                        MelonLogger.Msg($"[Darak/hud] alive={_count} bars={__0.Count} headSlot={_headSlot} visible={_visible} stagger={_stagger} b0={b0} b1={b1} strat={__instance.m_currentViewStrategy?.GetType().Name}.");
                        _loggedCount = count;
                        _loggedHeadSlot = _headSlot;
                        _loggedVisible = _visible;
                        _loggedStrategy = _strategy;
                    }
                }
                else if (_loggedCount != count)
                {
                    MelonLogger.Msg($"[Darak/hud] alive={_count} bars={__0.Count} headSlot={_headSlot}.");
                    _loggedCount = count;
                }
            }
            catch (Exception ex) { Warn(ex); }
        }

        private static string Name(bool head) => LocalizationSystem.Get()?.ActiveLanguage switch
        {
            Language.SimplifiedChinese => head ? "颠覆者达拉克（残躯）" : "颠覆者达拉克",
            Language.TraditionalChinese => head ? "福斯泰德達拉克（殘軀）" : "福斯泰德達拉克",
            _ => head ? "Falstead Darak (Severed)" : "Falstead Darak"
        };

        private static void Warn(Exception ex)
        {
            if (_warned) return;
            _warned = true;
            MelonLogger.Warning($"[DarakDualBoss] HUD update failed ({ex.GetType().Name})");
        }
    }
}
