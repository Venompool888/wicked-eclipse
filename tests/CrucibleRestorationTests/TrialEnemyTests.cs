using System;
using CrucibleRestoration;
using CrucibleRestoration.Diagnostics;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class TrialEnemyTests
    {
        private const long One = 65536;
        private const long First = QuestGateEvaluator.Step011Unlock1stTrial;
        private const long Playlist = CoopTrialPolicy.FirstPlaylist;

        private static PolicyDecision Rules(int players, bool enable, bool allowCoop = true, bool offline = false) =>
            EchoTrialPolicy.EvaluateGameplayOverrides(
                SessionSafetySnapshot.FromFrame(offline, players, players, false, false),
                new EchoTrialConfig { AllowMultiplayer = allowCoop, ReduceTrialEnemyStats = enable }.Normalize());

        [Theory]
        [InlineData(1, 1, TrialPhase.Open)]
        [InlineData(2, 2, TrialPhase.Open)]
        [InlineData(2, 2, TrialPhase.Locked)]
        [InlineData(2, 1, TrialPhase.Locked)]
        [InlineData(3, 3, TrialPhase.Locked)]
        [InlineData(4, 4, TrialPhase.Locked)]
        public void FirstWaveUsesTheSameRuleWithLegacyAndCurrentPreferences(int active, int connected, TrialPhase phase)
        {
            var shared = SessionSafetySnapshot.FromFrame(false, active, connected, false, false);
            var legacy = new EchoTrialConfig { AllowMultiplayer = true, AllowCoopReentry = true };
            var current = new EchoTrialConfig
            {
                AllowMultiplayer = true, AllowCoopReentry = true, UnlockTrial2 = true, CoopDiagnostics = true,
                DropEchoBag = true, KeepEchoBoons = true, ReduceTrialEnemyStats = true
            };

            bool Scales(EchoTrialConfig config) => TrialEnemyPolicy.Enabled(
                EchoTrialPolicy.EvaluateGameplayOverrides(shared, config.Normalize()), phase, First, Playlist);

            Assert.True(legacy.HookEnemyStats);
            Assert.True(current.HookEnemyStats);
            Assert.Equal(Scales(legacy), Scales(current));
            Assert.False(Scales(current));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OfflineReductionSurvivesChangingRealmsWithoutRestart(bool allowCoop)
        {
            var config = new EchoTrialConfig { AllowMultiplayer = allowCoop, ReduceTrialEnemyStats = true }.Normalize();
            foreach (bool offline in new[] { true, false, true })
            {
                var session = SessionSafetySnapshot.FromFrame(offline, 1, 1, false, false);
                var policy = EchoTrialPolicy.EvaluateGameplayOverrides(session, config);
                Assert.Equal(offline, TrialEnemyPolicy.Enabled(policy, TrialPhase.Open, First, Playlist));
                Assert.Equal(offline, TrialEnemyPolicy.Enabled(policy, TrialPhase.Locked, First, Playlist));
            }
            Assert.True(config.ReduceTrialEnemyStats);
            Assert.False(config.Cooperative.ReduceTrialEnemyStats);
            Assert.Equal(600 * One, 800 * (One + TrialEnemyPolicy.HealthDeltaRaw));
            Assert.Equal(39 * One, TrialEnemyPolicy.DamageRaw(52 * One));
        }

        [Fact]
        public void DoesNotEnableOtherTrialsOrBypassSessionPreferences()
        {
            var def = EchoTrialConfig.CreateDefault();
            Assert.True(def.ReduceTrialEnemyStats);
            Assert.True(def.HookEnemyStats);
            Assert.False(def.Cooperative.ReduceTrialEnemyStats);
            Assert.False(def.ReportEnemyReduction);
            Assert.False(new EchoTrialConfig { AllowMultiplayer = false, ReduceTrialEnemyStats = false }.HookEnemyStats);
            Assert.True(new EchoTrialConfig { ReduceTrialEnemyStats = true }.HookEnemyStats);
            Assert.False(TrialEnemyPolicy.Enabled(Rules(1, false, true, true), TrialPhase.Locked, First, Playlist));
            Assert.False(TrialEnemyPolicy.Enabled(Rules(2, true, true, true), TrialPhase.Locked, First, Playlist));
            Assert.False(TrialEnemyPolicy.Enabled(Rules(2, false), TrialPhase.Locked, First, Playlist));
            Assert.False(TrialEnemyPolicy.Enabled(Rules(2, true, false), TrialPhase.Locked, First, Playlist));
            foreach (bool offline in new[] { true, false })
            {
                var policy = Rules(1, true, true, offline);
                Assert.False(TrialEnemyPolicy.Enabled(policy, TrialPhase.Locked, First, 0));
                Assert.False(TrialEnemyPolicy.Enabled(policy, TrialPhase.Locked, 0, Playlist));
                Assert.False(TrialEnemyPolicy.Enabled(policy, TrialPhase.Locked, QuestGateEvaluator.Step012Unlock2ndTrial, Playlist));
                foreach (var phase in new[] { TrialPhase.Generating, TrialPhase.Resetting, TrialPhase.Finished })
                    Assert.False(TrialEnemyPolicy.Enabled(policy, phase, First, Playlist));
            }
        }

        [Fact]
        public void FixedPointDamageMatchesNativeRoundingWithoutOverflow()
        {
            for (long raw = 0; raw <= 4096; raw++)
                Assert.Equal((raw * 3 + 2) / 4, TrialEnemyPolicy.DamageRaw(raw));
            Assert.Equal(-One, TrialEnemyPolicy.DamageRaw(-One));
            Assert.Equal(6917529027641081855L, TrialEnemyPolicy.DamageRaw(long.MaxValue));
        }

        [Fact]
        public void EnemySamplesBoundRepeatedCacheRebuildsAndRestartWithTheSession()
        {
            var tracker = new SessionLifecycleTracker();
            tracker.EnterRealm();
            Assert.True(tracker.TryReportEnemyStats(3780, 10, 100, 0, 49152));
            Assert.False(tracker.TryReportEnemyStats(3781, 10, 100, 0, 49152));
            Assert.True(tracker.TryReportEnemyStats(3803, 10, 90, 0, 49152));
            for (int i = 0; i < 30; ++i)
                Assert.True(tracker.TryReportEnemyStats(3803, 10, 90, i + 1, 49152));
            Assert.False(tracker.TryReportEnemyStats(3810, 11, 90, 0, 49152));
            Assert.True(tracker.TryReportEnemyStats(4200, 11, 90, 0, 49152));
            tracker.ExitToMenu();
            tracker.EnterRealm();
            Assert.True(tracker.TryReportEnemyStats(4200, 11, 90, 0, 49152));
        }

        [Fact]
        public void DiagnosticsReportEffectiveSharedRulesWithoutChangingOfflineSettings()
        {
            var config = new EchoTrialConfig
            {
                AllowMultiplayer = true, DropEchoBag = true, KeepEchoBoons = true, ReduceTrialEnemyStats = true, UnlockTrial2 = false
            }.Normalize();
            var row = CoopTraceFormat.Rules(config);
            Assert.True(CoopTraceFormat.Valid(row));
            Assert.EndsWith("dropEchoBag=True keepEchoBoons=True reduceTrialEnemyStats=False storyEntrance=True directSacrifice=True trial2=False", row);
            Assert.Contains("reduceTrialEnemyStats=False", config.FormatSummary());
            Assert.Contains("offlineReduceTrialEnemyStats=True", config.FormatSummary());
        }
    }
}
