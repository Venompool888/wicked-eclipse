using System;
using System.Collections.Generic;
using System.Globalization;

namespace CrucibleRestoration
{
    public enum SessionConnectivityMode
    {
        Unknown = 0,
        OfflineSingleplayer = 1,
        OnlineCoopOrPrivate = 2,
        OnlineMultiplayer = 3,
    }

    public readonly record struct OfferingDefinition(long Guid, string Key, string TierName, int TierRank);

    public enum StageRoll { Native, Skip, RewardOnly }

    internal enum RoomRecordAction { Native, Reacquire, SkipUnavailable }

    // ReleaseBuffers zeroes the entire BlockList. Reset only clears the element
    // count, so a live empty list must never be mistaken for a returned buffer.
    internal readonly record struct RoomBufferState(bool HasPool, bool HasBlocks, int BlockCount, int Count)
    {
        private bool Released => !HasPool && !HasBlocks && BlockCount == 0 && Count == 0;

        internal static RoomRecordAction Decide(bool active, RoomBufferState entered, RoomBufferState completed)
        {
            if (!entered.Released || !completed.Released) return RoomRecordAction.Native;
            return active ? RoomRecordAction.SkipUnavailable : RoomRecordAction.Reacquire;
        }
    }

    public readonly record struct SpokenEntranceProgress(bool MetElsa, bool GuardAdmitted, bool ReachedChamber,
        long BloodDoor = 0, long Whisper = 0, long AtriumElsa = 0,
        long Step010 = 0, bool SacramentComplete = false, bool FirstFootingComplete = false)
    {
        public bool CanEnter => ReachedChamber || (MetElsa && GuardAdmitted);
        internal bool IntroComplete => AtriumElsa == QuestGateEvaluator.QuestStepStateCompleted;

        // Montain tests the entire -1 mask. The chamber conversation sets bit
        // 256, removing him even on old worlds that never saw his admission.
        internal static SpokenEntranceProgress FromEvents(bool met, long guardFlags, bool reached, long elsaFlags,
            long bloodDoor = 0, long whisper = 0, long atriumElsa = 0,
            long step010 = 0, bool sacramentComplete = false, bool firstFootingComplete = false) =>
            new(met, guardFlags != 0,
                reached || bloodDoor > 0 || whisper > 0 || atriumElsa > 0 || (elsaFlags & 256L) != 0,
                bloodDoor, whisper, atriumElsa, step010, sacramentComplete, firstFootingComplete);
    }

    internal readonly record struct MasonrySnapshot(long Loaded, bool Stable, bool Busy, bool Conflict)
    {
        internal bool ShouldRefresh(long desired) =>
            desired == EchoTrialPolicy.OrumMasonryLevel1NuggetGuid &&
            Loaded == EchoTrialPolicy.OrumMasonryNoticeNuggetGuid &&
            Stable && !Busy && !Conflict;
    }

    internal readonly record struct MasonryFloorSnapshot(long Loaded, bool Stable, bool Busy, bool Conflict)
    {
        internal bool ShouldRefresh(long desired) =>
            desired == EchoTrialPolicy.StonemasonsShopFloorDestroyedNuggetGuid &&
            Loaded == EchoTrialPolicy.StonemasonsShopDefaultNuggetGuid &&
            Stable && !Busy && !Conflict;
    }

    public readonly record struct EnvironmentCompatibility(
        bool IsSupported,
        bool IsExactTargetUnity,
        string UnityVersion,
        string Summary);

