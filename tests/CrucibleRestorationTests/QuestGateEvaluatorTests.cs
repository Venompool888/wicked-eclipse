using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class QuestGateEvaluatorTests
    {
        [Fact]
        public void DefaultConfig_DefersTrialAndShopUnlocksUntilIntroAndLeavesBloodDoorNative()
        {
            var cfg = EchoTrialConfig.CreateDefault();

            // Built-in story entrance keeps trials, shop, and blood door native before Step055 completes.
            Assert.False(QuestGateEvaluator.EvaluateCondition(QuestGateEvaluator.Step011Unlock1stTrial, QuestGateEvaluator.QuestStepStateCompleted, false, cfg, true).ShouldOverride);
            Assert.False(QuestGateEvaluator.EvaluateCondition(QuestGateEvaluator.Step012Unlock2ndTrial, 2, false, cfg, true).ShouldOverride);
            Assert.False(QuestGateEvaluator.EvaluateCondition(QuestGateEvaluator.Step013Unlock3rdTrial, 2, false, cfg, true).ShouldOverride);
            Assert.False(QuestGateEvaluator.EvaluateCondition(QuestGateEvaluator.Step014Unlock4thTrial, 2, false, cfg, true).ShouldOverride);
            Assert.False(QuestGateEvaluator.EvaluateCondition(QuestGateEvaluator.Step040MakeBloodOffering, QuestGateEvaluator.QuestStepStateActive, false, cfg, true).ShouldOverride);
            Assert.False(QuestGateEvaluator.EvaluateCondition(QuestGateEvaluator.Step023UnlockShop, QuestGateEvaluator.QuestStepStateCompleted, false, cfg, true).ShouldOverride);

            var t1 = QuestGateEvaluator.EvaluateCondition(
                QuestGateEvaluator.Step011Unlock1stTrial,
                QuestGateEvaluator.QuestStepStateCompleted,
                invert: false,
                cfg,
                overridesAllowed: true,
                introComplete: true);
            Assert.True(t1.ShouldOverride);
            Assert.True(t1.ResultValue);
            Assert.Equal("Trial1", t1.RuleName);

            var t2 = QuestGateEvaluator.EvaluateCondition(QuestGateEvaluator.Step012Unlock2ndTrial, 2, false, cfg, true, introComplete: true);
            Assert.True(t2.ShouldOverride);
            Assert.True(t2.ResultValue);
            Assert.Equal("Trial2", t2.RuleName);
            Assert.False(QuestGateEvaluator.EvaluateCondition(QuestGateEvaluator.Step013Unlock3rdTrial, 2, false, cfg, true, introComplete: true).ShouldOverride);
            Assert.False(QuestGateEvaluator.EvaluateCondition(QuestGateEvaluator.Step014Unlock4thTrial, 2, false, cfg, true, introComplete: true).ShouldOverride);
            Assert.False(QuestGateEvaluator.EvaluateCondition(QuestGateEvaluator.Step040MakeBloodOffering, QuestGateEvaluator.QuestStepStateActive, false, cfg, true, introComplete: true).ShouldOverride);

            var shop = QuestGateEvaluator.EvaluateCondition(
                QuestGateEvaluator.Step023UnlockShop,
                QuestGateEvaluator.QuestStepStateCompleted,
                invert: false,
                cfg,
                overridesAllowed: true,
                introComplete: true);
            Assert.True(shop.ShouldOverride);
            Assert.True(shop.ResultValue);
            Assert.Equal("SeneschalShop", shop.RuleName);
        }

        [Fact]
        public void EvaluateCondition_MatchesExpectedStateAndRespectsInvert()
        {
            var cfg = new EchoTrialConfig { UnlockTrial1 = true, UnlockBloodDoor = true };

            // Inverted condition expecting Completed returns false because Trial1 virtual state is Completed after intro.
            var invertedTrial = QuestGateEvaluator.EvaluateCondition(
                QuestGateEvaluator.Step011Unlock1stTrial,
                QuestGateEvaluator.QuestStepStateCompleted,
                invert: true,
                cfg,
                overridesAllowed: true,
                introComplete: true);
            Assert.True(invertedTrial.ShouldOverride);
            Assert.False(invertedTrial.ResultValue);

            // Non-matching state checks pass through to original game state so quest progression isn't spoofed.
            var inactiveCheck = QuestGateEvaluator.EvaluateCondition(
                QuestGateEvaluator.Step011Unlock1stTrial,
                QuestGateEvaluator.QuestStepStateInactive,
                invert: false,
                cfg,
                overridesAllowed: true,
                introComplete: true);
            Assert.False(inactiveCheck.ShouldOverride);

            // BloodDoor stays native under built-in story entrance.
            var bloodActiveDefault = QuestGateEvaluator.EvaluateCondition(
                QuestGateEvaluator.Step040MakeBloodOffering,
                QuestGateEvaluator.QuestStepStateActive,
                invert: false,
                cfg,
                overridesAllowed: true,
                introComplete: true);
            Assert.False(bloodActiveDefault.ShouldOverride);

            var bloodCompletedCheck = QuestGateEvaluator.EvaluateCondition(
                QuestGateEvaluator.Step040MakeBloodOffering,
                QuestGateEvaluator.QuestStepStateCompleted,
                invert: false,
                cfg,
                overridesAllowed: true,
                introComplete: true);
            Assert.False(bloodCompletedCheck.ShouldOverride);

            var noStoryCfg = new EchoTrialConfig { UnlockAtriumAccess = false, UnlockBloodDoor = true };
            var invertedBloodActive = QuestGateEvaluator.EvaluateCondition(
                QuestGateEvaluator.Step040MakeBloodOffering,
                QuestGateEvaluator.QuestStepStateActive,
                invert: true,
                noStoryCfg,
                overridesAllowed: true);
            Assert.True(invertedBloodActive.ShouldOverride);
            Assert.False(invertedBloodActive.ResultValue);
        }

        [Fact]
        public void EvaluateIsQuestStepComplete_OverridesEnabledTrialsAndShopNotBloodDoor()
        {
            var cfg = new EchoTrialConfig
            {
                UnlockTrial1 = true,
                UnlockTrial2 = true,
                UnlockTrial3 = false,
                UnlockTrial4 = true,
                UnlockBloodDoor = true,
                UnlockSeneschalShop = true,
            };

            Assert.False(QuestGateEvaluator.EvaluateIsQuestStepComplete(QuestGateEvaluator.Step011Unlock1stTrial, cfg, true).ShouldOverride);
            Assert.False(QuestGateEvaluator.EvaluateIsQuestStepComplete(QuestGateEvaluator.Step012Unlock2ndTrial, cfg, true).ShouldOverride);
            Assert.False(QuestGateEvaluator.EvaluateIsQuestStepComplete(QuestGateEvaluator.Step023UnlockShop, cfg, true).ShouldOverride);

            Assert.True(QuestGateEvaluator.EvaluateIsQuestStepComplete(QuestGateEvaluator.Step011Unlock1stTrial, cfg, true, introComplete: true).ResultValue);
            Assert.True(QuestGateEvaluator.EvaluateIsQuestStepComplete(QuestGateEvaluator.Step012Unlock2ndTrial, cfg, true, introComplete: true).ResultValue);
            Assert.False(QuestGateEvaluator.EvaluateIsQuestStepComplete(QuestGateEvaluator.Step013Unlock3rdTrial, cfg, true, introComplete: true).ShouldOverride);
            Assert.True(QuestGateEvaluator.EvaluateIsQuestStepComplete(QuestGateEvaluator.Step014Unlock4thTrial, cfg, true, introComplete: true).ResultValue);
            Assert.True(QuestGateEvaluator.EvaluateIsQuestStepComplete(QuestGateEvaluator.Step023UnlockShop, cfg, true, introComplete: true).ResultValue);
            Assert.False(QuestGateEvaluator.EvaluateIsQuestStepComplete(QuestGateEvaluator.Step040MakeBloodOffering, cfg, true, introComplete: true).ShouldOverride);
        }

        [Fact]
        public void OverridesDisallowed_PassesThroughAllSteps()
        {
            var cfg = new EchoTrialConfig
            {
                UnlockTrial1 = true,
                UnlockTrial2 = true,
                UnlockTrial3 = true,
                UnlockTrial4 = true,
                UnlockBloodDoor = true,
                UnlockSeneschalShop = true,
            };

            Assert.False(QuestGateEvaluator.EvaluateCondition(QuestGateEvaluator.Step011Unlock1stTrial, 2, false, cfg, false).ShouldOverride);
            Assert.False(QuestGateEvaluator.EvaluateIsQuestStepComplete(QuestGateEvaluator.Step011Unlock1stTrial, cfg, false).ShouldOverride);
            Assert.False(QuestGateEvaluator.EvaluateCondition(QuestGateEvaluator.Step040MakeBloodOffering, 1, false, cfg, false).ShouldOverride);
            Assert.False(QuestGateEvaluator.EvaluateCondition(QuestGateEvaluator.Step023UnlockShop, 2, false, cfg, false).ShouldOverride);
        }

        [Theory]
        [InlineData(QuestGateEvaluator.Step011Unlock1stTrial, true)]
        [InlineData(QuestGateEvaluator.Step012Unlock2ndTrial, true)]
        [InlineData(QuestGateEvaluator.Step013Unlock3rdTrial, true)]
        [InlineData(QuestGateEvaluator.Step014Unlock4thTrial, true)]
        [InlineData(QuestGateEvaluator.Step040MakeBloodOffering, true)]
        [InlineData(QuestGateEvaluator.Step023UnlockShop, true)]
        [InlineData(0L, false)]
        [InlineData(QuestGateEvaluator.AllRoadsLead, false)]
        [InlineData(QuestGateEvaluator.Sacrament, false)]
        [InlineData(QuestGateEvaluator.Step010TalkWithElsaAtMarket, false)]
        [InlineData(QuestGateEvaluator.Step055TalkWithElsaInAtrium, false)]
        [InlineData(1234567890123456789L, false)]
        public void IsCrucibleStepGuid_MatchesOnlyTheSixCrucibleSteps(long stepGuid, bool expected)
        {
            Assert.Equal(expected, QuestGateEvaluator.IsCrucibleStepGuid(stepGuid));
        }

        [Fact]
        public void ShouldBypassElsaSpawnProximity_DefersMarketElsaWhileWhisperIsPresentOrUncertain()
        {
            Assert.True(QuestGateEvaluator.ShouldBypassElsaSpawnProximity(
                QuestGateEvaluator.ElsaMarket,
                QuestGateEvaluator.ElsaSacrament,
                storyEntranceAllowed: true,
                allRoadsRegistered: false,
                sacramentComplete: true,
                step010State: QuestGateEvaluator.QuestStepStateActive,
                whisperElsaPresentOrUncertain: false));

            Assert.False(QuestGateEvaluator.ShouldBypassElsaSpawnProximity(
                QuestGateEvaluator.ElsaMarket,
                QuestGateEvaluator.ElsaSacrament,
                storyEntranceAllowed: true,
                allRoadsRegistered: false,
                sacramentComplete: true,
                step010State: QuestGateEvaluator.QuestStepStateActive,
                whisperElsaPresentOrUncertain: true));
        }
    }
}
