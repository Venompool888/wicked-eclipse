using System;
using System.IO;
using CrucibleRestoration;
using CrucibleRestoration.Diagnostics;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class DirectSacrificePolicyTests
    {
        private static EchoTrialConfig EnabledSolo(bool unlockTrial1 = true, bool unlockTrial2 = true) => new EchoTrialConfig
        {
            DisableContentInstancing = true,
            UnlockTrial1 = unlockTrial1,
            UnlockTrial2 = unlockTrial2,
            UnlockTrial3 = true,
            UnlockTrial4 = true,
        };

        private static EchoTrialConfig EnabledCoop(bool unlockTrial2 = true) => new EchoTrialConfig
        {
            AllowMultiplayer = true,
            DisableContentInstancing = true,
            UnlockTrial1 = true,
            UnlockTrial2 = unlockTrial2,
        }.Normalize().Cooperative;

        [Fact]
        public void BuiltInOnAcrossDefaultNormalizeAndCooperative()
        {
            var def = EchoTrialConfig.CreateDefault();
            Assert.True(def.DirectAltarBloodSacrifice);
            Assert.True(def.Normalize().DirectAltarBloodSacrifice);
            Assert.True(def.Cooperative.DirectAltarBloodSacrifice);
            Assert.Contains("directSacrifice=True", def.FormatSummary());

            var coop = new EchoTrialConfig { AllowMultiplayer = true };
            Assert.True(coop.Normalize().DirectAltarBloodSacrifice);
            Assert.True(coop.Cooperative.DirectAltarBloodSacrifice);
            Assert.Contains("directSacrifice=True", coop.FormatSummary());
        }

        [Fact]
        public void AltarDiagnosticsDistinguishNativeRefusalFromPendingOfferingsPerStatueAndRealm()
        {
            var tracker = new SessionLifecycleTracker();
            tracker.EnterRealm();
            Assert.True(tracker.TryReportAltarCheck(17, false, null, false, hero: 1));
            Assert.False(tracker.TryReportAltarCheck(17, false, null, false, hero: 1));
            Assert.True(tracker.TryReportAltarCheck(18, false, null, false, hero: 1));
            Assert.True(tracker.TryReportAltarCheck(17, true, null, false, hero: 1));
            Assert.True(tracker.TryReportAltarCheck(17, true, 0, false, hero: 1));
            Assert.True(tracker.TryReportAltarCheck(17, true, 0, true, hero: 1));
            Assert.True(tracker.TryReportAltarCheck(17, true, 123, false, hero: 1));
            Assert.True(tracker.TryReportAltarCheck(17, true, null, false, hero: 2));
            Assert.False(tracker.TryReportAltarCheck(17, true, 123, false, hero: 1));
            Assert.False(tracker.TryReportAltarCheck(17, true, null, false, hero: 2));
            Assert.True(tracker.TryReportAltarCheck(17, true, 0, false, hero: 1));
            tracker.ExitToMenu();
            tracker.EnterRealm();
            Assert.True(tracker.TryReportAltarCheck(17, true, 0, false, hero: 1));
        }

        [Fact]
        public void AltarDiagnosticsKeyByRawEntityHeroVersionAndDeduplicateAllowedAndStep()
        {
            var tracker = new SessionLifecycleTracker();
            tracker.EnterRealm();
            const long statueV1 = (1L << 32) | 17L;
            const long statueV2 = (2L << 32) | 17L;
            const long heroV1 = (1L << 32) | 1L;
            const long heroV2 = (2L << 32) | 1L;

            Assert.True(tracker.TryReportAltarCheck(statueV1, true, 0, false, heroV1, allowed: true, step: QuestGateEvaluator.Step011Unlock1stTrial));
            Assert.False(tracker.TryReportAltarCheck(statueV1, true, 0, false, heroV1, allowed: true, step: QuestGateEvaluator.Step011Unlock1stTrial));
            Assert.True(tracker.TryReportAltarCheck(statueV2, true, 0, false, heroV1, allowed: true, step: QuestGateEvaluator.Step011Unlock1stTrial));
            Assert.True(tracker.TryReportAltarCheck(statueV1, true, 0, false, heroV2, allowed: true, step: QuestGateEvaluator.Step011Unlock1stTrial));
            Assert.True(tracker.TryReportAltarCheck(statueV1, true, 0, false, heroV1, allowed: false, step: QuestGateEvaluator.Step011Unlock1stTrial));
            Assert.True(tracker.TryReportAltarCheck(statueV1, true, 0, false, heroV1, allowed: true, step: QuestGateEvaluator.Step012Unlock2ndTrial));
        }

        [Fact]
        public void BaselineOfferingIsCommonTierLevelOne()
        {
            Assert.Equal(EchoTrialPolicy.CrucibleOfferingCommonGuid, DirectSacrificePolicy.BaselineOfferingGuid);
            Assert.Equal(401081939122295075L, DirectSacrificePolicy.BaselineOfferingGuid);
            Assert.True(EchoTrialPolicy.TryGetOffering(DirectSacrificePolicy.BaselineOfferingGuid, out var offering));
            Assert.Equal(1, offering.TierRank);
        }

        [Fact]
        public void HookInstallationCoversDefaultSoloCoopAndBossRushConfigs()
        {
            Assert.False(DirectSacrificePolicy.ShouldInstallAltarHooks(null));
            Assert.False(DirectSacrificePolicy.ShouldInstallOfferingHook(null));

            var defaultSolo = EchoTrialConfig.CreateDefault();
            Assert.True(DirectSacrificePolicy.ShouldInstallAltarHooks(defaultSolo));
            Assert.True(DirectSacrificePolicy.ShouldInstallOfferingHook(defaultSolo));

            var coopDefault = new EchoTrialConfig { AllowMultiplayer = true };
            Assert.True(DirectSacrificePolicy.ShouldInstallAltarHooks(coopDefault));
            Assert.True(DirectSacrificePolicy.ShouldInstallOfferingHook(coopDefault));

            var bossRushDefault = new EchoTrialConfig { UnlockTrial2 = true };
            Assert.True(DirectSacrificePolicy.ShouldInstallAltarHooks(bossRushDefault));
            Assert.True(DirectSacrificePolicy.ShouldInstallOfferingHook(bossRushDefault));
        }

        [Fact]
        public void EligibleStatuesIncludeOnlyTrial1AndReadyTrial2InSoloAndCoop()
        {
            var solo = EnabledSolo();
            Assert.True(DirectSacrificePolicy.IsEligibleStatue(solo, QuestGateEvaluator.Step011Unlock1stTrial));
            Assert.True(DirectSacrificePolicy.IsEligibleStatue(solo, QuestGateEvaluator.Step012Unlock2ndTrial, bossRushReady: true));
            Assert.False(DirectSacrificePolicy.IsEligibleStatue(solo, QuestGateEvaluator.Step012Unlock2ndTrial, bossRushReady: false));

            var coop = EnabledCoop();
            Assert.True(DirectSacrificePolicy.IsEligibleStatue(coop, QuestGateEvaluator.Step011Unlock1stTrial));
            Assert.True(DirectSacrificePolicy.IsEligibleStatue(coop, QuestGateEvaluator.Step012Unlock2ndTrial, bossRushReady: true));
            Assert.False(DirectSacrificePolicy.IsEligibleStatue(coop, QuestGateEvaluator.Step012Unlock2ndTrial, bossRushReady: false));

            // Trial 1 disabled
            var noT1 = EnabledSolo(unlockTrial1: false, unlockTrial2: true);
            Assert.False(DirectSacrificePolicy.IsEligibleStatue(noT1, QuestGateEvaluator.Step011Unlock1stTrial));
            Assert.True(DirectSacrificePolicy.IsEligibleStatue(noT1, QuestGateEvaluator.Step012Unlock2ndTrial));

            // Trial 2 disabled or legacy pool disabled (BossRushPolicy.Enabled requires DisableContentInstancing)
            var noT2 = EnabledSolo(unlockTrial1: true, unlockTrial2: false);
            Assert.False(DirectSacrificePolicy.IsEligibleStatue(noT2, QuestGateEvaluator.Step012Unlock2ndTrial));
            var noLegacy = new EchoTrialConfig { UnlockTrial2 = true, DisableContentInstancing = false };
            Assert.False(DirectSacrificePolicy.IsEligibleStatue(noLegacy, QuestGateEvaluator.Step012Unlock2ndTrial));

            // Null config fails closed
            Assert.False(DirectSacrificePolicy.IsEligibleStatue(null, QuestGateEvaluator.Step011Unlock1stTrial));
            Assert.False(DirectSacrificePolicy.IsEligibleStatue(null, QuestGateEvaluator.Step012Unlock2ndTrial));
        }

        [Theory]
        [InlineData(QuestGateEvaluator.Step013Unlock3rdTrial)]
        [InlineData(QuestGateEvaluator.Step014Unlock4thTrial)]
        [InlineData(QuestGateEvaluator.Step040MakeBloodOffering)]
        [InlineData(QuestGateEvaluator.Step023UnlockShop)]
        [InlineData(0L)]
        [InlineData(999999999999L)]
        public void NeverBridgesTrial3Trial4OrUnknownStatues(long statueStep)
        {
            var solo = EnabledSolo();
            Assert.False(DirectSacrificePolicy.IsConfiguredStatue(solo, statueStep));
            Assert.False(DirectSacrificePolicy.IsEligibleStatue(solo, statueStep));
            Assert.False(DirectSacrificePolicy.ShouldBlockAltarCanInteract(solo, statueStep, QuestGateEvaluator.Step011Unlock1stTrial, true));
            Assert.Equal(DirectSacrificeDecision.PassThrough,
                DirectSacrificePolicy.EvaluateAltarInteract(solo, statueStep, true, false, 0, false));
            Assert.Equal(DirectSacrificeDecision.PassThrough,
                DirectSacrificePolicy.EvaluateRunOffering(solo, statueStep, false, TrialCheck.Proceed));
        }

        [Fact]
        public void BlocksCanInteractAndReOfferingWhenPendingPlaylistOrEncounterExists()
        {
            var cfg = EnabledSolo();

            // Clear state: prompt visible, direct offer allowed
            Assert.False(DirectSacrificePolicy.ShouldBlockAltarCanInteract(cfg, QuestGateEvaluator.Step011Unlock1stTrial, 0, false));
            Assert.False(DirectSacrificePolicy.ShouldBlockAltarCanInteract(cfg, QuestGateEvaluator.Step012Unlock2ndTrial, 0, false));
            Assert.Equal(DirectSacrificeDecision.DirectOffer,
                DirectSacrificePolicy.EvaluateAltarInteract(cfg, QuestGateEvaluator.Step011Unlock1stTrial, true, false, 0, false));
            Assert.Equal(DirectSacrificeDecision.DirectOffer,
                DirectSacrificePolicy.EvaluateAltarInteract(cfg, QuestGateEvaluator.Step012Unlock2ndTrial, true, false, 0, false, bossRushReady: true));

            // Pending playlist blocks both Trial 1 and Trial 2 altars
            Assert.True(DirectSacrificePolicy.ShouldBlockAltarCanInteract(cfg, QuestGateEvaluator.Step011Unlock1stTrial, QuestGateEvaluator.Step011Unlock1stTrial, false));
            Assert.True(DirectSacrificePolicy.ShouldBlockAltarCanInteract(cfg, QuestGateEvaluator.Step012Unlock2ndTrial, QuestGateEvaluator.Step011Unlock1stTrial, false));
            Assert.Equal(DirectSacrificeDecision.Block,
                DirectSacrificePolicy.EvaluateAltarInteract(cfg, QuestGateEvaluator.Step011Unlock1stTrial, true, false, QuestGateEvaluator.Step011Unlock1stTrial, false));
            Assert.Equal(DirectSacrificeDecision.Block,
                DirectSacrificePolicy.EvaluateAltarInteract(cfg, QuestGateEvaluator.Step012Unlock2ndTrial, true, false, QuestGateEvaluator.Step012Unlock2ndTrial, false));

            // Pending encounter blocks both Trial 1 and Trial 2 altars
            Assert.True(DirectSacrificePolicy.ShouldBlockAltarCanInteract(cfg, QuestGateEvaluator.Step011Unlock1stTrial, 0, true));
            Assert.True(DirectSacrificePolicy.ShouldBlockAltarCanInteract(cfg, QuestGateEvaluator.Step012Unlock2ndTrial, 0, true));
            Assert.Equal(DirectSacrificeDecision.Block,
                DirectSacrificePolicy.EvaluateAltarInteract(cfg, QuestGateEvaluator.Step011Unlock1stTrial, true, false, 0, true));
            Assert.Equal(DirectSacrificeDecision.Block,
                DirectSacrificePolicy.EvaluateAltarInteract(cfg, QuestGateEvaluator.Step012Unlock2ndTrial, true, false, 0, true));

            // CanInteract false, run in progress, or Boss Rush not ready all fail closed (Block)
            Assert.Equal(DirectSacrificeDecision.Block,
                DirectSacrificePolicy.EvaluateAltarInteract(cfg, QuestGateEvaluator.Step011Unlock1stTrial, false, false, 0, false));
            Assert.Equal(DirectSacrificeDecision.Block,
                DirectSacrificePolicy.EvaluateAltarInteract(cfg, QuestGateEvaluator.Step011Unlock1stTrial, true, true, 0, false));
            Assert.Equal(DirectSacrificeDecision.Block,
                DirectSacrificePolicy.EvaluateAltarInteract(cfg, QuestGateEvaluator.Step012Unlock2ndTrial, true, false, 0, false, bossRushReady: false));
        }

        [Fact]
        public void EvaluateRunOfferingEnforcesProceedRunStateAndBossRushReadiness()
        {
            var cfg = EnabledCoop();

            Assert.Equal(DirectSacrificeDecision.DirectOffer,
                DirectSacrificePolicy.EvaluateRunOffering(cfg, QuestGateEvaluator.Step011Unlock1stTrial, false, TrialCheck.Proceed));
            Assert.Equal(DirectSacrificeDecision.DirectOffer,
                DirectSacrificePolicy.EvaluateRunOffering(cfg, QuestGateEvaluator.Step012Unlock2ndTrial, false, TrialCheck.Proceed, bossRushReady: true));

            Assert.Equal(DirectSacrificeDecision.Block,
                DirectSacrificePolicy.EvaluateRunOffering(cfg, QuestGateEvaluator.Step011Unlock1stTrial, true, TrialCheck.Proceed));
            Assert.Equal(DirectSacrificeDecision.Block,
                DirectSacrificePolicy.EvaluateRunOffering(cfg, QuestGateEvaluator.Step011Unlock1stTrial, false, TrialCheck.AlreadyOffered));
            Assert.Equal(DirectSacrificeDecision.Block,
                DirectSacrificePolicy.EvaluateRunOffering(cfg, QuestGateEvaluator.Step011Unlock1stTrial, false, TrialCheck.PlayersChanging));
            Assert.Equal(DirectSacrificeDecision.Block,
                DirectSacrificePolicy.EvaluateRunOffering(cfg, QuestGateEvaluator.Step011Unlock1stTrial, false, TrialCheck.Transition));
            Assert.Equal(DirectSacrificeDecision.Block,
                DirectSacrificePolicy.EvaluateRunOffering(cfg, QuestGateEvaluator.Step012Unlock2ndTrial, false, TrialCheck.MissingFloor, bossRushReady: false));
            Assert.Equal(DirectSacrificeDecision.Block,
                DirectSacrificePolicy.EvaluateRunOffering(cfg, QuestGateEvaluator.Step012Unlock2ndTrial, false, TrialCheck.Proceed, bossRushReady: false));

            Assert.Equal(DirectSacrificeDecision.PassThrough,
                DirectSacrificePolicy.EvaluateRunOffering(null, QuestGateEvaluator.Step011Unlock1stTrial, false, TrialCheck.Proceed));
        }

        [Fact]
        public void CoopParityIncludesBuiltInDirectSacrificeFlag()
        {
            var directCfg = new EchoTrialConfig
            {
                AllowMultiplayer = true,
                UnlockTrial1 = true,
                DisableContentInstancing = true,
                UnlockTrial2 = true,
                AllowCoopReentry = true,
            };
            var direct = CoopConfigParity.Compute(directCfg);
            Assert.Equal(direct, CoopConfigParity.Compute(directCfg.Cooperative));
            Assert.Contains("story=1 directSacrifice=1", direct.Flags);

            var noAtriumCfg = new EchoTrialConfig
            {
                AllowMultiplayer = true,
                UnlockTrial1 = true,
                DisableContentInstancing = true,
                UnlockTrial2 = true,
                AllowCoopReentry = true,
                UnlockAtriumAccess = false,
            };
            var noAtrium = CoopConfigParity.Compute(noAtriumCfg);
            Assert.NotEqual(direct.Hash, noAtrium.Hash);
            Assert.DoesNotContain("story=1", noAtrium.Flags);
            Assert.Contains("directSacrifice=1", noAtrium.Flags);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MelonReportAndRecordedRulesAgreeOnDirectSacrificeAndCatchPeerMismatch(bool withStoryEntrance)
        {
            var config = new EchoTrialConfig
            {
                AllowMultiplayer = true,
                UnlockAtriumAccess = withStoryEntrance,
            };
            var rules = CoopTraceFormat.Rules(config.Cooperative);
            Assert.True(CoopTraceFormat.Valid(rules));
            Assert.Contains("directSacrifice=True", rules);

            string melonLog = string.Join(Environment.NewLine, new[]
            {
                "[00:00:01.000] Game Name: NoRestForTheWicked",
                "[00:00:01.001] Unity Version: 6000.3.30f1",
                "[00:00:02.000] [Crucible_Restoration] Crucible Restoration v1.0.0 initializing",
                "[00:00:02.001] [Crucible_Restoration] Build: 1.0.0 | abc1234 (main, clean) | 2026-12-26 20:30 |",
                "[00:00:02.002] [Crucible_Restoration] Target: OpenBeta Build 27653031 | CLR=6.0.0 | x64=True",
                "[00:00:02.003] [Crucible_Restoration] Config: " + config.FormatSummary(),
                "[00:00:02.100] [Crucible_Restoration] [hooks] All OpenBeta CrucibleRestoration Harmony + NativeHook detours installed cleanly.",
                "[00:00:03.000] [Crucible_Restoration] [direct-offer] frame=100 hero=4 key=2251363314814285506 offering=401081939122295075 level=1",
                "[00:00:03.001] [Crucible_Restoration] " + CoopTraceTests.Offer,
                "[00:00:03.002] [Crucible_Restoration] " + CoopTraceTests.Paid,
            });

            var report = CoopReport.FromMelon(new StringReader(melonLog));
            Assert.False(report.HasLoss);
            Assert.Equal(rules, report.Find("[rules]"));

            var legacyReport = CoopReport.FromMelon(new StringReader(melonLog.Replace("directSacrifice=True, ", "")));
            Assert.DoesNotContain("directSacrifice=True", legacyReport.Find("[rules]"));
            Assert.Contains("配置不同", CoopComparison.Compare(report, legacyReport).Describe());
        }

        [Fact]
        public void TraceFormatRejectsOutOfOrderOrDuplicateDirectSacrificeRule()
        {
            const string prefix = CoopTraceTests.Rules +
                " food=True noPenalties=True reentry=False dropEchoBag=False keepEchoBoons=False reduceTrialEnemyStats=False";
            Assert.True(CoopTraceFormat.Valid(prefix + " directSacrifice=True trial2=False"));
            Assert.True(CoopTraceFormat.Valid(prefix + " storyEntrance=True directSacrifice=True trial2=False"));
            Assert.False(CoopTraceFormat.Valid(prefix + " directSacrifice=True storyEntrance=True trial2=False"));
            Assert.False(CoopTraceFormat.Valid(prefix + " directSacrifice=True directSacrifice=False trial2=False"));
            Assert.False(CoopTraceFormat.Valid(CoopTraceTests.Rules + " directSacrifice=True"));
        }

        [Fact]
        public void StatueMutexAllowsSelfAndBlocksOtherPlayerHoldingStatue()
        {
            Assert.Equal(StatueMutexDecision.MissingCallerSlot,
                DirectSacrificePolicy.EvaluateStatueMutex(null, out ulong prevNull));
            Assert.Equal(0UL, prevNull);

            Assert.Equal(StatueMutexDecision.MissingCallerSlot,
                DirectSacrificePolicy.EvaluateStatueMutex(Array.Empty<StatueSlotState>(), out _));

            // Solo caller without statue
            Assert.Equal(StatueMutexDecision.Allow,
                DirectSacrificePolicy.EvaluateStatueMutex(new[]
                {
                    new StatueSlotState(isCaller: true, holdingStatue: false, statueRaw: 0),
                }, out ulong prevEmpty));
            Assert.Equal(0UL, prevEmpty);

            // Caller already holding statue preserves previous handle for rollback
            Assert.Equal(StatueMutexDecision.Allow,
                DirectSacrificePolicy.EvaluateStatueMutex(new[]
                {
                    new StatueSlotState(isCaller: true, holdingStatue: true, statueRaw: 0x00000002_00000011UL),
                    new StatueSlotState(isCaller: false, holdingStatue: false, statueRaw: 0),
                }, out ulong prevSelf));
            Assert.Equal(0x00000002_00000011UL, prevSelf);

            // Another player holding a statue blocks caller even if caller is free
            Assert.Equal(StatueMutexDecision.BlockedByOtherPlayer,
                DirectSacrificePolicy.EvaluateStatueMutex(new[]
                {
                    new StatueSlotState(isCaller: true, holdingStatue: false, statueRaw: 0),
                    new StatueSlotState(isCaller: false, holdingStatue: true, statueRaw: 0x00000003_00000022UL),
                }, out _));

            // Another player holding a statue still blocks even if caller also holds one
            Assert.Equal(StatueMutexDecision.BlockedByOtherPlayer,
                DirectSacrificePolicy.EvaluateStatueMutex(new[]
                {
                    new StatueSlotState(isCaller: true, holdingStatue: true, statueRaw: 0x00000001_00000005UL),
                    new StatueSlotState(isCaller: false, holdingStatue: true, statueRaw: 0x00000003_00000022UL),
                }, out _));

            // Missing caller slot when only peers are present
            Assert.Equal(StatueMutexDecision.MissingCallerSlot,
                DirectSacrificePolicy.EvaluateStatueMutex(new[]
                {
                    new StatueSlotState(isCaller: false, holdingStatue: false, statueRaw: 0),
                }, out _));
        }

        [Fact]
        public void OfferingInitPlanAndExpectedOffsetsMatchOpenBetaContract()
        {
            const ulong statueRaw = 0x00000004_0000002AUL;
            var plan = DirectSacrificePolicy.CreateOfferingInitPlan(statueRaw);
            Assert.Equal(0UL, plan.EncounterIdLow);
            Assert.Equal(0UL, plan.EncounterIdHigh);
            Assert.Equal(DirectSacrificePolicy.BaselineOfferingGuid, plan.OfferingGuid);
            Assert.Equal(401081939122295075L, plan.OfferingGuid);
            Assert.Equal(statueRaw, plan.StatueRaw);
            Assert.Equal(0, plan.OfferingLevel);
            Assert.False(plan.KeepActionExecutionId);

            Assert.True(DirectSacrificePolicy.HasExpectedInstanceOffsets(0x58, 0x30, 0x40, 0x48, 0x50));
            Assert.False(DirectSacrificePolicy.HasExpectedInstanceOffsets(0x60, 0x30, 0x40, 0x48, 0x50));
            Assert.False(DirectSacrificePolicy.HasExpectedInstanceOffsets(0x58, 0x34, 0x40, 0x48, 0x50));
            Assert.False(DirectSacrificePolicy.HasExpectedInstanceOffsets(0x58, 0x30, 0x44, 0x48, 0x50));
            Assert.False(DirectSacrificePolicy.HasExpectedInstanceOffsets(0x58, 0x30, 0x40, 0x4C, 0x50));
            Assert.False(DirectSacrificePolicy.HasExpectedInstanceOffsets(0x58, 0x30, 0x40, 0x48, 0x54));
        }

        [Theory]
        [InlineData(7, -1, -2, true, false, false)]
        [InlineData(-1, -1, -2, true, false, true)]
        [InlineData(-2, -1, -2, true, false, true)]
        [InlineData(7, -1, -2, false, false, true)]
        [InlineData(7, -1, -2, true, true, true)]
        [InlineData(0, 0, -1, false, true, true)]
        public void ShouldRollbackStatueHandlesInvalidBlockedMissingCallbackAndExceptions(
            int executionId,
            int invalidId,
            int blockedId,
            bool callbackInvoked,
            bool threw,
            bool expectedRollback)
        {
            Assert.Equal(expectedRollback,
                DirectSacrificePolicy.ShouldRollbackStatue(executionId, invalidId, blockedId, callbackInvoked, threw));
        }
    }
}