    public readonly record struct SessionSafetySnapshot(
        bool InActiveRealm,
        SessionConnectivityMode ConnectivityMode,
        int ActiveConnectedPlayers,
        bool IsPrivateRealm = true,
        bool IsMatchmaking = false,
        bool IsInstancedRealm = false)
    {
        public bool HasMultiplePlayers => ActiveConnectedPlayers > 1;
        public bool IsOnlineNonPrivate => !IsPrivateRealm &&
                                          (ConnectivityMode == SessionConnectivityMode.OnlineCoopOrPrivate ||
                                           ConnectivityMode == SessionConnectivityMode.OnlineMultiplayer);

        public static SessionSafetySnapshot FromFrame(
            bool? offline, int active, int connected, bool matchmaking, bool instanced)
        {
            int players = Math.Max(active, connected);
            var mode = !offline.HasValue ? SessionConnectivityMode.Unknown
                : !offline.Value || players > 1 || matchmaking ? SessionConnectivityMode.OnlineMultiplayer
                : SessionConnectivityMode.OfflineSingleplayer;
            return new SessionSafetySnapshot(true, mode, players, offline == true, matchmaking, instanced);
        }
    }

    public readonly record struct PolicyDecision(EchoTrialConfig Config, string Reason, bool IsCoop = false)
    {
        public bool Allowed => Config != null;
        // A view exception on one PC must not change subsequent quest answers in a replay.
        // For networked core actions an exception affects the current invocation only.
        public bool CanApplyCore(bool localHookReady) => Allowed && (IsCoop || localHookReady);

        // HUD failures on one peer must never change food use or trial rewards on a replay.
        // Require an active Trial 1 or Trial 2 phase offline too so trial HUD/food/modifier
        // overrides never leak into Sacrament or pre-Sacrament story progression.
        public EchoTrialConfig TrialRules(bool localHookReady, TrialPhase phase, long statue, long source)
        {
            if (!CanApplyCore(localHookReady)) return null;
            return (phase is TrialPhase.Open or TrialPhase.Locked) &&
                CoopTrialPolicy.Matches(Config, statue, source)
                ? Config : null;
        }
    }

    /// <summary>
    /// Pure runtime decision policies and verified OpenBeta asset tables for Echo Trial restoration.
    /// </summary>
    public static class EchoTrialPolicy
    {
        public const string TargetBuildLabel = "OpenBeta Build 27653031";
        public const string TargetUnityPrefix = "6000.3.";

        public const long CrucibleEntrancePoolGuid = 4382439252241576884L;
        public const long DanosProjectOrumMasonryNodeGuid = 1272545447669040423L;
        public const long OrumMasonryNoticeNuggetGuid = 4187612376377821792L;
        public const long OrumMasonryLevel1NuggetGuid = 2993181563921495900L;
        public const long OrumMasonryUpgradeDirectorGuid = 2697029108223799390L;

        public const long StonemasonsShopNodeGuid = 1575856413158547722L;
        public const long StonemasonsShopDefaultNuggetGuid = 1041949887000693019L;
        public const long StonemasonsShopFloorDestroyedNuggetGuid = 831605131842422391L;
        public const long GlobalCrucibleBeforeAllRoadsLeadGuid = 3231649090363501821L;
        public const long GlobalCrucibleAfterAllRoadsLeadGuid = 95026355802630707L;

        public const long CrucibleOfferingCommonGuid = 401081939122295075L;
        public const long CrucibleOfferingRareGuid = 3405961436601501249L;
        public const long CrucibleOfferingPlaguedGuid = 2765678211782482100L;
        public const long CrucibleOfferingUniqueGuid = 4361616036775203623L;

        public const int FoodWheelKind = 1;

        public const long SeneschalRestockActivityGuid = 657434733410973867L;

        public static readonly IReadOnlyList<long> GrinnichRestockActivityGuids = new[]
        {
            467186094111553660L,
            2880604105648708459L,
            650611525442376422L,
            2584503700021216834L,
            3400552858713417213L,
            3362917886696793529L,
        };

        public static readonly IReadOnlyList<OfferingDefinition> AllOfferings = new[]
        {
            new OfferingDefinition(CrucibleOfferingCommonGuid, "crucibleOfferingCommon", "Common", 1),
            new OfferingDefinition(CrucibleOfferingRareGuid, "crucibleOfferingRare", "Rare", 2),
            new OfferingDefinition(CrucibleOfferingPlaguedGuid, "crucibleOfferingPlagued", "Plagued", 3),
            new OfferingDefinition(CrucibleOfferingUniqueGuid, "crucibleOfferingUnique", "Unique", 4),
        };

