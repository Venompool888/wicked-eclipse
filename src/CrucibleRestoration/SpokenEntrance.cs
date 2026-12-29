using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Timeline;
using Il2CppMoon.Wwise.MoonWwiseTypes;
using Il2CppQuantum;
using Il2CppQuantum.StreamingGraph;
using UnityEngine;
using PatchOwner = HarmonyLib.Harmony;
using static CrucibleRestoration.QuestGateEvaluator;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private const long ElsaController = 39762266560499725L;

        private static readonly Dictionary<long, LocalizedMessage> _marketMessages =
            new Dictionary<long, LocalizedMessage>();
        private static readonly HashSet<IntPtr> _marketRuntimeMessagePtrs =
            new HashSet<IntPtr>();
        private static readonly SpokenMarketRestoreTracker<SubtitleAnimator, LocalizedMessage, MoonTimeline> _marketRestoreTracker =
            new SpokenMarketRestoreTracker<SubtitleAnimator, LocalizedMessage, MoonTimeline>();
        private static readonly HashSet<long> _marketWarnedActions = new HashSet<long>();
        private static readonly HashSet<long> _marketAppliedActions = new HashSet<long>();

        private static readonly Dictionary<string, LocalizedMessage> _crucibleMessages =
            new Dictionary<string, LocalizedMessage>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<IntPtr> _crucibleRuntimeMessagePtrs =
            new HashSet<IntPtr>();
        private static readonly HashSet<string> _crucibleWarnedIds =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _crucibleAppliedIds =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Presentation-only optional hook for Elsa's 7 marketplace dialogue lines (#52).
        // Failure to preload or patch must never affect core quest or trial hooks.
        private static void InstallMarketDialogueHook(PatchOwner harmony)
        {
            try
            {
                RuntimeHelpers.RunClassConstructor(typeof(TimelineActionView).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(SubtitleAnimator).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(LocalizedMessage).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(MoonTimeline).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(WwiseSoundAnimatorV).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(DialogueLineContext).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(EventReference).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(SerializableGuid).TypeHandle);

                MethodInfo prefixMethod = typeof(EchoTrialHooks).GetMethod(
                    nameof(PrefixMarketDialogueStartView), BindingFlags.NonPublic | BindingFlags.Static);
                if (prefixMethod == null)
                    throw new MissingMethodException(typeof(EchoTrialHooks).FullName, nameof(PrefixMarketDialogueStartView));
                RuntimeHelpers.PrepareMethod(prefixMethod.MethodHandle);

                // Verified unique RVA (0xBF76B8, sharedCount=1) in OpenBeta IL2CPP v39.
                PatchRequired(
                    harmony,
                    typeof(TimelineActionView),
                    "OnStartView",
                    Type.EmptyTypes,
                    typeof(void),
                    prefix: nameof(PrefixMarketDialogueStartView));
            }
            catch (Exception ex)
            {
                _logBuffer.EnqueueWarning(
                    $"[spoken-dialogue] Optional market dialogue hook unavailable ({ex.GetType().Name}); quest and trial hooks remain active.");
            }
        }

        // Client-side presentation only: populates a runtime LocalizedMessage on the
        // TimelineActionView's SubtitleAnimator before playback starts, without touching
        // Quantum Frame state, ActionData GUIDs, or Step010 progression.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PrefixMarketDialogueStartView(TimelineActionView __instance)
        {
            if (!_installed || __instance == null) return;
            var config = _config;
            if (config == null || !config.StoryEntrance || !_sessionTracker.InRealm ||
                _marketDialogueBreaker == null || !_marketDialogueBreaker.CanExecute)
                return;

            try
            {
                long actionGuid = __instance.QuantumAsset?.AssetGuid.Value ?? 0L;
                if (actionGuid == 0L || !SpokenMarketDialogueCatalog.TryGetLine(config, actionGuid, out var spec))
                    return;

                MoonTimeline timeline = __instance.EffectiveTimeline;
                SubtitleAnimator subtitle = ResolveMarketSubtitle(__instance, timeline);
                if (subtitle == null)
                {
                    if (_marketWarnedActions.Add(actionGuid))
                        _logBuffer.EnqueueWarning(
                            $"[spoken-dialogue] action={actionGuid} line={spec.LineName} missing SubtitleAnimator; keeping native view.");
                    return;
                }

                LocalizedMessage runtimeMessage = GetOrCreateMarketMessage(spec);
                if (runtimeMessage == null)
                {
                    if (_marketWarnedActions.Add(actionGuid))
                        _logBuffer.EnqueueWarning(
                            $"[spoken-dialogue] action={actionGuid} line={spec.LineName} failed to create runtime LocalizedMessage.");
                    return;
                }

                _marketRestoreTracker.Track(
                    subtitle.Pointer,
                    subtitle,
                    subtitle.TextMessage,
                    timeline,
                    static s => s != null,
                    IsMarketRuntimeMessage,
                    runtimeMessage);

                subtitle.TextMessage = runtimeMessage;

                if (spec.HasAudioFallback)
                    ClearTimelineWwiseEventCache(timeline);

                if (_marketAppliedActions.Add(actionGuid))
                    _logBuffer.EnqueueInfo(
                        $"[spoken-dialogue] action={actionGuid} line={spec.LineName} mode={(spec.UsesNativeAudio ? "native-audio" : "fallback-audio")} event={spec.ExpectedWwiseEventId}");
            }
            catch (Exception ex)
            {
                RecordHookFailure(_marketDialogueBreaker, ex);
            }
        }

        private static SubtitleAnimator ResolveMarketSubtitle(TimelineActionView view, MoonTimeline timeline)
        {
            if (timeline != null)
            {
                if (timeline.WwiseSoundCount > 0)
                {
                    WwiseSoundAnimatorV sound = timeline.WwiseSoundAt(0);
                    if (sound != null)
                    {
                        SubtitleAnimator bound = DialogueLineContext.FindSubtitleFor(sound);
                        if (bound != null) return bound;
                    }
                }

                int payloadCount = timeline.PayloadCount;
                for (int i = 0; i < payloadCount; i++)
                {
                    SubtitleAnimator payloadSub = timeline.PayloadAt(i).Payload?.TryCast<SubtitleAnimator>();
                    if (payloadSub != null) return payloadSub;
                }
            }

            return view.GetComponentInChildren<SubtitleAnimator>(true);
        }

        private static LocalizedMessage GetOrCreateMarketMessage(SpokenMarketLine spec)
        {
            if (_marketMessages.TryGetValue(spec.ActionGuid, out LocalizedMessage existing) && existing != null)
                return existing;

            LocalizedMessage msg = ScriptableObject.CreateInstance(Il2CppType.Of<LocalizedMessage>())?
                .TryCast<LocalizedMessage>();
            if (msg == null) return null;

            msg.hideFlags = HideFlags.HideAndDontSave;
            msg.name = spec.MessageId;
            msg.Id = spec.MessageId;
            msg.HiddenInThisBuild = false;

            SpokenMarketTexts t = spec.Texts;
            msg.English = t.English;
            msg.French = t.French;
            msg.Italian = t.Italian;
            msg.German = t.German;
            msg.Spanish = t.Spanish;
            msg.BrazilianPortuguese = t.BrazilianPortuguese;
            msg.TraditionalChinese = t.TraditionalChinese;
            msg.SimplifiedChinese = t.SimplifiedChinese;
            msg.Korean = t.Korean;
            msg.Russian = t.Russian;
            msg.Japanese = t.Japanese;
            msg.Polish = t.Polish;
            msg.Turkish = t.Turkish;

            if (spec.TryGetAudioGuidParts(out ulong data1, out ulong data2))
            {
                var evt = new EventReference();
                evt.m_mediaItemGuid = new SerializableGuid(data1, data2);
                evt.m_shortId = 0u;
                msg.AudioEvent = evt;
            }

            _marketMessages[spec.ActionGuid] = msg;
            _marketRuntimeMessagePtrs.Add(msg.Pointer);
            return msg;
        }

        private static void InstallCrucibleDialogueHook(PatchOwner harmony)
        {
            try
            {
                int catalogCount = SpokenCrucibleDialogueCatalog.Count;

                RuntimeHelpers.RunClassConstructor(typeof(SubtitleAnimator).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(LocalizedMessage).TypeHandle);

                MethodInfo prefixMethod = typeof(EchoTrialHooks).GetMethod(
                    nameof(PrefixCrucibleSubtitleStartPlayback), BindingFlags.NonPublic | BindingFlags.Static);
                if (prefixMethod == null)
                    throw new MissingMethodException(typeof(EchoTrialHooks).FullName, nameof(PrefixCrucibleSubtitleStartPlayback));
                RuntimeHelpers.PrepareMethod(prefixMethod.MethodHandle);

                // Verified unique RVA (0x4CC177C, sharedCount=1) in OpenBeta IL2CPP v39.
                PatchRequired(
                    harmony,
                    typeof(SubtitleAnimator),
                    "OnStartPlayback",
                    Type.EmptyTypes,
                    typeof(void),
                    prefix: nameof(PrefixCrucibleSubtitleStartPlayback));

                _logBuffer.EnqueueInfo(
                    $"[spoken-crucible] Optional Crucible subtitle hook installed ({catalogCount} entries).");
            }
            catch (Exception ex)
            {
                _logBuffer.EnqueueWarning(
                    $"[spoken-crucible] Optional Crucible subtitle hook unavailable ({ex.GetType().Name}); quest and trial hooks remain active.");
            }
        }

        // Client-side presentation only: restores stripped OpenBeta hex-ID Crucible /
        // Spoken-and-Unspoken / cinematic subtitles before display without touching Quantum
        // simulation state or WwiseSoundAnimatorV event caches. Keeps orig.Id for nrfw_zh coexistence.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PrefixCrucibleSubtitleStartPlayback(SubtitleAnimator __instance)
        {
            if (!_installed || __instance == null) return;
            var config = _config;
            if (config == null || !config.StoryEntrance || !_sessionTracker.InRealm ||
                _marketDialogueBreaker == null || !_marketDialogueBreaker.CanExecute)
                return;

            try
            {
                LocalizedMessage orig = __instance.TextMessage;
                if (orig == null || IsAnyRuntimeDialogueMessage(orig))
                    return;

                string origId = orig.Id;
                if (!SpokenCrucibleDialogueCatalog.ShouldRestoreOriginal(
                        origId,
                        !string.IsNullOrEmpty(orig.English),
                        !string.IsNullOrEmpty(orig.SimplifiedChinese),
                        config.StoryEntrance))
                    return;

                if (!SpokenCrucibleDialogueCatalog.TryGetLine(origId, out var spec))
                    return;

                LocalizedMessage runtimeMessage = GetOrCreateCrucibleMessage(spec, orig);
                if (runtimeMessage == null)
                {
                    if (_crucibleWarnedIds.Add(spec.Id))
                        _logBuffer.EnqueueWarning(
                            $"[spoken-crucible] id={spec.Id} group={spec.Group} failed to create runtime LocalizedMessage.");
                    return;
                }

                _marketRestoreTracker.Track(
                    __instance.Pointer,
                    __instance,
                    orig,
                    null,
                    static s => s != null,
                    IsAnyRuntimeDialogueMessage,
                    runtimeMessage);

                __instance.TextMessage = runtimeMessage;

                if (_crucibleAppliedIds.Add(spec.Id))
                    _logBuffer.EnqueueInfo(
                        $"[spoken-crucible] id={spec.Id} group={spec.Group} locales={spec.Texts.PopulatedLocaleCount}");
            }
            catch (Exception ex)
            {
                RecordHookFailure(_marketDialogueBreaker, ex);
            }
        }

        private static LocalizedMessage GetOrCreateCrucibleMessage(SpokenCrucibleLine spec, LocalizedMessage orig)
        {
            if (_crucibleMessages.TryGetValue(spec.Id, out LocalizedMessage existing) && existing != null)
            {
                EventReference origAudioExisting = orig.AudioEvent;
                EventReference currentAudio = existing.AudioEvent;
                if (origAudioExisting == null)
                {
                    if (currentAudio != null)
                        existing.AudioEvent = null;
                }
                else if (currentAudio == null || currentAudio.Pointer != origAudioExisting.Pointer)
                {
                    existing.AudioEvent = origAudioExisting;
                }
                return existing;
            }

            LocalizedMessage msg = ScriptableObject.CreateInstance(Il2CppType.Of<LocalizedMessage>())?
                .TryCast<LocalizedMessage>();
            if (msg == null) return null;

            msg.hideFlags = HideFlags.HideAndDontSave;
            msg.name = $"CrucibleRestoration.Crucible.{spec.Id}";
            // Preserve the original 32-char lowercase hex ID so nrfw_zh matches byId in zh_cn/zh_tw.
            msg.Id = spec.Id;
            msg.HiddenInThisBuild = false;

            SpokenMarketTexts t = spec.Texts;
            msg.English = SpokenCrucibleDialogueCatalog.MergeLocale(orig.English, t.English);
            msg.French = SpokenCrucibleDialogueCatalog.MergeLocale(orig.French, t.French);
            msg.Italian = SpokenCrucibleDialogueCatalog.MergeLocale(orig.Italian, t.Italian);
            msg.German = SpokenCrucibleDialogueCatalog.MergeLocale(orig.German, t.German);
            msg.Spanish = SpokenCrucibleDialogueCatalog.MergeLocale(orig.Spanish, t.Spanish);
            msg.BrazilianPortuguese = SpokenCrucibleDialogueCatalog.MergeLocale(orig.BrazilianPortuguese, t.BrazilianPortuguese);
            msg.TraditionalChinese = SpokenCrucibleDialogueCatalog.MergeLocale(orig.TraditionalChinese, t.TraditionalChinese);
            msg.SimplifiedChinese = SpokenCrucibleDialogueCatalog.MergeLocale(orig.SimplifiedChinese, t.SimplifiedChinese);
            msg.Korean = SpokenCrucibleDialogueCatalog.MergeLocale(orig.Korean, t.Korean);
            msg.Russian = SpokenCrucibleDialogueCatalog.MergeLocale(orig.Russian, t.Russian);
            msg.Japanese = SpokenCrucibleDialogueCatalog.MergeLocale(orig.Japanese, t.Japanese);
            msg.Polish = SpokenCrucibleDialogueCatalog.MergeLocale(orig.Polish, t.Polish);
            msg.Turkish = SpokenCrucibleDialogueCatalog.MergeLocale(orig.Turkish, t.Turkish);

            EventReference origAudio = orig.AudioEvent;
            if (origAudio != null)
                msg.AudioEvent = origAudio;

            _crucibleMessages[spec.Id] = msg;
            _crucibleRuntimeMessagePtrs.Add(msg.Pointer);
            return msg;
        }

        private static bool IsMarketRuntimeMessage(LocalizedMessage msg) =>
            msg != null && _marketRuntimeMessagePtrs.Contains(msg.Pointer);

        private static bool IsCrucibleRuntimeMessage(LocalizedMessage msg) =>
            msg != null && _crucibleRuntimeMessagePtrs.Contains(msg.Pointer);

        private static bool IsAnyRuntimeDialogueMessage(LocalizedMessage msg) =>
            IsMarketRuntimeMessage(msg) || IsCrucibleRuntimeMessage(msg);

        private static void ClearTimelineWwiseEventCache(MoonTimeline timeline)
        {
            if (timeline == null) return;
            int count = timeline.WwiseSoundCount;
            for (int i = 0; i < count; i++)
            {
                WwiseSoundAnimatorV sound = timeline.WwiseSoundAt(i);
                if (sound != null)
                {
                    sound.m_effectiveEventResolved = false;
                    sound.m_effectiveEvent = null;
                }
            }
        }

        private static void RestoreAndClearMarketDialogueState()
        {
            try
            {
                foreach (var entry in _marketRestoreTracker.DrainAll())
                {
                    try
                    {
                        if (entry.Subtitle != null)
                        {
                            LocalizedMessage current = entry.Subtitle.TextMessage;
                            if (SpokenMarketRestoreTracker<SubtitleAnimator, LocalizedMessage, MoonTimeline>.ShouldRestore(
                                    entry,
                                    current,
                                    static (cur, installed) => cur.Pointer == installed.Pointer))
                            {
                                entry.Subtitle.TextMessage = entry.OriginalMessage != null ? entry.OriginalMessage : null;
                            }
                        }
                        if (entry.Timeline != null)
                            ClearTimelineWwiseEventCache(entry.Timeline);
                    }
                    catch
                    {
                        // Best-effort per-entry restore during scene exit or application quit.
                    }
                }

                foreach (LocalizedMessage msg in _marketMessages.Values)
                {
                    try
                    {
                        if (msg != null) UnityEngine.Object.Destroy(msg);
                    }
                    catch
                    {
                        // Ignore teardown errors during quit.
                    }
                }

                foreach (LocalizedMessage msg in _crucibleMessages.Values)
                {
                    try
                    {
                        if (msg != null) UnityEngine.Object.Destroy(msg);
                    }
                    catch
                    {
                        // Ignore teardown errors during quit.
                    }
                }
            }
            finally
            {
                _marketMessages.Clear();
                _marketRuntimeMessagePtrs.Clear();
                _marketWarnedActions.Clear();
                _marketAppliedActions.Clear();
                _crucibleMessages.Clear();
                _crucibleRuntimeMessagePtrs.Clear();
                _crucibleWarnedIds.Clear();
                _crucibleAppliedIds.Clear();
                _marketDialogueBreaker?.Reset();
            }
        }

        private static void InstallElsaProximityHooks(PatchOwner harmony)
        {
            if (sizeof(EntityRef) != 8 ||
                !MatchesUnboxedField<InteractableComponent>(
                    nameof(InteractableComponent.InteractionStarterRef), 0))
            {
                throw new InvalidOperationException("Incompatible OpenBeta InteractableComponent layout.");
            }

            // Verified unique RVAs in OpenBeta (sharedCount=1):
            // DisableDespawnDueToProximityWithAnyHero (0x38B8388), DisableSpawnDueToProximityWithAnyHero (0x14AB9B0).
            PatchRequired(
                harmony,
                typeof(NpcSpawnerData),
                "DisableDespawnDueToProximityWithAnyHero",
                new[] { typeof(Frame), typeof(NpcInstanceData), typeof(EntityRef) },
                typeof(bool),
                prefix: nameof(PrefixDisableElsaDespawnProximity));

            PatchRequired(
                harmony,
                typeof(NpcSpawnerData),
                "DisableSpawnDueToProximityWithAnyHero",
                new[] { typeof(Frame), typeof(NpcInstanceData), typeof(EntityRef) },
                typeof(bool),
                prefix: nameof(PrefixDisableElsaSpawnProximity));
        }

        private enum ElsaInteractionState
        {
            NotInteracting = 0,
            Interacting = 1,
            ReadFailed = 2,
        }

        // After FirstFooting, patrolling Elsa (155992186) stays spawned near the Whisper
        // and blocks market Elsa (2103180064) via OnlySpawnIfAllTargetsAreUnspawned.
        // Bypass only the proximity prevention check for the two earlier Sacrament Elsa
        // instances while Sacrament is complete and Step010 is still open, preserving
        // active dialogue interactions so a player mid-conversation is never interrupted.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixDisableElsaDespawnProximity(
            Frame __0, NpcInstanceData __1, EntityRef __2, ref bool __result)
        {
            if (!_installed || _elsaProximityBreaker == null || __0 == null || __1 == null) return true;
            long npcGuid;
            long step010;
            EntityRef npcEntity;
            try
            {
                npcGuid = __1.Guid;
                if (npcGuid != ElsaPatrol && npcGuid != ElsaAtWhisper) return true;
                if (__1.NpcData.Id.Value != ElsaSacrament) return true;

                var policy = Resolve(__0);
                bool storyAllowed = policy.CanApplyCore(_elsaProximityBreaker.CanExecute) &&
                                    policy.Config.StoryEntrance;
                if (!storyAllowed) return true;

                bool registered = QuestAPI.TryResolveRuntimeQuest(
                    __0, new AssetRefGameQuestData { Id = (AssetGuid)AllRoadsLead }) != null;
                bool sacramentComplete = QuestAPI.IsQuestComplete(
                    __0, new AssetRefGameQuestData { Id = (AssetGuid)Sacrament });
                step010 = SpokenStep(__0, Step010TalkWithElsaAtMarket);
                if (!IsElsaMarketProximityWindow(storyAllowed, registered, sacramentComplete, step010))
                    return true;

                ElsaInteractionState interaction = CheckElsaInteraction(__0, __2, out npcEntity);
                bool blockDespawn = interaction != ElsaInteractionState.NotInteracting;
                if (!ShouldBypassElsaDespawnProximity(
                        npcGuid, __1.NpcData.Id.Value, storyAllowed, registered, sacramentComplete, step010, blockDespawn))
                {
                    if (__0.IsVerified && blockDespawn)
                    {
                        try
                        {
                            if (_sessionTracker.TryReportElsaProximity(npcGuid, bypassed: false, (int)interaction))
                            {
                                string reason = interaction == ElsaInteractionState.Interacting ? "interacting" : "read-failed";
                                _logBuffer.EnqueueInfo(
                                    $"[spoken-elsa] frame={__0.Number} npc={npcGuid} despawn-proximity=kept reason={reason} spawner={__2.Index} step010={step010}");
                            }
                        }
                        catch
                        {
                            // Diagnostic logging must never affect simulation control flow or trip breakers.
                        }
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                RecordHookFailure(_elsaProximityBreaker, ex);
                return true;
            }

            __result = false;
            if (__0.IsVerified)
            {
                try
                {
                    if (_sessionTracker.TryReportElsaProximity(npcGuid, bypassed: true, (int)ElsaInteractionState.NotInteracting))
                    {
                        _logBuffer.EnqueueInfo(
                            $"[spoken-elsa] frame={__0.Number} npc={npcGuid} despawn-proximity=bypassed spawner={__2.Index} entity={npcEntity.Index} step010={step010}");
                    }
                }
                catch
                {
                    // Never alter an already-decided simulation override on diagnostic failure.
                }
            }
            return false;
        }

        // Once patrolling Elsa despawns, allow market Elsa (2103180064) to spawn
        // immediately even if a hero is standing near the Sacrament market/whisper
        // after InitCullProtectionActive was cleared on an earlier frame.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixDisableElsaSpawnProximity(
            Frame __0, NpcInstanceData __1, EntityRef __2, ref bool __result)
        {
            if (!_installed || _elsaProximityBreaker == null || __0 == null || __1 == null) return true;
            long npcGuid;
            long step010;
            try
            {
                npcGuid = __1.Guid;
                if (npcGuid != ElsaMarket) return true;
                if (__1.NpcData.Id.Value != ElsaSacrament) return true;

                var policy = Resolve(__0);
                bool storyAllowed = policy.CanApplyCore(_elsaProximityBreaker.CanExecute) &&
                                    policy.Config.StoryEntrance;
                if (!storyAllowed) return true;

                bool registered = QuestAPI.TryResolveRuntimeQuest(
                    __0, new AssetRefGameQuestData { Id = (AssetGuid)AllRoadsLead }) != null;
                bool sacramentComplete = QuestAPI.IsQuestComplete(
                    __0, new AssetRefGameQuestData { Id = (AssetGuid)Sacrament });
                step010 = SpokenStep(__0, Step010TalkWithElsaAtMarket);

                bool whisperPresentOrUncertain = IsWhisperElsaSpawnedOrUncertain(__0, out string whisperReason);
                if (!ShouldBypassElsaSpawnProximity(
                        npcGuid, __1.NpcData.Id.Value, storyAllowed, registered, sacramentComplete, step010,
                        whisperPresentOrUncertain))
                {
                    if (__0.IsVerified && whisperPresentOrUncertain)
                    {
                        try
                        {
                            if (_sessionTracker.TryReportElsaProximity(npcGuid, bypassed: false, (int)ElsaInteractionState.Interacting))
                            {
                                _logBuffer.EnqueueInfo(
                                    $"[spoken-elsa] frame={__0.Number} npc={npcGuid} spawn-proximity=deferred reason={whisperReason} spawner={__2.Index} step010={step010}");
                            }
                        }
                        catch
                        {
                            // Diagnostic logging must never affect simulation control flow or trip breakers.
                        }
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                RecordHookFailure(_elsaProximityBreaker, ex);
                return true;
            }

            __result = false;
            if (__0.IsVerified)
            {
                try
                {
                    if (_sessionTracker.TryReportElsaProximity(npcGuid, bypassed: true, (int)ElsaInteractionState.NotInteracting))
                    {
                        _logBuffer.EnqueueInfo(
                            $"[spoken-elsa] frame={__0.Number} npc={npcGuid} spawn-proximity=bypassed spawner={__2.Index} step010={step010}");
                    }
                }
                catch
                {
                    // Never alter an already-decided simulation override on diagnostic failure.
                }
            }
            return false;
        }

        private static bool IsWhisperElsaSpawnedOrUncertain(Frame frame, out string reason)
        {
            try
            {
                EntityRef whisper = frame.GetNpcEntity(new PureId(unchecked((int)ElsaAtWhisper)));
                if (!whisper.IsValid || !frame.Exists(whisper))
                {
                    reason = string.Empty;
                    return false;
                }

                ElsaInteractionState state = CheckElsaEntityInteraction(frame, whisper);
                reason = state switch
                {
                    ElsaInteractionState.Interacting => "whisper-interacting",
                    ElsaInteractionState.ReadFailed => "whisper-uncertain",
                    _ => "whisper-spawned",
                };
                return true;
            }
            catch
            {
                reason = "whisper-read-failed";
                return true;
            }
        }

        private static ElsaInteractionState CheckElsaInteraction(Frame frame, EntityRef spawner, out EntityRef npcEntity)
        {
            npcEntity = EntityRef.None;
            if (!spawner.IsValid) return ElsaInteractionState.ReadFailed;
            npcEntity = NpcSpawnerData.GetSpawnedEntityInstanceRef(frame, spawner);
            if (!npcEntity.IsValid || !frame.Exists(npcEntity)) return ElsaInteractionState.NotInteracting;
            return CheckElsaEntityInteraction(frame, npcEntity);
        }

        private static ElsaInteractionState CheckElsaEntityInteraction(Frame frame, EntityRef npcEntity)
        {
            int index = ResolveComponentIndex<InteractableComponent>(ref _interactableComponentIndex);
            if (index < 0 || !ComponentSizeMatches(Il2CppClassPointerStore<InteractableComponent>.NativeClassPtr, sizeof(InteractableComponent)))
                return ElsaInteractionState.ReadFailed;

            ulong* blocks = stackalloc ulong[8];
            if (!TryGetComponentSetBlocks(frame, npcEntity, blocks))
                return ElsaInteractionState.ReadFailed;
            // Missing InteractableComponent on a live Elsa entity is treated as uncertain (fail safe).
            if (!IsComponentBitSet(blocks, index))
                return ElsaInteractionState.ReadFailed;

            var interactable = (InteractableComponent*)frame.GetPointer(npcEntity, index, EcsAccess.Read);
            if (interactable == null) return ElsaInteractionState.ReadFailed;
            return interactable->InteractionStarterRef.IsValid
                ? ElsaInteractionState.Interacting
                : ElsaInteractionState.NotInteracting;
        }

        // All Roads Lead is stripped in the beta. Its conditions also appear on
        // unrelated characters throughout Sacrament. Match only Elsa's own conditions
        // (StoryEntrance) and stonemasonsShop's before/afterARL ambience states
        // (UnlockAtriumAccess), never the missing quest alone.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixElsaPrerequisite(QuantumConditionQuestState __instance, Frame __0, ref bool __result)
        {
            if (!_installed || _conditionBreaker == null || __instance == null || __0 == null) return true;
            try
            {
                var quest = __instance.Step;
                if (quest.Id.Value != AllRoadsLead || __instance.State != QuantumConditionQuestState.QuestState.Completed)
                    return true;
                var policy = Resolve(__0);
                bool bootstrapOnly = false;
                if (!policy.Allowed &&
                    policy.Reason == "waiting-for-session" &&
                    __0.ActivePlayerCount == 0 &&
                    __0.PlayerConnectedCount == 0)
                {
                    var bootstrap = SessionSafetyGate.ResolveStoryBootstrapFrame(__0, _config);
                    if (bootstrap.CanApplyCore(_conditionBreaker.CanExecute))
                    {
                        policy = bootstrap;
                        bootstrapOnly = true;
                    }
                }
                if (!policy.CanApplyCore(_conditionBreaker.CanExecute)) return true;

                bool registered = QuestAPI.TryResolveRuntimeQuest(__0, quest) != null;
                if (registered) return true;

                if (policy.Config.StoryEntrance)
                {
                    bool sacramentComplete = QuestAPI.IsQuestComplete(__0,
                        new AssetRefGameQuestData { Id = (AssetGuid)Sacrament });
                    long matchedNpcGuid = 0L;
                    bool isElsa = sacramentComplete &&
                        (bootstrapOnly
                            ? TryMatchElsaSpawn(__0, __instance, out matchedNpcGuid)
                            : IsElsaCondition(__0, __instance, out matchedNpcGuid));
                    var elsaDecision = EvaluateElsaPrerequisite(quest.Id.Value, (int)__instance.State, __instance.Invert,
                        isElsa, registered, sacramentComplete);
                    if (elsaDecision.ShouldOverride)
                    {
                        __result = elsaDecision.ResultValue;
                        try
                        {
                            if (bootstrapOnly && __0.IsVerified && matchedNpcGuid != 0L &&
                                _sessionTracker.TryReportElsaBootstrap(matchedNpcGuid, __result))
                            {
                                _logBuffer.EnqueueInfo(
                                    $"[spoken-elsa] frame={__0.Number} bootstrap-override npc={matchedNpcGuid} passed={__result} coop={policy.IsCoop}");
                            }
                            else if (policy.Config.DiagnosticLogging)
                            {
                                LogDiagnosticRateLimited(policy.Config, $"[spoken] Elsa prerequisite frame={__0.Number} passed={__result}");
                            }
                        }
                        catch
                        {
                            // Never alter an already-decided simulation override on diagnostic failure.
                        }
                        return false;
                    }
                }

                if (bootstrapOnly) return true;

                if (policy.Config.UnlockAtriumAccess && IsMasonryFloorCondition(__0, __instance))
                {
                    var progress = policy.Config.StoryEntrance ? ReadSpokenEntrance(__0, report: __0.IsVerified) : default;
                    var floorDecision = EvaluateMasonryFloorPrerequisite(
                        quest.Id.Value,
                        (int)__instance.State,
                        __instance.Invert,
                        isMasonryFloorCondition: true,
                        registered,
                        policy.Config,
                        policy.Allowed,
                        progress);
                    if (floorDecision.ShouldOverride)
                    {
                        __result = floorDecision.ResultValue;
                        try
                        {
                            if (policy.Config.DiagnosticLogging)
                                LogDiagnosticRateLimited(policy.Config, $"[atrium-floor] ambience prerequisite frame={__0.Number} passed={__result}");
                        }
                        catch
                        {
                            // Never alter an already-decided simulation override on diagnostic failure.
                        }
                        return false;
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                RecordHookFailure(_conditionBreaker, ex);
                return true;
            }
        }

        private static bool IsMasonryFloorCondition(Frame frame, QuantumConditionQuestState condition)
        {
            var manager = frame.Context?.ResourceManager;
            if (manager == null) return false;
            return MatchesAmbienceCondition(manager, EchoTrialPolicy.GlobalCrucibleBeforeAllRoadsLeadGuid, condition) ||
                   MatchesAmbienceCondition(manager, EchoTrialPolicy.GlobalCrucibleAfterAllRoadsLeadGuid, condition);
        }

        private static bool MatchesAmbienceCondition(IResourceManager manager, long ambienceGuid, QuantumConditionQuestState condition)
        {
            var ambience = manager.GetAsset((AssetGuid)ambienceGuid)?.TryCast<AmbienceStateDefinitionData>();
            return ContainsCondition(ambience?.Conditions, condition);
        }

        private static bool TryMatchElsaSpawn(Frame frame, QuantumConditionQuestState condition, out long matchedNpcGuid)
        {
            matchedNpcGuid = 0L;
            var storage = frame.InstanceDataStorage;
            if (condition.Invert || storage?.m_storageNpcInstanceData?.m_lookup == null)
                return false;
            if (MatchesElsaSpawn(storage, ElsaMarket, condition)) { matchedNpcGuid = ElsaMarket; return true; }
            if (MatchesElsaSpawn(storage, ElsaAtWhisper, condition)) { matchedNpcGuid = ElsaAtWhisper; return true; }
            if (MatchesElsaSpawn(storage, ElsaPatrol, condition)) { matchedNpcGuid = ElsaPatrol; return true; }
            return false;
        }

        private static bool IsElsaCondition(Frame frame, QuantumConditionQuestState condition, out long matchedNpcGuid)
        {
            if (TryMatchElsaSpawn(frame, condition, out matchedNpcGuid))
                return true;

            var controller = frame.Context.ResourceManager?.GetAsset((AssetGuid)ElsaController)?
                .TryCast<NpcDialogInteractionControllerData>();
            var branches = controller?.InteractionBranches;
            if (branches == null) return false;
            for (int i = 0; i < branches.Length; i++)
                if (ContainsCondition(branches[i]?.Conditions, condition)) return true;
            return false;
        }

        private static bool MatchesElsaSpawn(InstanceDataStorageSystem storage, long id, QuantumConditionQuestState condition)
        {
            if (!storage.TryResolveNpcInstance(new NpcInstanceDataId { InternalId = id }, out var reference))
                return false;
            var npc = storage.Get(reference);
            if (npc == null || npc.Guid != id || npc.NpcData.Id.Value != ElsaSacrament) return false;
            // Hide the earlier two appearances when the market appearance becomes eligible.
            return ContainsCondition(id == ElsaMarket ? npc.RequiredSpawnConditions : npc.DisableConditions, condition);
        }

        private static bool ContainsCondition(ConditionCollection collection, QuantumConditionQuestState condition)
        {
            var quests = collection?.Quests;
            if (quests == null) return false;
            for (int i = 0; i < quests.Length; i++)
                if (quests[i]?.Pointer == condition.Pointer) return true;
            return false;
        }

        // SetDesiredActivityState updates the request, not the interactives already
        // integrated beside Montain. Only refresh the old notice on this leaf.
        private static void CheckMasonryEntrance(Frame frame, RuntimeStreamingNode node, StreamingPayloadValue desired)
        {
            if (!frame.IsVerified || desired.HasMask != 1 || desired.Mask == 0 ||
                node.Id.Value != EchoTrialPolicy.DanosProjectOrumMasonryNodeGuid ||
                node.Kind != StreamingNodeKind.Bucket || node.Children is { Length: > 0 }) return;

            if (!StreamingPayloadBridge.TryReadNodeState(frame, node, out var state)) return;
            var snapshot = new MasonrySnapshot(
                state.IntegratedNuggetGuid,
                state.IsActiveAndStable,
                state.IsBusy,
                state.IntegratedNuggetGuid == EchoTrialPolicy.OrumMasonryNoticeNuggetGuid &&
                StreamingPayloadBridge.HasOtherEntranceRequest(frame, node));

            if (_sessionTracker.TryReportMasonry(snapshot))
                _logBuffer.EnqueueInfo($"[atrium] frame={frame.Number} loaded={snapshot.Loaded} " +
                    $"stable={snapshot.Stable} busy={snapshot.Busy} conflict={snapshot.Conflict} " +
                    $"refresh={snapshot.ShouldRefresh(desired.NuggetGuid)}");
            if (snapshot.ShouldRefresh(desired.NuggetGuid))
                IntegrationAPI.ForceReIntegrateNodeRecursively(frame, node);
        }

        // OpenBeta gates stonemasonsShop/{default, floorDestroyed} on the stripped
        // All Roads Lead quest. Enforce DesiredAmbienceState=floorDestroyed on verified
        // frames and force-reintegrate if an existing save is stuck on the intact floor.
        private static void EnsureMasonryFloorFissure(Frame frame)
        {
            if (!frame.IsVerified) return;

            var shopNodeGuid = (AssetGuid)EchoTrialPolicy.StonemasonsShopNodeGuid;
            var floorDestroyedGuid = (AssetGuid)EchoTrialPolicy.StonemasonsShopFloorDestroyedNuggetGuid;
            var shopNode = StreamingAPI.FindStreamingNode(frame, shopNodeGuid);
            if (shopNode == null || shopNode.Id.Value != shopNodeGuid.Value ||
                shopNode.Kind != StreamingNodeKind.Bucket || shopNode.Children is { Length: > 0 })
                return;

            if (!StreamingPayloadBridge.TryGetDesiredAmbienceState(frame, shopNode, out var desiredFloor) ||
                desiredFloor.NuggetGuid != floorDestroyedGuid.Value ||
                desiredFloor.HasMask != 1 || desiredFloor.Mask == 0)
            {
                if (StreamingAPI.GetContentCollectionForStreamingNode(frame, shopNodeGuid) == null) return;
                if (!StreamingPayloadBridge.TryGetContentMask(frame, shopNodeGuid, floorDestroyedGuid, out ulong floorMask) || floorMask == 0)
                    return;

                StreamingPayloadBridge.SetDesiredAmbienceState(frame, shopNode, floorDestroyedGuid.Value, floorMask);
                if (!StreamingPayloadBridge.TryGetDesiredAmbienceState(frame, shopNode, out desiredFloor) ||
                    desiredFloor.NuggetGuid != floorDestroyedGuid.Value ||
                    desiredFloor.HasMask != 1 || desiredFloor.Mask != floorMask)
                    throw new InvalidOperationException("Masonry interior floor ambience request was not retained.");
            }

            if (desiredFloor.HasMask != 1 || desiredFloor.Mask == 0) return;
            if (!StreamingPayloadBridge.TryReadNodeState(frame, shopNode, out var floorState)) return;

            bool conflict = floorState.IntegratedNuggetGuid == EchoTrialPolicy.StonemasonsShopDefaultNuggetGuid &&
                            StreamingPayloadBridge.HasOtherAmbienceOverride(frame, shopNode);
            var snapshot = new MasonryFloorSnapshot(
                floorState.IntegratedNuggetGuid,
                floorState.IsActiveAndStable,
                floorState.IsBusy,
                conflict);

            bool refresh = snapshot.ShouldRefresh(desiredFloor.NuggetGuid);
            if (_sessionTracker.TryReportMasonryFloor(snapshot))
                _logBuffer.EnqueueInfo(
                    $"[atrium-floor] frame={frame.Number} loaded={snapshot.Loaded} " +
                    $"stable={snapshot.Stable} busy={snapshot.Busy} conflict={snapshot.Conflict} " +
                    $"refresh={refresh}");
            if (refresh)
                IntegrationAPI.ForceReIntegrateNodeRecursively(frame, shopNode);
        }

        // Read the original step state, not either of the patched completion queries.
        private static long SpokenStep(Frame frame, long guid) =>
            QuestAPI.GetStepState(frame, new AssetRefGameQuestStepData { Id = (AssetGuid)guid });

        private static bool AtriumIntroComplete(Frame frame, EchoTrialConfig cfg, long step) =>
            cfg.StoryEntrance && IsConfiguredUnlock(step, cfg) &&
            SpokenStep(frame, Step055TalkWithElsaInAtrium) == QuestStepStateCompleted;

        private static SpokenEntranceProgress ReadSpokenEntrance(Frame frame, bool report = true)
        {
            // Montain's first conversation sets this event. The default storefront
            // contains the notice, and only the level 1 payload has the teleport.
            long step010 = SpokenStep(frame, Step010TalkWithElsaAtMarket);
            bool met = step010 == QuestStepStateCompleted;
            long guard = LegacyQuestAPI.GetWorldEventFlagState(frame,
                new AssetRefWorldEventData { Id = (AssetGuid)GuardMontainInteraction });
            // Existing shortcut worlds may have reached the antechamber before
            // step 010 existed for the player. Never require another guard encounter.
            // The door can already be open before the altar unlock. Keep these
            // steps distinct so completing the conversation also produces a log.
            long bloodDoor = SpokenStep(frame, Step040MakeBloodOffering);
            long whisper = SpokenStep(frame, Step050AwakenTheCrypt);
            long atriumElsa = SpokenStep(frame, Step055TalkWithElsaInAtrium);
            bool reached = bloodDoor > 0 || whisper > 0 || atriumElsa > 0 ||
                           SpokenStep(frame, Step020MeetElsaInAntechamber) == QuestStepStateCompleted ||
                           SpokenStep(frame, Step030TalkToElsaInAntechamber) > 0;
            long elsa = reached ? 0 : LegacyQuestAPI.GetWorldEventFlagState(frame,
                new AssetRefWorldEventData { Id = (AssetGuid)ElsaCrucibleDialog });
            bool sacramentComplete = false;
            bool firstFootingComplete = false;
            if (report)
            {
                try
                {
                    sacramentComplete = QuestAPI.IsQuestComplete(frame,
                        new AssetRefGameQuestData { Id = (AssetGuid)Sacrament });
                    firstFootingComplete = QuestAPI.IsQuestComplete(frame,
                        new AssetRefGameQuestData { Id = (AssetGuid)FirstFooting });
                }
                catch
                {
                    // Diagnostic quest reads must never disrupt entrance progression.
                }
            }
            var progress = SpokenEntranceProgress.FromEvents(
                met, guard, reached, elsa, bloodDoor, whisper, atriumElsa,
                step010, sacramentComplete, firstFootingComplete);
            if (report && _sessionTracker.TryReportSpokenEntrance(progress))
                _logBuffer.EnqueueInfo(
                    $"[spoken] frame={frame.Number} market={met} guard={progress.GuardAdmitted} " +
                    $"chamber={progress.ReachedChamber} door={progress.CanEnter} " +
                    $"step040={bloodDoor} step050={whisper} step055={atriumElsa} introComplete={progress.IntroComplete} " +
                    $"step010={step010} sacrament={sacramentComplete} firstFooting={firstFootingComplete}");
            return progress;
        }
    }
}
