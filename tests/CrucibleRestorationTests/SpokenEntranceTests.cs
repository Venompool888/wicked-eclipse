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
    }
}