        private static readonly HashSet<string> MainMenuSceneNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "mainMenu",
            "main_menu",
            "startMenu",
            "start_menu",
            "title",
            "titleScreen",
            "title_screen",
        };

        public static bool IsMainMenuScene(string sceneName)
        {
            if (string.IsNullOrWhiteSpace(sceneName)) return false;

            string candidate = sceneName.Trim();
            int slash = Math.Max(candidate.LastIndexOf('/'), candidate.LastIndexOf('\\'));
            if (slash >= 0 && slash + 1 < candidate.Length)
            {
                candidate = candidate.Substring(slash + 1);
            }

            if (candidate.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
            {
                candidate = candidate.Substring(0, candidate.Length - ".unity".Length);
            }

            return MainMenuSceneNames.Contains(candidate);
        }

        public static bool TryGetOffering(long guid, out OfferingDefinition offering)
        {
            for (int i = 0; i < AllOfferings.Count; i++)
            {
                if (AllOfferings[i].Guid == guid)
                {
                    offering = AllOfferings[i];
                    return true;
                }
            }

            offering = default;
            return false;
        }

        public static bool IsTargetOfferingVendorActivity(long activityGuid, out string vendorName)
        {
            if (activityGuid == SeneschalRestockActivityGuid)
            {
                vendorName = "Seneschal";
                return true;
            }

            for (int i = 0; i < GrinnichRestockActivityGuids.Count; i++)
            {
                if (GrinnichRestockActivityGuids[i] == activityGuid)
                {
                    vendorName = "Grinnich";
                    return true;
                }
            }

            vendorName = string.Empty;
            return false;
        }

        public static EnvironmentCompatibility EvaluateEnvironment(
            string unityVersion,
            bool is64BitProcess,
            bool il2CppInteropAvailable)
        {
            string normalizedUnity = string.IsNullOrWhiteSpace(unityVersion) ? "unknown" : unityVersion.Trim();
            if (!is64BitProcess)
            {
                return new EnvironmentCompatibility(
                    false,
                    false,
                    normalizedUnity,
                    $"[env] Unsupported architecture: requires 64-bit process (unity={normalizedUnity}).");
            }

            if (!il2CppInteropAvailable)
            {
                return new EnvironmentCompatibility(
                    false,
                    false,
                    normalizedUnity,
                    $"[env] Il2CppInterop runtime unavailable; cannot install hooks (unity={normalizedUnity}).");
            }

            bool isUnity6000_3 = normalizedUnity.StartsWith(TargetUnityPrefix, StringComparison.OrdinalIgnoreCase);
            bool isUnity6OrNewer = TryParseMajorVersion(normalizedUnity, out int major) && major >= 6000;

            if (!isUnity6OrNewer)
            {
                return new EnvironmentCompatibility(
                    false,
                    false,
                    normalizedUnity,
                    $"[env] Unsupported Unity runtime '{normalizedUnity}'; expected {TargetUnityPrefix}* ({TargetBuildLabel}).");
            }

            string summary = isUnity6000_3
                ? $"[env] Verified target baseline: Unity={normalizedUnity}, target={TargetBuildLabel}, x64=true"
                : $"[env] WARN Unity={normalizedUnity} differs from tested {TargetUnityPrefix}* ({TargetBuildLabel}); proceeding carefully.";

            return new EnvironmentCompatibility(true, isUnity6000_3, normalizedUnity, summary);
        }

        public static PolicyDecision EvaluateGameplayOverrides(SessionSafetySnapshot session, EchoTrialConfig config)
        {
            if (config == null)
            {
                return new PolicyDecision(null, "missing-config");
            }

            if (!session.InActiveRealm)
            {
                return new PolicyDecision(null, "not-in-realm");
            }

            if (session.IsInstancedRealm)
            {
                return new PolicyDecision(null, "instanced-realm-skipped");
            }

            if (session.ConnectivityMode == SessionConnectivityMode.Unknown || session.ActiveConnectedPlayers <= 0)
            {
                return new PolicyDecision(null, "waiting-for-session");
            }

            if (session.IsMatchmaking)
            {
                return new PolicyDecision(null, "matchmaking-skipped");
            }

            if (session.HasMultiplePlayers || session.IsOnlineNonPrivate || session.ConnectivityMode == SessionConnectivityMode.OnlineMultiplayer)
            {
                if (!config.AllowMultiplayer) return new PolicyDecision(null, "multiplayer-safe-gated");
                if (!config.UnlockTrial1 || !config.DisableContentInstancing)
                    return new PolicyDecision(null, "coop-requires-trial1-and-legacy-pool");
                return new PolicyDecision(config.Cooperative, "multiplayer-allowed", true);
            }

            if (session.IsPrivateRealm && session.ConnectivityMode == SessionConnectivityMode.OnlineCoopOrPrivate)
            {
                return new PolicyDecision(config, "solo-private-realm-online");
            }

            return new PolicyDecision(config, "offline-or-solo-private-realm");
        }

        // Narrow bootstrap policy strictly for Elsa's AllRoadsLead spawn/disable
        // conditions during zero-player realm load frames (LoadPersistentData).
        // Must stay a pure function of deterministic Frame state (never gate on
        // a process-local hasBootstrapped latch). Preserves every safety and
        // co-op lockstep gate except ActiveConnectedPlayers == 0.
        public static PolicyDecision EvaluateStoryBootstrapOverrides(SessionSafetySnapshot session, EchoTrialConfig config)
        {
            if (config == null)
            {
                return new PolicyDecision(null, "missing-config");
            }

            if (!session.InActiveRealm)
            {
                return new PolicyDecision(null, "not-in-realm");
            }

            if (session.IsInstancedRealm)
            {
                return new PolicyDecision(null, "instanced-realm-skipped");
            }

            if (session.ConnectivityMode == SessionConnectivityMode.Unknown || session.ActiveConnectedPlayers < 0)
            {
                return new PolicyDecision(null, "waiting-for-session");
            }

            if (session.IsMatchmaking)
            {
                return new PolicyDecision(null, "matchmaking-skipped");
            }

            if (session.HasMultiplePlayers || session.IsOnlineNonPrivate || session.ConnectivityMode == SessionConnectivityMode.OnlineMultiplayer)
            {
                if (!config.AllowMultiplayer) return new PolicyDecision(null, "multiplayer-safe-gated");
                if (!config.UnlockTrial1 || !config.DisableContentInstancing)
                    return new PolicyDecision(null, "coop-requires-trial1-and-legacy-pool");
                if (!config.Cooperative.StoryEntrance) return new PolicyDecision(null, "story-entrance-disabled");
                return new PolicyDecision(config.Cooperative, "story-bootstrap-multiplayer", true);
            }

            if (!config.StoryEntrance)
            {
                return new PolicyDecision(null, "story-entrance-disabled");
            }

            if (session.IsPrivateRealm && session.ConnectivityMode == SessionConnectivityMode.OnlineCoopOrPrivate)
            {
                return new PolicyDecision(config, "story-bootstrap-solo-private-online");
            }

            return new PolicyDecision(config, "story-bootstrap-offline");
        }

        public static bool ShouldClearContentInstancing(bool currentFlag, EchoTrialConfig config, bool overridesAllowed)
        {
            return overridesAllowed && config != null && config.DisableContentInstancing && currentFlag;
        }

        public static bool ShouldInstallAllRoadsLeadConditionHook(EchoTrialConfig config) =>
            config != null && (config.UnlockAtriumAccess || config.StoryEntrance);

        public static bool ShouldUnlockAtriumAccess(EchoTrialConfig config, bool overridesAllowed,
            SpokenEntranceProgress progress = default)
        {
            return overridesAllowed && config != null && config.UnlockAtriumAccess &&
                   (!config.StoryEntrance || progress.CanEnter);
        }

        public static bool ShouldMutateOrumMasonryDirector(EchoTrialConfig config, PolicyDecision decision)
        {
            return decision.Allowed && !decision.IsCoop && config is { UnlockAtriumAccess: true, StoryEntrance: false };
        }

        public static bool ShouldEnableOfferingStock(EchoTrialConfig config, bool overridesAllowed)
        {
            return overridesAllowed && config != null && config.EnableOfferingsStock;
        }

        public static bool ShouldAllowFreeOfferingFallback(EchoTrialConfig config, bool overridesAllowed)
        {
            return overridesAllowed && config != null && config.AllowFreeOfferingFallback;
        }

        // Native floor art uses the display number. Messages use the zero-based index.
        internal static int FloorLabelIndex(int positionFloor, int skipped) =>
            unchecked(positionFloor + skipped - 1);

        internal static bool MissingFloorLabel(int index, int count) => index < 0 || index >= count;

        public static bool ShouldDisableStageModifierChoices(EchoTrialConfig config, bool overridesAllowed)
        {
            return overridesAllowed && config != null && config.DisableStageModifierChoices;
        }

        public static bool ShouldDisableMidRunSeneschalRoom(EchoTrialConfig config, bool overridesAllowed)
        {
            return overridesAllowed && config != null && config.UnlockTrial1;
        }

        public static StageRoll PlanStageRoll(bool verified, bool hasVerifiedData, int floor, int rewardCount)
        {
            // OpenBeta 27544212, strategy 1806776677807478828. Options live in shared
            // verified data. The run's own reward list survives player respawns.
            if (floor is not (2 or 4 or 6 or 8)) return StageRoll.Native;
            if (!verified || !hasVerifiedData || rewardCount < 0 || rewardCount >= floor / 2)
                return StageRoll.Skip;
            return StageRoll.RewardOnly;
        }

        public static bool ShouldRestoreFoodHealing(EchoTrialConfig config, bool overridesAllowed)
        {
            return overridesAllowed && config != null && config.RestoreFoodHealingAndDisableTraceHeal;
        }

        public static bool ShouldOverrideFoodWheel(int wheelKind, EchoTrialConfig config, bool overridesAllowed)
        {
            return wheelKind == FoodWheelKind && ShouldRestoreFoodHealing(config, overridesAllowed);
        }

        public static bool ShouldSuppressCruciblePluginAction(
            bool interactWasPressed,
            EchoTrialConfig config,
            bool overridesAllowed,
            bool foodBagUnlockReady = true)
        {
            return foodBagUnlockReady && ShouldRestoreFoodHealing(config, overridesAllowed) && !interactWasPressed;
        }

        // Single atomic readiness gate for the entire healing-replacement subsystem.
        // Solo/offline: ALL 4 breakers + FoodBagHookInstalled must be ready so any single
        // breaker trip reverts food bag, controller suppression, HUD, and Trace Heal together.
        // Co-op: process-wide hook installation fails open identically on all peers, while
        // single-peer local breaker trips stay ignored on simulation callbacks for lockstep.
        public static bool CanUseFoodReplacement(
            bool foodBagHookInstalled,
            bool foodBagBreakerReady,
            bool traceHealBreakerReady,
            bool cruciblePluginBreakerReady,
            bool foodHealBreakerReady,
            bool isCoop) =>
            foodBagHookInstalled &&
            (isCoop || (foodBagBreakerReady && traceHealBreakerReady && cruciblePluginBreakerReady && foodHealBreakerReady));

        // Fail open to vanilla Trace Heal whenever the [F] food-bag unlock hook is not
        // installed, or (offline) when either healing circuit breaker has tripped so
        // solo players never lose both heals while co-op peers stay lockstep-deterministic.
        public static bool ShouldBlockTraceHeal(
            EchoTrialConfig config,
            bool overridesAllowed,
            bool foodBagHookInstalled,
            bool foodBagBreakerReady,
            bool traceHealBreakerReady,
            bool isCoop = false)
        {
            return ShouldRestoreFoodHealing(config, overridesAllowed) &&
                   CanUseFoodReplacement(
                       foodBagHookInstalled,
                       foodBagBreakerReady,
                       traceHealBreakerReady,
                       cruciblePluginBreakerReady: true,
                       foodHealBreakerReady: true,
                       isCoop);
        }

        public static bool ShouldRunLoopGuards(EchoTrialConfig config, bool overridesAllowed)
        {
            return overridesAllowed && config != null && config.EnableLoopGuards;
        }

        public static bool IsAtriumStreamingReady(
            bool isVerified,
            int activePlayerCount,
            bool hasInstanceDataStorage,
            bool hasResourceManager,
            bool hasContentSets,
            bool hasPayloadRequests,
            bool hasStreamingStorages = true)
        {
            return isVerified &&
                   activePlayerCount > 0 &&
                   hasInstanceDataStorage &&
                   hasResourceManager &&
                   hasContentSets &&
                   hasPayloadRequests &&
                   hasStreamingStorages;
        }

        public static bool IsPvpTeam(long teamGuid, long[] pvpTeamGuids)
        {
            if (teamGuid == 0 || pvpTeamGuids == null) return false;
            for (int i = 0; i < pvpTeamGuids.Length; i++)
            {
                if (pvpTeamGuids[i] == teamGuid) return true;
            }
            return false;
        }

        public static bool TrySelectFirstRewardModifier(long[] rewardModifierGuids, out long selectedGuid)
        {
            if (rewardModifierGuids != null)
            {
                for (int i = 0; i < rewardModifierGuids.Length; i++)
                {
                    if (rewardModifierGuids[i] != 0)
                    {
                        selectedGuid = rewardModifierGuids[i];
                        return true;
                    }
                }
            }

            selectedGuid = 0;
            return false;
        }

        private static bool TryParseMajorVersion(string version, out int major)
        {
            major = 0;
            if (string.IsNullOrWhiteSpace(version)) return false;
            int dot = version.IndexOf('.');
            string head = dot > 0 ? version.Substring(0, dot) : version;
            return int.TryParse(head, NumberStyles.Integer, CultureInfo.InvariantCulture, out major);
        }
    }

