using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public class EchoKnightRescueTests
    {
        private const long First = QuestGateEvaluator.Step011Unlock1stTrial;
        private const long Playlist = CoopTrialPolicy.FirstPlaylist;

        [Theory]
        [InlineData(9, CoopTrialPolicy.EchoKnightFloor, 9, true)]
        [InlineData(9, CoopTrialPolicy.EchoKnightFloor, 0, true)] // Ordinary in-place rescue
        [InlineData(8, CoopTrialPolicy.EchoKnightFloor, 9, false)]
        [InlineData(9, 0, 9, false)]
        [InlineData(9, 1, 9, false)]
        [InlineData(0, CoopTrialPolicy.EchoKnightFloor, 0, false)]
        public void LedgeRescueRequiresAnAllyInTheSameArena(int floor, long room, int ledgeFloor, bool expected)
        {
            Assert.Equal(expected, CoopTrialPolicy.RescueFloorMatches(floor, room, ledgeFloor));
        }

        [Theory]
        [InlineData(TrialPhase.Locked, First, Playlist, true)]
        [InlineData(TrialPhase.Locked, 9L, Playlist, false)]
        [InlineData(TrialPhase.Locked, First, 9L, false)]
        [InlineData(TrialPhase.Open, First, Playlist, false)]
        [InlineData(TrialPhase.Generating, First, Playlist, false)]
        [InlineData(TrialPhase.Resetting, First, Playlist, false)]
        [InlineData(TrialPhase.Finished, First, Playlist, false)]
        public void EchoKnightRescueRequiresTheMatchingSharedTrial(TrialPhase phase, long statue, long source, bool expected)
        {
            foreach (bool reentry in new[] { true, false })
            {
                var config = new EchoTrialConfig { AllowMultiplayer = true, AllowCoopReentry = reentry };
                var shared = SessionSafetySnapshot.FromFrame(false, 2, 2, false, false);
                var policy = EchoTrialPolicy.EvaluateGameplayOverrides(shared, config);
                Assert.Equal(expected, CoopTrialPolicy.AllowBossRescue(policy, phase, statue, source));
                Assert.Equal(expected, CoopTrialPolicy.AllowBossRescue(
                    EchoTrialPolicy.EvaluateGameplayOverrides(shared, EchoTrialConfig.CreateDefault()), phase, statue, source));
                Assert.False(CoopTrialPolicy.AllowBossRescue(
                    EchoTrialPolicy.EvaluateGameplayOverrides(shared, new EchoTrialConfig { AllowMultiplayer = false }), phase, statue, source));
                Assert.False(CoopTrialPolicy.AllowBossRescue(new PolicyDecision(config, "solo"), phase, statue, source));
            }
        }

        [Theory]
        [InlineData(true, false, 65537L, true)]
        [InlineData(true, false, 65536L, false)]
        [InlineData(true, false, 0L, false)]
        [InlineData(true, true, 65536L, true)]
        [InlineData(false, true, 131072L, false)]
        public void RescueUsesTheOrdinaryHealthThreshold(bool alive, bool infinite, long raw, bool expected)
        {
            Assert.Equal(expected, CoopTrialPolicy.CanPayRescueCost(alive, infinite, raw));
        }
    }
}
