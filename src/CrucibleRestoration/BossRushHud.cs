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
        private static IntPtr _brokenVowInstanceLookup;
        private static readonly Hud.HealthTrace[] _verifiedHealth = new Hud.HealthTrace[2];

        private sealed class ShownBarsSnapshot
        {
            internal static readonly ShownBarsSnapshot Empty = new(0UL, 0UL);
            internal readonly ulong Body;
            internal readonly ulong Shield;

            internal ShownBarsSnapshot(ulong body, ulong shield)
            {
                Body = body;
                Shield = shield;
            }
        }

        // Only local presentation owns these fields. Never retain a frame or a component pointer.
        private static BossStatsView _hudOwner;
        private static Hud.Bars _hudBars;
        private static EntityRef _hudExecutioner, _hudShield;
        private static ShownBarsSnapshot _shownBars = ShownBarsSnapshot.Empty;
        private static int _hudLanguage = -1;
        private static bool _hudVisible, _hudShowStagger, _hudWatchingCinematic;
        private static readonly (bool Body, string Name)[] _hudLabels = new (bool, string)[2];
        private static Hud.HudNameCache _hudNameCache;
        private static readonly System.Collections.Generic.List<CombatantRegistration> _hudBindingSnapshot = new();
        private static readonly System.Collections.Generic.HashSet<string> HudWarnings = new();

        private static bool IsBrokenVowBarShown(ulong entityRaw)
        {
            if (entityRaw == 0UL) return false;
            var shown = Volatile.Read(ref _shownBars);
            return entityRaw == shown.Body || entityRaw == shown.Shield;
        }

        private static void SetBrokenVowBarsShown(ulong bodyRaw, ulong shieldRaw) =>
            Volatile.Write(ref _shownBars, bodyRaw == 0UL && shieldRaw == 0UL
                ? ShownBarsSnapshot.Empty
                : new ShownBarsSnapshot(bodyRaw, shieldRaw));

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
            LeaveBrokenVowHud();
            Array.Clear(_verifiedHealth);
            HudWarnings.Clear();
            Volatile.Write(ref _hudControllerIndex, -1);
            Volatile.Write(ref _hudPoiseIndex, -1);
        }

        private static bool OwnsBrokenVowHud(BossStatsView view) =>
            view is { WasCollected: false } && _hudOwner is { WasCollected: false } && view.Pointer == _hudOwner.Pointer;

        private static void ClearBrokenVowHudOwner()
        {
            SetBrokenVowBarsShown(0UL, 0UL);
            Volatile.Write(ref _hudWatchingCinematic, false);
            _hudOwner = null;
            _hudLanguage = -1;
            _hudVisible = false;
            _hudExecutioner = _hudShield = default;
            _hudShowStagger = false;
            Array.Clear(_hudLabels);
            _hudNameCache.Clear();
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
                if (OwnsBrokenVowHud(__instance)) LeaveBrokenVowHud();
            }
            catch (Exception ex) { ReportBrokenVowHudError("native release", ex); }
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
                    if (!Shield.IsValid || !Frame.Exists(Shield) || ReadBrokenVowLiveHealth(Frame, Shield) is null)
                        Shield = BoundCombatant(false);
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
                Role expectedRole = body ? Role.Executioner : Role.BulwarkShield;
                SnapshotCombatants(_hudBindingSnapshot);
                EntityRef candidate = default;
                for (int i = 0; i < _hudBindingSnapshot.Count; i++)
                {
                    var entry = _hudBindingSnapshot[i];
                    if (entry.Role != expectedRole) continue;
                    var view = entry.View;
                    try
                    {
                        if (IsViewCollected(view) || view == null || !Frame.Exists(entry.Entity)) continue;
                        if (view.IsDead) continue;
                        if (ReadBrokenVowLiveHealth(Frame, entry.Entity) is not null)
                        {
                            _hudBindingSnapshot.Clear();
                            return entry.Entity;
                        }
                        if (!candidate.IsValid) candidate = entry.Entity;
                    }
                    catch (Exception ex) { ReportBrokenVowHudError("bound view", ex); }
                }
                _hudBindingSnapshot.Clear();
                if (candidate.IsValid && body) return candidate;
                // During a view rebind, reuse only a previously identified entity
                // from this battle. Exists checks the full index and version. The
                // caller still reads health and poise anew from this frame.
                var previous = body ? _hudExecutioner : _hudShield;
                return previous.IsValid && Frame.Exists(previous) && ReadBrokenVowLiveHealth(Frame, previous) is not null
                    ? previous : candidate;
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
            if (zone != Hud.Zone) return 0;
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
                if (room != Hud.Room)
                {
                    if (OwnsBrokenVowHud(__instance)) LeaveBrokenVowHud();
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
                bool watchingCinematic = __instance.IsPlayerWatchingCinematic;
                bool visible = Hud.ShouldBlendInHud(true, watchingCinematic);
                bool nextShowStagger = _hudShowStagger;
                try { nextShowStagger = Core.SettingsData?.ShowEnemiesStaggerBars?.GetValue() ?? false; }
                catch (Exception ex) { ReportBrokenVowHudError("stagger setting", ex); }
                int language = Hud.LangEnglish;
                try { language = BrokenVowHudLanguage(); }
                catch (Exception ex) { ReportBrokenVowHudError("language", ex); }

                // Snapshot the previous labels before resolving either slot so a pooled
                // TMP label read during BindBrokenVowName still knows what the other slot held.
                bool sameLanguage = _hudLanguage == language;
                var prev0 = sameLanguage ? _hudLabels[0] : default;
                var prev1 = sameLanguage ? _hudLabels[1] : default;
                bool relabel = !sameLanguage || _hudExecutioner != reader.Body || _hudShield != reader.Shield;
                _hudNameCache.Sync(language, reader.Body.Raw, reader.Shield.Raw);

                var next0 = default((bool Body, string Name));
                var next1 = default((bool Body, string Name));
                bool needsNative0 = false, needsNative1 = false;
                for (int i = 0; i < bars.Count; ++i)
                {
                    bool body = i == bars.Slots.ExecutionerSlot;
                    ulong entityRaw = body ? reader.Body.Raw : reader.Shield.Raw;
                    string cached = _hudNameCache.Get(language, body, entityRaw);
                    var prevSlot = i == 0 ? prev0 : prev1;
                    var prevOther = i == 0 ? prev1 : prev0;
                    string name;
                    if (cached != null)
                    {
                        name = cached;
                    }
                    else
                    {
                        string native = relabel ? null : prevSlot.Name;
                        name = Hud.ResolveBarName(language, body, native, prevSlot, prevOther);
                        if (language is not (Hud.LangEnglish or Hud.LangSimplifiedChinese or Hud.LangTraditionalChinese))
                        {
                            if (i == 0) needsNative0 = true;
                            else needsNative1 = true;
                        }
                    }
                    if (i == 0) next0 = (body, name);
                    else next1 = (body, name);
                }

                stage = "groups";
                var groups = __instance.ViewElementGroups;
                if (groups is not { WasCollected: false })
                {
                    CommitBrokenVowHudSnapshot(__instance, visible, watchingCinematic, nextShowStagger,
                        bars, reader.Body, reader.Shield, language, next0, next1, 0UL, 0UL);
                    return;
                }
                bool resize = groups.Count < bars.Count;
                for (int i = 0; !resize && i < groups.Count; ++i)
                    resize = (groups[i]?.gameObject?.activeSelf == true) != (i < bars.Count);
                if (resize) __instance.SetElementsCount(bars.Count);
                // The absent-boss native path blends out every update. Finish the
                // opposing blend now, so its alpha cannot cancel ours each frame.
                __instance.BossStatsViewBlend(visible, 1f, 1f, 1f);
                groups = __instance.ViewElementGroups;
                ulong shownBody = 0UL, shownShield = 0UL;
                for (int i = 0; i < bars.Count && i < groups.Count; ++i)
                {
                    bool slotIsBody = i == 0 ? next0.Body : next1.Body;
                    try
                    {
                        var group = groups[i];
                        if (group is not { WasCollected: false }) continue;
                        var next = i == 0 ? next0 : next1;
                        bool body = next.Body;
                        slotIsBody = body;
                        var bar = body ? bars.Body : bars.Shield;
                        bool needsNative = i == 0 ? needsNative0 : needsNative1;
                        if (resize || relabel || needsNative)
                        {
                            var prevSlot = i == 0 ? prev0 : prev1;
                            var prevOther = i == 0 ? prev1 : prev0;
                            string resolved = BindBrokenVowName(__instance, group, language, body,
                                reader.Body, reader.Shield, prevSlot, prevOther, next.Name);
                            next = (body, resolved);
                            if (i == 0) next0 = next;
                            else next1 = next;
                        }
                        if (group.HealthbarFill is { WasCollected: false } fill)
                        {
                            fill.fillAmount = bar.Health;
                            if (visible && group.gameObject?.activeInHierarchy == true && fill.gameObject?.activeInHierarchy == true)
                            {
                                if (body) shownBody = reader.Body.Raw;
                                else shownShield = reader.Shield.Raw;
                            }
                        }
                        if (group.BossName is { WasCollected: false } label && label.text != next.Name)
                            label.text = next.Name;
                        if (group.StaggerBarFill is { WasCollected: false } poise) poise.fillAmount = bar.Stagger;
                        if (group.StaggerBarRoot is { WasCollected: false } root && root.activeSelf != nextShowStagger)
                            root.SetActive(nextShowStagger);
                    }
                    catch (Exception ex)
                    {
                        if (slotIsBody) shownBody = 0UL;
                        else shownShield = 0UL;
                        ReportBrokenVowHudError("group fill", ex);
                    }
                }
                // Commit the complete staged HUD snapshot atomically only after group calls succeed.
                CommitBrokenVowHudSnapshot(__instance, visible, watchingCinematic, nextShowStagger,
                    bars, reader.Body, reader.Shield, language, next0, next1, shownBody, shownShield);
            }
            catch (Exception ex)
            {
                ReportBrokenVowHudError(stage, ex);
                if (stage != "groups" && OwnsBrokenVowHud(__instance)) LeaveBrokenVowHud();
            }
        }

        private static void CommitBrokenVowHudSnapshot(BossStatsView owner, bool visible, bool watchingCinematic,
            bool showStagger, Hud.Bars bars, EntityRef executioner, EntityRef shield, int language,
            (bool Body, string Name) slot0, (bool Body, string Name) slot1, ulong shownBody, ulong shownShield)
        {
            _hudOwner = owner;
            _hudVisible = visible;
            Volatile.Write(ref _hudWatchingCinematic, watchingCinematic);
            _hudShowStagger = showStagger;
            RecordBrokenVowBars(bars);
            _hudExecutioner = executioner;
            _hudShield = shield;
            _hudLanguage = language;
            _hudLabels[0] = slot0;
            _hudLabels[1] = slot1;
            SetBrokenVowBarsShown(shownBody, shownShield);
        }

        private static string BindBrokenVowName(BossStatsView view, BossStatsViewElementGroup group,
            int language, bool body, EntityRef executioner, EntityRef shield,
            (bool Body, string Name) prevSlot, (bool Body, string Name) prevOther, string fallback)
        {
            try
            {
                ulong entityRaw = Hud.SelectBindingEntity(body, executioner.Raw, shield.Raw);
                var entity = body ? executioner : shield;
                SnapshotCombatants(_hudBindingSnapshot);
                CombatantRegistration matched = null;
                for (int i = 0; i < _hudBindingSnapshot.Count; i++)
                {
                    var entry = _hudBindingSnapshot[i];
                    if (entry.Entity.Raw == entityRaw && !IsViewCollected(entry.View) && entry.View != null)
                    {
                        matched = entry;
                        break;
                    }
                }
                _hudBindingSnapshot.Clear();
                if (matched == null) return fallback;

                view.SetTrackedBossEntity(matched.View, group);
                string raw = group.BossName?.text;
                if (string.IsNullOrWhiteSpace(raw) ||
                    (prevSlot.Body != body && raw == prevSlot.Name) ||
                    _hudNameCache.MatchesOtherRole(language, body, raw))
                {
                    return fallback;
                }
                string resolved = Hud.ResolveBarName(language, body, raw, prevSlot, prevOther);
                bool isEnglishFallback = language is not (Hud.LangEnglish or Hud.LangSimplifiedChinese or Hud.LangTraditionalChinese)
                    && raw == (body ? "Broken Vow" : "Bulwark");
                if (!isEnglishFallback)
                    _hudNameCache.Store(language, body, entity.Raw, resolved);
                return resolved;
            }
            catch (Exception ex)
            {
                ReportBrokenVowHudError("native name", ex);
                return fallback;
            }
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
                if (!OwnsBrokenVowHud(__instance)) return;
                int count = _hudVisible ? _hudBars.Count : 0;
                if (Hud.RebuildPublication(__0.Count, __0.Alpha, count))
                    __0.Begin(count, count > 0 ? 1f : 0f);
                ulong pubBody = 0UL, pubShield = 0UL;
                for (int i = 0; i < count; ++i)
                {
                    var label = _hudLabels[i];
                    var bar = label.Body ? _hudBars.Body : _hudBars.Shield;
                    __0.SetBar(i, true, bar.Health, bar.Stagger, _hudShowStagger, LocStr.Literal(label.Name));
                    if (label.Body) pubBody = _hudExecutioner.Raw;
                    else pubShield = _hudShield.Raw;
                }
                if (_hudVisible && count > 0 && __0.Alpha > 0f)
                    SetBrokenVowBarsShown(pubBody, pubShield);
                else
                    SetBrokenVowBarsShown(0UL, 0UL);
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
