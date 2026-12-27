using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class BossRushDropPolicyTests
    {
        private const int Trace = BossRushDropPolicy.CrucibleTraceContentType;
        private const long Trial2Key = QuestGateEvaluator.Step012Unlock2ndTrial;
        private const long Trial2Source = BossRushPolicy.Playlist;
        private const long NativeRaw = 3L << 16;

        [Fact]
        public void TraceMatchesTheOpenBetaEnumValue() => Assert.Equal(0, Trace);

        [Theory]
        [InlineData(0, true)]  // CrucibleTrace
        [InlineData(1, false)] // Gold
        [InlineData(2, false)] // CrucibleCurrency
        [InlineData(3, false)] // Health
        [InlineData(4, false)] // Experience
        [InlineData(5, false)] // ClassInsight
        [InlineData(-1, false)]
        [InlineData(6, false)]
        [InlineData(int.MaxValue, false)]
        public void OnlyTraceIsSuppressedInBossRush(int contentType, bool suppress)
        {
            Assert.Equal(suppress, BossRushDropPolicy.ShouldZeroEnemyDrop(true, contentType));
            Assert.Equal(suppress, BossRushDropPolicy.ShouldZeroEnemyDrop(EchoTrialConfig.CreateDefault(),
                TrialPhase.Open, Trial2Key, Trial2Source, contentType));
            Assert.Equal(suppress ? 0L : NativeRaw,
                BossRushDropPolicy.ResolveEnemyDropRawAmount(true, contentType, NativeRaw));

            Assert.False(BossRushDropPolicy.ShouldZeroEnemyDrop(false, contentType));
            Assert.Equal(NativeRaw, BossRushDropPolicy.ResolveEnemyDropRawAmount(false, contentType, NativeRaw));
        }

        [Theory]
        [InlineData(true, 1, TrialPhase.Open)]
        [InlineData(true, 1, TrialPhase.Locked)]
        [InlineData(false, 1, TrialPhase.Open)]
        [InlineData(false, 1, TrialPhase.Locked)]
        [InlineData(false, 2, TrialPhase.Open)]
        [InlineData(false, 2, TrialPhase.Locked)]
        [InlineData(false, 3, TrialPhase.Open)]
        [InlineData(false, 3, TrialPhase.Locked)]
        [InlineData(false, 4, TrialPhase.Open)]
        [InlineData(false, 4, TrialPhase.Locked)]
        public void ActiveTrial2SuppressesTraceOfflineAndOnline(bool offline, int active, TrialPhase phase)
        {
            var config = EchoTrialConfig.CreateDefault();
            var session = SessionSafetySnapshot.FromFrame(offline, active, active, matchmaking: false, instanced: false);
            var decision = EchoTrialPolicy.EvaluateGameplayOverrides(session, config);

            // Even an online private realm with only its first player uses the co-op rules.
            Assert.Equal(!offline, decision.IsCoop);
            Assert.Same(offline ? config : config.Cooperative, decision.Config);
            bool suppress = BossRushDropPolicy.ShouldZeroEnemyDrop(decision.Config, phase, Trial2Key, Trial2Source, Trace);
            Assert.True(suppress);
            Assert.Equal(0L, BossRushDropPolicy.ResolveEnemyDropRawAmount(suppress, Trace, NativeRaw));

            AssertPreserved(decision.Config, phase, QuestGateEvaluator.Step011Unlock1stTrial, CoopTrialPolicy.FirstPlaylist);
        }

        [Theory]
        [InlineData(Trial2Key, CoopTrialPolicy.FirstPlaylist)]
        [InlineData(Trial2Key, 1509816363606571268L)] // Old playlist GUID, now the fourth statue's.
        [InlineData(Trial2Key, 0L)]
        [InlineData(QuestGateEvaluator.Step011Unlock1stTrial, Trial2Source)]
        [InlineData(QuestGateEvaluator.Step013Unlock3rdTrial, Trial2Source)]
        [InlineData(0L, Trial2Source)]
        public void BothTrial2IdentifiersMustMatch(long playlistKey, long sourcePlaylist)
        {
            AssertPreserved(EchoTrialConfig.CreateDefault(), TrialPhase.Open, playlistKey, sourcePlaylist);
        }

        [Theory]
        [InlineData(TrialPhase.Generating)]
        [InlineData(TrialPhase.Resetting)]
        [InlineData(TrialPhase.Finished)]
        public void InactivePhasesPreserveTrace(TrialPhase phase)
        {
            AssertPreserved(EchoTrialConfig.CreateDefault(), phase, Trial2Key, Trial2Source);
        }

        [Fact]
        public void DisabledOrMissingConfigPreservesTrace()
        {
            AssertPreserved(new EchoTrialConfig { UnlockTrial2 = false }, TrialPhase.Open, Trial2Key, Trial2Source);
            AssertPreserved(new EchoTrialConfig { DisableContentInstancing = false }, TrialPhase.Open, Trial2Key, Trial2Source);
            AssertPreserved(null, TrialPhase.Open, Trial2Key, Trial2Source);
        }

        [Theory]
        [InlineData(TrialPhase.Open)]
        [InlineData(TrialPhase.Locked)]
        public void CoOpWithoutMultiplayerPermissionPreservesTrace(TrialPhase phase)
        {
            var config = new EchoTrialConfig { AllowMultiplayer = false };
            var session = SessionSafetySnapshot.FromFrame(false, 2, 2, matchmaking: false, instanced: false);
            var decision = EchoTrialPolicy.EvaluateGameplayOverrides(session, config);
            Assert.False(decision.Allowed);
            AssertPreserved(decision.Config, phase, Trial2Key, Trial2Source);
        }

        [Theory]
        [InlineData(0L)]
        [InlineData(1L)]
        [InlineData(NativeRaw)]
        [InlineData(1L << 48)]
        [InlineData(long.MaxValue)]
        public void RawAmountsAreZeroedOrPreservedWithoutConversion(long nativeRaw)
        {
            Assert.Equal(0L, BossRushDropPolicy.ResolveEnemyDropRawAmount(true, Trace, nativeRaw));
            Assert.Equal(nativeRaw, BossRushDropPolicy.ResolveEnemyDropRawAmount(false, Trace, nativeRaw));
            Assert.Equal(nativeRaw, BossRushDropPolicy.ResolveEnemyDropRawAmount(true, 3, nativeRaw));
        }

        private static void AssertPreserved(EchoTrialConfig config, TrialPhase phase, long key, long source)
        {
            bool suppress = BossRushDropPolicy.ShouldZeroEnemyDrop(config, phase, key, source, Trace);
            Assert.False(suppress);
            Assert.Equal(NativeRaw, BossRushDropPolicy.ResolveEnemyDropRawAmount(suppress, Trace, NativeRaw));
        }
    }
}