    internal sealed class BoonScreenHealControlTracker
    {
        internal readonly record struct OriginalState(
            bool HasButton,
            bool ButtonActive,
            bool HasCost,
            bool CostActive,
            bool HasScale,
            bool ScaleActive);

        private readonly Dictionary<IntPtr, OriginalState> _saved = new();

        internal int TrackedCount => _saved.Count;

        internal bool Capture(
            IntPtr screenPtr,
            bool hasButton,
            bool buttonActive,
            bool hasCost,
            bool costActive,
            bool hasScale,
            bool scaleActive)
        {
            if (screenPtr == IntPtr.Zero) return false;
            if (_saved.ContainsKey(screenPtr)) return false;
            _saved[screenPtr] = new OriginalState(hasButton, buttonActive, hasCost, costActive, hasScale, scaleActive);
            return true;
        }

        internal bool TryTakeRestore(IntPtr screenPtr, out OriginalState state)
        {
            if (screenPtr != IntPtr.Zero && _saved.Remove(screenPtr, out state))
                return true;
            state = default;
            return false;
        }

        internal void Clear() => _saved.Clear();
    }

    /// <summary>
    /// Tracks realm session transitions so per-session mutations/caches reset cleanly across main-menu re-entry.
    /// </summary>
    public sealed class SessionLifecycleTracker
    {
        // Set before hook publication. EnterRealm/ExitToMenu reset only session data.
        internal CoopRuntimeStatus Runtime { get; set; }
        private readonly object _gate = new object();
        private long _sessionEpoch;
        private long _activeSessionId;
        private bool _inRealm;
        private (int Active, int Connected, string Reason)? _lastFrameDiagnostics;
        private TrialCheck? _reportedPoolState;
        private bool _reportedGenerating;
        private bool _multiplayerNoticeLogged;
        private string _loggedCoopParityHash;
        private bool _atriumApplied;
        private SpokenEntranceProgress? _reportedEntrance;
        private readonly Dictionary<long, bool> _reportedElsaBootstraps = new();
        private readonly Dictionary<long, (bool Bypassed, int ReasonCode)> _reportedElsaProximities = new();
        private readonly Dictionary<(long EntityRaw, long HeroRaw, bool Verified), (long? Pending, bool Encounter, bool Allowed, long Step)> _altarChecks = new();
        private MasonrySnapshot? _reportedMasonry;
        private MasonryFloorSnapshot? _reportedMasonryFloor;
        private bool _vendorStockApplied;
        private bool _poolCleared;
        private readonly Dictionary<int, (long Base, long Percent, long Compound)> _enemySamples = new();
        private int _enemyWindow, _enemyReports;

