using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class CoopPoolAdmissionTests
    {
        private const long First = CoopTrialPolicy.FirstPlaylist, Rush = BossRushPolicy.Playlist;
        private const long Key1 = QuestGateEvaluator.Step011Unlock1stTrial, Key2 = QuestGateEvaluator.Step012Unlock2ndTrial;
        private static readonly EchoTrialConfig Both = new();

        [Theory]
        [InlineData(First, Key1)]
        [InlineData(Rush, Key2)]
        public void ClearingTheStatueAfterInteractionCannotAuthorizeAQueuedDive(long source, long key)
        {
            TrialCheck? At(TrialPhase phase, long selected) =>
                CoopTrialPolicy.CheckPoolAdmission(Both, 3, 3, phase, source, selected);

            Assert.Equal(TrialCheck.Proceed, At(TrialPhase.Open, key));
            Assert.Equal(TrialCheck.WrongPlaylist, At(TrialPhase.Locked, 0));
            Assert.Equal(TrialCheck.Transition, At(TrialPhase.Resetting, 0));
            Assert.Equal(TrialCheck.WrongPlaylist, At(TrialPhase.Open, -1));
            Assert.Equal(TrialCheck.Proceed, At(TrialPhase.Open, key));
        }

        [Fact]
        public void EveryPhaseRequiresMatchingKnownSelectionOrLeavesUnrelatedPoolsAlone()
        {
            foreach (var phase in System.Enum.GetValues<TrialPhase>())
            foreach (var active in new[] { 0, 2, 3, 4 })
            foreach (var source in new[] { 0, -1, First, Rush })
            foreach (var key in new[] { 0, -1, Key1, Key2 })
            {
                TrialCheck? result = CoopTrialPolicy.CheckPoolAdmission(Both, active, 3, phase, source, key);
                if (source is not (First or Rush) && key is not (Key1 or Key2))
                    Assert.Null(result);
                else if (active != 3)
                    Assert.Equal(TrialCheck.PlayersChanging, result);
                else if (phase is not (TrialPhase.Open or TrialPhase.Locked))
                    Assert.Equal(TrialCheck.Transition, result);
                else if ((source, key) is (First, Key1) or (Rush, Key2))
                    Assert.Equal(TrialCheck.Proceed, result);
                else
                    Assert.Equal(TrialCheck.WrongPlaylist, result);
            }
        }

        [Fact]
        public void InactiveRestorationsDoNotClaimOtherPoolInteractions()
        {
            var config = new EchoTrialConfig { UnlockTrial1 = false, UnlockTrial2 = false };
            Assert.Null(CoopTrialPolicy.CheckPoolAdmission(config, 3, 3, TrialPhase.Open, Rush, Key2));
            Assert.Null(CoopTrialPolicy.CheckPoolAdmission(config, 3, 3, TrialPhase.Open, First, Key1));
            Assert.Null(CoopTrialPolicy.CheckPoolAdmission(null, 3, 3, TrialPhase.Open, Rush, Key2));
        }
    }
}
