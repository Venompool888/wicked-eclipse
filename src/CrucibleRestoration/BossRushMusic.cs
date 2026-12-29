using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppMoon.Timeline;
using Il2CppMoon.Wwise.MoonWwiseTypes;
using Il2CppQuantum;
using MelonLoader;
using ManagerOutputData = Il2CppMoon.Forsaken.PlayerMusicManagerQuantum.PlayerMusicManagerQtnDataRequest.ManagerOutputData;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleRestoration
{
    // Main-thread presentation-layer Boss Rush BGM override.
    // 1. Resets stale PlayerMusicManager boss type/phase caches once per Boss Rush floor
    //    transition or death-cadence completion (preserving F7 Broken Vow m_bossTypeId).
    // 2. Populates PlayerMusicManager.NextBossTypeState for F1-F5 Story BGM without
    //    mutating shared Quantum strategy assets.
    // 3. Suppresses legacy BossC F1-F5 BossBattleZone WwiseStateAnimator musicBoss writes
    //    (OnStartPlayback/OnStopPlayback) while leaving F6, F7, Story, and non-musicBoss untouched.
    internal static class BossRushMusic
    {
        private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private readonly struct HookTargets
        {
            internal readonly MethodInfo PassAlongBossDirectorTypeState;
            internal readonly MethodInfo WwiseStateAnimatorStart;
            internal readonly MethodInfo WwiseStateAnimatorStop;

            internal HookTargets(
                MethodInfo passAlongBossDirectorTypeState,
                MethodInfo wwiseStateAnimatorStart,
                MethodInfo wwiseStateAnimatorStop)
            {
                PassAlongBossDirectorTypeState = passAlongBossDirectorTypeState;
                WwiseStateAnimatorStart = wwiseStateAnimatorStart;
                WwiseStateAnimatorStop = wwiseStateAnimatorStop;
            }
        }

        private static readonly Dictionary<long, StateReference> StateCache = new(5);
        private static readonly Dictionary<long, string> StateSourceCache = new(5);
        private static readonly HashSet<string> LoggedWarnings = new();
        private static readonly HashSet<string> LoggedSuppressions = new();
        private static readonly BossRushMusicPolicy.StrategyResolveRetryTracker ResolveRetries = new();
        private static readonly BossRushMusicPolicy.FloorMusicCacheResetTracker CacheResetTracker = new();

        private static volatile bool _installed;
        private static volatile DiagnosticLogBuffer _logBuffer;
        private static volatile EchoTrialConfig _config = EchoTrialConfig.CreateDefault().Normalize();
        private static HookCircuitBreaker _breaker = new(
            "BossRushMusic",
            EchoTrialConfig.DefaultCircuitBreakerMaxErrors,
            EchoTrialConfig.DefaultLogRateLimitMs);

        private static IntPtr _lastLoggedCorePtr;
        private static long _lastLoggedStrategyGuid;
        private static uint _lastLoggedStateId;

        internal static bool Installed => _installed;

        internal static bool Install(PatchOwner harmony) => Install(harmony, null, null);

        internal static bool Install(PatchOwner harmony, DiagnosticLogBuffer log, EchoTrialConfig config = null)
        {
            _logBuffer = log;
            _config = (config ?? EchoTrialConfig.CreateDefault()).Normalize();
            _breaker = new HookCircuitBreaker("BossRushMusic", _config.CircuitBreakerMaxErrors, _config.LogRateLimitMs);

            if (_installed) return true;
            if (harmony == null)
            {
                LogWarning("[boss-music] disabled: missing Harmony owner");
                return false;
            }

            var applied = new List<(MethodInfo Target, MethodInfo Patch)>(3);
            try
            {
                if (!TryBindTargetMethod(out HookTargets targets, out string bindError))
                {
                    LogWarning($"[boss-music] disabled: reflection binding failed ({bindError})");
                    return false;
                }

                PreloadInteropMetadata();

                var postfix = typeof(BossRushMusic).GetMethod(
                    nameof(PostfixPassAlongBossDirectorTypeState),
                    BindingFlags.Static | BindingFlags.NonPublic);
                var startPrefix = typeof(BossRushMusic).GetMethod(
                    nameof(PrefixWwiseStateAnimatorStart),
                    BindingFlags.Static | BindingFlags.NonPublic);
                var stopPrefix = typeof(BossRushMusic).GetMethod(
                    nameof(PrefixWwiseStateAnimatorStop),
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (postfix == null || startPrefix == null || stopPrefix == null)
                {
                    LogWarning("[boss-music] disabled: missing internal patch handler");
                    return false;
                }

                harmony.Patch(targets.PassAlongBossDirectorTypeState, postfix: new HarmonyMethod(postfix));
                applied.Add((targets.PassAlongBossDirectorTypeState, postfix));

                harmony.Patch(targets.WwiseStateAnimatorStart, prefix: new HarmonyMethod(startPrefix));
                applied.Add((targets.WwiseStateAnimatorStart, startPrefix));

                harmony.Patch(targets.WwiseStateAnimatorStop, prefix: new HarmonyMethod(stopPrefix));
                applied.Add((targets.WwiseStateAnimatorStop, stopPrefix));

                _installed = true;
                LogInfo(
                    "[boss-music] installed reflection hooks on PlayerMusicManagerQuantum.PassAlongBossDirectorTypeState " +
                    "and WwiseStateAnimator.OnStartPlayback/OnStopPlayback (F1-F5 Story BGM + animator guard; F1-F7 phase cache reset; F6/F7 native)");
                return true;
            }
            catch (Exception ex)
            {
                _installed = false;
                for (int i = applied.Count - 1; i >= 0; i--)
                {
                    try { harmony.Unpatch(applied[i].Target, applied[i].Patch); } catch { }
                }

                LogWarning($"[boss-music] disabled: failed to install BossRushMusic patches ({ex.GetType().Name}: {ex.Message})");
                return false;
            }
        }

        internal static void Reset()
        {
            // Release cached IL2CPP StateReference wrappers on session exit/replacement
            // so live asset references are never retained across realm transitions.
            StateCache.Clear();
            StateSourceCache.Clear();
            LoggedWarnings.Clear();
            LoggedSuppressions.Clear();
            ResolveRetries.Clear();
            CacheResetTracker.Clear();
            _lastLoggedCorePtr = IntPtr.Zero;
            _lastLoggedStrategyGuid = 0L;
            _lastLoggedStateId = 0u;
            _breaker?.Reset();
        }

        internal static void Uninstall()
        {
            _installed = false;
            Reset();
        }

        private static bool TryBindTargetMethod(out HookTargets targets, out string error)
        {
            targets = default;

            Type managerQuantumType = typeof(PlayerMusicManagerQuantum);
            Type outputDataType = typeof(ManagerOutputData);
            MethodInfo passAlong = managerQuantumType.GetMethod(
                nameof(PlayerMusicManagerQuantum.PassAlongBossDirectorTypeState),
                InstanceFlags,
                binder: null,
                types: new[] { outputDataType },
                modifiers: null);
            if (passAlong == null || passAlong.ReturnType != typeof(void))
            {
                error = "PlayerMusicManagerQuantum.PassAlongBossDirectorTypeState(ManagerOutputData)";
                return false;
            }

            if (managerQuantumType.GetProperty(nameof(PlayerMusicManagerQuantum.CoreManager), InstanceFlags)?.GetMethod == null)
            {
                error = "PlayerMusicManagerQuantum.CoreManager";
                return false;
            }

            Type musicManagerType = typeof(PlayerMusicManager);
            PropertyInfo nextBossProp = musicManagerType.GetProperty(nameof(PlayerMusicManager.NextBossTypeState), InstanceFlags);
            if (nextBossProp?.GetMethod == null || nextBossProp.SetMethod == null ||
                nextBossProp.PropertyType != typeof(StateReference))
            {
                error = "PlayerMusicManager.NextBossTypeState";
                return false;
            }

            PropertyInfo bossTypeIdProp = musicManagerType.GetProperty(nameof(PlayerMusicManager.m_bossTypeId), InstanceFlags);
            if (bossTypeIdProp?.GetMethod == null || bossTypeIdProp.SetMethod == null ||
                bossTypeIdProp.PropertyType != typeof(uint))
            {
                error = "PlayerMusicManager.m_bossTypeId";
                return false;
            }

            PropertyInfo bossPhaseIdProp = musicManagerType.GetProperty(nameof(PlayerMusicManager.m_bossPhaseId), InstanceFlags);
            if (bossPhaseIdProp?.GetMethod == null || bossPhaseIdProp.SetMethod == null ||
                bossPhaseIdProp.PropertyType != typeof(uint))
            {
                error = "PlayerMusicManager.m_bossPhaseId";
                return false;
            }

            PropertyInfo waitDeathProp = musicManagerType.GetProperty(nameof(PlayerMusicManager.WaitForDeathCadence), InstanceFlags);
            if (waitDeathProp?.GetMethod == null || waitDeathProp.PropertyType != typeof(bool))
            {
                error = "PlayerMusicManager.WaitForDeathCadence";
                return false;
            }

            if (outputDataType.GetProperty(nameof(ManagerOutputData.Director), InstanceFlags)?.GetMethod == null)
            {
                error = "ManagerOutputData.Director";
                return false;
            }

            if (typeof(BossBattleDirector).GetProperty(nameof(BossBattleDirector.StrategyData), InstanceFlags)?.GetMethod == null)
            {
                error = "BossBattleDirector.StrategyData";
                return false;
            }

            if (typeof(StateReference).GetConstructor(InstanceFlags, null, Type.EmptyTypes, null) == null ||
                typeof(MediaItemReference).GetProperty(nameof(MediaItemReference.SerializedGuid), InstanceFlags)?.SetMethod == null ||
                typeof(MediaEnumReference).GetProperty(nameof(MediaEnumReference.GroupSerializedGuid), InstanceFlags)?.SetMethod == null ||
                typeof(MediaItemReference).GetMethod(nameof(MediaItemReference.GetId), InstanceFlags, null, new[] { typeof(Il2CppSystem.Object) }, null) == null ||
                typeof(MediaEnumReference).GetMethod(nameof(MediaEnumReference.GetGroupId), InstanceFlags, null, new[] { typeof(Il2CppSystem.Object) }, null) == null)
            {
                error = "StateReference GUID/ID accessors";
                return false;
            }

            Type animatorType = typeof(WwiseStateAnimator);
            MethodInfo animatorStart = animatorType.GetMethod(
                nameof(WwiseStateAnimator.OnStartPlayback),
                InstanceFlags,
                binder: null,
                types: Type.EmptyTypes,
                modifiers: null);
            if (animatorStart == null || animatorStart.ReturnType != typeof(void))
            {
                error = "WwiseStateAnimator.OnStartPlayback()";
                return false;
            }

            MethodInfo animatorStop = animatorType.GetMethod(
                nameof(WwiseStateAnimator.OnStopPlayback),
                InstanceFlags,
                binder: null,
                types: Type.EmptyTypes,
                modifiers: null);
            if (animatorStop == null || animatorStop.ReturnType != typeof(void))
            {
                error = "WwiseStateAnimator.OnStopPlayback()";
                return false;
            }

            PropertyInfo entryStateProp = animatorType.GetProperty(nameof(WwiseStateAnimator.EntryState), InstanceFlags);
            if (entryStateProp?.GetMethod == null || entryStateProp.PropertyType != typeof(StateReference))
            {
                error = "WwiseStateAnimator.EntryState";
                return false;
            }

            PropertyInfo exitStateProp = animatorType.GetProperty(nameof(WwiseStateAnimator.ExitState), InstanceFlags);
            if (exitStateProp?.GetMethod == null || exitStateProp.PropertyType != typeof(StateReference))
            {
                error = "WwiseStateAnimator.ExitState";
                return false;
            }

            PropertyInfo zoneIdProp = typeof(BossBattleZone).GetProperty(nameof(BossBattleZone.m_zoneId), InstanceFlags);
            if (zoneIdProp?.GetMethod == null || zoneIdProp.PropertyType != typeof(int))
            {
                error = "BossBattleZone.m_zoneId";
                return false;
            }

            if (typeof(UnityEngine.Component).GetMethod(
                    nameof(UnityEngine.Component.GetComponentInParent),
                    InstanceFlags,
                    binder: null,
                    types: new[] { typeof(Il2CppSystem.Type), typeof(bool) },
                    modifiers: null) == null)
            {
                error = "UnityEngine.Component.GetComponentInParent(Type, bool)";
                return false;
            }

            targets = new HookTargets(passAlong, animatorStart, animatorStop);
            error = null;
            return true;
        }

        private static void PreloadInteropMetadata()
        {
            RuntimeHelpers.RunClassConstructor(typeof(PlayerMusicManagerQuantum).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(PlayerMusicManager).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(ManagerOutputData).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(BossBattleDirector).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(BossBattleDirectorStrategyDataBaseAsset).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(BossBattleZone).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(WwiseStateAnimator).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(SerializableGuid).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(MediaItemReference).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(MediaEnumReference).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(StateReference).TypeHandle);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PostfixPassAlongBossDirectorTypeState(
            PlayerMusicManagerQuantum __instance,
            ManagerOutputData __0)
        {
            if (!_installed || _breaker.IsTripped) return;

            try
            {
                if (__instance is not { WasCollected: false } || __0 is not { WasCollected: false }) return;

                var core = __instance.CoreManager;
                if (core is not { WasCollected: false }) return;

                var director = __0.Director;
                if (director is not { WasCollected: false }) return;

                long strategyGuid = director.StrategyData.Id.Value;
                if (!BossRushMusicPolicy.IsBossRushFloorStrategy(strategyGuid)) return;

                var viewFrame = ViewFrame.ActiveNoAssertMaybeNull;
                if (!IsActiveBossRush(viewFrame)) return;

                bool waitForDeathCadence = core.WaitForDeathCadence;
                var (resetTypeId, resetPhaseId) = CacheResetTracker.Evaluate(
                    core.Pointer.ToInt64(),
                    strategyGuid,
                    waitForDeathCadence);
                if (resetTypeId || resetPhaseId)
                {
                    uint prevTypeId = core.m_bossTypeId;
                    uint prevPhaseId = core.m_bossPhaseId;
                    if (resetTypeId) core.m_bossTypeId = 0u;
                    if (resetPhaseId) core.m_bossPhaseId = 0u;
                    LogInfo(
                        $"[boss-music] reset-cache strategy={strategyGuid} waitDeath={waitForDeathCadence} " +
                        $"type:{prevTypeId}->{(resetTypeId ? 0u : prevTypeId)} " +
                        $"phase:{prevPhaseId}->{(resetPhaseId ? 0u : prevPhaseId)}");
                }

                if (!BossRushMusicPolicy.TryResolveStoryBossMusic(true, strategyGuid, out var target)) return;

                if (!TryGetOrCreateStateReference(viewFrame, target, out var state, out string source)) return;

                var current = core.NextBossTypeState;
                if (current is { WasCollected: false } && current.Pointer == state.Pointer) return;

                core.NextBossTypeState = state;
                LogOverrideOnce(core.Pointer, target, source);
            }
            catch (Exception ex)
            {
                var report = _breaker.RecordFailure(ex);
                if (report.ShouldLog)
                {
                    LogWarning($"[boss-music] {report.Message}");
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixWwiseStateAnimatorStart(WwiseStateAnimator __instance)
        {
            return !ShouldSuppressZoneMusicAnimator(__instance, isStart: true);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixWwiseStateAnimatorStop(WwiseStateAnimator __instance)
        {
            return !ShouldSuppressZoneMusicAnimator(__instance, isStart: false);
        }

        private static bool ShouldSuppressZoneMusicAnimator(WwiseStateAnimator animator, bool isStart)
        {
            if (!_installed || _breaker.IsTripped) return false;

            try
            {
                if (animator is not { WasCollected: false }) return false;

                var viewFrame = ViewFrame.ActiveNoAssertMaybeNull;
                if (!IsActiveBossRush(viewFrame)) return false;

                StateReference stateRef = isStart ? animator.EntryState : animator.ExitState;
                if (stateRef is not { WasCollected: false } || !stateRef.IsValid()) return false;

                uint groupId = stateRef.GetGroupId(animator);
                if (groupId != BossRushMusicPolicy.BossMusicGroupId) return false;

                var zone = animator.GetComponentInParent(Il2CppType.Of<BossBattleZone>(), true)?.TryCast<BossBattleZone>();
                if (zone is not { WasCollected: false }) return false;

                int zoneId = zone.m_zoneId;
                if (!BossRushMusicPolicy.ShouldSuppressZoneMusicAnimator(true, groupId, zoneId)) return false;

                string phase = isStart ? "start" : "stop";
                string logKey = $"suppress:{phase}:{zoneId}:{groupId}";
                if (LoggedSuppressions.Add(logKey))
                {
                    uint stateId = stateRef.GetId(animator);
                    LogInfo(
                        $"[boss-music] suppressed BossBattleZone WwiseStateAnimator {phase} " +
                        $"zone={zoneId} group={groupId} state={stateId}");
                }

                return true;
            }
            catch (Exception ex)
            {
                var report = _breaker.RecordFailure(ex);
                if (report.ShouldLog)
                {
                    LogWarning($"[boss-music] {report.Message}");
                }
                return false;
            }
        }

        private static bool IsActiveBossRush(ViewFrame viewFrame)
        {
            if (!EchoTrialHooks.Installed || viewFrame is not { WasCollected: false }) return false;

            var frame = viewFrame.GetQtnVerified();
            if (frame is not { WasCollected: false }) return false;

            long source = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
            if (source != BossRushPolicy.Playlist) return false;

            var decision = SessionSafetyGate.ResolveFrame(frame, _config);
            if (!BossRushPolicy.Active(
                    decision.Config,
                    (TrialPhase)InfiniteDungeonAPI.GetDungeonState(frame),
                    InfiniteDungeonAPI.GetSelectedPlaylistKey(frame).Id.Value,
                    source))
            {
                return false;
            }

            return InfiniteDungeonAPI.GetCurrentMode(frame) == InfiniteDungeonPlaylistType.BossRush;
        }

        private static bool TryGetOrCreateStateReference(
            ViewFrame viewFrame,
            StoryBossMusicTarget target,
            out StateReference state,
            out string source)
        {
            if (StateCache.TryGetValue(target.BossCStrategyGuid, out var cached) &&
                cached is { WasCollected: false })
            {
                state = cached;
                source = StateSourceCache.TryGetValue(target.BossCStrategyGuid, out var cachedSource)
                    ? cachedSource
                    : "cache";
                return true;
            }

            long nowMs = Environment.TickCount64;
            if (!ResolveRetries.CanAttempt(target.BossCStrategyGuid, nowMs))
            {
                state = null;
                source = null;
                return false;
            }

            if (TryResolveFromLoadedStoryAsset(viewFrame, target, out state))
            {
                source = "story-asset";
            }
            else if (TryBuildStateReference(target, out state))
            {
                source = "constructed";
            }
            else
            {
                bool latched = ResolveRetries.RecordFailure(target.BossCStrategyGuid, nowMs, out int failures);
                if (latched)
                {
                    LogWarningOnce(
                        $"latched:{target.BossCStrategyGuid}",
                        $"[boss-music] latching F{target.Floor} {target.BossLabel} music override after {failures}/{ResolveRetries.MaxAttempts} failed attempts until session reset");
                }
                state = null;
                source = null;
                return false;
            }

            ResolveRetries.RecordSuccess(target.BossCStrategyGuid);
            // Keeping the Il2CppObjectBase wrapper strongly referenced in StateCache retains
            // its IL2CPP GC handle so Boehm GC cannot collect the native StateReference.
            StateCache[target.BossCStrategyGuid] = state;
            StateSourceCache[target.BossCStrategyGuid] = source;
            return true;
        }

        private static bool TryResolveFromLoadedStoryAsset(
            ViewFrame viewFrame,
            StoryBossMusicTarget target,
            out StateReference state)
        {
            state = null;
            if (viewFrame is not { WasCollected: false } || target.StoryStrategyGuid <= 0L) return false;

            try
            {
                // triggerLoading=false guarantees we never stall streaming or initiate an async load.
                var lookup = viewFrame.IAssetWrapperResolver_TryFindWrapper((AssetGuid)target.StoryStrategyGuid, false);
                if (lookup is not { WasCollected: false } || lookup.IsInvalidId || lookup.IsLoading) return false;

                var assetBase = lookup.AssetBase;
                if (assetBase is not { WasCollected: false }) return false;

                var strategyAsset = assetBase.TryCast<BossBattleDirectorStrategyDataBaseAsset>();
                var candidate = strategyAsset?.DirectorMusicState;
                if (candidate is not { WasCollected: false }) return false;

                if (!ValidateStateReference(candidate, target, out _, out _)) return false;

                state = candidate;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryBuildStateReference(StoryBossMusicTarget target, out StateReference state)
        {
            state = null;
            try
            {
                var candidate = new StateReference
                {
                    SerializedGuid = new SerializableGuid(target.StateGuidData1, target.StateGuidData2),
                    GroupSerializedGuid = new SerializableGuid(target.GroupGuidData1, target.GroupGuidData2)
                };

                if (!ValidateStateReference(candidate, target, out uint resolvedStateId, out uint resolvedGroupId))
                {
                    LogWarningOnce(
                        $"resolve:{target.BossCStrategyGuid}",
                        $"[boss-music] failed to resolve Wwise state for F{target.Floor} {target.BossLabel} " +
                        $"(got state={resolvedStateId} group={resolvedGroupId}, expected state={target.StateId} group={target.GroupId}); leaving native");
                    return false;
                }

                state = candidate;
                return true;
            }
            catch (Exception ex)
            {
                LogWarningOnce(
                    $"build:{target.BossCStrategyGuid}:{ex.GetType().Name}",
                    $"[boss-music] failed to build StateReference for F{target.Floor} {target.BossLabel} ({ex.GetType().Name}); leaving native");
                return false;
            }
        }

        private static bool ValidateStateReference(
            StateReference candidate,
            StoryBossMusicTarget target,
            out uint resolvedStateId,
            out uint resolvedGroupId)
        {
            // Calling GetId/GetGroupId warms MediaItemReference.m_shortId and MediaEnumReference.m_groupShortId
            // through Moon's native Wwise media table before PlayerMusicManager ever invokes StateReference.SetValue.
            resolvedStateId = candidate.GetId(null);
            resolvedGroupId = candidate.GetGroupId(null);
            return candidate.IsValid() &&
                BossRushMusicPolicy.IsResolvedStateValid(target, resolvedStateId, resolvedGroupId);
        }

        private static void LogOverrideOnce(IntPtr corePtr, StoryBossMusicTarget target, string source)
        {
            if (_lastLoggedCorePtr == corePtr &&
                _lastLoggedStrategyGuid == target.BossCStrategyGuid &&
                _lastLoggedStateId == target.StateId)
            {
                return;
            }

            _lastLoggedCorePtr = corePtr;
            _lastLoggedStrategyGuid = target.BossCStrategyGuid;
            _lastLoggedStateId = target.StateId;
            LogInfo(
                $"[boss-music] override F{target.Floor} {target.BossLabel} " +
                $"strategy={target.BossCStrategyGuid} -> state={target.StateId} group={target.GroupId} source={source}");
        }

        private static void LogInfo(string message)
        {
            var log = _logBuffer;
            if (log != null) log.EnqueueInfo(message);
            else MelonLogger.Msg(message);
        }

        private static void LogWarning(string message)
        {
            var log = _logBuffer;
            if (log != null) log.EnqueueWarning(message);
            else MelonLogger.Warning(message);
        }

        private static void LogWarningOnce(string key, string message)
        {
            if (LoggedWarnings.Add(key)) LogWarning(message);
        }
    }
}
