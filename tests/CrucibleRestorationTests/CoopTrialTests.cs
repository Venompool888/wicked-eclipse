using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class CoopTrialTests
    {
        private static readonly EchoTrialConfig Enabled = new() { AllowMultiplayer = true };

        [Theory]
        [InlineData(1485587607739743779L)]
        [InlineData(5973112006018325L)]
        public void SecondDiveLosesItsPoolTargetWhenTheFirstPlayerStartsTheRoom(long source)
        {
            var shared = EchoTrialPolicy.EvaluateGameplayOverrides(
                SessionSafetySnapshot.FromFrame(false, 2, 2, false, false), Enabled);
            const long dive = 0x2DF35E8CD9769DB4;
            // Both actions are live at 26282. The first arrival at 26447 removes
            // the pool before the second action reaches its transfer at 26463.
            const ulong pool = (7UL << 32) | 1763;
            Assert.False(CoopTrialPolicy.ShouldDetachDiveTarget(shared, source, dive, pool, exists: true));
            Assert.True(CoopTrialPolicy.ShouldDetachDiveTarget(shared, source, dive, pool, exists: false));
            Assert.False(CoopTrialPolicy.ShouldDetachDiveTarget(shared, source, dive, 0, exists: false));
            // A rollback can bring the pool back. Never remember the previous frame's answer.
            Assert.False(CoopTrialPolicy.ShouldDetachDiveTarget(shared, source, dive, pool, exists: true));
            var group = new OpenEntryRoster();
            group.Include(false, true, 0, true);
            Assert.Equal(OpenEntryAction.Join, group.Plan(false, 0, TrialPhase.Locked));
        }

        [Theory]
        [InlineData(CoopTrialPolicy.FirstPlaylist, true)]
        [InlineData(CoopTrialPolicy.FirstPlaylist, false)]
        [InlineData(BossRushPolicy.Playlist, true)]
        [InlineData(BossRushPolicy.Playlist, false)]
        public void OfflineDiveDetachesOnlyTheStalePoolTarget(long source, bool allowMultiplayer)
        {
            var solo = EchoTrialPolicy.EvaluateGameplayOverrides(
                SessionSafetySnapshot.FromFrame(true, 1, 1, false, false),
                new EchoTrialConfig { AllowMultiplayer = allowMultiplayer });
            const ulong pool = (1UL << 32) | 3712;
            const long dive = CoopTrialPolicy.EnterRunAction;
            Assert.False(solo.IsCoop);
            Assert.False(CoopTrialPolicy.ShouldDetachDiveTarget(solo, source, dive, pool, true));
            Assert.True(CoopTrialPolicy.ShouldDetachDiveTarget(solo, source, dive, pool, false));
            Assert.False(CoopTrialPolicy.ShouldDetachDiveTarget(solo, source, dive, 0, false));
            Assert.False(CoopTrialPolicy.ShouldDetachDiveTarget(solo, source, dive + 1, pool, false));
            Assert.False(CoopTrialPolicy.ShouldDetachDiveTarget(solo, 0, dive, pool, false));
            Assert.False(CoopTrialPolicy.ShouldDetachDiveTarget(solo, 99, dive, pool, false));
        }

        [Fact]
        public void OfflineDiveRequiresAnEnabledInRealmTrial()
        {
            var solo = SessionSafetySnapshot.FromFrame(true, 1, 1, false, false);
            foreach (var config in new[]
            {
                new EchoTrialConfig { DisableContentInstancing = false },
                new EchoTrialConfig { UnlockTrial1 = false, UnlockTrial2 = false }
            })
            {
                var policy = EchoTrialPolicy.EvaluateGameplayOverrides(solo, config);
                foreach (long source in new[] { CoopTrialPolicy.FirstPlaylist, BossRushPolicy.Playlist })
                    Assert.False(CoopTrialPolicy.ShouldDetachDiveTarget(
                        policy, source, CoopTrialPolicy.EnterRunAction, 1, false));
            }
        }

        [Fact]
        public void MissingTargetsOnOtherTeleportsAndInRejectedSessionsStayNative()
        {
            const long dive = 0x2DF35E8CD9769DB4;
            const long trial = 1485587607739743779L;
            var shared = EchoTrialPolicy.EvaluateGameplayOverrides(
                SessionSafetySnapshot.FromFrame(false, 2, 2, false, false), Enabled);
            Assert.False(CoopTrialPolicy.ShouldDetachDiveTarget(shared, trial, dive + 1, 1, false));
            Assert.False(CoopTrialPolicy.ShouldDetachDiveTarget(shared, 0, dive, 1, false));
            Assert.False(CoopTrialPolicy.ShouldDetachDiveTarget(shared, 99, dive, 1, false));
            foreach (var session in new[]
            {
                SessionSafetySnapshot.FromFrame(true, 0, 0, false, false),
                SessionSafetySnapshot.FromFrame(true, 1, 1, false, true),
                SessionSafetySnapshot.FromFrame(null, 1, 1, false, false),
                SessionSafetySnapshot.FromFrame(false, 2, 2, true, false),
                SessionSafetySnapshot.FromFrame(false, 2, 2, false, true)
            })
            {
                var policy = EchoTrialPolicy.EvaluateGameplayOverrides(session, Enabled);
                Assert.False(CoopTrialPolicy.ShouldDetachDiveTarget(policy, trial, dive, 1, false));
            }
        }

        [Theory]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        public void OpenPoolInitializesTheRoomOnceEvenWhileTheLeaderIsStillInTransit(int players)
        {
            foreach (bool reverse in new[] { false, true })
            {
                var participating = new bool[players];
                OpenEntryRoster Read(int hero)
                {
                    var group = new OpenEntryRoster();
                    for (int i = 0; i < players; i++)
                    {
                        int member = reverse ? players - 1 - i : i;
                        group.Include(member == hero, participating[member], 0, started: false);
                    }
                    return group;
                }

                for (int hero = 0; hero < players; hero++)
                {
                    Assert.Equal(hero == 0 ? OpenEntryAction.Start : OpenEntryAction.Join, Read(hero).Plan(false, 0));
                    participating[hero] = true;
                    Assert.Equal(OpenEntryAction.Wait, Read(hero).Plan(true, 0));
                }
                Assert.Equal(OpenEntryAction.Retry, Read(0).Plan(false, 0));
                Assert.Equal(OpenEntryAction.Wait, Read(0).Plan(false, 1));
            }
        }

        [Fact]
        public void AQueuedDiveCanJoinButNeverStartAfterThePoolLocks()
        {
            var group = new OpenEntryRoster();
            Assert.Equal(OpenEntryAction.Start, group.Plan(false, 0, TrialPhase.Open));
            Assert.Equal(OpenEntryAction.Wait, group.Plan(false, 0, TrialPhase.Locked));
            group.Include(self: false, inRun: true, completed: 0, started: true);
            Assert.Equal(OpenEntryAction.Join, group.Plan(false, 0, TrialPhase.Locked));
            Assert.Equal(OpenEntryAction.Wait, group.Plan(false, 0, TrialPhase.Resetting));
            group.Include(self: true, inRun: true, completed: 0, started: true);
            Assert.Equal(OpenEntryAction.Wait, group.Plan(true, 0, TrialPhase.Locked));
            Assert.Equal(OpenEntryAction.Wait, group.Plan(false, 1, TrialPhase.Locked));
            Assert.Equal(OpenEntryAction.Retry, group.Plan(false, 0, TrialPhase.Locked));
            group.Include(self: false, inRun: true, completed: 1, started: true);
            Assert.Equal(OpenEntryAction.Wait, group.Plan(false, 0, TrialPhase.Locked));
        }

        [Fact]
        public void JoiningPreservesStartedStateAndNeverRewindsAProgressedParty()
        {
            var group = new OpenEntryRoster();
            group.Include(self: false, inRun: true, completed: 0, started: true);
            group.Include(self: false, inRun: false, completed: 4, started: false);
            Assert.True(group.PeerStarted);
            Assert.Equal(OpenEntryAction.Join, group.Plan(false, 0));
            group.Include(self: false, inRun: true, completed: 1, started: false);
            Assert.Equal(OpenEntryAction.Wait, group.Plan(false, 0));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ASharedRefreshNeverNeedsThePotentiallyStaleSelectedStatue(bool rush)
        {
            var cfg = new EchoTrialConfig { AllowMultiplayer = true, UnlockTrial2 = rush };
            var policy = EchoTrialPolicy.EvaluateGameplayOverrides(
                SessionSafetySnapshot.FromFrame(false, 2, 2, false, false), cfg);
            Assert.True(CoopTrialPolicy.SkipPredictedStreaming(policy, false, true, CoopTrialPolicy.FirstPlaylist));
            Assert.Equal(rush, CoopTrialPolicy.SkipPredictedStreaming(policy, false, true, BossRushPolicy.Playlist));
            Assert.False(CoopTrialPolicy.SkipPredictedStreaming(policy, false, true, 0));
            Assert.False(CoopTrialPolicy.SkipPredictedStreaming(policy, true, true, CoopTrialPolicy.FirstPlaylist));
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void PredictedPoolTriggerCannotReintegrateTheSharedFirstTrial(
            bool coop, bool firstPlaylist)
        {
            var session = SessionSafetySnapshot.FromFrame(!coop, coop ? 2 : 1, coop ? 2 : 1, false, false);
            foreach (bool allowReturn in new[] { true, false })
            {
                var policy = EchoTrialPolicy.EvaluateGameplayOverrides(session,
                    new EchoTrialConfig { AllowMultiplayer = true, AllowCoopReentry = allowReturn });
                foreach (bool verified in new[] { false, false, true, false, true })
                    Assert.Equal(coop && firstPlaylist && !verified,
                        CoopTrialPolicy.SkipPredictedPoolTrigger(policy, verified,
                            firstPlaylist ? CoopTrialPolicy.FirstPlaylist : 29));
            }
        }

        [Theory]
        [InlineData(true, false, true, 1485587607739743779L, true)]
        [InlineData(true, true, true, 1485587607739743779L, false)]
        [InlineData(false, false, true, 1485587607739743779L, false)]
        [InlineData(true, false, false, 1485587607739743779L, false)]
        [InlineData(true, false, true, 0, false)]
        [InlineData(true, false, true, 5973112006018325L, false)]
        public void OnlyForcedPredictedUpdatesOfTheFirstSharedTrialAreSkipped(
            bool coop, bool verified, bool forced, long playlist, bool expected)
        {
            var firstOnly = new EchoTrialConfig { AllowMultiplayer = true, UnlockTrial2 = false };
            Assert.Equal(expected, CoopTrialPolicy.SkipPredictedStreaming(
                new PolicyDecision(firstOnly, "test", coop), verified, forced, playlist));
            if (playlist == BossRushPolicy.Playlist)
            {
                Assert.Equal(coop && !verified && forced, CoopTrialPolicy.SkipPredictedStreaming(
                    new PolicyDecision(Enabled, "test", coop), verified, forced, playlist));
            }
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(2, 2)]
        [InlineData(2, 1)]
        [InlineData(4, 4)]
        public void ReplaysNeverConsumeOrDelayTheVerifiedUpdate(int active, int connected)
        {
            var session = SessionSafetySnapshot.FromFrame(false, active, connected, false, false);
            var policy = EchoTrialPolicy.EvaluateGameplayOverrides(session, Enabled);
            foreach (bool verified in new[] { false, false, true, false, true, true })
            {
                Assert.Equal(!verified, CoopTrialPolicy.SkipPredictedStreaming(
                    policy, verified, true, CoopTrialPolicy.FirstPlaylist));
            }
            Assert.True(CoopTrialPolicy.SkipPredictedStreaming(EchoTrialPolicy.EvaluateGameplayOverrides(
                session, EchoTrialConfig.CreateDefault()), false, true, CoopTrialPolicy.FirstPlaylist));
            Assert.False(CoopTrialPolicy.SkipPredictedStreaming(EchoTrialPolicy.EvaluateGameplayOverrides(
                session, new EchoTrialConfig { AllowMultiplayer = false }), false, true, CoopTrialPolicy.FirstPlaylist));
        }

        [Fact]
        public void PoolAndGenerationDiagnosticsOnlySuppressRepeatsInsideTheSameAttempt()
        {
            var tracker = new SessionLifecycleTracker();
            tracker.EnterRealm();
            Assert.True(tracker.TryReportPoolState(TrialCheck.Transition));
            Assert.False(tracker.TryReportPoolState(TrialCheck.Transition));
            Assert.True(tracker.TryReportPoolState(TrialCheck.Proceed));
            Assert.True(tracker.TryReportGeneration(TrialPhase.Generating));
            Assert.False(tracker.TryReportGeneration(TrialPhase.Generating));
            Assert.True(tracker.TryReportGeneration(TrialPhase.Open));
            // Generation can finish within one UpdateGenerating call on consecutive runs.
            Assert.True(tracker.TryReportGeneration(TrialPhase.Open));
            Assert.True(tracker.TryReportPoolState(TrialCheck.Proceed));
            Assert.True(tracker.TryReportGeneration(TrialPhase.Generating));
            tracker.ExitToMenu();
            tracker.EnterRealm();
            Assert.True(tracker.TryReportGeneration(TrialPhase.Generating));
            Assert.True(tracker.TryReportPoolState(TrialCheck.Proceed));
        }

        [Fact]
        public void DoNotReplaceAPendingTrialOrEncounterWithTheFirstStatue()
        {
            Assert.Equal(TrialCheck.AlreadyOffered, CoopTrialPolicy.CheckOffering(
                2, 2, TrialPhase.Open, QuestGateEvaluator.Step012Unlock2ndTrial, CoopTrialPolicy.FirstPlaylist));
            Assert.Equal(TrialCheck.AlreadyOffered, CoopTrialPolicy.CheckOffering(
                2, 2, TrialPhase.Open, 0, CoopTrialPolicy.FirstPlaylist, encounterPending: true));
        }

        [Theory]
        [InlineData(1, 2, TrialPhase.Open, 1485587607739743779L, TrialCheck.PlayersChanging)]
        [InlineData(2, 1, TrialPhase.Open, 1485587607739743779L, TrialCheck.PlayersChanging)]
        [InlineData(2, 2, TrialPhase.Generating, 1485587607739743779L, TrialCheck.Transition)]
        [InlineData(2, 2, TrialPhase.Resetting, 1485587607739743779L, TrialCheck.Transition)]
        [InlineData(2, 2, TrialPhase.Finished, 1485587607739743779L, TrialCheck.Transition)]
        [InlineData(2, 2, TrialPhase.Locked, 0, TrialCheck.WrongPlaylist)]
        [InlineData(2, 2, TrialPhase.Open, 29, TrialCheck.WrongPlaylist)]
        [InlineData(2, 2, TrialPhase.Open, 1485587607739743779L, TrialCheck.Proceed)]
        [InlineData(2, 2, TrialPhase.Locked, 1485587607739743779L, TrialCheck.Proceed)]
        public void PoolWaitsForATrialOneSourceButAllowsSecondPlayerAfterLock(int active, int connected,
            TrialPhase phase, long source, TrialCheck expected)
        {
            Assert.Equal(expected, CoopTrialPolicy.CheckEntry(active, connected, phase, source));
        }

        [Theory]
        [InlineData(-1, 0, 0, 0, TrialCheck.MissingFloor)]
        [InlineData(-1, 12, 34, 56, TrialCheck.MissingFloor)]
        [InlineData(0, 0, 34, 56, TrialCheck.MissingFloor)]
        [InlineData(0, 12, 0, 56, TrialCheck.MissingFloor)]
        [InlineData(0, 12, 34, 0, TrialCheck.MissingSpawn)]
        [InlineData(0, 12, 34, 56, TrialCheck.Proceed)]
        [InlineData(1, 72, 48, 23, TrialCheck.Proceed)]
        public void ASelectedPlaylistAloneDoesNotMakeATeleportDestination(int index, long floor,
            long chunk, long spawn, TrialCheck expected)
        {
            Assert.Equal(expected, CoopTrialPolicy.CheckDestination(index, floor, chunk, spawn));
        }

        [Fact]
        public void LocalErrorHistoryCannotSilentlyChangeOnlineQuestAndPoolRules()
        {
            var errors = new HookCircuitBreaker("quest", maxErrors: 1);
            errors.RecordFailure("earlier local view failed");
            var solo = SessionSafetySnapshot.FromFrame(true, 1, 1, false, false);
            var shared = SessionSafetySnapshot.FromFrame(false, 2, 2, false, false);
            Assert.False(EchoTrialPolicy.EvaluateGameplayOverrides(solo, Enabled).CanApplyCore(errors.CanExecute));
            Assert.True(EchoTrialPolicy.EvaluateGameplayOverrides(shared, Enabled).CanApplyCore(errors.CanExecute));
            Assert.True(EchoTrialPolicy.EvaluateGameplayOverrides(shared, EchoTrialConfig.CreateDefault()).CanApplyCore(true));
            Assert.False(EchoTrialPolicy.EvaluateGameplayOverrides(shared, new EchoTrialConfig { AllowMultiplayer = false }).CanApplyCore(true));
        }

        [Theory]
        [InlineData(1, 2, TrialPhase.Open, 0, 1485587607739743779L, TrialCheck.PlayersChanging)]
        [InlineData(2, 1, TrialPhase.Open, 0, 1485587607739743779L, TrialCheck.PlayersChanging)]
        [InlineData(0, 0, TrialPhase.Locked, 0, 1485587607739743779L, TrialCheck.PlayersChanging)]
        [InlineData(2, 2, TrialPhase.Generating, 0, 1485587607739743779L, TrialCheck.Transition)]
        [InlineData(2, 2, TrialPhase.Resetting, 0, 1485587607739743779L, TrialCheck.Transition)]
        [InlineData(2, 2, (TrialPhase)42, 0, 1485587607739743779L, TrialCheck.Transition)]
        [InlineData(2, 2, TrialPhase.Open, 2251363314814285506L, 1485587607739743779L, TrialCheck.AlreadyOffered)]
        [InlineData(2, 2, TrialPhase.Locked, 0, 0, TrialCheck.WrongPlaylist)]
        [InlineData(2, 2, TrialPhase.Open, 0, 555, TrialCheck.WrongPlaylist)]
        [InlineData(2, 2, TrialPhase.Locked, 0, 1485587607739743779L, TrialCheck.Proceed)]
        [InlineData(2, 2, TrialPhase.Open, 0, 1485587607739743779L, TrialCheck.Proceed)]
        public void CheckBeforePayment(int active, int connected, TrialPhase phase, long pending,
            long playlist, TrialCheck expected)
        {
            Assert.Equal(expected, CoopTrialPolicy.CheckOffering(active, connected, phase, pending, playlist));
        }

        [Fact]
        public void ReplayingTheSameOfferingFrameDoesNotUseLocalHistory()
        {
            const long first = 1485587607739743779L;
            Assert.Equal(TrialCheck.Proceed, CoopTrialPolicy.CheckOffering(2, 2, TrialPhase.Locked, 0, first));
            Assert.Equal(TrialCheck.Transition, CoopTrialPolicy.CheckOffering(2, 2, TrialPhase.Generating,
                QuestGateEvaluator.Step011Unlock1stTrial, first));
            Assert.Equal(TrialCheck.Proceed, CoopTrialPolicy.CheckOffering(2, 2, TrialPhase.Locked, 0, first));
        }

        [Theory]
        [InlineData(SessionConnectivityMode.Unknown, 1, false)]
        [InlineData(SessionConnectivityMode.OnlineMultiplayer, 0, false)]
        [InlineData(SessionConnectivityMode.OnlineMultiplayer, 2, true)]
        public void NeverEnableDuringTeardownOrMatchmaking(SessionConnectivityMode mode, int players, bool matchmaking)
        {
            var session = new SessionSafetySnapshot(true, mode, players, IsPrivateRealm: false, IsMatchmaking: matchmaking);
            Assert.False(EchoTrialPolicy.EvaluateGameplayOverrides(session, Enabled).Allowed);
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(1, 2)]
        [InlineData(2, 2)]
        [InlineData(2, 1)]
        [InlineData(4, 4)]
        public void SharedWorldPinsTheOptionalSecondTrialAndNativePaymentEvenBeforeSecondPlayerArrives(int active, int connected)
        {
            var host = new EchoTrialConfig
            {
                AllowMultiplayer = true, AllowFreeOfferingFallback = true,
                UnlockTrial2 = true, UnlockTrial3 = true, UnlockTrial4 = true,
            };
            var frame = SessionSafetySnapshot.FromFrame(false, active, connected, false, false);
            foreach (var local in new[] { host, Enabled })
            {
                var decision = EchoTrialPolicy.EvaluateGameplayOverrides(frame, local);
                Assert.True(decision.IsCoop);
                var cfg = decision.Config;
                Assert.True(EchoTrialPolicy.ShouldClearContentInstancing(true, cfg, decision.Allowed));
                Assert.False(EchoTrialPolicy.ShouldUnlockAtriumAccess(cfg, decision.Allowed));
                Assert.True(EchoTrialPolicy.ShouldUnlockAtriumAccess(cfg, decision.Allowed, new SpokenEntranceProgress(true, true, false)));
                Assert.False(QuestGateEvaluator.EvaluateIsQuestStepComplete(
                    QuestGateEvaluator.Step011Unlock1stTrial, cfg, decision.Allowed).ShouldOverride);
                Assert.True(QuestGateEvaluator.EvaluateIsQuestStepComplete(
                    QuestGateEvaluator.Step011Unlock1stTrial, cfg, decision.Allowed, introComplete: true).ShouldOverride);
                Assert.Equal(local.UnlockTrial2, cfg.UnlockTrial2);
                Assert.False(cfg.UnlockTrial3 || cfg.UnlockTrial4);
                Assert.False(EchoTrialPolicy.ShouldEnableOfferingStock(cfg, decision.Allowed));
                Assert.False(EchoTrialPolicy.ShouldAllowFreeOfferingFallback(cfg, decision.Allowed));
                Assert.False(EchoTrialPolicy.ShouldRunLoopGuards(cfg, decision.Allowed));
                Assert.True(EchoTrialPolicy.ShouldRestoreFoodHealing(cfg, decision.Allowed));
                Assert.True(EchoTrialPolicy.ShouldDisableStageModifierChoices(cfg, decision.Allowed));
            }
            Assert.True(host.EnableOfferingsStock && host.EnableLoopGuards && host.AllowFreeOfferingFallback);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void FoodAndTraceTreatmentFollowTheSamePinnedSettingAcrossReplays(bool food)
        {
            var settings = new EchoTrialConfig
            {
                AllowMultiplayer = true,
                RestoreFoodHealingAndDisableTraceHeal = food,
            }.Normalize();
            foreach (int connected in new[] { 1, 2, 2, 1, 2 })
            {
                var frame = SessionSafetySnapshot.FromFrame(false, 2, connected, false, false);
                var policy = EchoTrialPolicy.EvaluateGameplayOverrides(frame, settings);
                var cfg = policy.Config;
                Assert.True(policy.IsCoop);
                Assert.Equal(food, EchoTrialPolicy.ShouldOverrideFoodWheel(1, cfg, policy.Allowed));
                Assert.False(EchoTrialPolicy.ShouldOverrideFoodWheel(2, cfg, policy.Allowed));
                Assert.Equal(food, EchoTrialPolicy.ShouldSuppressCruciblePluginAction(false, cfg, policy.Allowed));
                Assert.False(EchoTrialPolicy.ShouldSuppressCruciblePluginAction(true, cfg, policy.Allowed));
                Assert.False(cfg.EnableOfferingsStock || cfg.AllowFreeOfferingFallback || cfg.EnableLoopGuards);
            }
        }

        [Theory]
        [InlineData(TrialPhase.Open, 2251363314814285506L, 1485587607739743779L, true)]
        [InlineData(TrialPhase.Locked, 2251363314814285506L, 1485587607739743779L, true)]
        [InlineData(TrialPhase.Generating, 2251363314814285506L, 1485587607739743779L, false)]
        [InlineData(TrialPhase.Resetting, 2251363314814285506L, 1485587607739743779L, false)]
        [InlineData(TrialPhase.Finished, 2251363314814285506L, 1485587607739743779L, false)]
        [InlineData(TrialPhase.Locked, 0, 1485587607739743779L, false)]
        [InlineData(TrialPhase.Locked, 2251363314814285506L, 0, false)]
        [InlineData(TrialPhase.Open, 346285554720904463L, 1485587607739743779L, false)]
        [InlineData(TrialPhase.Locked, 2251363314814285506L, 42, false)]
        public void OnlineTrialRulesRequireBothFirstStatueAndGeneratedPlaylist(
            TrialPhase phase, long statue, long source, bool expected)
        {
            var frame = SessionSafetySnapshot.FromFrame(false, 2, 2, false, false);
            var policy = EchoTrialPolicy.EvaluateGameplayOverrides(frame, Enabled);
            foreach (bool localReady in new[] { true, false, true })
            {
                var cfg = policy.TrialRules(localReady, phase, statue, source);
                Assert.Equal(expected, EchoTrialPolicy.ShouldRestoreFoodHealing(cfg, cfg != null));
                Assert.Equal(expected, EchoTrialPolicy.ShouldDisableStageModifierChoices(cfg, cfg != null));
            }
            Assert.Null(EchoTrialPolicy.EvaluateGameplayOverrides(frame, new EchoTrialConfig { AllowMultiplayer = false })
                .TrialRules(true, phase, statue, source));
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        public void SharedWorldCanRollBackFoodAndPenaltyRulesIndependently(bool food, bool noPenalties)
        {
            var cfg = new EchoTrialConfig
            {
                AllowMultiplayer = true,
                RestoreFoodHealingAndDisableTraceHeal = food,
                DisableStageModifierChoices = noPenalties
            }.Normalize();
            var decision = EchoTrialPolicy.EvaluateGameplayOverrides(
                SessionSafetySnapshot.FromFrame(false, 2, 2, false, false), cfg);
            var trial = decision.TrialRules(false, TrialPhase.Locked, 2251363314814285506L, 1485587607739743779L);
            Assert.Equal(noPenalties, EchoTrialPolicy.ShouldDisableStageModifierChoices(trial, decision.Allowed));
            Assert.Equal(food, EchoTrialPolicy.ShouldRestoreFoodHealing(trial, decision.Allowed));
            Assert.False(trial.AllowFreeOfferingFallback || trial.EnableLoopGuards || trial.EnableOfferingsStock);
        }

        [Fact]
        public void OfflineFeaturesSurviveReturningFromSharedWorld()
        {
            var shared = SessionSafetySnapshot.FromFrame(false, 1, 1, false, false);
            var solo = SessionSafetySnapshot.FromFrame(true, 1, 1, false, false);
            Assert.True(EchoTrialPolicy.EvaluateGameplayOverrides(shared, EchoTrialConfig.CreateDefault()).Allowed);
            Assert.False(EchoTrialPolicy.EvaluateGameplayOverrides(shared, EchoTrialConfig.CreateDefault()).Config.EnableOfferingsStock);
            Assert.False(EchoTrialPolicy.EvaluateGameplayOverrides(shared, new EchoTrialConfig { AllowMultiplayer = false }).Allowed);
            Assert.False(EchoTrialPolicy.EvaluateGameplayOverrides(shared, Enabled).Config.EnableOfferingsStock);
            var offline = EchoTrialPolicy.EvaluateGameplayOverrides(solo, Enabled);
            Assert.False(offline.IsCoop);
            Assert.True(offline.Config.EnableOfferingsStock);
            Assert.True(offline.Config.RestoreFoodHealingAndDisableTraceHeal);
            Assert.True(offline.Config.EnableLoopGuards);
            Assert.False(EchoTrialPolicy.EvaluateGameplayOverrides(shared, Enabled).Config.EnableOfferingsStock);
        }

        [Fact]
        public void RejectUnknownFramesInstancedSessionsAndMissingRequiredOptions()
        {
            var shared = SessionSafetySnapshot.FromFrame(false, 2, 2, false, false);
            var noGame = SessionSafetySnapshot.FromFrame(null, 1, 1, false, false);
            var instanced = SessionSafetySnapshot.FromFrame(false, 2, 2, false, true);
            Assert.False(EchoTrialPolicy.EvaluateGameplayOverrides(noGame, Enabled).Allowed);
            Assert.False(EchoTrialPolicy.EvaluateGameplayOverrides(instanced, Enabled).Allowed);
            Assert.False(EchoTrialPolicy.EvaluateGameplayOverrides(shared,
                new EchoTrialConfig { AllowMultiplayer = true, UnlockTrial1 = false }).Allowed);
            Assert.False(EchoTrialPolicy.EvaluateGameplayOverrides(shared,
                new EchoTrialConfig { AllowMultiplayer = true, DisableContentInstancing = false }).Allowed);
        }

        [Fact]
        public void ReportVerifiedPlayerChangesOnceEvenWithoutAMenuBetweenSessions()
        {
            var tracker = new SessionLifecycleTracker();
            tracker.EnterRealm();
            Assert.True(tracker.TryMarkFrameDiagnosticsLogged(1, 1, "multiplayer-allowed"));
            Assert.False(tracker.TryMarkFrameDiagnosticsLogged(1, 1, "multiplayer-allowed"));
            Assert.True(tracker.TryMarkFrameDiagnosticsLogged(1, 2, "multiplayer-allowed"));
            Assert.True(tracker.TryMarkFrameDiagnosticsLogged(2, 2, "multiplayer-allowed"));
            Assert.True(tracker.TryMarkFrameDiagnosticsLogged(1, 1, "multiplayer-allowed"));
            Assert.True(tracker.TryMarkFrameDiagnosticsLogged(1, 1, "waiting-for-session"));
        }
    }
}
