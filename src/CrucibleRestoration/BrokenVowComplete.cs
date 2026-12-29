using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.AiControl;
using PatchOwner = HarmonyLib.Harmony;
using static CrucibleRestoration.BrokenVowPolicy;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static readonly object _brokenVowCompleteLock = new();
        private static readonly ContentLedger _brokenVowLedger = new();
        private static int _brokenVowCompleteErrors;
        private static volatile BossRushContentState _rushContent = BossRushContentState.Blocked("not-initialized");

        private static bool IsNativeAssetGone(Exception error) =>
            error is ObjectDisposedException or ObjectCollectedException;

        private static void LogContentUndoError(int index, Exception error) =>
            _logBuffer?.EnqueueWarning($"[boss-content] undo edit={index} failed ({error.GetType().Name})");

        private static void InstallBrokenVowComplete(PatchOwner harmony)
        {
            // OpenBeta 27544212 KB: unique 0x179E3C4 (resolved by reflection).
            PatchRequired(harmony, typeof(InitializeContentSystem), nameof(InitializeContentSystem.OnInit),
                new[] { typeof(Frame) }, typeof(void), prefix: nameof(PrefixBrokenVowCompleteInit));
            ResetBrokenVowComplete();
        }

        private static void ResetBrokenVowComplete()
        {
            lock (_brokenVowCompleteLock)
            {
                UndoBrokenVowCompleteLocked();
                _brokenVowCompleteErrors = 0;
            }
        }

        // Only undo assets owned by a different simulation game instance. A late view
        // callback observing ptrA -> ptrB must never undo Session B's already-applied edits.
        private static void ResetBrokenVowCompleteIfNotOwnedBy(long activeGameId)
        {
            lock (_brokenVowCompleteLock)
            {
                if (!_brokenVowLedger.IsDirty &&
                    !ShouldUndoOnSessionReplacement(_brokenVowLedger.OwnerSessionId, activeGameId))
                    return;
                UndoBrokenVowCompleteLocked();
                _brokenVowCompleteErrors = 0;
            }
        }

        private static bool UndoBrokenVowCompleteLocked()
        {
            _rushContent = BossRushContentState.Blocked("undo");
            bool clean = _brokenVowLedger.UndoAll(LogContentUndoError, IsNativeAssetGone);
            if (!clean)
            {
                int remaining = _brokenVowLedger.PendingUndoCount;
                _rushContent = BossRushContentState.Blocked($"undo-incomplete:{remaining}");
                _logBuffer?.EnqueueWarning(
                    $"[boss-content] retained {remaining} unresolved live undo edit(s); blocking new transactions until reverted");
                return false;
            }
            _rushContent = BossRushContentState.Blocked("not-initialized");
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PrefixBrokenVowCompleteInit(Frame __0)
        {
            lock (_brokenVowCompleteLock)
            {
                _rushContent = BossRushContentState.Blocked("initializing");
                bool allowed = false;
                try
                {
                    // OnInit precedes players and playlists. Mirror SessionSafetyGate's realm and
                    // co-op checks here; BossRushPolicy.Enabled already requires DisableContentInstancing.
                    var user = __0?.RuntimeConfig?.User;
                    var game = __0?.Game;
                    long activeGameId = game != null ? game.Pointer.ToInt64() : 0;
                    var flags = user?.InitialGameFlags ?? default;
                    bool instanced = (flags & (MoonGameFlags.IsInstancedSession | MoonGameFlags.IsCrucibleSession |
                        MoonGameFlags.IsEncounterSession | MoonGameFlags.IsCinematicRewatchSession | MoonGameFlags.PlayPrologue)) != 0
                        || user?.IsInInstancedRealm() == true;
                    bool matchmaking = (flags & MoonGameFlags.IsMatchmaking) != 0;
                    bool offline = game?.IsOffline == true;
                    allowed = _installed && CanPatchContentAssets(BossRushPolicy.Enabled(_config), user != null && game != null,
                        instanced, matchmaking, offline, _config?.AllowMultiplayer == true) && (offline || _config.UnlockTrial1);
                    if (!allowed)
                    {
                        UndoBrokenVowCompleteLocked();
                        return;
                    }

                    // If a new session starts before the main-thread replacement callback runs (or
                    // if a prior undo left unresolved live edits), revert cleanly before staging.
                    if (_brokenVowLedger.IsDirty ||
                        ShouldUndoOnSessionReplacement(_brokenVowLedger.OwnerSessionId, activeGameId))
                    {
                        if (!UndoBrokenVowCompleteLocked())
                            return;
                    }

                    var context = __0.Context;
                    var resources = context?.ResourceManager;
                    var serializer = context?.AssetSerializer;
                    if (resources == null || serializer == null)
                    {
                        _rushContent = BossRushContentState.Blocked("missing-resources");
                        if (Interlocked.Increment(ref _brokenVowCompleteErrors) <= 5)
                            _logBuffer?.EnqueueWarning("[broken-vow-content] missing resources or serializer");
                        return;
                    }

                    T Asset<T>(long guid) where T : AssetObject =>
                        resources.GetAsset(new AssetGuid { Value = guid })?.TryCast<T>()
                        ?? throw new InvalidOperationException($"Missing Broken Vow content asset {guid}.");

                    var body = Asset<NpcEntityData>(EntityDataGuid);
                    var director = Asset<BossBattleDirectorStrategyData>(DirectorStrategyGuid);
                    var executioner = Asset<GenericBossAiControllerData>(ControllerGuid);
                    var shield = Asset<GenericBossAiControllerData>(ShieldControllerGuid);
                    var edits = new List<(Action Apply, Action Undo)>();
                    var staged = new List<IntPtr>(8);
                    string polygon = null;
                    if (Stage(body) && !body.IsBoss)
                        edits.Add((() => body.IsBoss = true, () => body.IsBoss = false));
                    if (Stage(director))
                        polygon = StageBrokenVowDirector(edits, director, Asset<BossBattleDirectorStrategyData>);
                    if (Stage(executioner)) StageBrokenVowExecutionerAi(edits, executioner, serializer);
                    if (Stage(shield)) StageBrokenVowShieldAi(edits, shield, serializer);

                    StageDonorEncounters(edits, Stage, resources, serializer,
                        out var donorAStorage, out var donorAStrategy, out var donorBStorage, out var donorBStrategy);

                    if (staged.Count > 0)
                    {
                        _brokenVowLedger.CommitBatch(edits, staged, activeGameId, IsNativeAssetGone);
                        _logBuffer?.EnqueueInfo($"[broken-vow-content] assets={staged.Count} edits={edits.Count}{polygon}");
                    }
                    else
                    {
                        _brokenVowLedger.ConfirmOwnerSession(activeGameId);
                    }

                    bool brokenVowReady = _brokenVowLedger.HasApplied(body.Pointer) &&
                        _brokenVowLedger.HasApplied(director.Pointer) &&
                        _brokenVowLedger.HasApplied(executioner.Pointer) &&
                        _brokenVowLedger.HasApplied(shield.Pointer);
                    bool donorAReady = _brokenVowLedger.HasApplied(donorAStorage.Pointer) &&
                        _brokenVowLedger.HasApplied(donorAStrategy.Pointer);
                    bool donorBReady = _brokenVowLedger.HasApplied(donorBStorage.Pointer) &&
                        _brokenVowLedger.HasApplied(donorBStrategy.Pointer);
                    _rushContent = BossRushContentState.Publish(
                        _brokenVowLedger.OwnerSessionId, brokenVowReady, donorAReady, donorBReady);

                    bool Stage(AssetObject asset)
                    {
                        if (_brokenVowLedger.HasApplied(asset.Pointer)) return false;
                        staged.Add(asset.Pointer);
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    if (_brokenVowLedger.IsDirty)
                    {
                        _rushContent = BossRushContentState.Blocked($"rollback-incomplete:{_brokenVowLedger.PendingUndoCount}");
                        _logBuffer?.EnqueueWarning(
                            $"[boss-content] commit rollback retained {_brokenVowLedger.PendingUndoCount} unresolved live undo edit(s)");
                    }
                    else
                    {
                        _rushContent = BossRushContentState.Blocked($"init-failed:{ex.GetType().Name}");
                    }
                    if (!allowed) UndoBrokenVowCompleteLocked();
                    // Only throttle diagnostics; a peer-local error must never disable a later init.
                    if (Interlocked.Increment(ref _brokenVowCompleteErrors) > 5) return;
                    _logBuffer?.Recorder?.Fault("other");
                    _logBuffer?.EnqueueWarning($"[broken-vow-content] initialization failed ({ex.GetType().Name})");
                }
            }
        }

        private static string StageBrokenVowDirector(List<(Action Apply, Action Undo)> edits,
            BossBattleDirectorStrategyData director, Func<long, BossBattleDirectorStrategyData> asset)
        {
            if (director.ZoneGuid != DirectorZoneGuid) throw new InvalidOperationException("Unexpected Executioner director zone.");
            var originalLinks = director.OnKilledWorldEventFlagDataLinks;
            if (originalLinks == null || originalLinks.Count == 0)
            {
                // Boss Rush copies ExecutionerDefeated (bit 524288 on 1680808782903340618) from
                // 3131818742681019273. Director 3763531183571783452 has no DisableConditions or
                // RequiredConditions blocking replays. ResetBrokenVowComplete undoes the link swap on exit.
                var source = asset(BossRushExecutionerDirectorStrategyGuid).OnKilledWorldEventFlagDataLinks;
                if (source != null && source.Count > 0)
                {
                    var links = new Il2CppSystem.Collections.Generic.List<QuantumConditionIsWorldEventSet>();
                    for (int i = 0; i < source.Count; i++) links.Add(source[i]);
                    edits.Add((() => director.OnKilledWorldEventFlagDataLinks = links,
                        () => director.OnKilledWorldEventFlagDataLinks = originalLinks));
                }
            }

            var warrick = asset(WarrickDirectorStrategyGuid).EmbeddedShape;
            var reference = warrick?.PolygonPoints;
            var shape = director.EmbeddedShape;
            var original = shape?.PolygonPoints;
            int currentCount = original?.Length ?? 0;
            int referenceCount = reference?.Length ?? 0;
            bool replace = referenceCount > currentCount;
            if (replace)
            {
                var points = new Il2CppStructArray<FPVector2>(referenceCount);
                for (int i = 0; i < referenceCount; i++) points[i] = reference[i];
                if (shape != null)
                    edits.Add((() => shape.PolygonPoints = points, () => shape.PolygonPoints = original));
                else
                {
                    var replacement = new EmbeddedShape
                    {
                        Type = warrick.Type, BoxExtents = warrick.BoxExtents, YOffset = warrick.YOffset,
                        Height = warrick.Height, Radius = warrick.Radius, ArcAngle = warrick.ArcAngle,
                        ApplyVerticalOffset = warrick.ApplyVerticalOffset, PolygonPoints = points
                    };
                    edits.Add((() => director.EmbeddedShape = replacement, () => director.EmbeddedShape = shape));
                }
            }
            return $" polygon={currentCount} warrick={referenceCount} copied={replace}";
        }

        private static void StageBrokenVowExecutionerAi(List<(Action Apply, Action Undo)> edits,
            GenericBossAiControllerData ai, IAssetSerializer serializer)
        {
            var groups = ai.ActionList?.ActionGroups;
            if (groups == null || groups.Length < 4) throw new InvalidOperationException("Missing Executioner action groups.");
            var config = ai.RangedRetaliationConfig ?? throw new InvalidOperationException("Missing ranged retaliation settings.");
            bool enabled = config.Enabled;
            int hits = config.MinRangedHits;
            var distance = config.MaxDistance;
            edits.Add((() => config.Enabled = true, () => config.Enabled = enabled));
            edits.Add((() => config.MinRangedHits = RangedRetaliationMinHits, () => config.MinRangedHits = hits));
            edits.Add((() => config.MaxDistance = FP.FromRaw(RangedRetaliationMaxDistRaw), () => config.MaxDistance = distance));

            foreach (var act in BrokenVowActions(groups[0].Actions))
            {
                var selection = act.SelectionParams;
                var cooldown = selection?.Cooldown;
                if (act.DebugParams?.Name == "If player far" && cooldown != null)
                {
                    var flags = cooldown.Flags;
                    edits.Add((() => cooldown.Flags = flags | (CooldownFlags)CooldownFlagRangedRetaliation,
                        () => cooldown.Flags = flags));
                }
                if (HasBrokenVowCondition(selection?.Conditions, CondTargetPlayerIsHealing))
                {
                    var weight = selection.BaseWeight;
                    edits.Add((() => selection.BaseWeight = FP.FromRaw(HealingPunishWeightRaw), () => selection.BaseWeight = weight));
                }
            }

            var main = groups[1].Actions;
            foreach (var act in BrokenVowActions(main))
            {
                if (act.Data.Id.Value != RetimedShieldAttackGuid) continue;
                var combos = act.ComboParams;
                if (combos == null || combos.Length < 2) continue;
                var follow = combos[1];
                if (follow == null || follow.Action.Id.Value != RetimedShieldAttackBFastGuid) continue;
                var original = follow.Conditions;
                if (HasBrokenVowCondition(original, CondHealthFrac))
                {
                    var conditions = RewriteBrokenVowConditions(original, removeHealth: true);
                    edits.Add((() => follow.Conditions = conditions, () => follow.Conditions = original));
                }
            }

            var withoutShield = groups[2].Actions;
            foreach (var act in BrokenVowActions(withoutShield))
            {
                var selection = act.SelectionParams;
                long id = act.Data.Id.Value;
                if (id == SpinAttackNoTpGuid && act.DebugParams is { Mute: true } debug)
                    edits.Add((() => debug.Mute = false, () => debug.Mute = true));
                var original = selection?.Conditions;
                bool sword = id == RetimedSwordComboAttackGuid && HasBrokenVowCondition(original, CondHealthFrac);
                bool attach = id == ShieldAttachGuid && HasBrokenVowCondition(original, CondExecutionerShieldState);
                if (!sword && !attach) continue;
                var conditions = RewriteBrokenVowConditions(original, removeHealth: sword);
                edits.Add((() => selection.Conditions = conditions, () => selection.Conditions = original));
            }

            var scratch = CloneBrokenVowController(serializer, ai);
            var pool = BrokenVowTemplates(scratch);
            var extraWithoutShield = new List<ActionSelection>();
            // Reserve authored templates before selecting generic scratch actions.
            Append(withoutShield, extraWithoutShield, TwoHandSwordComboGuid, () =>
                UnmuteBrokenVowAction(TakeTemplate(TwoHandSwordComboGuid) ??
                    throw new InvalidOperationException("Missing authored Executioner two-handed combo."), "Phase 2 2h Combo"));
            Append(withoutShield, extraWithoutShield, SpinAttackNoTpGuid, () =>
            {
                var authored = TakeTemplate(SpinAttackNoTpGuid);
                return authored != null ? UnmuteBrokenVowAction(authored) :
                    Fresh("Spin Attack (No Teleport)", SpinAttackNoTpGuid, 786432, 13107, 131072, CooldownFlags.None,
                        Condition(CondAngle, 0, 10485760, 0), Condition(CondDistance, 2, 0, 589824));
            });
            Append(withoutShield, extraWithoutShield, TeleportCloseGuid, () =>
                Fresh("Without Shield Teleport Close", TeleportCloseGuid, 458752, 0, 196608,
                    (CooldownFlags)CooldownFlagRangedRetaliation, Condition(CondDistance, 1, 458752, 0)));
            AppendCombatAttacks(withoutShield, extraWithoutShield, spinFirst: true);
            StageBrokenVowGroup(edits, groups, 2, withoutShield, extraWithoutShield);

            var extraMain = new List<ActionSelection>();
            AppendCombatAttacks(main, extraMain, spinFirst: false);
            StageBrokenVowGroup(edits, groups, 1, main, extraMain);

            var dodge = groups[3].Actions;
            var extraDodge = new List<ActionSelection>();
            Append(dodge, extraDodge, Phase2TauntGuid, () =>
                Fresh("Phase 2 Transition Roar", Phase2TauntGuid, Phase2TauntCooldownRaw, 0, Phase2TauntWeightRaw,
                    CooldownFlags.None, Condition(CondHealthFrac, 2, 0, Phase2HealthThresholdRaw)));
            StageBrokenVowGroup(edits, groups, 3, dodge, extraDodge);

            ActionSelection TakeTemplate(long guid)
            {
                int i = pool.FindIndex(a => a.Data.Id.Value == guid);
                if (i < 0) return null;
                var chosen = pool[i];
                pool.RemoveAt(i);
                return chosen;
            }

            ActionSelection NextTemplate(bool needsCombo)
            {
                // Save combo-capable templates for the two delayed AOE follow-ups.
                int i = pool.FindIndex(a => needsCombo ? (a.ComboParams?.Length ?? 0) > 0 && a.ComboParams[0] != null
                    : (a.ComboParams?.Length ?? 0) == 0);
                if (i < 0 && !needsCombo && pool.Count > 0) i = 0;
                if (i < 0) throw new InvalidOperationException("Exhausted Executioner action templates.");
                var chosen = pool[i];
                pool.RemoveAt(i);
                return chosen;
            }

            ActionSelection Fresh(string name, long guid, long cooldown, long variation, long weight, CooldownFlags flags,
                params ConditionData[] conditions)
            {
                var template = NextTemplate(needsCombo: false);
                ConfigureCommon(template, name, guid, cooldown, variation, weight, flags, conditions);
                template.ComboParams = new Il2CppReferenceArray<ComboParams>(0);
                return template;
            }

            void AppendCombatAttacks(Il2CppReferenceArray<ActionSelection> original, List<ActionSelection> additions, bool spinFirst)
            {
                Append(original, additions, LongRunAttackGuid, () =>
                    Fresh("Long Run Attack", LongRunAttackGuid, 458752, 13107, 196608,
                        (CooldownFlags)CooldownFlagRangedRetaliation,
                        Condition(CondAngle, 0, 9175040, 0), Condition(CondDistance, 7, 327680, 983040)));
                if (spinFirst) AppendSpin();
                Append(original, additions, DelayedAttackGuid, () =>
                {
                    var template = NextTemplate(needsCombo: true);
                    ConfigureCommon(template, "Phase 2 Delayed AOE", DelayedAttackGuid, 1048576, 13107, 163840,
                        CooldownFlags.None, Condition(CondHealthFrac, 2, 0, Phase2HealthThresholdRaw),
                        Condition(CondAngle, 0, 10485760, 0), Condition(CondDistance, 2, 0, 524288));
                    var follow = template.ComboParams[0];
                    follow.Action = ActionReference(DelayedAttackFollowUpGuid);
                    follow.Probability = FP.FromRaw(65536);
                    follow.IgnoreTarget = false;
                    follow.Skippable = false;
                    follow.Timeout = default;
                    follow.Conditions = BrokenVowConditions(Condition(CondDistance, 2, 0, 524288));
                    template.ComboParams = BrokenVowReferenceArray(new[] { follow });
                    return template;
                });
                if (!spinFirst) AppendSpin();

                void AppendSpin() => Append(original, additions, SpinAttackForwardGuid, () =>
                    Fresh("Spin Forward", SpinAttackForwardGuid, 786432, 13107, 131072, CooldownFlags.None,
                        Condition(CondAngle, 0, 10485760, 0), Condition(CondDistance, 7, 196608, 589824)));
            }
        }

        private static void StageBrokenVowShieldAi(List<(Action Apply, Action Undo)> edits,
            GenericBossAiControllerData ai, IAssetSerializer serializer)
        {
            var groups = ai.ActionList?.ActionGroups;
            if (groups == null || groups.Length == 0) throw new InvalidOperationException("Missing shield action group.");
            var original = groups[0].Actions;
            var additions = new List<ActionSelection>();
            List<ActionSelection> templates = null;
            Append(original, additions, ShieldLeftAttackGuid, () => Swipe("Shield Left Swipe", ShieldLeftAttackGuid));
            Append(original, additions, ShieldRightAttackGuid, () => Swipe("Shield Right Swipe", ShieldRightAttackGuid));
            StageBrokenVowGroup(edits, groups, 0, original, additions);

            ActionSelection Swipe(string name, long guid)
            {
                templates ??= BrokenVowTemplates(CloneBrokenVowController(serializer, ai));
                if (additions.Count >= templates.Count) throw new InvalidOperationException("Exhausted shield action templates.");
                return BuildShieldSwipe(templates[additions.Count], name, guid);
            }
        }

        private static ActionSelection BuildShieldSwipe(ActionSelection template, string name, long guid)
        {
            // VariationFrac is relative to the 3.5-second base: 0.2 / 3.5 in Q16.16.
            ConfigureCommon(template, name, guid, 229376, 3745, 98304, CooldownFlags.None,
                Condition(CondAngle, 0, 10485760, 0), Condition(CondDistance, 2, 0, 294912));
            template.ComboParams = new Il2CppReferenceArray<ComboParams>(0);
            return template;
        }

        private static void ConfigureCommon(ActionSelection template, string name, long guid,
            long cooldownRaw, long variationRaw, long weightRaw, CooldownFlags flags, params ConditionData[] conditions)
        {
            UnmuteBrokenVowAction(template, name);
            template.Data = ActionReference(guid);
            var selection = template.SelectionParams ?? throw new InvalidOperationException("Missing action selection settings.");
            selection.SelectionChance = FP.FromRaw(65536);
            selection.BaseWeight = FP.FromRaw(weightRaw);
            selection.Additives = new Il2CppStructArray<WeightData>(0);
            selection.Multipliers = new Il2CppStructArray<WeightData>(0);
            selection.Conditions = BrokenVowConditions(conditions);
            var cooldown = selection.Cooldown ?? throw new InvalidOperationException("Missing action cooldown settings.");
            cooldown.Flags = flags;
            cooldown.InitialCooldownTemp = default;
            cooldown.ReceiveChannels = CooldownChannel.None;
            cooldown.CooldownEvents = new Il2CppStructArray<CooldownEventData>(0);
            cooldown.BaseCooldown = new VariableCooldown { BaseValue = FP.FromRaw(cooldownRaw), VariationFrac = FP.FromRaw(variationRaw) };
        }

        private static ActionSelection UnmuteBrokenVowAction(ActionSelection action, string name = null)
        {
            var debug = action.DebugParams ?? new ActionDebugParams();
            if (name != null) debug.Name = name;
            debug.Mute = false;
            debug.Solo = false;
            action.DebugParams = debug;
            return action;
        }

        private static GenericBossAiControllerData CloneBrokenVowController(IAssetSerializer serializer, GenericBossAiControllerData ai)
        {
            var clones = serializer.AssetsFromByteArray(serializer.AssetToByteArray(ai));
            var scratch = clones?.Length == 1 ? clones[0]?.TryCast<GenericBossAiControllerData>() : null;
            if (scratch == null || scratch.Pointer == ai.Pointer) throw new InvalidOperationException("AI scratch clone failed.");
            return scratch;
        }

        private static List<ActionSelection> BrokenVowTemplates(GenericBossAiControllerData scratch)
        {
            var pool = new List<ActionSelection>();
            var seen = new HashSet<IntPtr>();
            var groups = scratch.ActionList?.ActionGroups;
            // Prefer spare templates in the last (unused) groups.
            for (int g = (groups?.Length ?? 0) - 1; g >= 0; g--)
                foreach (var action in BrokenVowActions(groups[g]?.Actions))
                    if (action.SelectionParams?.Cooldown != null && seen.Add(action.Pointer)) pool.Add(action);
            return pool;
        }

        private static IEnumerable<ActionSelection> BrokenVowActions(Il2CppReferenceArray<ActionSelection> actions)
        {
            for (int i = 0; i < (actions?.Length ?? 0); i++)
                if (actions[i] is { } action) yield return action;
        }

        private static bool HasAction(Il2CppReferenceArray<ActionSelection> actions, long guid)
        {
            foreach (var action in BrokenVowActions(actions))
                if (action.Data.Id.Value == guid) return true;
            return false;
        }

        private static void Append(Il2CppReferenceArray<ActionSelection> original, List<ActionSelection> additions,
            long guid, Func<ActionSelection> build)
        {
            if (!HasAction(original, guid)) additions.Add(build());
        }

        private static void StageBrokenVowGroup(List<(Action Apply, Action Undo)> edits,
            Il2CppReferenceArray<ActionSelectionGroup> groups, int index, Il2CppReferenceArray<ActionSelection> original,
            List<ActionSelection> additions)
        {
            if (additions.Count == 0) return;
            int count = original?.Length ?? 0;
            var actions = new ActionSelection[count + additions.Count];
            for (int i = 0; i < count; i++) actions[i] = original[i];
            additions.CopyTo(actions, count);
            var replacement = BrokenVowReferenceArray(actions);

            var klass = Il2CppClassPointerStore<ActionSelectionGroup>.NativeClassPtr;
            if (!IL2CPP.il2cpp_class_is_valuetype(klass))
            {
                edits.Add((() => groups[index].Actions = replacement, () => groups[index].Actions = original));
                return;
            }

            // The vendor wrapper is a managed reference even if the native group is
            // inline. Its array getter then boxes a copy; the setter must target the slot.
            int stride = IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(groups.Pointer));
            uint alignment = 0;
            var field = IL2CPP.il2cpp_class_get_field_from_name(klass, "Actions");
            if (field == IntPtr.Zero || stride != IL2CPP.il2cpp_class_value_size(klass, ref alignment))
                throw new InvalidOperationException("Unexpected inline action group layout.");
            int offset = checked((int)IL2CPP.il2cpp_field_get_offset(field)) - 2 * IntPtr.Size;
            if (offset < 0 || offset + IntPtr.Size > stride) throw new InvalidOperationException("Invalid action group slot.");
            IntPtr slot = IntPtr.Add(groups.Pointer, checked(4 * IntPtr.Size + index * stride + offset));
            edits.Add((() => SetInline(replacement), () => SetInline(original)));

            void SetInline(Il2CppReferenceArray<ActionSelection> value) =>
                IL2CPP.il2cpp_gc_wbarrier_set_field(groups.Pointer, slot, value?.Pointer ?? IntPtr.Zero);
        }

        private static Il2CppReferenceArray<T> BrokenVowReferenceArray<T>(T[] items) where T : Il2CppObjectBase
        {
            var result = new Il2CppReferenceArray<T>(items.Length);
            int stride = IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(result.Pointer));
            if (stride != IntPtr.Size || IL2CPP.il2cpp_class_is_valuetype(Il2CppClassPointerStore<T>.NativeClassPtr))
                throw new InvalidOperationException("Unexpected AI reference-array layout.");
            // The vendor array indexer writes references without the GC barrier.
            for (int i = 0; i < items.Length; i++)
                IL2CPP.il2cpp_gc_wbarrier_set_field(result.Pointer, IntPtr.Add(result.Pointer, checked((4 + i) * stride)),
                    items[i]?.Pointer ?? IntPtr.Zero);
            return result;
        }

        private static AssetRefCommonActionData ActionReference(long guid) => new() { Id = new AssetGuid { Value = guid } };

        private static ConditionData Condition(int parameter, int bits, long from, long to) => new()
        {
            Parameter = (ConditionType)parameter, PackedBits = bits, Fp0 = FP.FromRaw(from), Fp1 = FP.FromRaw(to)
        };

        private static Il2CppStructArray<ConditionData> BrokenVowConditions(params ConditionData[] conditions) => new(conditions);

        private static bool HasBrokenVowCondition(Il2CppStructArray<ConditionData> conditions, int parameter)
        {
            for (int i = 0; i < (conditions?.Length ?? 0); i++)
                if ((int)conditions[i].Parameter == parameter) return true;
            return false;
        }

        private static Il2CppStructArray<ConditionData> RewriteBrokenVowConditions(Il2CppStructArray<ConditionData> conditions,
            bool removeHealth)
        {
            var revised = new List<ConditionData>(conditions.Length);
            for (int i = 0; i < conditions.Length; i++)
            {
                var condition = conditions[i];
                if (removeHealth && (int)condition.Parameter == CondHealthFrac) continue;
                if (!removeHealth && (int)condition.Parameter == CondExecutionerShieldState)
                    condition.PackedBits = PackShieldState(ShieldStateDetachedAlive);
                revised.Add(condition);
            }
            return BrokenVowConditions(revised.ToArray());
        }
    }
}
