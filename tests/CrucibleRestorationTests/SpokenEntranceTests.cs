using CrucibleRestoration;
using CrucibleRestoration.Diagnostics;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class SpokenEntranceTests
    {
        private static EchoTrialConfig Story => new EchoTrialConfig
        {
            AllowMultiplayer = true, UnlockTrial2 = true
        }.Normalize();

        [Fact]
        public void FirstVisitKeepsTheClosedStorefrontOnlyInStoryMode()
        {
            var def = EchoTrialConfig.CreateDefault();
            Assert.True(def.RestoreSpokenAndUnspoken);
            Assert.True(def.StoryEntrance);
            Assert.False(typeof(EchoTrialConfig).GetProperty(nameof(EchoTrialConfig.RestoreSpokenAndUnspoken))!.CanWrite);
            Assert.False(EchoTrialPolicy.ShouldUnlockAtriumAccess(def, true));
            Assert.False(EchoTrialPolicy.ShouldUnlockAtriumAccess(Story, true));
            Assert.False(EchoTrialPolicy.ShouldUnlockAtriumAccess(Story.Cooperative, true));
        }

        [Theory]
        [InlineData(false, true, false, false)]
        [InlineData(true, false, false, false)]
        [InlineData(true, true, false, true)]
        [InlineData(false, false, true, true)]
        [InlineData(true, false, true, true)]
        public void GuardRequiresMarketConversationButNeverRelocksAVisitedChamber(
            bool market, bool guard, bool reached, bool open)
        {
            var progress = new SpokenEntranceProgress(market, guard, reached);
            var disabled = new EchoTrialConfig { UnlockAtriumAccess = false };
            Assert.True(disabled.RestoreSpokenAndUnspoken);
            Assert.False(disabled.StoryEntrance);
            Assert.False(EchoTrialPolicy.ShouldUnlockAtriumAccess(disabled, true, progress));
            foreach (var cfg in new[] { Story, Story.Cooperative })
            {
                Assert.Equal(open, EchoTrialPolicy.ShouldUnlockAtriumAccess(cfg, true, progress));
                Assert.False(EchoTrialPolicy.ShouldUnlockAtriumAccess(cfg, false, progress));
                Assert.False(EchoTrialPolicy.ShouldUnlockAtriumAccess(cfg, true, default));
            }
        }

        [Theory]
        [InlineData(0, 0, false)]
        [InlineData(-1, 0, true)]
        [InlineData(1, 0, true)]
        [InlineData(0, 64, false)]
        [InlineData(0, 256, true)]
        [InlineData(0, 320, true)]
        public void NativeGuardFlagsAndOnlyTheDialogueThatRetiresHimPermitEntry(
            long guardFlags, long elsaFlags, bool open)
        {
            var progress = SpokenEntranceProgress.FromEvents(true, guardFlags, false, elsaFlags);
            Assert.Equal(open, EchoTrialPolicy.ShouldUnlockAtriumAccess(Story, true, progress));
        }

        [Fact]
        public void ProgressLogsChangeOncePerTransitionAndResetOnRealmExit()
        {
            var tracker = new SessionLifecycleTracker();
            tracker.EnterRealm();
            var admitted = new SpokenEntranceProgress(true, true, false);
            Assert.True(tracker.TryReportSpokenEntrance(default));
            Assert.True(tracker.TryReportSpokenEntrance(admitted));
            Assert.False(tracker.TryReportSpokenEntrance(admitted));
            tracker.ExitToMenu();
            tracker.EnterRealm();
            Assert.True(tracker.TryReportSpokenEntrance(admitted));
        }

        [Fact]
        public void ReachedChamberStillReportsBloodDoorWhisperAndFinalConversationChanges()
        {
            var tracker = new SessionLifecycleTracker();
            tracker.EnterRealm();
            var chamber = new SpokenEntranceProgress(false, false, true);
            Assert.True(tracker.TryReportSpokenEntrance(chamber));
            foreach (var (blood, whisper, elsa) in new[] { (1, 0, 0), (2, 1, 0), (2, 2, 1), (2, 2, 2) })
            {
                var progress = SpokenEntranceProgress.FromEvents(false, 0, false, 0, blood, whisper, elsa);
                Assert.True(progress.CanEnter);
                Assert.True(tracker.TryReportSpokenEntrance(progress));
                Assert.False(tracker.TryReportSpokenEntrance(progress));
                foreach (var step in new[] { QuestGateEvaluator.Step011Unlock1stTrial, QuestGateEvaluator.Step012Unlock2ndTrial })
                    Assert.Equal(elsa == 2, QuestGateEvaluator.IsCompletedStepEnabled(step, Story.Cooperative, progress.IntroComplete));
            }
        }

        [Theory]
        [InlineData(3131458977587129349L, 2, true, false, true, true)]
        [InlineData(3131458977587129349L, 2, false, false, true, false)]
        [InlineData(3131458977587129349L, 2, true, true, true, false)]
        [InlineData(3131458977587129349L, 2, true, false, false, false)]
        [InlineData(3131458977587129349L, 1, true, false, true, false)]
        [InlineData(2344511009826408226L, 2, true, false, true, false)]
        public void OnlyElsasMissingEndgameCheckChangesAfterSacrament(
            long quest, int state, bool elsa, bool registered, bool sacrament, bool replace)
        {
            foreach (bool invert in new[] { false, true })
            {
                var decision = QuestGateEvaluator.EvaluateElsaPrerequisite(quest, state, invert, elsa, registered, sacrament);
                Assert.Equal(replace, decision.ShouldOverride);
                if (replace) Assert.Equal(!invert, decision.ResultValue);
            }
        }

        [Fact]
        public void StoryLeavesTheBloodDoorToTheActualConversationEvenWithShortcutDefaults()
        {
            foreach (var cfg in new[] { Story, Story.Cooperative })
            {
                Assert.False(QuestGateEvaluator.EvaluateCondition(
                    2667563965767196101L, 1, false, cfg, true).ShouldOverride);
                Assert.False(QuestGateEvaluator.EvaluateCondition(
                    2667563965767196101L, 1, true, cfg, true).ShouldOverride);
                Assert.False(QuestGateEvaluator.EvaluateCondition(
                    2667563965767196101L, 1, false, cfg, true, introComplete: true).ShouldOverride);
            }
        }

        [Fact]
        public void TrialAndShopChecksCannotSkipTheAtriumIntroduction()
        {
            foreach (var cfg in new[] { Story, Story.Cooperative })
            foreach (long step in new[] { 2251363314814285506L, 346285554720904463L, 4149605938994617421L })
            {
                Assert.False(QuestGateEvaluator.EvaluateCondition(step, 2, false, cfg, true).ShouldOverride);
                Assert.False(QuestGateEvaluator.EvaluateIsQuestStepComplete(step, cfg, true).ShouldOverride);
                Assert.True(QuestGateEvaluator.EvaluateCondition(step, 2, false, cfg, true, introComplete: true).ResultValue);
                Assert.True(QuestGateEvaluator.EvaluateIsQuestStepComplete(step, cfg, true, introComplete: true).ResultValue);
                Assert.False(QuestGateEvaluator.EvaluateIsQuestStepComplete(step, cfg, false, introComplete: true).ShouldOverride);
            }
        }

        [Fact]
        public void GuardAtLoadedNoticeRequiresARefreshEvenWithLevelOneAlreadyRequested()
        {
            var notice = new MasonrySnapshot(4187612376377821792L, Stable: true, Busy: false, Conflict: false);
            Assert.True(notice.ShouldRefresh(2993181563921495900L));
            Assert.False((notice with { Busy = true }).ShouldRefresh(2993181563921495900L));
            Assert.False((notice with { Loaded = 2993181563921495900L }).ShouldRefresh(2993181563921495900L));
        }

        [Theory]
        [InlineData(0, true, false, false, 2993181563921495900L)]
        [InlineData(12345, true, false, false, 2993181563921495900L)]
        [InlineData(4187612376377821792L, false, false, false, 2993181563921495900L)]
        [InlineData(4187612376377821792L, true, true, false, 2993181563921495900L)]
        [InlineData(4187612376377821792L, true, false, true, 2993181563921495900L)]
        [InlineData(4187612376377821792L, true, false, false, 0)]
        [InlineData(4187612376377821792L, true, false, false, 4187612376377821792L)]
        public void NoRefreshDuringLoadingOrWhenTheTargetIsUnconfirmed(
            long loaded, bool stable, bool busy, bool conflict, long desired)
        {
            Assert.False(new MasonrySnapshot(loaded, stable, busy, conflict).ShouldRefresh(desired));
        }

        [Fact]
        public void GuardRouteDoesNotChangeConstructionAvailabilityEvenInSolo()
        {
            var solo = EchoTrialPolicy.EvaluateGameplayOverrides(
                SessionSafetySnapshot.FromFrame(true, 1, 1, false, false), Story);
            Assert.False(EchoTrialPolicy.ShouldMutateOrumMasonryDirector(solo.Config, solo));
        }

        [Fact]
        public void PeersCanDetectAnEntranceMismatchBeforeStarting()
        {
            var noAtrium = new EchoTrialConfig { AllowMultiplayer = true, UnlockTrial2 = true, UnlockAtriumAccess = false };
            Assert.Contains("story=1", CoopConfigParity.Compute(Story).Flags);
            Assert.NotEqual(CoopConfigParity.Compute(noAtrium).Hash, CoopConfigParity.Compute(Story.Cooperative).Hash);
            Assert.Equal(CoopConfigParity.Compute(Story), CoopConfigParity.Compute(Story.Cooperative));
            var trace = CoopTraceFormat.Rules(Story);
            Assert.Contains("storyEntrance=True", trace);
            Assert.NotEqual(CoopTraceFormat.Rules(noAtrium), trace);
            Assert.True(CoopTraceFormat.Valid(trace));
        }

        [Fact]
        public void MasonryFloorSnapshotRefreshesOnlyWhenIntactFloorIsLoadedAndFissureIsDesired()
        {
            var intact = new MasonryFloorSnapshot(
                EchoTrialPolicy.StonemasonsShopDefaultNuggetGuid,
                Stable: true,
                Busy: false,
                Conflict: false);
            Assert.True(intact.ShouldRefresh(EchoTrialPolicy.StonemasonsShopFloorDestroyedNuggetGuid));
            Assert.False((intact with { Stable = false }).ShouldRefresh(EchoTrialPolicy.StonemasonsShopFloorDestroyedNuggetGuid));
            Assert.False((intact with { Busy = true }).ShouldRefresh(EchoTrialPolicy.StonemasonsShopFloorDestroyedNuggetGuid));
            Assert.False((intact with { Conflict = true }).ShouldRefresh(EchoTrialPolicy.StonemasonsShopFloorDestroyedNuggetGuid));
            Assert.False((intact with { Loaded = EchoTrialPolicy.StonemasonsShopFloorDestroyedNuggetGuid })
                .ShouldRefresh(EchoTrialPolicy.StonemasonsShopFloorDestroyedNuggetGuid));
            Assert.False(intact.ShouldRefresh(EchoTrialPolicy.StonemasonsShopDefaultNuggetGuid));
            Assert.False(intact.ShouldRefresh(0L));
        }

        [Fact]
        public void MasonryFloorReportDeduplicatesPerSessionAndResetsOnMenuExit()
        {
            var tracker = new SessionLifecycleTracker();
            tracker.EnterRealm();
            var intact = new MasonryFloorSnapshot(EchoTrialPolicy.StonemasonsShopDefaultNuggetGuid, true, false, false);
            var destroyed = new MasonryFloorSnapshot(EchoTrialPolicy.StonemasonsShopFloorDestroyedNuggetGuid, true, false, false);

            Assert.True(tracker.TryReportMasonryFloor(intact));
            Assert.False(tracker.TryReportMasonryFloor(intact));
            Assert.True(tracker.TryReportMasonryFloor(destroyed));
            Assert.False(tracker.TryReportMasonryFloor(destroyed));

            tracker.ExitToMenu();
            tracker.EnterRealm();
            Assert.True(tracker.TryReportMasonryFloor(destroyed));
        }

        [Theory]
        [InlineData(3131458977587129349L, 2, true, false, true, true, true)]     // story mode + CanEnter=true
        [InlineData(3131458977587129349L, 2, true, false, true, false, false)]   // story mode + CanEnter=false
        [InlineData(3131458977587129349L, 2, true, false, false, true, false)]   // UnlockAtriumAccess=false
        [InlineData(3131458977587129349L, 2, false, false, true, true, false)]   // unrelated condition
        [InlineData(3131458977587129349L, 2, true, true, true, true, false)]     // quest registered natively
        [InlineData(3131458977587129349L, 1, true, false, true, true, false)]    // wrong quest state
        [InlineData(2344511009826408226L, 2, true, false, true, true, false)]    // wrong quest GUID
        public void MasonryFloorAmbiencePrerequisiteOverridesOnlyTargetConditionsWhenAtriumAllowed(
            long quest,
            int state,
            bool isMasonryFloor,
            bool registered,
            bool unlockAtrium,
            bool canEnter,
            bool expectOverride)
        {
            var cfg = new EchoTrialConfig
            {
                UnlockAtriumAccess = unlockAtrium,
            }.Normalize();
            var progress = canEnter ? new SpokenEntranceProgress(true, true, false) : default;

            foreach (bool invert in new[] { false, true })
            {
                var decision = QuestGateEvaluator.EvaluateMasonryFloorPrerequisite(
                    quest, state, invert, isMasonryFloor, registered, cfg, overridesAllowed: true, progress);
                Assert.Equal(expectOverride, decision.ShouldOverride);
                if (expectOverride)
                {
                    Assert.Equal(!invert, decision.ResultValue);
                    Assert.Equal("MasonryFloor", decision.RuleName);
                }

                var blocked = QuestGateEvaluator.EvaluateMasonryFloorPrerequisite(
                    quest, state, invert, isMasonryFloor, registered, cfg, overridesAllowed: false, progress);
                Assert.False(blocked.ShouldOverride);
            }
        }

        [Fact]
        public void AllRoadsLeadHookInstallRuleAndMasonryFloorConstantsMatchVerifiedOpenBetaData()
        {
            Assert.Equal(1575856413158547722L, EchoTrialPolicy.StonemasonsShopNodeGuid);
            Assert.Equal(1041949887000693019L, EchoTrialPolicy.StonemasonsShopDefaultNuggetGuid);
            Assert.Equal(831605131842422391L, EchoTrialPolicy.StonemasonsShopFloorDestroyedNuggetGuid);
            Assert.Equal(3231649090363501821L, EchoTrialPolicy.GlobalCrucibleBeforeAllRoadsLeadGuid);
            Assert.Equal(95026355802630707L, EchoTrialPolicy.GlobalCrucibleAfterAllRoadsLeadGuid);

            Assert.True(EchoTrialPolicy.ShouldInstallAllRoadsLeadConditionHook(EchoTrialConfig.CreateDefault()));
            Assert.True(EchoTrialPolicy.ShouldInstallAllRoadsLeadConditionHook(Story));
            Assert.False(EchoTrialPolicy.ShouldInstallAllRoadsLeadConditionHook(new EchoTrialConfig
            {
                UnlockAtriumAccess = false,
            }));
            Assert.False(EchoTrialPolicy.ShouldInstallAllRoadsLeadConditionHook(null));
        }

        [Fact]
        public void StoryBootstrapOverridesAllowZeroPlayerRealmLoadsWithoutRelaxingGlobalPolicy()
        {
            var cfg = Story;

            var offlineZero = SessionSafetySnapshot.FromFrame(offline: true, active: 0, connected: 0, matchmaking: false, instanced: false);
            var globalOfflineZero = EchoTrialPolicy.EvaluateGameplayOverrides(offlineZero, cfg);
            Assert.False(globalOfflineZero.Allowed);
            Assert.Equal("waiting-for-session", globalOfflineZero.Reason);

            var bootOfflineZero = EchoTrialPolicy.EvaluateStoryBootstrapOverrides(offlineZero, cfg);
            Assert.True(bootOfflineZero.Allowed);
            Assert.False(bootOfflineZero.IsCoop);
            Assert.Equal("story-bootstrap-offline", bootOfflineZero.Reason);

            var onlineZero = SessionSafetySnapshot.FromFrame(offline: false, active: 0, connected: 0, matchmaking: false, instanced: false);
            var globalOnlineZero = EchoTrialPolicy.EvaluateGameplayOverrides(onlineZero, cfg);
            Assert.False(globalOnlineZero.Allowed);
            Assert.Equal("waiting-for-session", globalOnlineZero.Reason);

            var bootOnlineZero = EchoTrialPolicy.EvaluateStoryBootstrapOverrides(onlineZero, cfg);
            Assert.True(bootOnlineZero.Allowed);
            Assert.True(bootOnlineZero.IsCoop);
            Assert.Same(cfg.Cooperative, bootOnlineZero.Config);
            Assert.Equal("story-bootstrap-multiplayer", bootOnlineZero.Reason);

            var soloPrivateOnlineZero = new SessionSafetySnapshot(
                InActiveRealm: true,
                SessionConnectivityMode.OnlineCoopOrPrivate,
                ActiveConnectedPlayers: 0,
                IsPrivateRealm: true,
                IsMatchmaking: false,
                IsInstancedRealm: false);
            var bootSoloPrivate = EchoTrialPolicy.EvaluateStoryBootstrapOverrides(soloPrivateOnlineZero, cfg);
            Assert.True(bootSoloPrivate.Allowed);
            Assert.False(bootSoloPrivate.IsCoop);
            Assert.Equal("story-bootstrap-solo-private-online", bootSoloPrivate.Reason);
        }

        [Fact]
        public void StoryBootstrapOverridesRejectUnsafeOrDisabledSessions()
        {
            var cfg = Story;
            var onlineZero = SessionSafetySnapshot.FromFrame(offline: false, active: 0, connected: 0, matchmaking: false, instanced: false);
            var offlineZero = SessionSafetySnapshot.FromFrame(offline: true, active: 0, connected: 0, matchmaking: false, instanced: false);

            Assert.Equal("missing-config", EchoTrialPolicy.EvaluateStoryBootstrapOverrides(offlineZero, null).Reason);
            Assert.Equal("not-in-realm", EchoTrialPolicy.EvaluateStoryBootstrapOverrides(
                new SessionSafetySnapshot(false, SessionConnectivityMode.OfflineSingleplayer, 0), cfg).Reason);
            Assert.Equal("instanced-realm-skipped", EchoTrialPolicy.EvaluateStoryBootstrapOverrides(
                SessionSafetySnapshot.FromFrame(true, 0, 0, false, instanced: true), cfg).Reason);
            Assert.Equal("waiting-for-session", EchoTrialPolicy.EvaluateStoryBootstrapOverrides(
                SessionSafetySnapshot.FromFrame(null, 0, 0, false, false), cfg).Reason);
            Assert.Equal("waiting-for-session", EchoTrialPolicy.EvaluateStoryBootstrapOverrides(
                new SessionSafetySnapshot(true, SessionConnectivityMode.OfflineSingleplayer, -1), cfg).Reason);
            Assert.Equal("matchmaking-skipped", EchoTrialPolicy.EvaluateStoryBootstrapOverrides(
                SessionSafetySnapshot.FromFrame(false, 0, 0, matchmaking: true, false), cfg).Reason);

            Assert.Equal("multiplayer-safe-gated", EchoTrialPolicy.EvaluateStoryBootstrapOverrides(
                onlineZero, new EchoTrialConfig { AllowMultiplayer = false }).Reason);
            Assert.Equal("coop-requires-trial1-and-legacy-pool", EchoTrialPolicy.EvaluateStoryBootstrapOverrides(
                onlineZero, new EchoTrialConfig { AllowMultiplayer = true, UnlockTrial1 = false }).Reason);
            Assert.Equal("coop-requires-trial1-and-legacy-pool", EchoTrialPolicy.EvaluateStoryBootstrapOverrides(
                onlineZero, new EchoTrialConfig { AllowMultiplayer = true, DisableContentInstancing = false }).Reason);

            var noStory = new EchoTrialConfig { UnlockAtriumAccess = false };
            Assert.Equal("story-entrance-disabled", EchoTrialPolicy.EvaluateStoryBootstrapOverrides(offlineZero, noStory).Reason);
            Assert.Equal("story-entrance-disabled", EchoTrialPolicy.EvaluateStoryBootstrapOverrides(onlineZero, noStory).Reason);
        }

        [Theory]
        [InlineData(QuestGateEvaluator.ElsaPatrol, QuestGateEvaluator.ElsaSacrament, true, false, true, 0L, false, true)]
        [InlineData(QuestGateEvaluator.ElsaPatrol, QuestGateEvaluator.ElsaSacrament, true, false, true, 1L, false, true)]
        [InlineData(QuestGateEvaluator.ElsaAtWhisper, QuestGateEvaluator.ElsaSacrament, true, false, true, 0L, false, true)]
        [InlineData(QuestGateEvaluator.ElsaPatrol, QuestGateEvaluator.ElsaSacrament, true, false, true, 0L, true, false)]   // active dialogue protected
        [InlineData(QuestGateEvaluator.ElsaAtWhisper, QuestGateEvaluator.ElsaSacrament, true, false, true, 0L, true, false)] // active dialogue protected
        [InlineData(QuestGateEvaluator.ElsaMarket, QuestGateEvaluator.ElsaSacrament, true, false, true, 0L, false, false)]  // never despawn market Elsa
        [InlineData(-48455789L, QuestGateEvaluator.ElsaSacrament, true, false, true, 0L, false, false)]                     // pre-inquisition Elsa untouched
        [InlineData(QuestGateEvaluator.ElsaPatrol, 999L, true, false, true, 0L, false, false)]                              // wrong NpcData GUID
        [InlineData(QuestGateEvaluator.ElsaPatrol, QuestGateEvaluator.ElsaSacrament, true, false, true, 2L, false, false)]  // Step010 complete
        [InlineData(QuestGateEvaluator.ElsaPatrol, QuestGateEvaluator.ElsaSacrament, true, false, false, 0L, false, false)] // Sacrament incomplete
        [InlineData(QuestGateEvaluator.ElsaPatrol, QuestGateEvaluator.ElsaSacrament, true, true, true, 0L, false, false)]   // AllRoadsLead registered
        [InlineData(QuestGateEvaluator.ElsaPatrol, QuestGateEvaluator.ElsaSacrament, false, false, true, 0L, false, false)] // story gate disallowed
        public void ElsaDespawnProximityBypassCoversOnlyNonInteractingPatrolAndWhisperInActiveWindow(
            long npcGuid, long npcDataGuid, bool storyAllowed, bool allRoadsRegistered,
            bool sacramentComplete, long step010, bool interacting, bool expected)
        {
            Assert.Equal(expected, QuestGateEvaluator.ShouldBypassElsaDespawnProximity(
                npcGuid, npcDataGuid, storyAllowed, allRoadsRegistered, sacramentComplete, step010, interacting));
        }

        [Theory]
        [InlineData(QuestGateEvaluator.ElsaMarket, QuestGateEvaluator.ElsaSacrament, true, false, true, 0L, true)]
        [InlineData(QuestGateEvaluator.ElsaMarket, QuestGateEvaluator.ElsaSacrament, true, false, true, 1L, true)]
        [InlineData(QuestGateEvaluator.ElsaPatrol, QuestGateEvaluator.ElsaSacrament, true, false, true, 0L, false)]
        [InlineData(QuestGateEvaluator.ElsaAtWhisper, QuestGateEvaluator.ElsaSacrament, true, false, true, 0L, false)]
        [InlineData(-48455789L, QuestGateEvaluator.ElsaSacrament, true, false, true, 0L, false)]
        [InlineData(QuestGateEvaluator.ElsaMarket, 999L, true, false, true, 0L, false)]
        [InlineData(QuestGateEvaluator.ElsaMarket, QuestGateEvaluator.ElsaSacrament, true, false, true, 2L, false)]
        [InlineData(QuestGateEvaluator.ElsaMarket, QuestGateEvaluator.ElsaSacrament, true, false, false, 0L, false)]
        [InlineData(QuestGateEvaluator.ElsaMarket, QuestGateEvaluator.ElsaSacrament, true, true, true, 0L, false)]
        [InlineData(QuestGateEvaluator.ElsaMarket, QuestGateEvaluator.ElsaSacrament, false, false, true, 0L, false)]
        public void ElsaSpawnProximityBypassCoversOnlyMarketElsaInActiveWindow(
            long npcGuid, long npcDataGuid, bool storyAllowed, bool allRoadsRegistered,
            bool sacramentComplete, long step010, bool expected)
        {
            Assert.Equal(expected, QuestGateEvaluator.ShouldBypassElsaSpawnProximity(
                npcGuid, npcDataGuid, storyAllowed, allRoadsRegistered, sacramentComplete, step010));
        }

        [Fact]
        public void ElsaDiagnosticReportsDeduplicatePerTransitionAndResetOnMenuExit()
        {
            var tracker = new SessionLifecycleTracker();
            tracker.EnterRealm();

            Assert.True(tracker.TryReportElsaBootstrap(QuestGateEvaluator.ElsaPatrol, true));
            Assert.False(tracker.TryReportElsaBootstrap(QuestGateEvaluator.ElsaPatrol, true));
            Assert.True(tracker.TryReportElsaBootstrap(QuestGateEvaluator.ElsaMarket, true));

            Assert.True(tracker.TryReportElsaProximity(QuestGateEvaluator.ElsaPatrol, bypassed: false, reasonCode: 1));
            Assert.False(tracker.TryReportElsaProximity(QuestGateEvaluator.ElsaPatrol, bypassed: false, reasonCode: 1));
            Assert.True(tracker.TryReportElsaProximity(QuestGateEvaluator.ElsaPatrol, bypassed: false, reasonCode: 2));
            Assert.True(tracker.TryReportElsaProximity(QuestGateEvaluator.ElsaPatrol, bypassed: true, reasonCode: 0));
            Assert.False(tracker.TryReportElsaProximity(QuestGateEvaluator.ElsaPatrol, bypassed: true, reasonCode: 0));

            var before = SpokenEntranceProgress.FromEvents(false, 0, false, 0, step010: 0, sacramentComplete: true, firstFootingComplete: false);
            var afterFirstFooting = SpokenEntranceProgress.FromEvents(false, 0, false, 0, step010: 0, sacramentComplete: true, firstFootingComplete: true);
            Assert.True(tracker.TryReportSpokenEntrance(before));
            Assert.False(tracker.TryReportSpokenEntrance(before));
            Assert.True(tracker.TryReportSpokenEntrance(afterFirstFooting));

            tracker.ExitToMenu();
            tracker.EnterRealm();
            Assert.True(tracker.TryReportElsaBootstrap(QuestGateEvaluator.ElsaPatrol, true));
            Assert.True(tracker.TryReportElsaProximity(QuestGateEvaluator.ElsaPatrol, bypassed: true, reasonCode: 0));
        }
    }
}