        public long SessionEpoch
        {
            get { lock (_gate) return _sessionEpoch; }
        }

        public bool InRealm
        {
            get { lock (_gate) return _inRealm; }
        }

        public long EnterRealm() => EnterRealm(0);

        internal long EnterRealm(long sessionId)
        {
            lock (_gate)
            {
                _sessionEpoch++;
                _activeSessionId = sessionId;
                _inRealm = true;
                ResetPerSessionFlagsLocked();
                return _sessionEpoch;
            }
        }

        internal bool TryDetectSessionReplacement(long sessionId) =>
            TryDetectSessionReplacement(sessionId, out _);

        internal bool TryDetectSessionReplacement(long sessionId, out long previousSessionId)
        {
            previousSessionId = 0;
            if (sessionId == 0) return false;
            lock (_gate)
            {
                if (!_inRealm) return false;
                if (_activeSessionId == 0)
                {
                    _activeSessionId = sessionId;
                    return false;
                }
                if (_activeSessionId == sessionId) return false;
                previousSessionId = _activeSessionId;
                _activeSessionId = sessionId;
                _sessionEpoch++;
                ResetPerSessionFlagsLocked();
                return true;
            }
        }

        public void ExitToMenu()
        {
            lock (_gate)
            {
                _inRealm = false;
                _activeSessionId = 0;
                ResetPerSessionFlagsLocked();
            }
        }

