using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppMoon.CheeseUI.Machinery;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using MelonLoader.NativeUtils;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleRestoration
{
    /// <summary>
    /// Installs and manages all OpenBeta Harmony patches and minimal NativeHooks with outermost try/catch,
    /// per-hook circuit breakers, rate-limited diagnostics, and clean session restoration.
    /// </summary>
    internal static unsafe partial class EchoTrialHooks
    {
        private const string HarmonyOwnerId = "WickedEclipse.CrucibleRestoration";

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate byte CrucibleWantsToPerformActionNative(IntPtr self, IntPtr framePtr, IntPtr paramsPtr, IntPtr method);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate byte CanUseFoodBagNative(EquipmentComponent* self, IntPtr framePtr, IntPtr method);

        private struct PendingDirectOfferingScope
        {
            public bool Active;
            public int FrameNumber;
            public EntityRef Hero;
            public EntityRef Statue;
            public long OfferingGuid;
            public bool Invoked;
        }

        [ThreadStatic]
        private static PendingDirectOfferingScope _pendingDirectOffering;

        private static readonly CrucibleWantsToPerformActionNative CrucibleWantsActionDetour = DetourCrucibleWantsToPerformAction;
        private static readonly CanUseFoodBagNative CanUseFoodBagDetour = DetourCanUseFoodBag;
        private static IntPtr _tryGetPerCharacterDataMethod;
        private static bool _directOfferingLayoutVerified;

        private static NativeHook<CrucibleWantsToPerformActionNative> _crucibleWantsActionHook;
        private static NativeHook<CanUseFoodBagNative> _canUseFoodBagHook;
        private static CrucibleWantsToPerformActionNative _crucibleWantsActionTrampoline;
        private static CanUseFoodBagNative _canUseFoodBagTrampoline;
        private static int _crucibleWantsActionInFlight;
        private static int _canUseFoodBagInFlight;
        private static int _crucibleWantsActionDetaching;
        private static int _canUseFoodBagDetaching;
        private static readonly BoonScreenHealControlTracker _boonHealTracker = new();
        private static int _updateParamsInputOffset = -1;

        private static PatchOwner _harmony;
        private static volatile bool _installed;
        private static volatile EchoTrialConfig _config = EchoTrialConfig.CreateDefault();
        private static SessionLifecycleTracker _sessionTracker;
        private static DiagnosticLogBuffer _logBuffer;

        private static HookCircuitBreaker _poolBreaker;
        private static HookCircuitBreaker _rescueBreaker;
        private static HookCircuitBreaker _atriumBreaker;
        private static HookCircuitBreaker _conditionBreaker;
        private static HookCircuitBreaker _elsaProximityBreaker;
        private static HookCircuitBreaker _marketDialogueBreaker;
        private static HookCircuitBreaker _questCompleteBreaker;
        private static HookCircuitBreaker _vendorStockBreaker;
        private static HookCircuitBreaker _freeOfferingBreaker;
        private static HookCircuitBreaker _directSacrificeBreaker;
        private static HookCircuitBreaker _shufflerBreaker;
        private static HookCircuitBreaker _stageModifierBreaker;
        private static HookCircuitBreaker _floorHudBreaker;
        private static HookCircuitBreaker _seneschalRoomBreaker;
        private static HookCircuitBreaker _foodHealBreaker;
        private static HookCircuitBreaker _traceHealBlockBreaker;
        private static HookCircuitBreaker _cruciblePluginNativeBreaker;
        private static HookCircuitBreaker _foodBagNativeBreaker;

        private static long _lastDiagnosticHitTick;
        private static int _actionComponentIndex = -1;
        private static int _teamComponentIndex = -1;
        private static int _interactableComponentIndex = -1;
        private static IntPtr _tryGetComponentSetMethod;

        internal static bool Installed => _installed;

        private static PolicyDecision Resolve(Frame frame) =>
            SessionSafetyGate.ResolveFrame(frame, _config, _sessionTracker, _logBuffer);

        internal static void UpdateConfig(EchoTrialConfig config)
        {
            _config = (config ?? EchoTrialConfig.CreateDefault()).Normalize();
        }

        internal static void Install(
            EchoTrialConfig config,
            SessionLifecycleTracker sessionTracker,
            DiagnosticLogBuffer logBuffer)
        {
            if (_harmony != null)
            {
                throw new InvalidOperationException("EchoTrialHooks already installed.");
            }

            _config = (config ?? EchoTrialConfig.CreateDefault()).Normalize();
            _sessionTracker = sessionTracker ?? throw new ArgumentNullException(nameof(sessionTracker));
            _logBuffer = logBuffer ?? throw new ArgumentNullException(nameof(logBuffer));

            InitBreakers(_config);
            PreloadMetadataAndHelpers();
            ResolveNativeFieldOffsets();
            if (DirectSacrificePolicy.ShouldInstallAltarHooks(_config))
            {
                VerifyDirectOfferingLayout();
            }

            if (FloorShufflerGuard.VerifyLayout(out string layoutSummary))
            {
                _logBuffer.EnqueueInfo($"[floor-shuffler] Verified OpenBeta layout: {layoutSummary}");
            }
            else
            {
                _logBuffer.EnqueueWarning($"[floor-shuffler] {layoutSummary}; runtime shuffler heal will pass through safely.");
            }

            var harmony = new PatchOwner(HarmonyOwnerId);
            try
            {
                if (_config.HookEnemyStats) InstallEnemyScaling(harmony);

                // 1. Legacy pool entry (DisableContentInstancing)
                PatchRequired(
                    harmony,
                    typeof(CrucibleEntrancePoolInteractableData),
                    "Interact",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef) },
                    typeof(ActionData),
                    prefix: nameof(PrefixPoolInteract),
                    finalizer: nameof(FinalizerPoolInteract));

                PatchRequired(
                    harmony,
                    typeof(CrucibleEntrancePoolInteractableData),
                    "CanInteract",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef) },
                    typeof(bool),
                    postfix: nameof(PostfixPoolCanInteract));

                if (BossRushPolicy.Enabled(_config))
                {
                    InstallBossRushRooms(harmony);
                    InstallWarrickLeap(harmony);
                    if (_config.HookBossRushCoop) InstallBossRushCoop(harmony);
                    InstallBossRushDrops(harmony);
                    InstallBrokenVowComplete(harmony);
                    InstallBrokenVowStats(harmony);
                    InstallBrokenVowShieldClaw(harmony);
                    InstallBossRushHud(harmony);
                    BossRushMusic.Install(harmony, _logBuffer, _config);
                }

                if (_config.HookPoolDive)
                {
                    // EnterCrucible inherits this unique update in both solo and shared realms.
                    if (sizeof(InteractionInstanceData) != 0x38 || sizeof(EntityRef) != 8 ||
                        !MatchesUnboxedField<InteractionInstanceData>(
                            nameof(InteractionInstanceData.InteractableEntityRef), 0x30))
                        throw new InvalidOperationException("Incompatible OpenBeta pool interaction layout.");
                    PatchRequired(harmony, typeof(TeleportToLocationActionData), "Update",
                        new[] { typeof(Frame), typeof(EntityRef), typeof(Il2CppPhoton.Deterministic.FP) },
                        typeof(void), prefix: nameof(PrefixPoolDiveUpdate));
                }

                if (_config.AllowMultiplayer || BossRushPolicy.Enabled(_config))
                {
                    if (_config.AllowMultiplayer)
                    {
                        // The director's OnPlayerDied signal can precede both the
                        // LastDeathPosition write and the native rescue trigger.
                        PatchRequired(harmony, typeof(HeroData), "OnCharacterDied",
                            new[] { typeof(Frame), typeof(EntityRef), typeof(Damage).MakeByRefType(),
                                typeof(DamageResponse).MakeByRefType() }, typeof(void),
                            prefix: nameof(PrefixHeroDeath), postfix: nameof(PostfixHeroDeath),
                            finalizer: nameof(FinalizerHeroDeath));
                        // Unique targets in 27653031 and 27657695. Patch only the
                        // dungeon director's response to a revival, never the global signal.
                        PatchRequired(harmony, typeof(InfiniteDungeonAPI), "ShouldForceRespawn",
                            new[] { typeof(Frame), typeof(RuntimeCharacterReference) }, typeof(bool),
                            postfix: nameof(PostfixShouldForceRespawn));
                        PatchRequired(harmony, typeof(ResurrectActionData), "CanInteract",
                            new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef) }, typeof(bool),
                            postfix: nameof(PostfixCanRescue));
                        // InfiniteDungeonDirector.OnHeroRespawned is an 8-byte tail-jump stub directly
                        // before OnPlayerDied (27657695 RVA 0x3B9271C -> 0x3B907C0). Capture RespawnInfo
                        // in DirectorSystem.OnHeroRespawned (unique RVA 0x3D1F7F8, 534B .pdata) and hook
                        // EndRunAndLeaveInstancedRealm (unique RVA 0x3B907C0, 176B .pdata) directly.
                        PatchRequired(harmony, typeof(Il2CppQuantum.Director.DirectorSystem), "OnHeroRespawned",
                            new[] { typeof(Frame), typeof(EntityRef), typeof(RespawnInfo) }, typeof(void),
                            prefix: nameof(PrefixDirectorHeroRespawned),
                            finalizer: nameof(FinalizerDirectorHeroRespawned));
                        PatchRequired(harmony, typeof(InfiniteDungeonDirector), "EndRunAndLeaveInstancedRealm",
                            new[] { typeof(Frame), typeof(EntityRef) }, typeof(void),
                            prefix: nameof(PrefixTrialEndRunOnRespawn),
                            postfix: _config.AllowCoopReentry && RecoveryEnabled ? nameof(PostfixTrialEndRunOnRespawn) : null);
                    }
                    if (_config.AllowMultiplayer && (_config.AllowCoopReentry || BossRushPolicy.Enabled(_config)))
                    {
                        if (_config.HookBossRushCoop || _config.AllowCoopReentry && RecoveryEnabled)
                            PatchRequired(harmony, typeof(InfiniteDungeonDirector), "Update", new[] { typeof(Frame) },
                                typeof(void), postfix: nameof(PostfixTrialRecoveryUpdate));
                        if (_config.AllowCoopReentry && _config.DropEchoBag)
                            PatchRequired(harmony, typeof(InfiniteDungeonAPI), "AwardExperiencePoints",
                                new[] { typeof(Frame), typeof(RuntimeCharacterReference), typeof(int) },
                                typeof(void), prefix: nameof(PrefixFirstFloorAward));
                        // 27653031, unique RVA 0x4E442E8. GetInteractionHintText is shared.
                        PatchRequired(harmony, typeof(CrucibleEntrancePoolInteractableDataAsset), "ShowInteractionHint",
                            new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef) }, typeof(bool),
                            prefix: nameof(PrefixShowPoolHint));
                        // 27653031, unique RVA 0x3A43824. UpdateStart and UpdateLoop share code.
                        PatchRequired(harmony, typeof(CrucibleTeleportActionData), "Execute",
                            new[] { typeof(Frame), typeof(EntityRef) }, typeof(bool),
                            prefix: nameof(PrefixBeginFloorChange));
                    }
                    PatchRequired(
                        harmony,
                        typeof(EnterCrucibleActionData),
                        "Execute",
                        new[] { typeof(Frame), typeof(EntityRef) },
                        typeof(bool),
                        prefix: nameof(PrefixEnterCrucible));

                    PatchRequired(
                        harmony,
                        typeof(InfiniteDungeonDirector),
                        "UpdateGenerating",
                        new[] { typeof(Frame) },
                        typeof(void),
                        postfix: nameof(PostfixUpdateGenerating));

                    // Instance method. The native trigger also runs in prediction.
                    PatchRequired(
                        harmony,
                        typeof(InfiniteDungeonDirector),
                        "TeleportPlayerIntoCrucible",
                        new[] { typeof(Frame), typeof(EntityRef), typeof(RuntimeCharacterReference) },
                        typeof(void),
                        prefix: nameof(PrefixReenterCrucible),
                        postfix: nameof(PostfixTeleportPlayerIntoCrucible));

                    // OpenBeta 27544212, RVA 0x3A41E48 (unique), void(Frame, bool).
                    // Only this trial director, never the global StreamingAPI.
                    PatchRequired(
                        harmony,
                        typeof(InfiniteDungeonDirector),
                        "UpdateStreaming",
                        new[] { typeof(Frame), typeof(bool) },
                        typeof(void),
                        prefix: nameof(PrefixTrialUpdateStreaming),
                        postfix: nameof(PostfixTrialUpdateStreaming));
                }

                // 2. Atrium access (danosProjectOrumMasonry -> level1 streaming nugget)
                // Resolve the full entrance layout before a verified frame can
                // write the exterior without being able to check the floor.
                bool entranceReady = false;
                StreamingPayloadBridge.RollbackFailureHandler = (primary, rollback) =>
                    _logBuffer?.EnqueueWarning(
                        $"[boss-rush] Director payload rollback failed ({rollback.GetType().Name}) after {primary.GetType().Name}.");
                try
                {
                    StreamingPayloadBridge.InitializeEntrance();
                    entranceReady = true;
                }
                catch (Exception error)
                {
                    _logBuffer.EnqueueError($"[atrium] Streaming bindings unavailable, entrance left native ({error.Message}).");
                }
                if (entranceReady)
                {
                    PatchRequired(harmony, typeof(ActivitySystem), "UpdateStreamingNodeStates",
                        new[] { typeof(Frame) }, typeof(void), postfix: nameof(PostfixUpdateStreamingNodeStates));
                }

                // 3. Quest step gates (QuestAPI + QuantumConditionQuestStepState)
                if (EchoTrialPolicy.ShouldInstallAllRoadsLeadConditionHook(_config))
                {
                    PatchRequired(
                        harmony,
                        typeof(QuantumConditionQuestState),
                        "ConditionPassedInternal",
                        new[] { typeof(Frame), typeof(EntityRef) },
                        typeof(bool),
                        prefix: nameof(PrefixElsaPrerequisite));
                }

                if (_config.StoryEntrance)
                {
                    InstallElsaProximityHooks(harmony);
                    InstallMarketDialogueHook(harmony);
                    InstallCrucibleDialogueHook(harmony);
                }

                PatchRequired(
                    harmony,
                    typeof(QuantumConditionQuestStepState),
                    "ConditionPassedInternal",
                    new[] { typeof(Frame), typeof(EntityRef) },
                    typeof(bool),
                    prefix: nameof(PrefixConditionPassedInternal));

                PatchRequired(
                    harmony,
                    typeof(QuestAPI),
                    "IsQuestStepComplete",
                    new[] { typeof(Frame), typeof(AssetRefGameQuestStepData) },
                    typeof(bool),
                    prefix: nameof(PrefixIsQuestStepCompleteRef));

                PatchRequired(
                    harmony,
                    typeof(QuestAPI),
                    "IsQuestStepComplete",
                    new[] { typeof(Frame), typeof(RuntimeQuestStep) },
                    typeof(bool),
                    prefix: nameof(PrefixIsQuestStepCompleteObj));

                // 4. 4-tier Crucible Offerings obtainability (vendor stock + optional free fallback)
                //    + optional direct altar blood sacrifice bridge
                if (DirectSacrificePolicy.ShouldInstallAltarHooks(_config))
                {
                    PatchRequired(
                        harmony,
                        typeof(CrucibleAltarInteractableData),
                        "Interact",
                        new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef) },
                        typeof(ActionData),
                        prefix: nameof(PrefixAltarInteract));

                    PatchRequired(
                        harmony,
                        typeof(CrucibleAltarInteractableData),
                        "CanInteract",
                        new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef) },
                        typeof(bool),
                        postfix: nameof(PostfixAltarCanInteract));

                    PatchRequired(
                        harmony,
                        typeof(MakeCrucibleOfferingActionData),
                        "Execute",
                        new[] { typeof(Frame), typeof(EntityRef) },
                        typeof(bool),
                        prefix: nameof(PrefixMakeCrucibleOfferingExecute));
                }

                if (DirectSacrificePolicy.ShouldInstallOfferingHook(_config))
                {
                    PatchRequired(
                        harmony,
                        typeof(MakeCrucibleOfferingActionData),
                        "TryMakeRunOffering",
                        new[] { typeof(Frame), typeof(EntityRef), typeof(AssetRefGameQuestStepData) },
                        typeof(bool),
                        prefix: nameof(PrefixTryMakeRunOffering),
                        postfix: nameof(PostfixTryMakeRunOffering));
                }

                PatchRequired(
                    harmony,
                    typeof(EconomyAPI),
                    "TryOpenVendorShop",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef), typeof(string).MakeByRefType(), typeof(bool).MakeByRefType() },
                    typeof(bool),
                    postfix: nameof(PostfixTryOpenVendorShop));

                PatchRequired(
                    harmony,
                    typeof(VendorInventoryRestockDirector),
                    "TryRestockVendor",
                    new[] { typeof(Frame) },
                    typeof(void),
                    postfix: nameof(PostfixTryRestockVendor));

                PatchRequired(
                    harmony,
                    typeof(InfiniteDungeonAPI),
                    "CanPayForRunOffering",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(HeroItemData) },
                    typeof(bool),
                    prefix: nameof(PrefixCanOrTryPayOffering));

                PatchRequired(
                    harmony,
                    typeof(InfiniteDungeonAPI),
                    "TryPayForRunOffering",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(HeroItemData) },
                    typeof(bool),
                    prefix: nameof(PrefixCanOrTryPayOffering));

                // 5. Trial 1 in-realm loop guard (FloorShuffler heal before SelectNextPlaylist)
                PatchRequired(
                    harmony,
                    typeof(InfiniteDungeonDirector),
                    "SelectNextPlaylist",
                    new[] { typeof(Frame) },
                    typeof(InfiniteDungeonPlaylist),
                    prefix: nameof(PrefixSelectNextPlaylist));

                // 6. Disable Floor 2/4/6/8 3-card debuff choice screen while preserving Floor 10 chest rewards
                PatchRequired(
                    harmony,
                    typeof(InfiniteDungeonRoguelitePlaylistRuleDirector),
                    "RollStageModifierOptions",
                    new[] { typeof(Frame), typeof(int) },
                    typeof(void),
                    prefix: nameof(PrefixRollStageModifierOptions),
                    postfix: nameof(PostfixRollStageModifierOptions));

                // OpenBeta 27653031: unique RVA 0x3A46960 (sharedCount=1, SAFE_UNIQUE_RVA).
                // Permanently suppress the 25% mid-run CheckpointA (Seneschal) room injection in Trial 1.
                PatchRequired(
                    harmony,
                    typeof(InfiniteDungeonRoguelitePlaylistRuleDirector),
                    "TryAddSeneschalRoom",
                    new[] { typeof(Frame), typeof(int) },
                    typeof(void),
                    prefix: nameof(PrefixTryAddSeneschalRoom));

                PatchRequired(
                    harmony,
                    typeof(InfiniteDungeonAPI),
                    "AddStageModifier",
                    new[] { typeof(Frame), typeof(AssetRefModifierData) },
                    typeof(void),
                    prefix: nameof(PrefixAddStageModifier));

                InstallFloorHudGuard(harmony);
                InstallRoomTelemetryGuard(harmony);
                PatchRequired(
                    harmony,
                    typeof(RogueliteCrucibleHUD),
                    "UpdateStageModifierChoice",
                    Type.EmptyTypes,
                    typeof(void),
                    prefix: nameof(PrefixUpdateStageModifierChoice));

                PatchRequired(
                    harmony,
                    typeof(PlayerMenu),
                    "OpenCrucibleModifierChoiceScreen",
                    Type.EmptyTypes,
                    typeof(void),
                    prefix: nameof(PrefixOpenCrucibleModifierChoiceScreen));

                // 7. Restore normal [F] food healing + HUD and disable Crucible Trace/Echo heal
                PatchRequired(
                    harmony,
                    typeof(InfiniteDungeonDirector),
                    "ShouldDisableHealingItemsUsage",
                    new[] { typeof(Frame), typeof(EntityRef) },
                    typeof(bool),
                    prefix: nameof(PrefixShouldDisableHealingItemsUsage));

                PatchRequired(
                    harmony,
                    typeof(PlayerEquipmentHUD),
                    "UpdateHUD",
                    new[] { typeof(Frame), typeof(EntityRef) },
                    typeof(void),
                    prefix: nameof(PrefixPlayerHudFoodSlot),
                    finalizer: nameof(FinalizerPlayerHudFoodSlot));

                PatchRequired(
                    harmony,
                    typeof(PlayerEquipmentHUD),
                    "RefreshSlotsWithCount",
                    new[] { typeof(Frame), typeof(EntityRef) },
                    typeof(void),
                    prefix: nameof(PrefixPlayerHudFoodSlot),
                    finalizer: nameof(FinalizerPlayerHudFoodSlot));

                PatchRequired(
                    harmony,
                    typeof(EquipmentHudMachinery),
                    "InCrucibleRun",
                    new[] { typeof(Frame), typeof(EntityRef) },
                    typeof(bool),
                    prefix: nameof(PrefixEquipmentHudInCrucibleRun));

                PatchRequired(
                    harmony,
                    typeof(HudSignals),
                    "WheelAllowed",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(int) },
                    typeof(bool),
                    prefix: nameof(PrefixHudSignalsWheelAllowed),
                    finalizer: nameof(FinalizerPlayerHudFoodSlot));

                PatchRequired(
                    harmony,
                    typeof(InfiniteDungeonAPI),
                    "IsPlayerInActiveRun",
                    new[] { typeof(Frame), typeof(RuntimeCharacterReference) },
                    typeof(bool),
                    prefix: nameof(PrefixIsPlayerInActiveRunHudOverride));

                PatchRequired(
                    harmony,
                    typeof(CrucibleHealActionData),
                    "Execute",
                    new[] { typeof(Frame), typeof(EntityRef) },
                    typeof(bool),
                    prefix: nameof(PrefixBlockCrucibleHealExecute));

                PatchRequired(
                    harmony,
                    typeof(InfiniteDungeonAPI),
                    "TryHealHeroWithTraces",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(RuntimeCharacterReference) },
                    typeof(void),
                    prefix: nameof(PrefixBlockTryHealHeroWithTraces));

                PatchRequired(
                    harmony,
                    typeof(CommandProcessingSystem),
                    "ExecuteRequestCrucibleHealPlayerCommand",
                    new[] { typeof(Frame), typeof(int), typeof(RequestCrucibleHealPlayerCommand) },
                    typeof(void),
                    prefix: nameof(PrefixBlockCrucibleHealCommand));

                PatchRequired(
                    harmony,
                    typeof(CrucibleUIHelper),
                    "RequestHeal",
                    Type.EmptyTypes,
                    typeof(void),
                    prefix: nameof(PrefixBlockCrucibleUIHelperRequestHeal));

                PatchRequired(
                    harmony,
                    typeof(CrucibleBoonScreen),
                    "Show",
                    Type.EmptyTypes,
                    typeof(void),
                    postfix: nameof(PostfixCrucibleBoonScreenShow));

                // NativeHooks for ValueType-this / ref-Il2CppValueType targets unsafe for Harmony
                InstallNativeHooks();
                int? activeCap = ModifierCapPatch.Install(_config, _logBuffer);
                _modifierRecoveryReady = false;
                if (activeCap.HasValue)
                {
                    InstallModifierRecovery(harmony);
                    if (_config.CoopDiagnostics) InstallModifierTrace();
                }
                if (_config.CoalesceModifierOverflow) InstallModifierOverflowGuard(harmony);

                var runtime = new CoopRuntimeStatus(_config.HeroModifierCap, activeCap, _modifierRecoveryReady, entranceReady);
                _sessionTracker.Runtime = runtime;
                _logBuffer.EnqueueInfo(runtime.FormatLogLine());
                _logBuffer.EnqueueInfo(runtime.Ready
                    ? "[hooks] All OpenBeta CrucibleRestoration Harmony + NativeHook detours installed cleanly."
                    : "[hooks] Partial installation: check [coop-runtime] before joining a shared realm.");
                if (!runtime.Ready)
                    _logBuffer.EnqueueError("[coop] Trial setup incomplete. Check [coop-runtime] on both peers before playing.");
                _harmony = harmony;
                _installed = true;
            }
            catch
            {
                _installed = false;
                BossRushMusic.Uninstall();
                ModifierCapPatch.Uninstall(_logBuffer);
                DetachNativeHooks();
                try { harmony.UnpatchSelf(); } catch { }
                throw;
            }
        }

        internal static void ResetForSessionExit()
        {
            ResetForSessionReplacement(0, undoBrokenVowComplete: true);
        }

        internal static void ResetForSessionReplacement(long activeGameId, bool undoBrokenVowComplete = false)
        {
            ResetModifierTrace();
            if (undoBrokenVowComplete) ResetBrokenVowComplete();
            else ResetBrokenVowCompleteIfNotOwnedBy(activeGameId);
            ResetBrokenVowStats();
            ResetBrokenVowShieldClaw();
            ResetBossRushHud();
            ResetBossRushDrops();
            BossRushMusic.Reset();
            _boonHealTracker.Clear();
            EchoBagView.Clear();
            _recoveryBreaker?.Reset();
            _enemyBreaker?.Reset();
            Volatile.Write(ref _roomWarnings, 0);
            if (undoBrokenVowComplete)
            {
                // Keep process-constant Quantum component index caches intact during live session replacement.
                Volatile.Write(ref _instanceIndex, -1);
                Volatile.Write(ref _instanceTypeIndex, -1);
                Volatile.Write(ref _boonsIndex, -1);
                Volatile.Write(ref _actionComponentIndex, -1);
                Volatile.Write(ref _teamComponentIndex, -1);
                Volatile.Write(ref _interactableComponentIndex, -1);
                Volatile.Write(ref _heroComponentIndex, -1);
                Volatile.Write(ref _healthComponentIndex, -1);
                Volatile.Write(ref _transformComponentIndex, -1);
                Volatile.Write(ref _movementIndex, -1);
                Volatile.Write(ref _controllerIndex, -1);
                Volatile.Write(ref _levelComponentIndex, -1);
                Volatile.Write(ref _classComponentIndex, -1);
            }
            ForgetPlaylist();
            _modifierRecoveryBreaker?.Reset();
            _poolBreaker?.Reset();
            _rescueBreaker?.Reset();
            _atriumBreaker?.Reset();
            _conditionBreaker?.Reset();
            _elsaProximityBreaker?.Reset();
            RestoreAndClearMarketDialogueState();
            _questCompleteBreaker?.Reset();
            _vendorStockBreaker?.Reset();
            _freeOfferingBreaker?.Reset();
            _directSacrificeBreaker?.Reset();
            _shufflerBreaker?.Reset();
            _stageModifierBreaker?.Reset();
            _floorHudBreaker?.Reset();
            _roomTelemetryBreaker?.Reset();
            _reportedMissingRoomBuffers = false;
            _seneschalRoomBreaker?.Reset();
            _foodHealBreaker?.Reset();
            _traceHealBlockBreaker?.Reset();
            _cruciblePluginNativeBreaker?.Reset();
            _foodBagNativeBreaker?.Reset();
        }

        internal static void UninstallOnQuit()
        {
            _installed = false;
            ResetBossRushHud();
            BossRushMusic.Uninstall();
            _boonHealTracker.Clear();
            StreamingPayloadBridge.RollbackFailureHandler = null;
            ResetBrokenVowComplete();
            ResetBrokenVowStats();
            ResetBrokenVowShieldClaw();
            EchoBagView.Clear();
            RestoreAndClearMarketDialogueState();
            ModifierCapPatch.Uninstall(_logBuffer);
            DetachNativeHooks();
            PatchOwner harmony = _harmony;
            _harmony = null;
            if (harmony != null)
            {
                try { harmony.UnpatchSelf(); } catch { }
            }
        }

        private static void InitBreakers(EchoTrialConfig config)
        {
            int maxErrors = config.CircuitBreakerMaxErrors;
            int rateMs = config.LogRateLimitMs;
            _poolBreaker = new HookCircuitBreaker("PoolInteract", maxErrors, rateMs);
            _rescueBreaker = new HookCircuitBreaker("EchoKnightRescue", maxErrors, rateMs);
            _recoveryBreaker = new HookCircuitBreaker("EchoRecovery", maxErrors, rateMs);
            _enemyBreaker = new HookCircuitBreaker("TrialEnemyScaling", maxErrors, rateMs);
            _atriumBreaker = new HookCircuitBreaker("AtriumStreaming", maxErrors, rateMs);
            _conditionBreaker = new HookCircuitBreaker("ConditionPassed", maxErrors, rateMs);
            _elsaProximityBreaker = new HookCircuitBreaker("ElsaProximity", maxErrors, rateMs);
            _marketDialogueBreaker = new HookCircuitBreaker("MarketDialoguePresentation", maxErrors, rateMs);
            _questCompleteBreaker = new HookCircuitBreaker("QuestStepComplete", maxErrors, rateMs);
            _vendorStockBreaker = new HookCircuitBreaker("VendorOfferingsStock", maxErrors, rateMs);
            _freeOfferingBreaker = new HookCircuitBreaker("FreeOfferingFallback", maxErrors, rateMs);
            _directSacrificeBreaker = new HookCircuitBreaker("DirectAltarSacrifice", maxErrors, rateMs);
            _shufflerBreaker = new HookCircuitBreaker("FloorShufflerGuard", maxErrors, rateMs);
            _stageModifierBreaker = new HookCircuitBreaker("StageModifierSuppression", maxErrors, rateMs);
            _floorHudBreaker = new HookCircuitBreaker("TrialFloorHud", maxErrors, rateMs);
            _roomTelemetryBreaker = new HookCircuitBreaker("RoomTelemetry", maxErrors, rateMs);
            _seneschalRoomBreaker = new HookCircuitBreaker("SeneschalRoomSuppression", maxErrors, rateMs);
            _foodHealBreaker = new HookCircuitBreaker("FoodHealingRestore", maxErrors, rateMs);
            _traceHealBlockBreaker = new HookCircuitBreaker("TraceHealBlock", maxErrors, rateMs);
            _cruciblePluginNativeBreaker = new HookCircuitBreaker("CruciblePluginWantsActionNative", maxErrors, rateMs);
            _foodBagNativeBreaker = new HookCircuitBreaker("CanUseFoodBagNative", maxErrors, rateMs);
            _modifierRecoveryBreaker = new HookCircuitBreaker("ModifierRecovery", maxErrors, rateMs);
        }

        private static void ResolveNativeFieldOffsets()
        {
            RuntimeHelpers.RunClassConstructor(typeof(PlayerControllerUpdateParameters).TypeHandle);
            IntPtr klass = Il2CppClassPointerStore<PlayerControllerUpdateParameters>.NativeClassPtr;
            IntPtr field = klass == IntPtr.Zero ? IntPtr.Zero : IL2CPP.GetIl2CppField(klass, "Input");
            if (field == IntPtr.Zero)
            {
                throw new MissingFieldException(typeof(PlayerControllerUpdateParameters).FullName, "Input");
            }
            int offset = checked((int)IL2CPP.il2cpp_field_get_offset(field) - 16);
            if (offset < 0)
            {
                throw new InvalidOperationException($"Invalid unboxed PlayerControllerUpdateParameters.Input offset: {offset}");
            }
            _updateParamsInputOffset = offset;

            RuntimeHelpers.RunClassConstructor(typeof(Il2CppQuantum.Core.FrameBase).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(ComponentSet).TypeHandle);
            IntPtr componentSetClass = Il2CppClassPointerStore<ComponentSet>.NativeClassPtr;
            uint componentSetAlign = 0;
            int componentSetSize = componentSetClass == IntPtr.Zero
                ? -1
                : IL2CPP.il2cpp_class_value_size(componentSetClass, ref componentSetAlign);
            if (componentSetSize != 64 || sizeof(EntityRef) != 8)
            {
                throw new InvalidOperationException(
                    $"Unexpected Quantum ComponentSet/EntityRef native layout: ComponentSet={componentSetSize}, EntityRef={sizeof(EntityRef)}");
            }

            FieldInfo tryGetComponentSetField = typeof(Il2CppQuantum.Core.FrameBase).GetField(
                "NativeMethodInfoPtr_TryGetComponentSet_Public_Boolean_EntityRef_byref_ComponentSet_0",
                BindingFlags.Static | BindingFlags.NonPublic);
            IntPtr tryGetComponentSetPtr =
                tryGetComponentSetField != null && tryGetComponentSetField.GetValue(null) is IntPtr resolvedPtr
                    ? resolvedPtr
                    : IntPtr.Zero;
            if (tryGetComponentSetPtr == IntPtr.Zero)
            {
                throw new MissingFieldException(
                    typeof(Il2CppQuantum.Core.FrameBase).FullName,
                    "NativeMethodInfoPtr_TryGetComponentSet_Public_Boolean_EntityRef_byref_ComponentSet_0");
            }
            _tryGetComponentSetMethod = tryGetComponentSetPtr;
        }

        private static void InstallNativeHooks()
        {
            if (!TryGetGameAssemblyRange(out ulong gaStart, out ulong gaEnd))
            {
                throw new InvalidOperationException("GameAssembly.dll PE range unavailable for NativeHook validation.");
            }

            IntPtr wantsAddr = ResolveNativeMethodPointer(
                typeof(CruciblePlayerControllerPlugin),
                "NativeMethodInfoPtr_WantsToPerformAction_Public_Virtual_Final_New_Boolean_Frame_byref_PlayerControllerUpdateParameters_0",
                gaStart,
                gaEnd);

            IntPtr canFoodAddr = ResolveNativeMethodPointer(
                typeof(EquipmentComponent),
                "NativeMethodInfoPtr_CanUseFoodBag_Public_Boolean_Frame_0",
                gaStart,
                gaEnd);

            _crucibleWantsActionHook = new NativeHook<CrucibleWantsToPerformActionNative>(
                wantsAddr,
                Marshal.GetFunctionPointerForDelegate(CrucibleWantsActionDetour));
            _crucibleWantsActionHook.Attach();
            _crucibleWantsActionTrampoline = _crucibleWantsActionHook.Trampoline;
            if (_crucibleWantsActionTrampoline == null)
            {
                throw new InvalidOperationException("CruciblePlayerControllerPlugin.WantsToPerformAction NativeHook trampoline null.");
            }

            _canUseFoodBagHook = new NativeHook<CanUseFoodBagNative>(
                canFoodAddr,
                Marshal.GetFunctionPointerForDelegate(CanUseFoodBagDetour));
            _canUseFoodBagHook.Attach();
            _canUseFoodBagTrampoline = _canUseFoodBagHook.Trampoline;
            if (_canUseFoodBagTrampoline == null)
            {
                throw new InvalidOperationException("EquipmentComponent.CanUseFoodBag NativeHook trampoline null.");
            }
            if (BossRushPolicy.Enabled(_config)) InstallPlaylistHook(gaStart, gaEnd);
        }

        private static void DetachNativeHooks()
        {
            DetachModifierTrace();
            DetachNativeHook(ref _playlistHook, ref _playlistOriginal, ref _playlistDetaching, ref _playlistInFlight,
                "AssetRefInfiniteDungeonPlaylist.Get");
            ForgetPlaylist();

            DetachNativeHook(ref _crucibleWantsActionHook, ref _crucibleWantsActionTrampoline,
                ref _crucibleWantsActionDetaching, ref _crucibleWantsActionInFlight,
                "CruciblePlayerControllerPlugin.WantsToPerformAction");
            DetachNativeHook(ref _canUseFoodBagHook, ref _canUseFoodBagTrampoline,
                ref _canUseFoodBagDetaching, ref _canUseFoodBagInFlight,
                "EquipmentComponent.CanUseFoodBag");
        }

        private static bool TryEnterNativeHook(ref int detaching, ref int inFlight)
        {
            if (Volatile.Read(ref detaching) != 0) return false;
            Interlocked.Increment(ref inFlight);
            // Full barrier pairs with Interlocked.Exchange in DetachNativeHook.
            if (Volatile.Read(ref detaching) != 0)
            {
                Interlocked.Decrement(ref inFlight);
                return false;
            }
            return true;
        }

        private static void DetachNativeHook<T>(
            ref NativeHook<T> hook,
            ref T trampoline,
            ref int detaching,
            ref int inFlight,
            string name) where T : Delegate
        {
            NativeHook<T> current = hook;
            if (current == null)
            {
                trampoline = null;
                return;
            }

            if (Interlocked.Exchange(ref detaching, 1) != 0)
            {
                _logBuffer?.EnqueueWarning($"[hooks] {name} NativeHook detach deferred (already detaching); pass-through retained.");
                return;
            }
            if (Volatile.Read(ref inFlight) != 0)
            {
                Volatile.Write(ref detaching, 0);
                _logBuffer?.EnqueueWarning($"[hooks] {name} NativeHook detach deferred (in-flight callers); pass-through retained.");
                return;
            }

            try
            {
                current.Detach();
                if (current.IsHooked)
                {
                    _logBuffer?.EnqueueWarning($"[hooks] {name} NativeHook remained active after detach; pass-through retained.");
                    return;
                }
                hook = null;
                trampoline = null;
            }
            catch (Exception ex)
            {
                _logBuffer?.EnqueueWarning($"[hooks] {name} NativeHook detach failed ({ex.GetType().Name}); pass-through retained.");
            }
            finally
            {
                Volatile.Write(ref detaching, 0);
            }
        }

        internal static bool TryGetGameAssemblyRange(out ulong start, out ulong end)
        {
            start = 0;
            end = 0;
            using var proc = Process.GetCurrentProcess();
            foreach (ProcessModule mod in proc.Modules)
            {
                if (string.Equals(mod.ModuleName, "GameAssembly.dll", StringComparison.OrdinalIgnoreCase))
                {
                    ulong s = (ulong)mod.BaseAddress.ToInt64();
                    ulong size = (ulong)mod.ModuleMemorySize;
                    if (s == 0 || size == 0) return false;
                    start = s;
                    end = s + size;
                    return true;
                }
            }
            return false;
        }

        private static IntPtr ResolveNativeMethodPointer(Type ownerType, string nativeFieldName, ulong gaStart, ulong gaEnd)
        {
            RuntimeHelpers.RunClassConstructor(ownerType.TypeHandle);
            FieldInfo field = ownerType.GetField(
                nativeFieldName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly);

            if (field == null || field.GetValue(null) is not IntPtr methodInfo || methodInfo == IntPtr.Zero)
            {
                throw new MissingFieldException(ownerType.FullName, nativeFieldName);
            }

            IntPtr fnPtr = Marshal.ReadIntPtr(methodInfo);
            ulong addr = (ulong)fnPtr.ToInt64();
            if (addr < gaStart || addr >= gaEnd)
            {
                throw new InvalidOperationException(
                    $"Resolved native pointer 0x{addr:X} for {ownerType.FullName}.{nativeFieldName} is outside GameAssembly.dll [0x{gaStart:X}..0x{gaEnd:X}).");
            }

            return fnPtr;
        }

        private static bool MatchesUnboxedField<T>(string name, int offset) where T : struct
        {
            RuntimeHelpers.RunClassConstructor(typeof(T).TypeHandle);
            IntPtr klass = Il2CppClassPointerStore<T>.NativeClassPtr;
            if (!ComponentSizeMatches(klass, Unsafe.SizeOf<T>()) || Marshal.OffsetOf<T>(name).ToInt64() != offset) return false;
            var field = IL2CPP.il2cpp_class_get_field_from_name(klass, name);
            return field != IntPtr.Zero && IL2CPP.il2cpp_field_get_offset(field) == offset + 16;
        }

        private static void PreloadMetadataAndHelpers()
        {
            RuntimeHelpers.RunClassConstructor(typeof(CrucibleEntrancePoolInteractableData).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(EnterCrucibleActionData).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(TeleportToLocationActionData).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(InfiniteDungeonGeneratedPlaylistEntry).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(WorldSpawnPointData).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(ActivitySystem).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(QuantumConditionQuestStepState).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(QuestAPI).TypeHandle);
            if (EchoTrialPolicy.ShouldInstallAllRoadsLeadConditionHook(_config))
            {
                RuntimeHelpers.RunClassConstructor(typeof(QuantumConditionQuestState).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(AmbienceStateDefinitionData).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(ConditionCollection).TypeHandle);
            }
            if (_config.StoryEntrance)
            {
                RuntimeHelpers.RunClassConstructor(typeof(LegacyQuestAPI).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(InstanceDataStorageSystem).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(NpcInstanceData).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(NpcSpawnerData).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(InteractableComponent).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(NpcDialogInteractionControllerData).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(InteractionActionData).TypeHandle);
            }
            RuntimeHelpers.RunClassConstructor(typeof(EconomyAPI).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(VendorInventoryRestockDirector).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(InfiniteDungeonAPI).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(MoonQuantumGame).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(MakeCrucibleOfferingActionData).TypeHandle);
            if (DirectSacrificePolicy.ShouldInstallAltarHooks(_config))
            {
                RuntimeHelpers.RunClassConstructor(typeof(CrucibleAltarInteractableData).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(GeneralInteractableData).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(InfiniteDungeonPerCharacterData).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(RuntimeCharacterDataAPI).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(ContributeCrucibleRunUpgradeItemActionInstanceData).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(CrucibleEncounterOffering).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(AssetRefHeroItemData).TypeHandle);
            }
            RuntimeHelpers.RunClassConstructor(typeof(InfiniteDungeonDirector).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(InfiniteDungeonRoguelitePlaylistRuleDirector).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(RogueliteCrucibleHUD).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(PlayerMenu).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(PlayerEquipmentHUD).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(EquipmentHudMachinery).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(HudSignals).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(CrucibleHealActionData).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(CommandProcessingSystem).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(CrucibleUIHelper).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(CrucibleBoonScreen).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(CruciblePlayerControllerPlugin).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(EquipmentComponent).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(ActionComponent).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(TeamComponent).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(ClassComponent).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(CharacterClassTraitData).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(AssetRefCharacterClassTraitData).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(ModifierSystem).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(HeroComponentExtension).TypeHandle);
            if (_config.AllowMultiplayer)
            {
                RuntimeHelpers.RunClassConstructor(typeof(BossBattleAPI).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(BossBattleDirector).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(Il2CppQuantum.Director.DirectorSystem).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(ResurrectActionData).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(HeroComponent).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(HeroData).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(MovementComponent).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(MovementInternal).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(CharacterControllerComponent).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(HealthComponent).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(TransformComponent).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(InfiniteDungeonPerCharacterData).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(TeleportAPI).TypeHandle);
            }
            if (_config.HookBossRushCoop || _config.AllowMultiplayer && _config.AllowCoopReentry && RecoveryEnabled)
            {
                RuntimeHelpers.RunClassConstructor(typeof(EntityInstanceData128Component).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(EntityInstanceDataTypeComponent).TypeHandle);
            }
            if (_config.AllowMultiplayer && _config.AllowCoopReentry)
            {
                if (_config.KeepEchoBoons)
                {
                    RuntimeHelpers.RunClassConstructor(typeof(BoonsComponent).TypeHandle);
                    RuntimeHelpers.RunClassConstructor(typeof(BoonInstance).TypeHandle);
                    RuntimeHelpers.RunClassConstructor(typeof(BoonsAPI).TypeHandle);
                }
                RuntimeHelpers.RunClassConstructor(typeof(CrucibleTeleportActionData).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(CrucibleEntrancePoolInteractableDataAsset).TypeHandle);
                RuntimeHelpers.PrepareMethod(typeof(EchoTrialHooks)
                    .GetMethod(nameof(PrefixShowPoolHint), BindingFlags.NonPublic | BindingFlags.Static).MethodHandle);
            }
            if (BossRushPolicy.Enabled(_config))
            {
                RuntimeHelpers.RunClassConstructor(typeof(InitializeContentSystem).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(BossBattleDirectorStrategyData).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(GenericBossAiControllerData).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(ExecutionerData).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(ExecutionerInstanceData).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(NpcSpawnerComponent).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(BossStatsView).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(PoiseComponent).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(SingleBossHealthBarStrategy).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(MultipleHealthBarsForMultipleBossesStrategy).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(BossBarsState).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(LocalizationSystem).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(LocStr).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(ExecutionerView).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(ExecutionerShieldView).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(CharacterView).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(GenericNpcEntityView).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(Il2CppMoon.MoonAnimator).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(Il2CppMoon.ClipAnimation).TypeHandle);
            }
            RuntimeHelpers.RunClassConstructor(typeof(Il2CppQuantum.Core.FrameBase).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(ComponentSet).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(ComponentTypeId).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(BasePayload).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(Il2CppSystem.Nullable<BasePayload>).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(Il2CppSystem.Nullable<ulong>).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(Il2CppSystem.Nullable<CreateItemParameters>).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(Il2Cppframeworks.session.SessionDefinition).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(Il2Cppframeworks.session.SessionDefinition.MultiplayerConfiguration).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(Il2CppSystem.Nullable<Il2Cppframeworks.session.SessionDefinition.MultiplayerConfiguration>).TypeHandle);

            string[] helperNames =
            {
                nameof(PrefixPoolInteract),
                nameof(FinalizerPoolInteract),
                nameof(PostfixPoolCanInteract),
                nameof(PrefixEnterCrucible),
                nameof(PrefixPoolDiveUpdate),
                nameof(PrefixBeginFloorChange),
                nameof(PostfixShouldForceRespawn),
                nameof(PostfixCanRescue),
                nameof(PrefixDirectorHeroRespawned),
                nameof(FinalizerDirectorHeroRespawned),
                nameof(PrefixTrialEndRunOnRespawn),
                nameof(PrefixHeroDeath),
                nameof(PostfixHeroDeath),
                nameof(FinalizerHeroDeath),
                nameof(PostfixTrialEndRunOnRespawn),
                nameof(PostfixTrialRecoveryUpdate),
                nameof(PrefixFirstFloorAward),
                nameof(PostfixEnemyHealth),
                nameof(PostfixEnemyDamage),
                nameof(PostfixUpdateGenerating),
                nameof(PrefixReenterCrucible),
                nameof(PostfixTeleportPlayerIntoCrucible),
                nameof(PrefixTrialUpdateStreaming),
                nameof(PostfixTrialUpdateStreaming),
                nameof(PostfixUpdateStreamingNodeStates),
                nameof(PrefixElsaPrerequisite),
                nameof(PrefixDisableElsaDespawnProximity),
                nameof(PrefixDisableElsaSpawnProximity),
                nameof(PrefixConditionPassedInternal),
                nameof(PrefixIsQuestStepCompleteRef),
                nameof(PrefixIsQuestStepCompleteObj),
                nameof(PostfixTryOpenVendorShop),
                nameof(PostfixTryRestockVendor),
                nameof(PrefixCanOrTryPayOffering),
                nameof(PrefixAltarInteract),
                nameof(PostfixAltarCanInteract),
                nameof(PrefixTryMakeRunOffering),
                nameof(PostfixTryMakeRunOffering),
                nameof(PrefixSelectNextPlaylist),
                nameof(PrefixRollStageModifierOptions),
                nameof(PostfixRollStageModifierOptions),
                nameof(PrefixTryAddSeneschalRoom),
                nameof(PrefixAddStageModifier),
                nameof(PrefixUpdateStageModifierChoice),
                nameof(PrefixOpenCrucibleModifierChoiceScreen),
                nameof(PrefixShouldDisableHealingItemsUsage),
                nameof(PrefixPlayerHudFoodSlot),
                nameof(FinalizerPlayerHudFoodSlot),
                nameof(PrefixEquipmentHudInCrucibleRun),
                nameof(PrefixHudSignalsWheelAllowed),
                nameof(PrefixIsPlayerInActiveRunHudOverride),
                nameof(PrefixBlockCrucibleHealExecute),
                nameof(PrefixBlockTryHealHeroWithTraces),
                nameof(PrefixBlockCrucibleHealCommand),
                nameof(PrefixBlockCrucibleUIHelperRequestHeal),
                nameof(PostfixCrucibleBoonScreenShow),
                nameof(PrefixModifierOverflowError),
                nameof(PrefixRestoreCharacterModifiers),
                nameof(PostfixRestoreCharacterModifiers),
                nameof(DetourCrucibleWantsToPerformAction),
                nameof(DetourCanUseFoodBag),
                nameof(PrefixMakeCrucibleOfferingExecute),
            };

            foreach (string name in helperNames)
            {
                if (name == nameof(PrefixElsaPrerequisite) && !EchoTrialPolicy.ShouldInstallAllRoadsLeadConditionHook(_config)) continue;
                if ((name == nameof(PrefixDisableElsaDespawnProximity) ||
                     name == nameof(PrefixDisableElsaSpawnProximity)) && !_config.StoryEntrance) continue;
                if ((name == nameof(PrefixAltarInteract) ||
                     name == nameof(PostfixAltarCanInteract) ||
                     name == nameof(PrefixMakeCrucibleOfferingExecute)) &&
                    !DirectSacrificePolicy.ShouldInstallAltarHooks(_config)) continue;
                MethodInfo method = typeof(EchoTrialHooks).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
                if (method == null) throw new MissingMethodException(typeof(EchoTrialHooks).FullName, name);
                RuntimeHelpers.PrepareMethod(method.MethodHandle);
            }
        }

        private static void PatchRequired(
            PatchOwner harmony,
            Type targetType,
            string methodName,
            Type[] argTypes,
            Type expectedReturnType,
            string prefix = null,
            string postfix = null,
            string finalizer = null)
        {
            MethodInfo target = targetType.GetMethod(
                methodName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static,
                null,
                argTypes,
                null);

            if (target == null || target.ReturnType != expectedReturnType || target.ContainsGenericParameters)
            {
                throw new MissingMethodException(targetType.FullName, methodName);
            }

            HarmonyMethod prefixMethod = prefix == null
                ? null
                : new HarmonyMethod(PrepareHookHandler(prefix));
            HarmonyMethod postfixMethod = postfix == null
                ? null
                : new HarmonyMethod(PrepareHookHandler(postfix));
            HarmonyMethod finalizerMethod = finalizer == null
                ? null
                : new HarmonyMethod(PrepareHookHandler(finalizer));

            harmony.Patch(target, prefix: prefixMethod, postfix: postfixMethod, finalizer: finalizerMethod);

            Patches info = PatchOwner.GetPatchInfo(target);
            bool registered = false;
            if (info != null)
            {
                foreach (string owner in info.Owners)
                {
                    if (owner == HarmonyOwnerId)
                    {
                        registered = true;
                        break;
                    }
                }
            }

            if (!registered)
            {
                throw new InvalidOperationException($"Harmony patch did not register for {targetType.FullName}.{methodName}");
            }
        }

        private static MethodInfo PrepareHookHandler(string methodName)
        {
            MethodInfo method = typeof(EchoTrialHooks).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new MissingMethodException(typeof(EchoTrialHooks).FullName, methodName);
            RuntimeHelpers.PrepareMethod(method.MethodHandle);
            return method;
        }

        // ------------------------------------------------------------------
        // 1. Legacy pool entry (UseContentInstancing = false)
        // ------------------------------------------------------------------

        // Shared side-effect-free admission check for both pool hint and interaction.
        private static bool IsBossRushPoolAdmissionReady(Frame frame, EchoTrialConfig config, out bool isBossRushTrial)
        {
            isBossRushTrial = BossRushPolicy.Enabled(config) &&
                              InfiniteDungeonAPI.GetSelectedPlaylistKey(frame).Id.Value ==
                              QuestGateEvaluator.Step012Unlock2ndTrial;
            return !isBossRushTrial || (IsBossRush(frame) && RushGenerated(frame));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixShowPoolHint(CrucibleEntrancePoolInteractableDataAsset __instance,
            Frame __0, EntityRef __1, EntityRef __2, ref bool __result)
        {
            if (!_installed || (!_config.AllowCoopReentry && !BossRushPolicy.Enabled(_config)) ||
                __0 == null || __instance == null) return true;
            try
            {
                var policy = SessionSafetyGate.ResolveFrame(__0, _config);
                if (!policy.IsCoop || !CoopTrialPolicy.Supported(policy.Config, InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value) ||
                    !IsBossRushPoolAdmissionReady(__0, policy.Config, out _) ||
                    CheckPoolState(__0) != TrialCheck.Proceed) return true;
                var context = __0.TryCast<IAssetResolutionContext>();
                if (context == null) return true;
                var pool = __instance.Get(context);
                if (pool == null) return true;
                var character = RuntimeCharacterDataAPI.GetCharacterRefOrDefault(__0, __1);
                var decision = ResolveReentry(__0, __1, character, policy, out _);
                // Ordinary dives use the native hint. Don't run the world's
                // interaction conditions a second time during a peer's dive.
                if (decision != ReentryDecision.Return ||
                    !CoopReentryPolicy.ShowReturnHint(pool.Guid.Value, pool.CanInteract(__0, __1, __2), decision))
                    return true;

                // The original writes the busy message before returning false.
                // Let PlayerInteractionView resolve the actual binding and localized label.
                __result = true;
                return false;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_poolBreaker, ex);
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixPoolCanInteract(CrucibleEntrancePoolInteractableData __instance,
            Frame __0, ref bool __result)
        {
            // Preserve every native refusal (another player's interaction, lobby, etc.).
            if (!_installed || !__result || !_config.AllowMultiplayer || __0 == null) return;
            try
            {
                if (__instance == null || __instance.Guid.Value != EchoTrialPolicy.CrucibleEntrancePoolGuid ||
                    !Resolve(__0).IsCoop || CheckPoolState(__0) is not TrialCheck check) return;
                __result = check == TrialCheck.Proceed;
                if (__0.IsVerified && _sessionTracker.TryReportPoolState(check))
                    _logBuffer?.EnqueueInfo($"[coop-ready] frame={__0.Number} players={__0.ActivePlayerCount}/{__0.PlayerConnectedCount} decision={check}");
            }
            catch (Exception ex)
            {
                RecordHookFailure(_poolBreaker, ex);
                __result = false;
            }
        }

        private static long SelectedTrial(Frame frame) =>
            CoopTrialPolicy.Expected(_config, InfiniteDungeonAPI.GetSelectedPlaylistKey(frame).Id.Value);

        private static TrialCheck? CheckPoolState(Frame frame) =>
            CoopTrialPolicy.CheckPoolAdmission(_config, frame.ActivePlayerCount, frame.PlayerConnectedCount,
                (TrialPhase)InfiniteDungeonAPI.GetDungeonState(frame), InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value,
                InfiniteDungeonAPI.GetSelectedPlaylistKey(frame).Id.Value);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixPoolInteract(CrucibleEntrancePoolInteractableData __instance,
            Frame __0, EntityRef __1, ref ActionData __result, out bool __state)
        {
            __state = false;
            if (!_installed || __instance == null || __0 == null) return true;
            try
            {
                var policy = Resolve(__0);
                if (!policy.Allowed || __instance.Guid.Value != EchoTrialPolicy.CrucibleEntrancePoolGuid) return true;
                bool rushReady = IsBossRushPoolAdmissionReady(__0, policy.Config, out bool second);
                if (!policy.CanApplyCore(_poolBreaker.CanExecute) && !second) return true;
                if (!rushReady)
                {
                    __result = null;
                    if (__0.IsVerified) _logBuffer?.EnqueueWarning("[boss-rush] Refused pool transfer: incomplete generated route.");
                    return false;
                }

                if (policy.IsCoop)
                {
                    if (CheckPoolState(__0) is not TrialCheck check) return true;
                    if (__0.IsVerified)
                        _logBuffer?.EnqueueInfo($"[coop-pool] frame={__0.Number} hero={__1.Index} decision={check}");
                    if (check != TrialCheck.Proceed || HandlePoolReturn(__0, __1, policy) ||
                        (second && !CanStartBossRushFromPool(__0)))
                    {
                        __result = null;
                        return false;
                    }
                }

                // Only Interact reads this flag. Do not change the shared asset from
                // a local HUD query, a streaming update, or a menu/reconnect callback.
                if (EchoTrialPolicy.ShouldClearContentInstancing(__instance.UseContentInstancing, policy.Config, policy.Allowed))
                {
                    __state = true;
                    __instance.UseContentInstancing = false;
                    if (_sessionTracker.TryMarkPoolCleared())
                        _logBuffer?.EnqueueInfo("[pool] Using in-realm interaction for this call.");
                }
                return true;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_poolBreaker, ex);
                if (!_config.AllowMultiplayer && !BossRushPolicy.Enabled(_config)) return true;
                __result = null;
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Exception FinalizerPoolInteract(CrucibleEntrancePoolInteractableData __instance,
            bool __state, Exception __exception)
        {
            try
            {
                if (__state && __instance != null) __instance.UseContentInstancing = true;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_poolBreaker, ex);
            }
            return __exception;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixEnterCrucible(EnterCrucibleActionData __instance, Frame __0,
            EntityRef __1, ref bool __result)
        {
            if (!_installed || __0 == null || __instance == null) return true;
            try
            {
                var policy = Resolve(__0);
                // The roster or dungeon may have changed since the interaction animation started.
                if (!policy.IsCoop || CheckPoolState(__0) is not TrialCheck check) return true;
                int index = -1;
                long floor = 0, chunk = 0, spawn = 0;
                if (check == TrialCheck.Proceed)
                {
                    var character = RuntimeCharacterDataAPI.GetCharacterRefOrDefault(__0, __1);
                    var target = __0.Context.ResourceManager?.GetAsset(__instance.TargetSpawnPoint.Id)
                        ?.TryCast<WorldSpawnPointData>();
                    if (!character.IsValid) check = TrialCheck.MissingCharacter;
                    else if (target == null) check = TrialCheck.MissingSpawn;
                    else
                    {
                        if (ResolveReentry(__0, __1, character, policy, out _) != ReentryDecision.Native)
                        {
                            // Returns are handled before requesting an action. Never
                            // authorize a stale or separately queued dive for them.
                            __result = false;
                            return false;
                        }
                        // FindNextFloorForPlayer records progress. Probe the pool's target position
                        // without recording a completed floor; the trigger owns the actual transfer.
                        var next = InfiniteDungeonAPI.FindNextFloorForPosition(
                            __0, character, target.Position, false, out index);
                        if (next != null)
                        {
                            floor = next.FloorData.Id.Value;
                            chunk = next.Chunk.Id.Value;
                            spawn = next.SpawnPoint.Id.Value;
                        }
                        check = CoopTrialPolicy.CheckDestination(index, floor, chunk, spawn);
                        if (check == TrialCheck.Proceed && SelectedTrial(__0) == BossRushPolicy.Playlist &&
                            (!BossRushPolicy.ValidPoolProbe(index, floor, chunk, spawn) ||
                             !CanStartBossRushFromPool(__0))) check = TrialCheck.MissingFloor;
                    }
                }
                if (__0.IsVerified)
                    _logBuffer?.EnqueueInfo($"[coop-entry] frame={__0.Number} hero={__1.Index} index={index} " +
                        $"floor={floor} chunk={chunk} spawn={spawn} decision={check}");
                if (check == TrialCheck.Proceed) return true;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_poolBreaker, ex);
            }
            __result = false;
            return false;
        }

        // Starting the room can unload the pool before even a solo dive has finished.
        // Native Update uses this ref only for facing before the timed transfer.
        // Its None branch still advances the animation and fires the usual trigger.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PrefixPoolDiveUpdate(TeleportToLocationActionData __instance, Frame __0, EntityRef __1)
        {
            if (!_installed || __instance == null || __0 == null) return;
            try
            {
                long action = __instance.Guid.Value;
                if (action != CoopTrialPolicy.EnterRunAction || !__0.Exists(__1)) return;
                var policy = SessionSafetyGate.ResolveFrame(__0, _config);
                if (!policy.CanApplyCore(_poolBreaker.CanExecute)) return;
                long source = InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value;
                if (!CoopTrialPolicy.Supported(policy.Config, source)) return;
                var data = __instance.GetOwnInstanceData<InteractionInstanceData>(__0, __1);
                if (data == null) return;
                var target = data->InteractableEntityRef;
                if (!CoopTrialPolicy.ShouldDetachDiveTarget(policy, source, action, target.Raw, __0.Exists(target))) return;

                // Frame-owned state only. A prediction rollback restores its own
                // target, and the verified replay tests the full entity version again.
                data->InteractableEntityRef = EntityRef.None;
                if (__0.IsVerified)
                    _logBuffer?.EnqueueInfo($"[{(policy.IsCoop ? "coop-dive" : "solo-dive")}] frame={__0.Number} hero={__1.Index} clearedStaleTarget={target.Index}");
            }
            catch (Exception ex) { RecordHookFailure(_poolBreaker, ex); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixUpdateGenerating(Frame __0)
        {
            if (_installed && __0 != null) BossRushAudio.OnTransition(__0);
            try
            {
                if (!_installed || __0 == null || !__0.IsVerified || !Resolve(__0).IsCoop || SelectedTrial(__0) == 0) return;
                var phase = (TrialPhase)InfiniteDungeonAPI.GetDungeonState(__0);
                if (!_sessionTracker.TryReportGeneration(phase)) return;
                _logBuffer?.EnqueueInfo($"[coop-generated] frame={__0.Number} phase={phase} " +
                    $"source={InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value}");
            }
            catch (Exception ex)
            {
                _logBuffer?.EnqueueWarning($"[coop-generated] Observation failed: {ex.GetType().Name}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixTeleportPlayerIntoCrucible(Frame __0, EntityRef __1, RuntimeCharacterReference __2)
        {
            try
            {
                if (!_installed || __0 == null || !__0.IsVerified || !Resolve(__0).IsCoop || SelectedTrial(__0) == 0) return;
                bool inRun = __2.IsValid && InfiniteDungeonAPI.IsPlayerInActiveRun(__0, __2);
                _logBuffer?.EnqueueInfo($"[coop-trigger] frame={__0.Number} hero={__1.Index} inRun={inRun} " +
                    $"phase={InfiniteDungeonAPI.GetDungeonState(__0)} source={InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value}");
            }
            catch (Exception ex)
            {
                _logBuffer?.EnqueueWarning($"[coop-trigger] Observation failed: {ex.GetType().Name}");
            }
        }

        // StartRunForCharacter and TeleportToNextSpawnPoint both force this update
        // on predicted frames. The native director writes a shared verified payload
        // before the teleport. Keep the rest of both actions native and let Quantum
        // evaluate the verified frame normally. No deferred calls or local latch.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixTrialUpdateStreaming(Frame __0, bool __1)
        {
            if (!_installed || __0 == null || !__1) return true;
            bool deferPredicted = false;
            try
            {
                bool verified = __0.IsVerified;
                if (verified) return true;
                var policy = Resolve(__0);
                if (!policy.IsCoop) return true;
                // The source read itself can fail during a reset. Defer that
                // forced shared write until verification, as for room transfers.
                deferPredicted = true;
                long source = InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value;
                if (!CoopTrialPolicy.SkipPredictedStreaming(policy, verified, __1, source)) return true;
            }
            catch (Exception)
            {
                _logBuffer?.Recorder?.Fault("stream");
                return !deferPredicted;
            }
            _logBuffer?.Recorder?.CountSkippedStreaming();
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixTrialUpdateStreaming(Frame __0, bool __1)
        {
            if (_installed && __0 != null && __1) BossRushAudio.OnTransition(__0);
            if (!_installed || __0 == null) return;
            try
            {
                bool verified = __0.IsVerified;
                if (BossRushPolicy.Enabled(_config) && verified)
                    MaintainBossRushRoom(__0);
                if (!__1 || !verified || !Resolve(__0).IsCoop) return;
                long source = InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value;
                if (CoopTrialPolicy.Supported(_config, source) && source == SelectedTrial(__0))
                    _logBuffer?.EnqueueInfo($"[coop-stream] frame={__0.Number} source={source}");
            }
            catch (Exception)
            {
                _logBuffer?.Recorder?.Fault("stream");
            }
        }

        // ------------------------------------------------------------------
        // 2. Atrium access (danosProjectOrumMasonry -> level1 streaming nugget)
        // ------------------------------------------------------------------

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixUpdateStreamingNodeStates(ActivitySystem __instance, Frame __0)
        {
            if (!_installed || _atriumBreaker == null) return;
            try
            {
                if (__0 == null) return;
                var shared = __0.m_sharedVerifiedData;
                var storage = __0.InstanceDataStorage;
                var streamingNodes = storage?.m_storageRuntimeStreamingNode;
                var contentCollections = storage?.m_storageContentCollection;
                bool ready = EchoTrialPolicy.IsAtriumStreamingReady(
                    isVerified: __0.IsVerified,
                    activePlayerCount: __0.ActivePlayerCount,
                    hasInstanceDataStorage: storage != null,
                    hasResourceManager: __0.Context?.ResourceManager != null,
                    hasContentSets: __instance != null && __instance.m_contentSets != null,
                    hasPayloadRequests: shared != null &&
                                        shared.StreamingNodePayloadRequests.m_values != null &&
                                        shared.StreamingNodePayloadRequests.Length > 0,
                    hasStreamingStorages: streamingNodes != null &&
                                          streamingNodes.m_storage != null &&
                                          streamingNodes.m_lookup != null &&
                                          contentCollections != null &&
                                          contentCollections.m_storage != null);
                if (!ready) return;

                var decision = Resolve(__0);
                EchoTrialConfig cfg = decision.Config;
                bool allowed = decision.CanApplyCore(_atriumBreaker.CanExecute);

                var progress = allowed && cfg.StoryEntrance ? ReadSpokenEntrance(__0) : default;
                if (!EchoTrialPolicy.ShouldUnlockAtriumAccess(cfg, allowed, progress)) return;

                // Only request content for this verified frame. Never modify a
                // vendor upgrade asset that survives a solo-to-shared transition.
                EnsureMasonryExteriorEntrance(__0, cfg, decision);
                EnsureMasonryFloorFissure(__0);
            }
            catch (Exception ex)
            {
                RecordHookFailure(_atriumBreaker, ex);
            }
        }

        private static void EnsureMasonryExteriorEntrance(Frame frame, EchoTrialConfig cfg, PolicyDecision decision)
        {
            var nodeGuid = (AssetGuid)EchoTrialPolicy.DanosProjectOrumMasonryNodeGuid;
            var nuggetGuid = (AssetGuid)EchoTrialPolicy.OrumMasonryLevel1NuggetGuid;
            var node = StreamingAPI.FindStreamingNode(frame, nodeGuid);
            if (node == null || node.Id.Value != nodeGuid.Value || node.Kind != StreamingNodeKind.Bucket) return;

            if (StreamingPayloadBridge.TryGetDesiredActivityState(frame, node, out StreamingPayloadValue desired) &&
                desired.NuggetGuid != 0)
            {
                if (cfg.StoryEntrance && desired.NuggetGuid == nuggetGuid.Value)
                    CheckMasonryEntrance(frame, node, desired);
                return;
            }

            if (StreamingAPI.GetContentCollectionForStreamingNode(frame, nodeGuid) == null) return;
            if (!StreamingPayloadBridge.TryGetContentMask(frame, nodeGuid, nuggetGuid, out ulong mask) || mask == 0) return;

            StreamingPayloadBridge.SetDesiredActivityState(frame, node, nuggetGuid.Value, mask);
            if (cfg.StoryEntrance)
            {
                if (!StreamingPayloadBridge.TryGetDesiredActivityState(frame, node, out desired) ||
                    desired.NuggetGuid != nuggetGuid.Value || desired.HasMask != 1 || desired.Mask != mask)
                    throw new InvalidOperationException("Masonry entrance activity request was not retained.");
                CheckMasonryEntrance(frame, node, desired);
            }

            if (_sessionTracker != null && _sessionTracker.TryMarkAtriumApplied())
            {
                _logBuffer?.EnqueueInfo($"[atrium] frame={frame.Number} requested level1 entrance streaming coop={decision.IsCoop}");
            }
        }

        // ------------------------------------------------------------------
        // 3. Quest step gates
        // ------------------------------------------------------------------

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixConditionPassedInternal(
            QuantumConditionQuestStepState __instance,
            Frame __0,
            ref bool __result)
        {
            if (!_installed || _conditionBreaker == null) return true;
            try
            {
                if (__instance == null || __0 == null) return true;
                long stepGuid = __instance.Step.Id.Value;
                if (!QuestGateEvaluator.IsCrucibleStepGuid(stepGuid)) return true;

                var policy = Resolve(__0);
                if (!policy.CanApplyCore(_conditionBreaker.CanExecute)) return true;
                EchoTrialConfig cfg = policy.Config;
                int expectedState = (int)__instance.State;
                bool invert = __instance.Invert;

                var decision = QuestGateEvaluator.EvaluateCondition(stepGuid, expectedState, invert, cfg, policy.Allowed,
                    AtriumIntroComplete(__0, cfg, stepGuid));
                if (!decision.ShouldOverride) return true;

                __result = decision.ResultValue;
                LogDiagnosticRateLimited(cfg, $"[quest-gate] ConditionPassedInternal rule={decision.RuleName} step={stepGuid} state={expectedState} invert={invert} -> {__result}");
                return false;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_conditionBreaker, ex);
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixIsQuestStepCompleteRef(
            Frame __0,
            AssetRefGameQuestStepData __1,
            ref bool __result)
        {
            if (!_installed || _questCompleteBreaker == null) return true;
            try
            {
                if (__0 == null) return true;
                long stepGuid = __1.Id.Value;
                if (!QuestGateEvaluator.IsCrucibleStepGuid(stepGuid)) return true;
                return HandleIsQuestStepComplete(__0, stepGuid, ref __result);
            }
            catch (Exception ex)
            {
                RecordHookFailure(_questCompleteBreaker, ex);
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixIsQuestStepCompleteObj(
            Frame __0,
            RuntimeQuestStep __1,
            ref bool __result)
        {
            if (!_installed || _questCompleteBreaker == null) return true;
            try
            {
                if (__0 == null || __1 == null) return true;
                long stepGuid = __1.AssetId.Id.Value;
                if (!QuestGateEvaluator.IsCrucibleStepGuid(stepGuid)) return true;
                return HandleIsQuestStepComplete(__0, stepGuid, ref __result);
            }
            catch (Exception ex)
            {
                RecordHookFailure(_questCompleteBreaker, ex);
                return true;
            }
        }

        private static bool HandleIsQuestStepComplete(Frame frame, long stepGuid, ref bool result)
        {
            if (!QuestGateEvaluator.IsCrucibleStepGuid(stepGuid)) return true;
            var policy = Resolve(frame);
            if (!policy.CanApplyCore(_questCompleteBreaker.CanExecute)) return true;
            EchoTrialConfig cfg = policy.Config;
            var decision = QuestGateEvaluator.EvaluateIsQuestStepComplete(stepGuid, cfg, policy.Allowed,
                AtriumIntroComplete(frame, cfg, stepGuid));
            if (!decision.ShouldOverride) return true;

            result = decision.ResultValue;
            LogDiagnosticRateLimited(cfg, $"[quest-gate] IsQuestStepComplete rule={decision.RuleName} step={stepGuid} -> {result}");
            return false;
        }

        // ------------------------------------------------------------------
        // 4. 4-tier Crucible Offerings obtainability
        // ------------------------------------------------------------------

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixTryOpenVendorShop(Frame __0, EntityRef __2, bool __result)
        {
            if (!__result || !_installed || _vendorStockBreaker == null || !_vendorStockBreaker.CanExecute) return;
            try
            {
                if (__0 == null || !__2.IsValid) return;
                EchoTrialConfig cfg = Resolve(__0).Config;
                bool allowed = cfg != null;
                if (!EchoTrialPolicy.ShouldEnableOfferingStock(cfg, allowed)) return;

                NpcVendorInteractionControllerData controller = EconomyAPI.TryGetVendorInteractionControllerData(__0, __2);
                var options = controller?.InteractionData?.Options;
                if (options == null) return;

                for (int i = 0; i < options.Length; i++)
                {
                    MenuInteractionOptionData option = options[i];
                    if (option == null ||
                        !option.IsLimitedStockVendor ||
                        option.InteractionType != MenuInteractionType.LimitedStockVendorScreen)
                    {
                        continue;
                    }

                    RuntimeActivity act = option.TryGetRestockActivity(__0);
                    if (act == null) continue;
                    TryStockOfferingsForActivity(__0, act, cfg);
                }
            }
            catch (Exception ex)
            {
                RecordHookFailure(_vendorStockBreaker, ex);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixTryRestockVendor(VendorInventoryRestockDirector __instance, Frame __0)
        {
            if (!_installed || _vendorStockBreaker == null || !_vendorStockBreaker.CanExecute) return;
            try
            {
                if (__instance == null || __0 == null) return;
                EchoTrialConfig cfg = Resolve(__0).Config;
                bool allowed = cfg != null;
                if (!EchoTrialPolicy.ShouldEnableOfferingStock(cfg, allowed)) return;

                RuntimeActivity act = __instance.ActivityRef.Get(__0);
                if (act == null) return;
                TryStockOfferingsForActivity(__0, act, cfg);
            }
            catch (Exception ex)
            {
                RecordHookFailure(_vendorStockBreaker, ex);
            }
        }

        private static void TryStockOfferingsForActivity(Frame frame, RuntimeActivity activity, EchoTrialConfig config)
        {
            long activityGuid = activity.Id.Value;
            if (!EchoTrialPolicy.IsTargetOfferingVendorActivity(activityGuid, out string vendorName)) return;

            EntityRef inv = activity.GetOrCreateInventoryEntity(frame);
            if (!inv.IsValid) return;

            IResourceManager manager = frame.Context?.ResourceManager;
            if (manager == null) return;

            int qty = config.OfferingRestockQuantity;
            var addedTiers = new List<string>(4);

            for (int i = 0; i < EchoTrialPolicy.AllOfferings.Count; i++)
            {
                OfferingDefinition offering = EchoTrialPolicy.AllOfferings[i];
                HeroItemData item = manager.GetAsset((AssetGuid)offering.Guid)?.TryCast<HeroItemData>();
                if (item == null) continue;
                if (InventoryAPI.HasItemOfType(frame, inv, item, 1, false)) continue;

                InventoryAPI.CreateInto(
                    frame,
                    inv,
                    item,
                    qty,
                    NewInventoryItemSource.Initialization,
                    TransferFallback.KeepInSource,
                    TransferFlags.SuppressNotification,
                    new Il2CppSystem.Nullable<CreateItemParameters>());
                addedTiers.Add($"{offering.TierName}x{qty}");
            }

            if (addedTiers.Count > 0 && frame.IsVerified)
            {
                bool first = _sessionTracker != null && _sessionTracker.TryMarkVendorStockApplied();
                if (first || config.DiagnosticLogging)
                {
                    _logBuffer?.EnqueueInfo($"[offerings] Stocked {vendorName} ({activityGuid}): {string.Join(", ", addedTiers)}");
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixAltarCanInteract(CrucibleAltarInteractableData __instance,
            Frame __0, EntityRef __1, EntityRef __2, ref bool __result)
        {
            if (!_installed || __instance == null || __0 == null) return;
            if (!__result)
            {
                // CanInteract can fail before the dungeon exists. Do not query it here.
                ReportAltarCheck(__0, __1, __2, null, false, false);
                return;
            }
            try
            {
                var policy = Resolve(__0);
                if (!policy.CanApplyCore(_directSacrificeBreaker.CanExecute)) return;
                var cfg = policy.Config;
                if (cfg == null || !cfg.DirectAltarBloodSacrifice) return;

                long statueStep = __instance.FindStatueUnlockStep(__0, __2).Id.Value;
                long pending = InfiniteDungeonAPI.GetSelectedPlaylistKey(__0).Id.Value;
                bool encounter = InfiniteDungeonAPI.HasEncounterOffering(__0);
                if (DirectSacrificePolicy.ShouldBlockAltarCanInteract(cfg, statueStep, pending, encounter))
                {
                    __result = false;
                }
                if (DirectSacrificePolicy.IsConfiguredStatue(cfg, statueStep))
                    ReportAltarCheck(__0, __1, __2, pending, encounter, __result, statueStep);
            }
            catch (Exception ex)
            {
                RecordHookFailure(_directSacrificeBreaker, ex);
            }
        }

        private static void ReportAltarCheck(Frame frame, EntityRef hero, EntityRef statue,
            long? pending, bool encounter, bool allowed, long step = 0)
        {
            try
            {
                bool verified = frame.IsVerified;
                if (_sessionTracker?.TryReportAltarCheck(unchecked((long)statue.Raw), verified, pending, encounter, unchecked((long)hero.Raw), allowed, step) != true) return;
                string detail = pending.HasValue
                    ? $"native=True step={step} pending={pending} encounter={encounter}"
                    : "native=False";
                _logBuffer?.EnqueueInfo($"[altar] frame={frame.Number} verified={verified} hero={hero.Index} " +
                    $"entity={statue.Index} {detail} allowed={allowed}");
            }
            catch
            {
                // Logging must never trip the offering circuit breaker or alter the result.
            }
        }

        private static void VerifyDirectOfferingLayout()
        {
            const string lookup =
                "NativeMethodInfoPtr_TryGetPerCharacterData_Public_Static_Boolean_Frame_RuntimeCharacterReference_byref_ptr_InfiniteDungeonPerCharacterData_0";
            var field = typeof(InfiniteDungeonAPI).GetField(lookup, BindingFlags.Static | BindingFlags.NonPublic);
            if (field?.GetValue(null) is not IntPtr methodPtr || methodPtr == IntPtr.Zero)
                throw new InvalidOperationException("Incompatible OpenBeta InfiniteDungeonAPI.TryGetPerCharacterData lookup.");

            IntPtr instClass = Il2CppClassPointerStore<ContributeCrucibleRunUpgradeItemActionInstanceData>.NativeClassPtr;
            IntPtr charClass = Il2CppClassPointerStore<InfiniteDungeonPerCharacterData>.NativeClassPtr;
            IntPtr actionClass = Il2CppClassPointerStore<ActionComponent>.NativeClassPtr;

            int encounterOff = Marshal.OffsetOf<ContributeCrucibleRunUpgradeItemActionInstanceData>(
                nameof(ContributeCrucibleRunUpgradeItemActionInstanceData.EncounterOffering)).ToInt32();
            int offeringOff = Marshal.OffsetOf<ContributeCrucibleRunUpgradeItemActionInstanceData>(
                nameof(ContributeCrucibleRunUpgradeItemActionInstanceData.RunOffering)).ToInt32();
            int statueOff = Marshal.OffsetOf<ContributeCrucibleRunUpgradeItemActionInstanceData>(
                nameof(ContributeCrucibleRunUpgradeItemActionInstanceData.StatueEntity)).ToInt32();
            int levelOff = Marshal.OffsetOf<ContributeCrucibleRunUpgradeItemActionInstanceData>(
                nameof(ContributeCrucibleRunUpgradeItemActionInstanceData.EncounterOfferingLevel)).ToInt32();

            IntPtr fEncounter = instClass == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(instClass, nameof(ContributeCrucibleRunUpgradeItemActionInstanceData.EncounterOffering));
            IntPtr fOffering = instClass == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(instClass, nameof(ContributeCrucibleRunUpgradeItemActionInstanceData.RunOffering));
            IntPtr fStatue = instClass == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(instClass, nameof(ContributeCrucibleRunUpgradeItemActionInstanceData.StatueEntity));
            IntPtr fLevel = instClass == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(instClass, nameof(ContributeCrucibleRunUpgradeItemActionInstanceData.EncounterOfferingLevel));
            IntPtr fInteracting = charClass == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_class_get_field_from_name(charClass, nameof(InfiniteDungeonPerCharacterData.InteractingWithTrialStatue));

            bool ok =
                sizeof(CrucibleEncounterOffering) == 16 &&
                sizeof(AssetRefHeroItemData) == 8 &&
                sizeof(EntityRef) == 8 &&
                sizeof(ContributeCrucibleRunUpgradeItemActionInstanceData) == DirectSacrificePolicy.ExpectedInstanceSize &&
                ComponentSizeMatches(instClass, DirectSacrificePolicy.ExpectedInstanceSize) &&
                ComponentSizeMatches(charClass, DirectSacrificePolicy.ExpectedPerCharacterDataSize) &&
                ComponentSizeMatches(actionClass, sizeof(ActionComponent)) &&
                DirectSacrificePolicy.HasExpectedInstanceOffsets(
                    sizeof(ContributeCrucibleRunUpgradeItemActionInstanceData),
                    encounterOff, offeringOff, statueOff, levelOff) &&
                fEncounter != IntPtr.Zero && IL2CPP.il2cpp_field_get_offset(fEncounter) == encounterOff + 16 &&
                fOffering != IntPtr.Zero && IL2CPP.il2cpp_field_get_offset(fOffering) == offeringOff + 16 &&
                fStatue != IntPtr.Zero && IL2CPP.il2cpp_field_get_offset(fStatue) == statueOff + 16 &&
                fLevel != IntPtr.Zero && IL2CPP.il2cpp_field_get_offset(fLevel) == levelOff + 16 &&
                fInteracting != IntPtr.Zero && IL2CPP.il2cpp_field_get_offset(fInteracting) == DirectSacrificePolicy.ExpectedInteractingStatueOffset + 16;

            if (!ok)
                throw new InvalidOperationException("Incompatible OpenBeta direct altar offering layout.");

            _tryGetPerCharacterDataMethod = methodPtr;
            _directOfferingLayoutVerified = true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixMakeCrucibleOfferingExecute(
            MakeCrucibleOfferingActionData __instance,
            Frame __0,
            EntityRef __1,
            ref bool __result)
        {
            if (!_pendingDirectOffering.Active || !_installed || __instance == null || __0 == null)
                return true;
            if (_pendingDirectOffering.Hero != __1 || _pendingDirectOffering.FrameNumber != __0.Number)
                return true;

            // Consume scope immediately so nested Execute calls cannot inherit it.
            var scope = _pendingDirectOffering;
            _pendingDirectOffering.Active = false;

            if (!_directOfferingLayoutVerified)
            {
                __result = false;
                return false;
            }

            try
            {
                var instance = __instance.GetOwnInstanceData<ContributeCrucibleRunUpgradeItemActionInstanceData>(__0, __1);
                if (instance == null)
                {
                    __result = false;
                    return false;
                }

                instance->EncounterOffering = default;
                instance->RunOffering.Id = (AssetGuid)scope.OfferingGuid;
                instance->StatueEntity = scope.Statue;
                instance->EncounterOfferingLevel = 0;
                _pendingDirectOffering.Invoked = true;
                return true;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_directSacrificeBreaker, ex);
                __result = false;
                return false;
            }
        }

        private static bool TryGetPerCharacterDataNative(
            Frame frame,
            RuntimeCharacterReference character,
            out byte* dataPtr)
        {
            dataPtr = null;
            if (frame == null || !character.IsValid || _tryGetPerCharacterDataMethod == IntPtr.Zero)
                return false;

            byte* nativePtr = null;
            void** args = stackalloc void*[3];
            args[0] = (void*)IL2CPP.Il2CppObjectBaseToPtrNotNull(frame);
            args[1] = &character;
            args[2] = &nativePtr;
            IntPtr error = IntPtr.Zero;
            IntPtr result = IL2CPP.il2cpp_runtime_invoke(_tryGetPerCharacterDataMethod, IntPtr.Zero, args, ref error);
            Il2CppException.RaiseExceptionIfNecessary(error);
            if (result == IntPtr.Zero || nativePtr == null) return false;
            IntPtr unboxed = IL2CPP.il2cpp_object_unbox(result);
            if (unboxed == IntPtr.Zero || *(byte*)unboxed == 0) return false;
            dataPtr = nativePtr;
            return true;
        }

        private static void RestoreInteractingStatue(Frame frame, EntityRef hero, RuntimeCharacterReference caller, EntityRef previousStatue)
        {
            if (TryGetPerCharacterDataNative(frame, caller, out var restorePtr))
            {
                *(EntityRef*)(restorePtr + DirectSacrificePolicy.ExpectedInteractingStatueOffset) = previousStatue;
            }
            else if (previousStatue == EntityRef.None)
            {
                InfiniteDungeonAPI.ClearTrialStatueInteraction(frame, hero);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixAltarInteract(CrucibleAltarInteractableData __instance,
            Frame __0, EntityRef __1, EntityRef __2, ref ActionData __result)
        {
            if (!_installed || __instance == null || __0 == null) return true;
            bool mutatedOrAttempted = false;
            bool isCoop = false;
            try
            {
                var policy = Resolve(__0);
                isCoop = policy.IsCoop;
                if (!policy.CanApplyCore(_directSacrificeBreaker.CanExecute)) return true;
                var cfg = policy.Config;
                if (cfg == null || !cfg.DirectAltarBloodSacrifice) return true;

                var statueStepRef = __instance.FindStatueUnlockStep(__0, __2);
                long statueStep = statueStepRef.Id.Value;
                if (!DirectSacrificePolicy.IsConfiguredStatue(cfg, statueStep)) return true;

                bool canInteract = __instance.CanInteract(__0, __1, __2);
                bool runInProgress = InfiniteDungeonAPI.IsCrucibleRunInProgress(__0);
                long pending = InfiniteDungeonAPI.GetSelectedPlaylistKey(__0).Id.Value;
                bool encounter = InfiniteDungeonAPI.HasEncounterOffering(__0);
                bool bossRushReady = true;
                if (canInteract && !runInProgress && pending == 0 && !encounter &&
                    statueStep == QuestGateEvaluator.Step012Unlock2ndTrial)
                {
                    bossRushReady = InfiniteDungeonAPI.TryGetPlaylistForKey(__0, statueStepRef, out var playlistRef) &&
                        RushReady(__0, playlistRef);
                }

                var decision = DirectSacrificePolicy.EvaluateAltarInteract(
                    cfg, statueStep, canInteract, runInProgress, pending, encounter, bossRushReady);
                if (decision == DirectSacrificeDecision.PassThrough) return true;
                if (decision == DirectSacrificeDecision.Block)
                {
                    __result = null;
                    return false;
                }

                if (!_directOfferingLayoutVerified || _tryGetPerCharacterDataMethod == IntPtr.Zero)
                {
                    if (__0.IsVerified)
                        _logBuffer?.EnqueueWarning($"[direct-offer] frame={__0.Number} hero={__1.Index} statue={statueStep} entity={__2.Index} outcome=layout-unverified");
                    __result = null;
                    return false;
                }

                var caller = RuntimeCharacterDataAPI.GetCharacterRefOrDefault(__0, __1);
                if (!caller.IsValid)
                {
                    if (__0.IsVerified)
                        _logBuffer?.EnqueueWarning($"[direct-offer] frame={__0.Number} hero={__1.Index} statue={statueStep} entity={__2.Index} outcome=missing-caller");
                    __result = null;
                    return false;
                }

                // Co-op mutual exclusion matching CrucibleAltarInteractableData.Interact.
                var roster = InfiniteDungeonAPI.GetPerCharacterData(__0);
                int rosterCount = roster == null ? 0 : roster.Count;
                var slots = new StatueSlotState[rosterCount];
                for (int i = 0; i < rosterCount; i++)
                {
                    var entry = roster[i];
                    var held = entry.InteractingWithTrialStatue;
                    slots[i] = new StatueSlotState(entry.Character == caller, held != EntityRef.None, held.Raw);
                }
                var mutex = DirectSacrificePolicy.EvaluateStatueMutex(slots, out _);
                if (mutex != StatueMutexDecision.Allow)
                {
                    if (__0.IsVerified)
                    {
                        string reason = mutex == StatueMutexDecision.BlockedByOtherPlayer
                            ? "blocked-other-player"
                            : "missing-caller-slot";
                        _logBuffer?.EnqueueInfo($"[direct-offer] frame={__0.Number} hero={__1.Index} statue={statueStep} entity={__2.Index} outcome={reason}");
                    }
                    __result = null;
                    return false;
                }

                var context = __0.TryCast<IAssetResolutionContext>();
                ActionData action = context == null ? null : __instance.HeroInteractionActionDataLink.Get(context);
                if (action == null || action.TryCast<MakeCrucibleOfferingActionData>() == null)
                {
                    if (__0.IsVerified)
                        _logBuffer?.EnqueueWarning($"[direct-offer] frame={__0.Number} hero={__1.Index} statue={statueStep} entity={__2.Index} outcome=missing-action");
                    __result = null;
                    return false;
                }

                ulong* blocks = stackalloc ulong[8];
                int actionIndex = ResolveComponentIndex<ActionComponent>(ref _actionComponentIndex);
                if (!TryGetComponentSetBlocks(__0, __1, blocks) || !IsComponentBitSet(blocks, actionIndex))
                {
                    if (__0.IsVerified)
                        _logBuffer?.EnqueueWarning($"[direct-offer] frame={__0.Number} hero={__1.Index} statue={statueStep} entity={__2.Index} outcome=missing-action-component");
                    __result = null;
                    return false;
                }

                var actions = (ActionComponent*)__0.GetPointer(__1, actionIndex, EcsAccess.Write);
                if (actions == null || !TryGetPerCharacterDataNative(__0, caller, out var callerData))
                {
                    if (__0.IsVerified)
                        _logBuffer?.EnqueueWarning($"[direct-offer] frame={__0.Number} hero={__1.Index} statue={statueStep} entity={__2.Index} outcome=missing-native-state");
                    __result = null;
                    return false;
                }

                var statueSlot = (EntityRef*)(callerData + DirectSacrificePolicy.ExpectedInteractingStatueOffset);
                EntityRef previousStatue = *statueSlot;
                mutatedOrAttempted = true;
                *statueSlot = __2;

                var plan = DirectSacrificePolicy.CreateOfferingInitPlan(__2.Raw);
                var previousScope = _pendingDirectOffering;
                _pendingDirectOffering = new PendingDirectOfferingScope
                {
                    Active = true,
                    FrameNumber = __0.Number,
                    Hero = __1,
                    Statue = __2,
                    OfferingGuid = plan.OfferingGuid,
                    Invoked = false,
                };

                int executionId = ActionComponent.InvalidExecutionId;
                bool threw = false;
                bool callbackInvoked = false;
                try
                {
                    executionId = actions->Execute(__0, action, default(OnBeforeActionExecutedCallback), plan.KeepActionExecutionId, ActionComponent.ActionLayer);
                    callbackInvoked = _pendingDirectOffering.Invoked;
                }
                catch
                {
                    threw = true;
                    callbackInvoked = _pendingDirectOffering.Invoked;
                    throw;
                }
                finally
                {
                    _pendingDirectOffering = previousScope;
                    if (DirectSacrificePolicy.ShouldRollbackStatue(
                            executionId,
                            ActionComponent.InvalidExecutionId,
                            ActionComponent.BlockedActionExecution,
                            callbackInvoked,
                            threw))
                    {
                        RestoreInteractingStatue(__0, __1, caller, previousStatue);
                        if (__0.IsVerified)
                            _logBuffer?.EnqueueWarning($"[direct-offer] frame={__0.Number} hero={__1.Index} statue={statueStep} entity={__2.Index} outcome=rollback exec={executionId} invoked={(callbackInvoked ? 1 : 0)} threw={(threw ? 1 : 0)}");
                    }
                    else if (__0.IsVerified)
                    {
                        _logBuffer?.EnqueueInfo($"[direct-offer] frame={__0.Number} hero={__1.Index} statue={statueStep} entity={__2.Index} outcome=executed exec={executionId}");
                    }
                }

                __result = null;
                return false;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_directSacrificeBreaker, ex);
                if (__0.IsVerified)
                    _logBuffer?.EnqueueWarning($"[direct-offer] frame={__0.Number} hero={__1.Index} entity={__2.Index} outcome=error err={ex.GetType().Name}");
                if (mutatedOrAttempted || isCoop)
                {
                    __result = null;
                    return false;
                }
                return true;
            }
        }

        // This action runs on every simulator, including replays. Never mark an offering
        // as spent in a process-local flag. Only the native action may consume the item.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixTryMakeRunOffering(Frame __0, EntityRef __1, AssetRefGameQuestStepData __2,
            ref bool __result, out bool __state)
        {
            __state = false;
            if (!_installed || __0 == null) return true;
            long key = __2.Id.Value;
            bool second = key == QuestGateEvaluator.Step012Unlock2ndTrial;
            try
            {
                var policy = Resolve(__0);
                var cfg = policy.Config;
                bool runInProgress = InfiniteDungeonAPI.IsCrucibleRunInProgress(__0);
                if (BossRushPolicy.Enabled(cfg) && (second ||
                    InfiniteDungeonAPI.GetSelectedPlaylistKey(__0).Id.Value == QuestGateEvaluator.Step012Unlock2ndTrial) &&
                    runInProgress)
                {
                    __result = false;
                    return false;
                }
                if (!second && key != QuestGateEvaluator.Step011Unlock1stTrial) return true;
                bool directConfigured = policy.CanApplyCore(_directSacrificeBreaker.CanExecute) &&
                    DirectSacrificePolicy.IsConfiguredStatue(cfg, key);
                bool managedOffer = second ? BossRushPolicy.Enabled(cfg) : policy.IsCoop;
                if (!managedOffer && !directConfigured) return true;

                var phase = (TrialPhase)InfiniteDungeonAPI.GetDungeonState(__0);
                long pending = InfiniteDungeonAPI.GetSelectedPlaylistKey(__0).Id.Value;
                long playlist = InfiniteDungeonAPI.TryGetPlaylistForKey(__0, __2, out var asset) ? asset.Id.Value : 0;
                int active = __0.ActivePlayerCount;
                int connected = policy.IsCoop ? __0.PlayerConnectedCount : active;
                bool encounter = InfiniteDungeonAPI.HasEncounterOffering(__0);
                var check = CoopTrialPolicy.CheckOffering(active, connected, phase, pending, playlist, encounter,
                    CoopTrialPolicy.Expected(cfg, key));
                bool bossRushReady = !second || (check == TrialCheck.Proceed && RushReady(__0, asset));
                if (second && check == TrialCheck.Proceed && !bossRushReady)
                    check = TrialCheck.MissingFloor;
                if (managedOffer && __0.IsVerified)
                    _logBuffer?.EnqueueInfo($"[coop-offer] frame={__0.Number} hero={__1.Index} players={active}/{connected} " +
                        $"phase={phase} pending={pending} encounter={encounter} playlist={playlist} decision={check}");

                if (directConfigured)
                {
                    var decision = DirectSacrificePolicy.EvaluateRunOffering(cfg, key, runInProgress, check, bossRushReady);
                    if (decision == DirectSacrificeDecision.DirectOffer)
                    {
                        var commonOffering = __0.Context?.ResourceManager?
                            .GetAsset((AssetGuid)DirectSacrificePolicy.BaselineOfferingGuid)?
                            .TryCast<HeroItemData>();
                        if (commonOffering == null)
                        {
                            if (__0.IsVerified)
                                _logBuffer?.EnqueueWarning($"[direct-offer] frame={__0.Number} hero={__1.Index} key={key} missing-baseline-offering");
                            __state = managedOffer;
                            __result = false;
                            return false;
                        }

                        InfiniteDungeonAPI.MakeRunOffering(__0, __2, commonOffering);
                        __state = managedOffer;
                        __result = true;
                        if (__0.IsVerified)
                            _logBuffer?.EnqueueInfo($"[direct-offer] frame={__0.Number} hero={__1.Index} key={key} offering={DirectSacrificePolicy.BaselineOfferingGuid} level={InfiniteDungeonAPI.GetOfferingLevel(__0)}");
                        return false;
                    }

                    if (decision == DirectSacrificeDecision.Block)
                    {
                        if (!managedOffer && __0.IsVerified)
                            LogDiagnosticRateLimited(cfg, $"[direct-offer] frame={__0.Number} hero={__1.Index} key={key} blocked check={check} inProgress={runInProgress}");
                        __result = false;
                        return false;
                    }
                }

                if (check == TrialCheck.Proceed)
                {
                    __state = true;
                    return true;
                }
            }
            catch (Exception ex)
            {
                if (_config.DirectAltarBloodSacrifice && _directSacrificeBreaker != null)
                    RecordHookFailure(_directSacrificeBreaker, ex);
                else
                    _logBuffer?.EnqueueWarning($"[coop-offer] Refused before payment: {ex.GetType().Name}");
            }
            __result = false;
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixTryMakeRunOffering(Frame __0, EntityRef __1, bool __state, bool __result)
        {
            if (!__state) return;
            try
            {
                if (__0.IsVerified)
                    _logBuffer?.EnqueueInfo($"[coop-offer] frame={__0.Number} hero={__1.Index} accepted={__result} " +
                        $"selected={InfiniteDungeonAPI.GetSelectedPlaylistKey(__0).Id.Value} " +
                        $"level={InfiniteDungeonAPI.GetOfferingLevel(__0)}");
            }
            catch (Exception ex)
            {
                _logBuffer?.EnqueueWarning($"[coop-offer] Result unavailable: {ex.GetType().Name}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixCanOrTryPayOffering(Frame __0, HeroItemData __2, ref bool __result)
        {
            if (!_installed || _freeOfferingBreaker == null || !_freeOfferingBreaker.CanExecute) return true;
            try
            {
                if (__0 == null || __2 == null) return true;
                EchoTrialConfig cfg = Resolve(__0).Config;
                bool allowed = cfg != null;
                if (!EchoTrialPolicy.ShouldAllowFreeOfferingFallback(cfg, allowed)) return true;

                if (!EchoTrialPolicy.TryGetOffering(__2.Guid.Value, out OfferingDefinition offering)) return true;

                __result = true;
                LogDiagnosticRateLimited(cfg, $"[offerings] Free offering fallback accepted for tier={offering.TierName} ({offering.Guid})");
                return false;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_freeOfferingBreaker, ex);
                return true;
            }
        }

        // ------------------------------------------------------------------
        // 5. Trial 1 runtime loop safety (FloorShuffler guard)
        // ------------------------------------------------------------------

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixSelectNextPlaylist(Frame __0)
        {
            if (!_installed || _shufflerBreaker == null || !_shufflerBreaker.CanExecute) return true;
            try
            {
                if (__0 == null) return true;
                EchoTrialConfig cfg = Resolve(__0).Config;
                bool allowed = cfg != null;
                if (!EchoTrialPolicy.ShouldRunLoopGuards(cfg, allowed)) return true;

                // The second template in ResourceManager still describes Horde.
                // BossRush contains no random floors. FinishGenerating rebuilds
                // both aggregator and shuffler before resolving its fixed entries.
                if (BossRushPolicy.Enabled(cfg) && InfiniteDungeonAPI.GetSelectedPlaylistKey(__0).Id.Value ==
                    QuestGateEvaluator.Step012Unlock2ndTrial) return true;

                FloorShufflerGuard.HealBeforeGenerate(__0, _logBuffer, cfg.DiagnosticLogging);
                return true;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_shufflerBreaker, ex);
                return true;
            }
        }

        // ------------------------------------------------------------------
        // 6. Suppress Floor 2/4/6/8 debuff choices while keeping Floor 10 rewards
        // ------------------------------------------------------------------

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixTryAddSeneschalRoom(Frame __0, int __1)
        {
            if (!_installed || _seneschalRoomBreaker == null || __0 == null) return true;
            try
            {
                var cfg = SessionSafetyGate.ResolveTrialFrame(__0, _config, _seneschalRoomBreaker.CanExecute);
                if (!EchoTrialPolicy.ShouldDisableMidRunSeneschalRoom(cfg, cfg != null)) return true;

                if (__0.IsVerified && (__1 == 1 || cfg.DiagnosticLogging))
                {
                    _logBuffer?.EnqueueInfo($"[seneschal-room] frame={__0.Number} floor={__1} suppressed");
                }
                return false;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_seneschalRoomBreaker, ex);
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixRollStageModifierOptions(Frame __0, int __1, out bool __state)
        {
            __state = false;
            if (!_installed || _stageModifierBreaker == null || __0 == null) return true;
            try
            {
                var cfg = SessionSafetyGate.ResolveTrialFrame(__0, _config, _stageModifierBreaker.CanExecute);
                if (!EchoTrialPolicy.ShouldDisableStageModifierChoices(cfg, cfg != null)) return true;

                // Roll itself writes the option list. Guard before the native call,
                // not only in the postfix, and never carry a decision across frames.
                bool verified = __0.IsVerified;
                bool hasData = verified && __0.m_qtnVerifiedData != null;
                int earned = hasData ? InfiniteDungeonAPI.GetRunRewardModifierCount(__0) : 0;
                var plan = EchoTrialPolicy.PlanStageRoll(verified, hasData, __1, earned);
                __state = plan == StageRoll.RewardOnly;
                return plan != StageRoll.Skip;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_stageModifierBreaker, ex);
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixRollStageModifierOptions(Frame __0, int __1, bool __state)
        {
            if (!__state) return;
            try
            {
                int count = InfiniteDungeonRoguelitePlaylistRuleDirector.GetStageModifierOptionCount(__0);
                if (count <= 0) return;
                long selectedRewardGuid = 0;
                var candidateGuids = new long[count];
                var options = new CrucibleStageModifierOption[count];
                for (int i = 0; i < count; i++)
                {
                    options[i] = InfiniteDungeonRoguelitePlaylistRuleDirector.GetStageModifierOption(__0, i);
                    candidateGuids[i] = options[i].RewardModifier.Id.Value;
                }

                // Match ChooseStageModifierOption's clear-before-grant order and
                // leave the ordinary boon shop and final chest calculation alone.
                InfiniteDungeonRoguelitePlaylistRuleDirector.ClearStageModifierOptions(__0);
                if (EchoTrialPolicy.TrySelectFirstRewardModifier(candidateGuids, out selectedRewardGuid))
                {
                    int index = Array.IndexOf(candidateGuids, selectedRewardGuid);
                    InfiniteDungeonAPI.AddRunRewardModifier(__0, options[index].RewardModifier);
                }

                _logBuffer?.EnqueueInfo($"[modifiers] frame={__0.Number} floor={__1} options={count} rewardModifier={selectedRewardGuid}");
            }
            catch (Exception ex)
            {
                RecordHookFailure(_stageModifierBreaker, ex);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixAddStageModifier(Frame __0)
        {
            if (!_installed || _stageModifierBreaker == null) return true;
            try
            {
                if (__0 == null) return true;
                EchoTrialConfig cfg = SessionSafetyGate.ResolveTrialFrame(__0, _config, _stageModifierBreaker.CanExecute);
                bool allowed = cfg != null;
                if (!EchoTrialPolicy.ShouldDisableStageModifierChoices(cfg, allowed)) return true;

                LogDiagnosticRateLimited(cfg, "[modifiers] Blocked AddStageModifier call to prevent debuff modifier application.");
                return false;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_stageModifierBreaker, ex);
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixUpdateStageModifierChoice(RogueliteCrucibleHUD __instance)
        {
            if (!_installed || _stageModifierBreaker == null || !_stageModifierBreaker.CanExecute) return true;
            try
            {
                if (__instance == null) return true;
                EchoTrialConfig cfg = SessionSafetyGate.ResolveView(_config);
                if (!EchoTrialPolicy.ShouldDisableStageModifierChoices(cfg, cfg != null))
                {
                    return true;
                }

                __instance.m_hasPendingStageModifierChoice = false;
                return false;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_stageModifierBreaker, ex);
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixOpenCrucibleModifierChoiceScreen()
        {
            if (!_installed || _stageModifierBreaker == null || !_stageModifierBreaker.CanExecute) return true;
            try
            {
                EchoTrialConfig cfg = SessionSafetyGate.ResolveView(_config);
                if (!EchoTrialPolicy.ShouldDisableStageModifierChoices(cfg, cfg != null))
                {
                    return true;
                }

                LogDiagnosticRateLimited(cfg, "[modifiers] Suppressed OpenCrucibleModifierChoiceScreen.");
                return false;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_stageModifierBreaker, ex);
                return true;
            }
        }

        // ------------------------------------------------------------------
        // 7. Restore normal [F] food healing + HUD & disable Trace/Echo heal
        // ------------------------------------------------------------------

        private static bool FoodBagHookInstalled =>
            _canUseFoodBagHook != null &&
            _canUseFoodBagHook.IsHooked &&
            _canUseFoodBagTrampoline != null;

        private static bool AllFoodBreakersReady =>
            _foodBagNativeBreaker?.CanExecute == true &&
            _traceHealBlockBreaker?.CanExecute == true &&
            _cruciblePluginNativeBreaker?.CanExecute == true &&
            _foodHealBreaker?.CanExecute == true;

        private static bool CanUseFoodReplacement(bool isCoop) =>
            EchoTrialPolicy.CanUseFoodReplacement(
                FoodBagHookInstalled,
                _foodBagNativeBreaker?.CanExecute == true,
                _traceHealBlockBreaker?.CanExecute == true,
                _cruciblePluginNativeBreaker?.CanExecute == true,
                _foodHealBreaker?.CanExecute == true,
                isCoop);

        private static bool CanBlockTraceHeal(EchoTrialConfig cfg, bool isCoop) =>
            EchoTrialPolicy.ShouldRestoreFoodHealing(cfg, cfg != null) &&
            CanUseFoodReplacement(isCoop);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static byte DetourCrucibleWantsToPerformAction(IntPtr self, IntPtr framePtr, IntPtr paramsPtr, IntPtr method)
        {
            if (!TryEnterNativeHook(ref _crucibleWantsActionDetaching, ref _crucibleWantsActionInFlight))
                return 0;
            try
            {
                var trampoline = Volatile.Read(ref _crucibleWantsActionTrampoline);
                if (!_installed ||
                    !FoodBagHookInstalled ||
                    _cruciblePluginNativeBreaker == null ||
                    _foodBagNativeBreaker == null ||
                    framePtr == IntPtr.Zero ||
                    paramsPtr == IntPtr.Zero)
                {
                    return trampoline != null ? trampoline(self, framePtr, paramsPtr, method) : (byte)0;
                }

                try
                {
                    int inputOff = _updateParamsInputOffset;
                    Input* input = inputOff < 0 ? null : *(Input**)IntPtr.Add(paramsPtr, inputOff);
                    if (input != null && input->UseFoodBagItem.WasPressed)
                    {
                        var cfg = SessionSafetyGate.ResolveTrialFrame(new Frame(framePtr), _config, AllFoodBreakersReady, out bool isCoop);
                        if (EchoTrialPolicy.ShouldSuppressCruciblePluginAction(input->Interact.WasPressed, cfg, cfg != null, CanUseFoodReplacement(isCoop)))
                        {
                            return 0;
                        }
                    }
                }
                catch (Exception ex)
                {
                    RecordHookFailure(_cruciblePluginNativeBreaker, ex);
                }

                return trampoline != null ? trampoline(self, framePtr, paramsPtr, method) : (byte)0;
            }
            finally
            {
                Interlocked.Decrement(ref _crucibleWantsActionInFlight);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static byte DetourCanUseFoodBag(EquipmentComponent* self, IntPtr framePtr, IntPtr method)
        {
            if (!TryEnterNativeHook(ref _canUseFoodBagDetaching, ref _canUseFoodBagInFlight))
                return 0;
            try
            {
                using var gameplay = FoodHudScope.ReadGameplay();
                var trampoline = Volatile.Read(ref _canUseFoodBagTrampoline);
                byte orig = trampoline != null ? trampoline(self, framePtr, method) : (byte)0;
                if (orig != 0) return 1;

                if (!_installed ||
                    !FoodBagHookInstalled ||
                    _foodBagNativeBreaker == null ||
                    self == null ||
                    framePtr == IntPtr.Zero)
                {
                    return 0;
                }

                try
                {
                    var frame = new Frame(framePtr);
                    var cfg = SessionSafetyGate.ResolveTrialFrame(frame, _config, AllFoodBreakersReady, out bool isCoop);
                    if (!CanUseFoodReplacement(isCoop) || !EchoTrialPolicy.ShouldRestoreFoodHealing(cfg, cfg != null)) return 0;

                    EntityRef owner = self->Owner;
                    RuntimeCharacterReference charRef = RuntimeCharacterDataAPI.GetCharacterRefOrDefault(frame, owner);
                    if (!charRef.IsValid || !InfiniteDungeonAPI.IsPlayerInActiveRun(frame, charRef))
                    {
                        return 0;
                    }

                    ulong* componentBlocks = stackalloc ulong[8];
                    if (!TryGetComponentSetBlocks(frame, owner, componentBlocks))
                    {
                        return 0;
                    }

                    int actionIndex = ResolveComponentIndex<ActionComponent>(ref _actionComponentIndex);
                    if (!IsComponentBitSet(componentBlocks, actionIndex))
                    {
                        return 0;
                    }

                    ActionComponent* ac = (ActionComponent*)frame.GetPointer(owner, actionIndex, EcsAccess.Read);
                    if (ac == null || !(*ac).IsExecutingGroundOrBalanceMovement(frame))
                    {
                        return 0;
                    }

                    int teamIndex = ResolveComponentIndex<TeamComponent>(ref _teamComponentIndex);
                    if (IsComponentBitSet(componentBlocks, teamIndex))
                    {
                        TeamComponent* tc = (TeamComponent*)frame.GetPointer(owner, teamIndex, EcsAccess.Read);
                        if (tc != null)
                        {
                            long teamGuid = tc->Data.Id.Value;
                            var pvpTeams = frame.SimulationConfig?.Game?.PvpTeamsData;
                            if (teamGuid != 0 && pvpTeams != null)
                            {
                                for (int i = 0; i < pvpTeams.Length; i++)
                                {
                                    if (pvpTeams[i].Id.Value == teamGuid)
                                    {
                                        return 0;
                                    }
                                }
                            }
                        }
                    }

                    return 1;
                }
                catch (Exception ex)
                {
                    RecordHookFailure(_foodBagNativeBreaker, ex);
                    return 0;
                }
            }
            finally
            {
                Interlocked.Decrement(ref _canUseFoodBagInFlight);
            }
        }

        internal static bool TryGetComponentSetBlocks(Frame frame, EntityRef owner, ulong* blocks)
        {
            if (_tryGetComponentSetMethod == IntPtr.Zero || blocks == null)
            {
                return false;
            }

            for (int i = 0; i < 8; i++)
            {
                blocks[i] = 0;
            }

            void** args = stackalloc void*[2];
            args[0] = &owner;
            args[1] = blocks;

            IntPtr exception = IntPtr.Zero;
            IntPtr result = IL2CPP.il2cpp_runtime_invoke(
                _tryGetComponentSetMethod,
                IL2CPP.Il2CppObjectBaseToPtrNotNull(frame),
                args,
                ref exception);
            Il2CppException.RaiseExceptionIfNecessary(exception);

            if (result == IntPtr.Zero)
            {
                return false;
            }

            IntPtr unboxed = IL2CPP.il2cpp_object_unbox(result);
            return unboxed != IntPtr.Zero && *(byte*)unboxed != 0;
        }

        internal static bool IsComponentBitSet(ulong* blocks, int index)
        {
            return (uint)index < 512U && (blocks[index >> 6] & (1UL << (index & 63))) != 0;
        }

        internal static int ResolveComponentIndex<TComponent>(ref int cachedIndex)
        {
            int idx = Volatile.Read(ref cachedIndex);
            if (idx >= 0) return idx;

            var reverseLookup = ComponentTypeId._reverseLookup;
            if (reverseLookup == null) return -1;

            Il2CppSystem.Type nativeType = Il2CppType.Of<TComponent>();
            if (nativeType == null || !reverseLookup.TryGetValue(nativeType, out idx) || idx < 0)
            {
                return -1;
            }

            Volatile.Write(ref cachedIndex, idx);
            return idx;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixShouldDisableHealingItemsUsage(Frame __0, ref bool __result)
        {
            if (!_installed || !FoodBagHookInstalled || _foodHealBreaker == null) return true;
            try
            {
                if (__0 == null) return true;
                var cfg = SessionSafetyGate.ResolveTrialFrame(__0, _config, AllFoodBreakersReady, out bool isCoop);
                if (!CanUseFoodReplacement(isCoop) || !EchoTrialPolicy.ShouldRestoreFoodHealing(cfg, cfg != null)) return true;

                __result = false;
                return false;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_foodHealBreaker, ex);
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixPlayerHudFoodSlot(Frame __0, out FoodHudScope __state)
        {
            __state = default;
            if (!_installed || !FoodBagHookInstalled || _foodHealBreaker == null || !_foodHealBreaker.CanExecute) return true;
            try
            {
                if (__0 == null) return true;
                EchoTrialConfig cfg = SessionSafetyGate.ResolveTrialFrame(__0, _config, AllFoodBreakersReady, out bool isCoop);
                if (!CanUseFoodReplacement(isCoop) || !EchoTrialPolicy.ShouldRestoreFoodHealing(cfg, cfg != null)) return true;

                __state = FoodHudScope.ShowFood();
                return true;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_foodHealBreaker, ex);
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixEquipmentHudInCrucibleRun(Frame __0, ref bool __result)
        {
            if (!_installed || !FoodBagHookInstalled || _foodHealBreaker == null || !_foodHealBreaker.CanExecute) return true;
            try
            {
                if (__0 == null) return true;
                EchoTrialConfig cfg = SessionSafetyGate.ResolveTrialFrame(__0, _config, AllFoodBreakersReady, out bool isCoop);
                if (!CanUseFoodReplacement(isCoop) || !EchoTrialPolicy.ShouldRestoreFoodHealing(cfg, cfg != null)) return true;

                __result = false;
                return false;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_foodHealBreaker, ex);
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixHudSignalsWheelAllowed(Frame __0, int __2, out FoodHudScope __state)
        {
            __state = default;
            if (!_installed || !FoodBagHookInstalled || _foodHealBreaker == null || !_foodHealBreaker.CanExecute) return true;
            try
            {
                if (__0 == null) return true;
                EchoTrialConfig cfg = SessionSafetyGate.ResolveTrialFrame(__0, _config, AllFoodBreakersReady, out bool isCoop);
                if (!CanUseFoodReplacement(isCoop) || !EchoTrialPolicy.ShouldOverrideFoodWheel(__2, cfg, cfg != null)) return true;

                __state = FoodHudScope.ShowFood();
                return true;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_foodHealBreaker, ex);
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Exception FinalizerPlayerHudFoodSlot(FoodHudScope __state, Exception __exception)
        {
            __state.Dispose();
            return __exception;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixIsPlayerInActiveRunHudOverride(ref bool __result)
        {
            if (!_installed || _foodHealBreaker == null || !_foodHealBreaker.CanExecute) return true;
            try
            {
                if (FoodHudScope.HideActiveRun)
                {
                    __result = false;
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_foodHealBreaker, ex);
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixBlockCrucibleHealExecute(Frame __0, ref bool __result)
        {
            if (!_installed || !FoodBagHookInstalled || _traceHealBlockBreaker == null || _foodBagNativeBreaker == null)
                return true;
            try
            {
                if (__0 == null) return true;
                var cfg = SessionSafetyGate.ResolveTrialFrame(__0, _config, AllFoodBreakersReady, out bool isCoop);
                if (!CanBlockTraceHeal(cfg, isCoop)) return true;

                __result = false;
                LogDiagnosticRateLimited(cfg, "[heal] Blocked CrucibleHealActionData.Execute.");
                return false;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_traceHealBlockBreaker, ex);
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixBlockTryHealHeroWithTraces(Frame __0)
        {
            if (!_installed || !FoodBagHookInstalled || _traceHealBlockBreaker == null || _foodBagNativeBreaker == null)
                return true;
            try
            {
                if (__0 == null) return true;
                var cfg = SessionSafetyGate.ResolveTrialFrame(__0, _config, AllFoodBreakersReady, out bool isCoop);
                if (!CanBlockTraceHeal(cfg, isCoop)) return true;

                LogDiagnosticRateLimited(cfg, "[heal] Blocked InfiniteDungeonAPI.TryHealHeroWithTraces.");
                return false;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_traceHealBlockBreaker, ex);
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixBlockCrucibleHealCommand(Frame __0)
        {
            if (!_installed || !FoodBagHookInstalled || _traceHealBlockBreaker == null || _foodBagNativeBreaker == null)
                return true;
            try
            {
                if (__0 == null) return true;
                var cfg = SessionSafetyGate.ResolveTrialFrame(__0, _config, AllFoodBreakersReady, out bool isCoop);
                if (!CanBlockTraceHeal(cfg, isCoop)) return true;

                LogDiagnosticRateLimited(cfg, "[heal] Blocked ExecuteRequestCrucibleHealPlayerCommand.");
                return false;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_traceHealBlockBreaker, ex);
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixBlockCrucibleUIHelperRequestHeal()
        {
            if (!_installed || !FoodBagHookInstalled || _traceHealBlockBreaker == null || _foodBagNativeBreaker == null || !_traceHealBlockBreaker.CanExecute)
                return true;
            try
            {
                EchoTrialConfig cfg = SessionSafetyGate.ResolveView(_config, AllFoodBreakersReady, out bool isCoop);
                if (!CanBlockTraceHeal(cfg, isCoop))
                {
                    return true;
                }

                LogDiagnosticRateLimited(cfg, "[heal] Blocked CrucibleUIHelper.RequestHeal.");
                return false;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_traceHealBlockBreaker, ex);
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixCrucibleBoonScreenShow(CrucibleBoonScreen __instance)
        {
            if (!_installed || __instance == null) return;
            try
            {
                bool shouldHide = false;
                EchoTrialConfig cfg = null;
                if (FoodBagHookInstalled)
                {
                    cfg = SessionSafetyGate.ResolveView(_config, AllFoodBreakersReady, out bool isCoop);
                    // In co-op, simulation hooks ignore local breaker trips for lockstep;
                    // keep the Trace Heal UI hidden so it stays consistent with simulation.
                    if (isCoop || (_traceHealBlockBreaker != null && _traceHealBlockBreaker.CanExecute))
                        shouldHide = CanBlockTraceHeal(cfg, isCoop);
                }

                var btn = __instance.m_healButton?.gameObject;
                var cost = __instance.m_healCost?.gameObject;
                var scale = __instance.m_healCostScale;
                IntPtr ptr = __instance.Pointer;

                if (!shouldHide)
                {
                    if (_boonHealTracker.TryTakeRestore(ptr, out var orig))
                    {
                        if (orig.HasButton && btn != null) btn.SetActive(orig.ButtonActive);
                        if (orig.HasCost && cost != null) cost.SetActive(orig.CostActive);
                        if (orig.HasScale && scale != null) scale.SetActive(orig.ScaleActive);
                        LogDiagnosticRateLimited(_config, "[heal] Restored CrucibleBoonScreen Trace Heal controls.");
                    }
                    return;
                }

                _boonHealTracker.Capture(
                    ptr,
                    btn != null, btn != null && btn.activeSelf,
                    cost != null, cost != null && cost.activeSelf,
                    scale != null, scale != null && scale.activeSelf);
                btn?.SetActive(false);
                cost?.SetActive(false);
                scale?.SetActive(false);
                LogDiagnosticRateLimited(cfg, "[heal] Hidden CrucibleBoonScreen Trace Heal button.");
            }
            catch (Exception ex)
            {
                if (_traceHealBlockBreaker != null) RecordHookFailure(_traceHealBlockBreaker, ex);
            }
        }

        // ------------------------------------------------------------------
        // Diagnostics & circuit breaker helpers
        // ------------------------------------------------------------------

        private static void RecordHookFailure(HookCircuitBreaker breaker, Exception ex)
        {
            var report = breaker.RecordFailure(ex);
            if (!report.ShouldLog) return;
            _logBuffer?.Recorder?.Fault(breaker == _poolBreaker ? "pool" : breaker == _atriumBreaker ? "atrium" :
                breaker == _directSacrificeBreaker ? "offer" :
                breaker == _questCompleteBreaker || breaker == _conditionBreaker || breaker == _elsaProximityBreaker ? "quest" : "other");
            if (report.JustTripped)
                _logBuffer?.EnqueueError(_config.AllowMultiplayer &&
                    (breaker == _poolBreaker || breaker == _rescueBreaker || breaker == _recoveryBreaker || breaker == _atriumBreaker ||
                     breaker == _directSacrificeBreaker ||
                     breaker == _enemyBreaker || breaker == _conditionBreaker || breaker == _elsaProximityBreaker || breaker == _questCompleteBreaker ||
                     breaker == _stageModifierBreaker || breaker == _seneschalRoomBreaker || breaker == _foodHealBreaker || breaker == _traceHealBlockBreaker ||
                     breaker == _cruciblePluginNativeBreaker || breaker == _foodBagNativeBreaker || breaker == _modifierRecoveryBreaker)
                    ? $"[coop] {breaker.HookName} reached its local error limit. Online checks retry per frame. Last error: {ex.GetType().Name}"
                    : report.Message);
            else
                _logBuffer?.EnqueueWarning(report.Message);
        }

        private static void LogDiagnosticRateLimited(EchoTrialConfig config, string message)
        {
            if (config == null || !config.DiagnosticLogging) return;
            long now = Stopwatch.GetTimestamp();
            long minInterval = (Stopwatch.Frequency * config.LogRateLimitMs) / 1000L;
            long prev = Interlocked.Read(ref _lastDiagnosticHitTick);
            if (now - prev < minInterval) return;
            if (Interlocked.CompareExchange(ref _lastDiagnosticHitTick, now, prev) == prev)
            {
                _logBuffer?.EnqueueInfo(message);
            }
        }
    }
}
