using CrucibleRestoration;
using CrucibleRestoration.Diagnostics;
using Xunit;

namespace CrucibleRestorationTests
{
    public class ModifierTraceTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void LoggingPreferencesNeverChangeSharedSimulationHooks(bool rush)
        {
            foreach (bool verbose in new[] { false, true })
            foreach (bool trace in new[] { false, true })
            {
                var config = new EchoTrialConfig
                {
                    AllowMultiplayer = true, AllowCoopReentry = true, UnlockTrial2 = rush,
                    ReduceTrialEnemyStats = true, DropEchoBag = true, KeepEchoBoons = true,
                    CoopDiagnostics = trace, DiagnosticLogging = verbose
                }.Normalize();
                foreach (var rules in new[] { config, config.Cooperative })
                {
                    Assert.False(rules.HookModifierAdds);
                    Assert.Equal(rush, rules.HookBossRushCoop);
                    Assert.Equal(trace, rules.CoopDiagnostics);
                    Assert.True(rules.HookEnemyStats);
                }
                Assert.True(config.ReduceTrialEnemyStats);
                Assert.False(config.Cooperative.ReduceTrialEnemyStats);
            }
        }

        [Fact]
        public void NativeModifierTracingRequiresAnExplicitSoloDiagnosticLaunch()
        {
            Assert.False(EchoTrialConfig.CreateDefault().HookModifierAdds);
            Assert.False(new EchoTrialConfig { CoopDiagnostics = true, UnlockTrial2 = true }.HookModifierAdds);
            var solo = new EchoTrialConfig { AllowMultiplayer = false, CoopDiagnostics = true, UnlockTrial2 = true };
            Assert.True(solo.HookModifierAdds);
            Assert.False(solo.HookBossRushCoop);
        }

        [Fact]
        public void OffByDefaultAndNeedsBothFailureAndFullList()
        {
            Assert.False(EchoTrialConfig.CreateDefault().CoopDiagnostics);
            Assert.False(ModifierTracePolicy.IsRejected(80, true));
            Assert.False(ModifierTracePolicy.IsRejected(81, false));
            Assert.True(ModifierTracePolicy.IsRejected(81, true));
            Assert.False(ModifierTracePolicy.IsRejected(200, true));
        }

        [Fact]
        public void NearAndFullAndFirstRejectionEachGetOwnSnapshot()
        {
            var policy = new ModifierTracePolicy();
            Assert.False(policy.Add(0, 1, 71, false, 3, false).Dump);
            Assert.True(policy.Add(0, 1, 72, false, 3, false).Dump);
            Assert.False(policy.Add(1, 1, 73, false, 3, false).Dump);
            Assert.True(policy.Add(1, 1, 81, false, 3, false).Dump);
            Assert.True(policy.Add(2, 1, 81, true, 3, false).Dump);
            for (int i = 0; i < 582; ++i)
                Assert.False(policy.Add(3, 1, 81, true, 3, false).Log);
            Assert.Equal((0, 583), policy.DrainCounts(1000));
            Assert.Equal(582, policy.Add(2100, 1, 81, true, 3, false).Suppressed);
            Assert.Equal((0, 1), policy.DrainCounts(2100));
            Assert.Equal((0, 0), policy.DrainCounts(3000));
        }

        [Fact]
        public void DistinguishTargetSourceAndPredictionWithoutFlooding()
        {
            var p = new ModifierTracePolicy();
            Assert.True(p.Add(0, 1, 81, true, 3, false).Log);
            Assert.True(p.Add(0, 1, 81, true, 4, false).Log);
            Assert.True(p.Add(0, 1, 81, true, 4, false, item: 9).Log);
            Assert.True(p.Add(0, 1, 81, true, 4, false, source: 21).Log);
            Assert.True(p.Add(0, 1, 81, true, 4, true).Dump);
            Assert.True(p.Add(0, 2, 81, true, 4, false).Dump);
            int logs = 0;
            for (int i = 0; i < 10000; ++i)
                if (p.Add(10, i, 81, true, i, true).Log) logs++;
            Assert.InRange(logs, 1, 24);
            Assert.True(p.Add(3000, 99999, 81, true, 17, false).Dump);
        }

        [Fact]
        public void ViewTracksTransitionsAndBaselineWithoutPollingSpam()
        {
            var p = new ModifierTracePolicy();
            var start = new ModifierView(1, true, true, 40);
            Assert.True(p.View(7, start).Dump);
            Assert.False(p.View(7, start).Log);
            Assert.True(p.View(7, start with { Alive = false }).Dump);
            Assert.True(p.View(7, start with { InRun = false }).Dump);
            Assert.True(p.View(7, start).Dump);
            Assert.True(p.View(7, start with { Floor = 2 }).Dump);
            Assert.True(p.View(7, start with { Floor = 2, Count = 75 }).Dump);
        }

        [Fact]
        public void SupportsRaisedModifierCapacity4096()
        {
            var policy = new ModifierTracePolicy(ModifierCapPolicy.DefaultRaisedCap);
            Assert.Equal(4096, policy.Capacity);
            Assert.Equal(4087, policy.Near);
            Assert.Equal(4096, new ModifierTracePolicy(4097).Capacity);
            Assert.False(ModifierTracePolicy.IsRejected(81, true, policy.Capacity));
            Assert.True(ModifierTracePolicy.IsRejected(4096, true, policy.Capacity));
            Assert.False(policy.Add(0, 1, 4086, false, 3, false).Dump);
            Assert.True(policy.Add(0, 1, 4087, false, 3, false).Dump);
            Assert.True(policy.Add(1, 1, 4096, false, 3, false).Dump);
            Assert.True(policy.Add(2, 1, 4096, true, 3, false).Dump);
            Assert.Equal((0, 1), policy.DrainCounts(1000));
        }
    }
}