        public bool TryMarkFrameDiagnosticsLogged(int active = 1, int connected = 1, string reason = null)
        {
            lock (_gate)
            {
                var key = (active, connected, reason);
                if (_lastFrameDiagnostics == key) return false;
                _lastFrameDiagnostics = key;
                return true;
            }
        }

        // Compare the first changed enemy values in each ten-second window.
        // This budget affects logging only, after the simulation has finished the write.
        internal bool TryReportEnemyStats(int frame, int entity, long baseline, long percent, long compound)
        {
            lock (_gate)
            {
                int window = frame / 600;
                if (_enemyWindow != window)
                {
                    _enemyWindow = window;
                    _enemyReports = 0;
                    _enemySamples.Clear();
                }
                var sample = (baseline, percent, compound);
                if (_enemyReports >= 32 || (_enemySamples.TryGetValue(entity, out var prior) && prior == sample))
                    return false;
                _enemySamples[entity] = sample;
                _enemyReports++;
                return true;
            }
        }

        // Diagnostic suppression only. Never use either return value to gate gameplay.
        public bool TryReportPoolState(TrialCheck check)
        {
            lock (_gate)
            {
                if (_reportedPoolState == check) return false;
                _reportedPoolState = check;
                return true;
            }
        }

        public bool TryReportGeneration(TrialPhase phase)
        {
            lock (_gate)
            {
                if (phase == TrialPhase.Generating && _reportedGenerating) return false;
                _reportedGenerating = phase == TrialPhase.Generating;
                _reportedPoolState = null;
                return true;
            }
        }

