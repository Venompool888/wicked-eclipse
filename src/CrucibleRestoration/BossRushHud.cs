using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;
using Hud = CrucibleRestoration.BossRushHudPolicy;
using Role = CrucibleRestoration.BrokenVowPolicy.EncounterCombatantRole;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static int _hudControllerIndex = -1;
        private static int _hudPoiseIndex = -1;
        private static int _brokenVowSpawnerIndex = -1;
        private static IntPtr _brokenVowInstanceLookup;
        private static readonly Hud.HealthTrace[] _verifiedHealth = new Hud.HealthTrace[2];

        // Only local presentation owns these fields. Never retain a frame or a component pointer.
        private static BossStatsView _huskView;
        private static string _huskOriginalName;
        private static BossStatsView _hudOwner;
        private static Hud.Bars _hudBars;
        private static EntityRef _hudExecutioner, _hudShield;
        private static ulong _shownBody, _shownShield;
        private static int _hudLanguage = -1;
        private static bool _hudVisible, _hudShowStagger;
        private static readonly (bool Body, string Name)[] _hudLabels = new (bool, string)[2];
        private static readonly System.Collections.Generic.HashSet<string> HudWarnings = new();

        private static void InstallBossRushHud(PatchOwner harmony)
        {
            // OpenBeta 27657695 unique methods. UpdateHud runs Core before publishing
            // the active groups. Leave the native strategy and its entity list alone.
            PatchRequired(harmony, typeof(BossStatsView), nameof(BossStatsView.ReleaseViewStrategy), Type.EmptyTypes,
                typeof(void), postfix: nameof(PostfixBossRushHudRelease));
            PatchRequired(harmony, typeof(BossStatsView), nameof(BossStatsView.PublishBars), new[] { typeof(BossBarsState) },
                typeof(void), postfix: nameof(PostfixBossRushPublishBars));
            PatchRequired(harmony, typeof(BossStatsView), nameof(BossStatsView.UpdateHudCore),
                new[] { typeof(Frame), typeof(float), typeof(EntityRef) }, typeof(void), postfix: nameof(PostfixBossRushHud));
        }

        private static void ResetBossRushHud()
        {
            LeaveHuskHud();
            LeaveBrokenVowHud();
            Array.Clear(_verifiedHealth);
            HudWarnings.Clear();
            Volatile.Write(ref _hudControllerIndex, -1);
            Volatile.Write(ref _hudPoiseIndex, -1);
            Volatile.Write(ref _brokenVowSpawnerIndex, -1);
        }

        private static bool OwnsBrokenVowHud(BossStatsView view) =>
            view is { WasCollected: false } && _hudOwner is { WasCollected: false } && view.Pointer == _hudOwner.Pointer;

        private static void ClearBrokenVowHudOwner()
        {
            Volatile.Write(ref _shownBody, 0UL);
            Volatile.Write(ref _shownShield, 0UL);
            _hudOwner = null;
            _hudLanguage = -1;
            _hudVisible = false;
            _hudExecutioner = _hudShield = default;
            _hudShowStagger = false;
            Array.Clear(_hudLabels);
            RecordBrokenVowBars(default);
        }

        private static void LeaveBrokenVowHud()
        {
            var view = _hudOwner;
            ClearBrokenVowHudOwner();
            try
            {
                if (view is not { WasCollected: false } || view == null) return;
                // Never clear another battle's groups if native code has already moved on.
                var current = view.m_currentViewStrategy;
                if (view.IsDuelOverride || current != null &&
                    (current.BossBattleZoneId != Hud.Zone || current.BountyId.Value != 0)) return;
                view.SetElementsCount(0);
            }
            catch (Exception ex) { ReportBrokenVowHudError("release", ex); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixBossRushHudRelease(BossStatsView __instance)
        {
            try
            {
                if (OwnsHuskHud(__instance)) LeaveHuskHud();
                if (OwnsBrokenVowHud(__instance)) LeaveBrokenVowHud();
            }
            catch (Exception ex) { ReportBrokenVowHudError("native release", ex); }
        }

        private static bool OwnsHuskHud(BossStatsView view) =>
            view is { WasCollected: false } && _huskView is { WasCollected: false } && view.Pointer == _huskView.Pointer;

        private static void UpdateHuskName(BossStatsView view)
        {
            _huskView = view;
            var groups = view.ViewElementGroups;
            if (groups is not { WasCollected: false, Count: > 0 } ||
                groups[0]?.BossName is not { WasCollected: false } label) return;
            string original = label.text;
            string corrected = Hud.ResolveName(Hud.HuskZone, original);
            if (original == corrected) return;
            _huskOriginalName = original;
            label.text = corrected;
        }

        private static void LeaveHuskHud()
        {
            var view = _huskView;
            string original = _huskOriginalName;
            _huskView = null;
            _huskOriginalName = null;
            try
            {
                // Restore only our own text if the next fight hasn't rebound the group yet.
                if (original != null && view is { WasCollected: false } && view != null &&
                    view.ViewElementGroups is { WasCollected: false, Count: > 0 } groups &&
                    groups[0]?.BossName is { WasCollected: false } label &&
                    Hud.ShouldRestoreHuskName(original, label.text)) label.text = original;
            }
            catch (Exception ex) { ReportBrokenVowHudError("husk release", ex); }
        }

        private static void* ReadHudComponent<T>(Frame frame, EntityRef entity, ref int cache, int size)
        {
            if (!entity.IsValid) return null;
            RuntimeHelpers.RunClassConstructor(typeof(T).TypeHandle);
            int index = ResolveComponentIndex<T>(ref cache);
            ulong* blocks = stackalloc ulong[8];
            if (!TryGetComponentSetBlocks(frame, entity, blocks) || !IsComponentBitSet(blocks, index)) return null;
            var klass = Il2CppClassPointerStore<T>.NativeClassPtr;
            if (!ComponentSizeMatches(klass, size)) return null;
            return frame.GetPointer(entity, index, EcsAccess.Read);
        }

        private static HealthComponent ReadBrokenVowLiveHealth(Frame frame, EntityRef entity, Role trace = Role.None)
        {
            if (!entity.IsValid) return null;
            var pointer = ReadHudComponent<HealthComponent>(frame, entity, ref _healthComponentIndex, HealthComponent.SIZE);
            if (pointer == null) return null;
            var boxed = IL2CPP.il2cpp_value_box(Il2CppClassPointerStore<HealthComponent>.NativeClassPtr, (IntPtr)pointer);
            if (boxed == IntPtr.Zero) return null;
            var health = new HealthComponent(boxed);
            if (BrokenVowPolicy.IsBrokenVowCombatant(trace) && frame.IsVerified)
            {
                try
                {
                    ref var history = ref _verifiedHealth[(int)trace - 1];
                    var change = history.Observe(entity.Raw, health.Amount.RawValue, health.IsDead);
                    if (change != null)
                        _logBuffer?.EnqueueInfo($"[broken-vow-hp] {trace} {change} frame={frame.Number} " +
                            $"hp={health.Amount.RawValue}/{health.MaxAmount.RawValue} infinite={health.IsInfinite()}");
                }
                catch (Exception ex) { ReportBrokenVowStatsError("health trace", ex); }
            }
            return health.IsDead || health.Amount.RawValue <= 0 ? null : health;
        }

        private static float ClampHudRatio(float value) => float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;

        private static float ReadBrokenVowStaggerRatio(Frame frame, EntityRef entity)
        {
            var poise = (PoiseComponent*)ReadHudComponent<PoiseComponent>(frame, entity, ref _hudPoiseIndex, PoiseComponent.SIZE);
            return poise == null ? 0f : ClampHudRatio(poise->GetStaggerFrac().AsFloat);
        }

        // Simulation only. Both spawner lookups reach LinkedEntityAPI.Resolve,
        // which asserts the simulation thread even if the entity is missing.
        private static bool TryFindAliveRoom7BulwarkShield(Frame frame, out EntityRef shield, bool trace)
        {
            var id = new PureId(BossRushPolicy.BossInstance(BossRushHudPolicy.Room));
            var spawnerEntity = frame.GetNpcSpawner(id);
            NpcSpawnerComponent spawner = null;
            if (spawnerEntity.IsValid)
            {
                // The interop generator boxes this native struct as a class, not an unmanaged pointer type.
                var pointer = ReadHudComponent<NpcSpawnerComponent>(frame, spawnerEntity, ref _brokenVowSpawnerIndex, NpcSpawnerComponent.SIZE);
                if (pointer != null)
                {
                    var boxed = IL2CPP.il2cpp_value_box(Il2CppClassPointerStore<NpcSpawnerComponent>.NativeClassPtr, (IntPtr)pointer);
                    if (boxed != IntPtr.Zero) spawner = new NpcSpawnerComponent(boxed);
                }
            }

            var main = spawner?.MainNpc.EntityInstanceRef ?? default;
            if (!main.IsValid || !frame.Exists(main)) main = frame.GetNpcEntity(id);
            if (trace && main.IsValid)
            {
                try { ReadBrokenVowLiveHealth(frame, main, Role.Executioner); }
                catch (Exception ex) { ReportBrokenVowStatsError("body health", ex); }
            }
            shield = default;
            var minions = spawner?.MinionsList;
            if (minions is not null && minions.Ptr.Offset != 0)
            {
                var list = frame.ResolveList(minions);
                if (list is not null && !list.IsDefault)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        var entity = list[i].EntityInstanceRef;
                        if (!IsLiveShield(entity)) continue;
                        shield = entity;
                        return true;
                    }
                }
            }

            // The spawned entity can be visible through the Executioner before the
            // spawner list has caught up. Do not use this fallback once the entity is gone.
            if (main.IsValid && frame.Exists(main))
            {
                try
                {
                    if (TryReadBrokenVowShieldState(frame, main, out bool detached, out var backup) &&
                        detached && IsLiveShield(backup)) shield = backup;
                }
                catch (Exception ex) { ReportBrokenVowStatsError("shield instance lookup", ex); }
            }

            return shield.IsValid;

            bool IsLiveShield(EntityRef entity) => entity.IsValid && entity != main &&
                ResolveBossRushRole(frame, entity) == Role.BulwarkShield &&
                ReadBrokenVowLiveHealth(frame, entity, trace ? Role.BulwarkShield : Role.None) is not null;
        }

        private static IntPtr ResolveBrokenVowInstanceLookup()
        {
            VerifyBrokenVowSize<ExecutionerInstanceData>();
            var type = typeof(EntityInstanceDataHelper);
            // Resolve the same closed native method as the generated wrapper. Its
            // T*& wrapper marshals an object ref instead of an unmanaged pointer slot.
            var store = type.GetNestedType("MethodInfoStoreGeneric_TryGetInstanceData2_Public_Static_Boolean_EntityRef_Frame_byref_ptr_T_0`1",
                BindingFlags.Public | BindingFlags.NonPublic)?.MakeGenericType(typeof(ExecutionerInstanceData));
            return store?.GetField("Pointer", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                ?.GetValue(null) is IntPtr method ? method : IntPtr.Zero;
        }

        private static bool TryReadBrokenVowShieldState(Frame frame, EntityRef main, out bool detached, out EntityRef shield)
        {
            detached = false;
            shield = default;
            if (ReferenceEquals(frame, null) || frame.WasCollected) return false;
            IntPtr method = Volatile.Read(ref _brokenVowInstanceLookup);
            if (method == IntPtr.Zero)
            {
                method = ResolveBrokenVowInstanceLookup();
                if (method == IntPtr.Zero) return false;
                Volatile.Write(ref _brokenVowInstanceLookup, method);
            }
            ExecutionerInstanceData* data = null;
            void** args = stackalloc void*[3];
            args[0] = &main;
            args[1] = (void*)frame.Pointer;
            args[2] = &data;
            IntPtr error = IntPtr.Zero;
            var result = IL2CPP.il2cpp_runtime_invoke(method, IntPtr.Zero, args, ref error);
            Il2CppException.RaiseExceptionIfNecessary(error);
            var unboxed = result == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_object_unbox(result);
            if (unboxed == IntPtr.Zero || *(byte*)unboxed == 0 || data == null) return false;
            detached = data->ShieldDetached;
            if (detached) shield = data->ShieldMinion;
            return true;
        }

        private struct EncounterReader : Hud.IBarReader
        {
            internal Frame Frame;
            internal EntityRef Body, Shield;

            public Hud.Bar Read(bool body)
            {
                EntityRef entity;
                if (body)
                {
                    Body = BoundCombatant(true);
                    entity = Body;
                }
                else
                {
                    // The native attachment flag is authoritative while the owner lives.
                    // A surviving shield can still have a view after the body dies.
                    try
                    {
                        if (Body.IsValid && TryReadBrokenVowShieldState(Frame, Body, out bool detached, out var minion))
                        {
                            if (!detached) return default;
                            if (minion.IsValid && Frame.Exists(minion) && ResolveBossRushRole(Frame, minion) == Role.BulwarkShield)
                                Shield = minion;
                        }
                    }
                    catch (Exception ex) { ReportBrokenVowHudError("shield attachment", ex); }
                    if (!Shield.IsValid) Shield = BoundCombatant(false);
                    entity = Shield;
                }
                // Binding and the HUD can start on different ticks. An empty slot
                // will be retried on the next update without a spawner query.
                if (!entity.IsValid) return default;
                var health = ReadBrokenVowLiveHealth(Frame, entity);
                if (health is null)
                {
                    if (body) Body = default;
                    else Shield = default;
                    return default;
                }
                float ratio = Hud.HealthRatio(health.Amount.RawValue, health.MaxAmount.RawValue);
                float stagger = 0f;
                try { stagger = ReadBrokenVowStaggerRatio(Frame, entity); }
                catch (Exception ex) { ReportBrokenVowHudError("poise", ex); }
                return new Hud.Bar(ratio, stagger);
            }

            private EntityRef BoundCombatant(bool body)
            {
                foreach (var binding in ShieldClaws.Values)
                {
                    var view = binding.View;
                    if ((view is ExecutionerView) != body) continue;
                    try
                    {
                        if (!IsViewCollected(view) && view != null && !view.IsDead && Frame.Exists(binding.Entity))
                            return binding.Entity;
                    }
                    catch (Exception ex) { ReportBrokenVowHudError("bound view", ex); }
                }
                // During a view rebind, reuse only a previously identified entity
                // from this battle. Exists checks the full index and version. The
                // caller still reads health and poise anew from this frame.
                var previous = body ? _hudExecutioner : _hudShield;
                return previous.IsValid && Frame.Exists(previous) ? previous : default;
            }
        }

        // Read only this controller's progress. The whole-party room selector is for
        // verified streaming and can be unavailable on the interpolated HUD frame.
        private static int ViewedBossRushRoom(BossStatsView view, Frame frame, EntityRef controllerEntity)
        {
            if (!_installed || frame is not { WasCollected: false } || !controllerEntity.IsValid || !IsBossRush(frame)) return 0;
            var controller = (PlayerControllerComponent*)ReadStructComponent<PlayerControllerComponent>(
                frame, controllerEntity, ref _hudControllerIndex);
            if (controller == null) return 0;
            var hero = (HeroComponent*)ReadStructComponent<HeroComponent>(frame, controller->Hero, ref _heroComponentIndex);
            if (hero == null || !hero->CharacterReference.IsValid) return 0;
            int zone = hero->BossBattleInfo.DirectorZoneId;
            if (zone != Hud.Zone && zone != Hud.HuskZone) return 0;
            var character = hero->CharacterReference;
            if (!InfiniteDungeonAPI.IsPlayerInActiveRun(frame, character)) return 0;
            return Hud.ViewedRoom(InfiniteDungeonAPI.GetCompletedFloorsForPlayer(frame, character) + 1,
                zone, hero->BountyId.Value, view.IsDuelOverride, view.m_currentViewStrategy?.BossBattleZoneId);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixBossRushHud(BossStatsView __instance, Frame __0, EntityRef __2)
        {
            string stage = "viewer";
            try
            {
                if (__instance is not { WasCollected: false }) return;
                int room = ViewedBossRushRoom(__instance, __0, __2);
                if (_huskView is not null && OwnsHuskHud(__instance) != (room == Hud.HuskRoom)) LeaveHuskHud();
                if (room != Hud.Room)
                {
                    if (OwnsBrokenVowHud(__instance)) LeaveBrokenVowHud();
                    if (room == Hud.HuskRoom)
                    {
                        stage = "husk name";
                        UpdateHuskName(__instance);
                    }
                    return;
                }
                if (!OwnsBrokenVowHud(__instance) && _hudOwner is not null) LeaveBrokenVowHud();

                var reader = new EncounterReader { Frame = __0 };
                var bars = Hud.ReadBars(ref reader, static (body, error) =>
                    ReportBrokenVowHudError(body ? "body" : "shield", error));
                if (bars.Count == 0)
                {
                    if (OwnsBrokenVowHud(__instance)) LeaveBrokenVowHud();
                    return;
                }

                stage = "bars";
                bool visible = Hud.ShouldBlendInHud(true, __instance.IsPlayerWatchingCinematic);
                _hudOwner = __instance;
                _hudVisible = visible;
                Volatile.Write(ref _shownBody, 0UL);
                Volatile.Write(ref _shownShield, 0UL);
                RecordBrokenVowBars(bars);
                try { _hudShowStagger = Core.SettingsData?.ShowEnemiesStaggerBars?.GetValue() ?? false; }
                catch (Exception ex) { ReportBrokenVowHudError("stagger setting", ex); }
                int language = Hud.LangEnglish;
                try { language = BrokenVowHudLanguage(); }
                catch (Exception ex) { ReportBrokenVowHudError("language", ex); }

                // Build the synchronized HUD snapshot first. In particular, a missing
                // TMP label or an unbound legacy group must not lose the health values.
                bool relabel = _hudLanguage != language || _hudExecutioner != reader.Body || _hudShield != reader.Shield;
                for (int i = 0; i < bars.Count; ++i)
                {
                    bool body = i == bars.Slots.ExecutionerSlot;
                    string native = relabel ? null : _hudLabels[i].Name;
                    _hudLabels[i] = (body, Hud.ResolveBarName(language, body, native, _hudLabels[i], _hudLabels[1 - i]));
                }
                _hudExecutioner = reader.Body;
                _hudShield = reader.Shield;
                _hudLanguage = language;
                for (int i = bars.Count; i < _hudLabels.Length; ++i) _hudLabels[i] = default;

                stage = "groups";
                var groups = __instance.ViewElementGroups;
                if (groups is not { WasCollected: false }) return;
                bool resize = groups.Count < bars.Count;
                for (int i = 0; !resize && i < groups.Count; ++i)
                    resize = (groups[i]?.gameObject?.activeSelf == true) != (i < bars.Count);
                if (resize) __instance.SetElementsCount(bars.Count);
                // The absent-boss native path blends out every update. Finish the
                // opposing blend now, so its alpha cannot cancel ours each frame.
                __instance.BossStatsViewBlend(_hudVisible, 1f, 1f, 1f);
                groups = __instance.ViewElementGroups;
                for (int i = 0; i < bars.Count && i < groups.Count; ++i)
                {
                    try
                    {
                        var group = groups[i];
                        if (group is not { WasCollected: false }) continue;
                        bool body = _hudLabels[i].Body;
                        var bar = body ? bars.Body : bars.Shield;
                        if (group.HealthbarFill is { WasCollected: false } fill)
                        {
                            fill.fillAmount = bar.Health;
                            MarkBrokenVowBarShown(body);
                        }
                        if (resize || relabel)
                            BindBrokenVowName(__instance, group, i, language, body);
                        if (group.BossName is { WasCollected: false } label && label.text != _hudLabels[i].Name)
                            label.text = _hudLabels[i].Name;
                        if (group.StaggerBarFill is { WasCollected: false } poise) poise.fillAmount = bar.Stagger;
                        if (group.StaggerBarRoot is { WasCollected: false } root && root.activeSelf != _hudShowStagger)
                            root.SetActive(_hudShowStagger);
                    }
                    catch (Exception ex) { ReportBrokenVowHudError("group fill", ex); }
                }
            }
            catch (Exception ex)
            {
                ReportBrokenVowHudError(stage, ex);
                if (stage == "viewer" && OwnsHuskHud(__instance)) LeaveHuskHud();
                if (stage != "groups" && OwnsBrokenVowHud(__instance)) LeaveBrokenVowHud();
            }
        }

        private static void MarkBrokenVowBarShown(bool body)
        {
            if (body) Volatile.Write(ref _shownBody, _hudExecutioner.Raw);
            else Volatile.Write(ref _shownShield, _hudShield.Raw);
        }

        private static void BindBrokenVowName(BossStatsView view, BossStatsViewElementGroup group,
            int slot, int language, bool body)
        {
            try
            {
                var entity = body ? _hudExecutioner : _hudShield;
                foreach (var binding in ShieldClaws.Values)
                {
                    if (binding.Entity != entity || IsViewCollected(binding.View) || binding.View == null) continue;
                    view.SetTrackedBossEntity(binding.View, group);
                    _hudLabels[slot] = (body, Hud.ResolveBarName(language, body, group.BossName?.text,
                        _hudLabels[slot], _hudLabels[1 - slot]));
                    break;
                }
            }
            catch (Exception ex) { ReportBrokenVowHudError("native name", ex); }
        }

        private static void RecordBrokenVowBars(Hud.Bars bars)
        {
            if (Hud.DescribeSlotChange(_hudBars.Slots, bars.Slots) is { } message) _logBuffer?.EnqueueInfo(message);
            _hudBars = bars;
        }

        private static int BrokenVowHudLanguage() => LocalizationSystem.Get() is { WasCollected: false } localization
            ? (int)localization.ActiveLanguage : (int)Language.English;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixBossRushPublishBars(BossStatsView __instance, BossBarsState __0)
        {
            try
            {
                if (!_installed || __0 is not { WasCollected: false }) return;
                if (OwnsHuskHud(__instance))
                {
                    // The published name can come from a localization binding independently
                    // of the TMP label. Preserve all of the native single bar's other fields.
                    if (__0.Count != 1 || __0.m_bars is not { Length: > 0 } bars) return;
                    var bar = bars[0];
                    if (!bar.Shown || bar.StoredName.IsDefault) return;
                    string original = bar.Name.ToString();
                    string corrected = Hud.ResolveName(Hud.HuskZone, original);
                    if (original != corrected)
                        __0.SetBar(0, bar.Shown, bar.Health, bar.Stagger, bar.StaggerShown, LocStr.Literal(corrected));
                    return;
                }
                if (!OwnsBrokenVowHud(__instance)) return;
                int count = _hudVisible ? _hudBars.Count : 0;
                if (Hud.RebuildPublication(__0.Count, __0.Alpha, count))
                    __0.Begin(count, count > 0 ? 1f : 0f);
                for (int i = 0; i < count; ++i)
                {
                    var label = _hudLabels[i];
                    var bar = label.Body ? _hudBars.Body : _hudBars.Shield;
                    __0.SetBar(i, true, bar.Health, bar.Stagger, _hudShowStagger, LocStr.Literal(label.Name));
                    MarkBrokenVowBarShown(label.Body);
                }
            }
            catch (Exception ex) { ReportBrokenVowHudError("publish", ex); }
        }

        private static void ReportBrokenVowHudError(string stage, Exception error)
        {
            // Throttle diagnostics only. A transient failure must not block later frames.
            if (HudWarnings.Add(stage))
                _logBuffer?.EnqueueWarning($"[boss-hud] {stage} failed ({error.GetType().Name}), retrying");
        }
    }
}
