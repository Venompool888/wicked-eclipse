using CrucibleRestoration;
using CrucibleRestoration.Diagnostics;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class BuiltInReleaseConfigTests
    {
        private const string ExpectedReleaseParityFlags =
            "mp=1 t1=1 legacy=1 t2=1 reentry=1 food=1 noDebuff=1 atrium=1 blood=1 shop=1 bag=1 boons=1 story=1 directSacrifice=1 rushRoster=2 vowPct=80 modCap=4096";

        [Fact]
        public void DefaultAndNormalizedMatchExactV1ReleasePreset()
        {
            var raw = EchoTrialConfig.CreateDefault();
            var norm = raw.Normalize();

            foreach (var cfg in new[] { raw, norm })
            {
                Assert.True(cfg.DisableContentInstancing);
                Assert.True(cfg.UnlockAtriumAccess);
                Assert.True(cfg.RestoreSpokenAndUnspoken);
                Assert.True(cfg.StoryEntrance);

                Assert.True(cfg.UnlockTrial1);
                Assert.True(cfg.UnlockTrial2);
                Assert.False(cfg.UnlockTrial3);
                Assert.False(cfg.UnlockTrial4);
                Assert.True(cfg.UnlockBloodDoor);
                Assert.True(cfg.UnlockSeneschalShop);

                Assert.True(cfg.EnableOfferingsStock);
                Assert.Equal(5, cfg.OfferingRestockQuantity);
                Assert.False(cfg.AllowFreeOfferingFallback);
                Assert.True(cfg.DirectAltarBloodSacrifice);

                Assert.True(cfg.DisableStageModifierChoices);
                Assert.True(cfg.RestoreFoodHealingAndDisableTraceHeal);

                Assert.True(cfg.EnableLoopGuards);
                Assert.True(cfg.AllowMultiplayer);
                Assert.True(cfg.AllowCoopReentry);
                Assert.True(cfg.DropEchoBag);
                Assert.True(cfg.KeepEchoBoons);
                Assert.True(cfg.ReduceTrialEnemyStats);
                Assert.True(cfg.CoalesceModifierOverflow);
                Assert.Equal(4096, cfg.HeroModifierCap);
                Assert.Equal(ModifierCapPolicy.DefaultRaisedCap, cfg.HeroModifierCap);

                Assert.Equal(5, cfg.CircuitBreakerMaxErrors);
                Assert.Equal(2000, cfg.LogRateLimitMs);
                Assert.False(cfg.DiagnosticLogging);
                Assert.False(cfg.CoopDiagnostics);

                Assert.False(cfg.HookModifierAdds);
                Assert.True(cfg.HookBossRushCoop);
                Assert.True(cfg.HookEnemyStats);
                Assert.False(cfg.ReportEnemyReduction);
            }
        }

        [Fact]
        public void CooperativeSnapshotPinsNativeEnemiesAndSharedRules()
        {
            var coop = EchoTrialConfig.CreateDefault().Cooperative;

            Assert.True(coop.DisableContentInstancing);
            Assert.True(coop.UnlockAtriumAccess);
            Assert.True(coop.RestoreSpokenAndUnspoken);
            Assert.True(coop.StoryEntrance);

            Assert.True(coop.UnlockTrial1);
            Assert.True(coop.UnlockTrial2);
            Assert.False(coop.UnlockTrial3);
            Assert.False(coop.UnlockTrial4);
            Assert.True(coop.UnlockBloodDoor);
            Assert.True(coop.UnlockSeneschalShop);

            Assert.False(coop.EnableOfferingsStock);
            Assert.Equal(5, coop.OfferingRestockQuantity);
            Assert.False(coop.AllowFreeOfferingFallback);
            Assert.True(coop.DirectAltarBloodSacrifice);

            Assert.True(coop.DisableStageModifierChoices);
            Assert.True(coop.RestoreFoodHealingAndDisableTraceHeal);

            Assert.False(coop.EnableLoopGuards);
            Assert.True(coop.AllowMultiplayer);
            Assert.True(coop.AllowCoopReentry);
            Assert.True(coop.DropEchoBag);
            Assert.True(coop.KeepEchoBoons);
            Assert.False(coop.ReduceTrialEnemyStats);
            Assert.True(coop.CoalesceModifierOverflow);
            Assert.Equal(ModifierCapPolicy.DefaultRaisedCap, coop.HeroModifierCap);

            Assert.Equal(5, coop.CircuitBreakerMaxErrors);
            Assert.Equal(2000, coop.LogRateLimitMs);
            Assert.False(coop.DiagnosticLogging);
            Assert.False(coop.CoopDiagnostics);

            Assert.False(coop.HookModifierAdds);
            Assert.True(coop.HookBossRushCoop);
            Assert.True(coop.HookEnemyStats);
            Assert.False(coop.ReportEnemyReduction);
        }

        [Fact]
        public void ParityMatchesReleaseFlagsAcrossDefaultCooperativeAndNull()
        {
            var def = EchoTrialConfig.CreateDefault();
            var defParity = CoopConfigParity.Compute(def);
            var coopParity = CoopConfigParity.Compute(def.Cooperative);
            var nullParity = CoopConfigParity.Compute(null);

            Assert.Equal(ExpectedReleaseParityFlags, defParity.Flags);
            Assert.Equal(defParity, coopParity);
            Assert.Equal(defParity, nullParity);
        }

        [Fact]
        public void EchoTrialPreferencesTypeIsRemoved()
        {
            Assert.Null(typeof(EchoTrialConfig).Assembly.GetType("CrucibleRestoration.EchoTrialPreferences"));
            Assert.Null(typeof(EchoTrialConfig).Assembly.GetType("EchoTrialRestoration.EchoTrialPreferences"));
        }

        [Fact]
        public void EmbeddedSubtitleResourceUsesCrucibleRestorationLogicalName()
        {
            Assert.Equal("CrucibleRestoration.Resources.crucible_subtitles.json", SpokenCrucibleDialogueCatalog.EmbeddedResourceName);
            using var stream = typeof(SpokenCrucibleDialogueCatalog).Assembly
                .GetManifestResourceStream(SpokenCrucibleDialogueCatalog.EmbeddedResourceName);
            Assert.NotNull(stream);
        }
    }
}