        public bool TryBeginMultiplayerGateNotice()
        {
            lock (_gate)
            {
                if (_multiplayerNoticeLogged) return false;
                _multiplayerNoticeLogged = true;
                return true;
            }
        }

        public bool IsCoopParityLogged(string hash)
        {
            if (string.IsNullOrEmpty(hash)) return true;
            lock (_gate)
            {
                return string.Equals(_loggedCoopParityHash, hash, StringComparison.Ordinal);
            }
        }

        public bool TryMarkCoopParityLogged(string hash)
        {
            if (string.IsNullOrEmpty(hash)) return false;
            lock (_gate)
            {
                if (string.Equals(_loggedCoopParityHash, hash, StringComparison.Ordinal)) return false;
                _loggedCoopParityHash = hash;
                return true;
            }
        }

        internal bool TryReportSpokenEntrance(SpokenEntranceProgress progress)
        {
            lock (_gate)
            {
                if (_reportedEntrance == progress) return false;
                _reportedEntrance = progress;
                return true;
            }
        }

        internal bool TryReportElsaBootstrap(long npcGuid, bool passed)
        {
            lock (_gate)
            {
                if (_reportedElsaBootstraps.TryGetValue(npcGuid, out bool previous) && previous == passed)
                    return false;
                _reportedElsaBootstraps[npcGuid] = passed;
                return true;
            }
        }

        internal bool TryReportElsaProximity(long npcGuid, bool bypassed, int reasonCode)
        {
            lock (_gate)
            {
                var state = (bypassed, reasonCode);
                if (_reportedElsaProximities.TryGetValue(npcGuid, out var previous) && previous == state)
                    return false;
                _reportedElsaProximities[npcGuid] = state;
                return true;
            }
        }

        // A native rejection skips the offering queries (null), unlike an empty pool (0).
        // Key by full 64-bit raw handles so recycled entity/hero slots are never conflated.
        internal bool TryReportAltarCheck(long entity, bool verified, long? pending, bool encounter, long hero,
            bool allowed = false, long step = 0)
        {
            lock (_gate)
            {
                var key = (entity, hero, verified);
                var state = (pending, encounter, allowed, step);
                if (_altarChecks.TryGetValue(key, out var previous) && previous == state) return false;
                _altarChecks[key] = state;
                return true;
            }
        }

        internal bool TryReportMasonry(MasonrySnapshot snapshot)
        {
            lock (_gate)
            {
                if (_reportedMasonry == snapshot) return false;
                _reportedMasonry = snapshot;
                return true;
            }
        }

        internal bool TryReportMasonryFloor(MasonryFloorSnapshot snapshot)
        {
            lock (_gate)
            {
                if (_reportedMasonryFloor == snapshot) return false;
                _reportedMasonryFloor = snapshot;
                return true;
            }
        }

        public bool TryMarkAtriumApplied()
        {
            lock (_gate)
            {
                if (_atriumApplied) return false;
                _atriumApplied = true;
                return true;
            }
        }

        public bool TryMarkVendorStockApplied()
        {
            lock (_gate)
            {
                if (_vendorStockApplied) return false;
                _vendorStockApplied = true;
                return true;
            }
        }

        public bool TryMarkPoolCleared()
        {
            lock (_gate)
            {
                if (_poolCleared) return false;
                _poolCleared = true;
                return true;
            }
        }

        public void ResetPoolCleared()
        {
            lock (_gate)
            {
                _poolCleared = false;
            }
        }

        private void ResetPerSessionFlagsLocked()
        {
            _lastFrameDiagnostics = null;
            _enemySamples.Clear();
            _enemyReports = 0;
            _reportedPoolState = null;
            _reportedGenerating = false;
            _multiplayerNoticeLogged = false;
            _loggedCoopParityHash = null;
            _atriumApplied = false;
            _reportedEntrance = null;
            _reportedElsaBootstraps.Clear();
            _reportedElsaProximities.Clear();
            _altarChecks.Clear();
            _reportedMasonry = null;
            _reportedMasonryFloor = null;
            _vendorStockApplied = false;
            _poolCleared = false;
        }
    }
}
