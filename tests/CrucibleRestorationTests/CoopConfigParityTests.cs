using System;
using System.IO;
using System.Text.RegularExpressions;
using CrucibleRestoration;
using CrucibleRestoration.Diagnostics;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class CoopConfigParityTests
    {
        private static EchoTrialConfig BaselineCoop() => new EchoTrialConfig
        {
            AllowMultiplayer = true,
            UnlockTrial1 = true,
            DisableContentInstancing = true,
            UnlockTrial2 = true,
            AllowCoopReentry = true,
            RestoreFoodHealingAndDisableTraceHeal = true,
            DisableStageModifierChoices = true,
            UnlockAtriumAccess = true,
            UnlockBloodDoor = true,
            UnlockSeneschalShop = true,
            DropEchoBag = true,
            KeepEchoBoons = true,
        };

        [Fact]
        public void ConfirmedRuntimeKeepsThePublishedParityAndSurvivesRealmSwitches()
        {
            var cfg = BaselineCoop();
            var runtime = new CoopRuntimeStatus(4096, 4096, true, true);
            var tracker = new SessionLifecycleTracker { Runtime = runtime };
            Assert.True(runtime.Ready);
            Assert.Equal("[coop-runtime] requested=4096 active=4096 recovery=True entrance=True", runtime.FormatLogLine());
            Assert.Equal(CoopConfigParity.Compute(cfg), CoopConfigParity.ComputeRuntime(cfg, tracker.Runtime));
            tracker.ExitToMenu();
            tracker.EnterRealm();
            Assert.Same(runtime, tracker.Runtime);
        }

        [Theory]
        [InlineData(81, true, true, "modCap=81")]
        [InlineData(null, true, true, "modCap=unknown")]
        [InlineData(4096, false, true, "recovery=0")]
        [InlineData(4096, true, false, "entranceStreaming=0")]
        public void SameConfigurationDoesNotHideFailedRuntimeSetup(int? active, bool recovery, bool entrance, string flag)
        {
            var cfg = BaselineCoop();
            var runtime = new CoopRuntimeStatus(4096, active, recovery, entrance);
            var observed = CoopConfigParity.ComputeRuntime(cfg.Cooperative, runtime);
            Assert.False(runtime.Ready);
            Assert.Contains(flag, observed.Flags);
            Assert.NotEqual(CoopConfigParity.Compute(cfg).Hash, observed.Hash);
            if (active != 4096) Assert.DoesNotContain("modCap=4096", observed.Flags);
            Assert.Equal(4096, cfg.HeroModifierCap);
        }

        [Fact]
        public void MissingRuntimeSnapshotIsNotAConfirmation()
        {
            var cfg = BaselineCoop();
            var unknown = CoopConfigParity.ComputeRuntime(cfg, null);
            Assert.Contains("modCap=unknown", unknown.Flags);
            Assert.NotEqual(CoopConfigParity.Compute(cfg).Hash, unknown.Hash);
        }

        [Fact]
        public void HashIsDeterministicUppercaseEightHexAndMatchesCooperativeSnapshot()
        {
            var a = CoopConfigParity.Compute(BaselineCoop());
            var b = CoopConfigParity.Compute(BaselineCoop().Normalize());
            var c = CoopConfigParity.Compute(BaselineCoop().Cooperative);
            var def = CoopConfigParity.Compute(EchoTrialConfig.CreateDefault());

            Assert.Equal(a, b);
            Assert.Equal(a, c);
            Assert.Equal(a, def);
            Assert.Matches(new Regex(@"\A[0-9A-F]{8}\z"), a.Hash);
            Assert.Equal(
                "mp=1 t1=1 legacy=1 t2=1 reentry=1 food=1 noDebuff=1 atrium=1 blood=1 shop=1 bag=1 boons=1 story=1 directSacrifice=1 rushRoster=2 vowPct=80 modCap=4096",
                a.Flags);
            Assert.Equal($"[coop] parity={a.Hash} flags=({a.Flags})", a.FormatLogLine());

            // Null config falls back deterministically to default config.
            Assert.Equal(def, CoopConfigParity.Compute(null));
        }

        [Fact]
        public void DisabledBossRushOmitsBrokenVowBalance()
        {
            var cfg = new EchoTrialConfig { UnlockTrial2 = false };
            Assert.DoesNotContain("vowPct=", CoopConfigParity.Compute(cfg).Flags);
        }

        [Fact]
        public void EveryLockstepCriticalFlagFlipsTheParityHash()
        {
            var baseline = CoopConfigParity.Compute(BaselineCoop());
            var variants = new (string Name, EchoTrialConfig Config)[]
            {
                ("AllowMultiplayer", new EchoTrialConfig
                {
                    AllowMultiplayer = false, UnlockTrial1 = true, DisableContentInstancing = true,
                    UnlockTrial2 = true, AllowCoopReentry = true, RestoreFoodHealingAndDisableTraceHeal = true,
                    DisableStageModifierChoices = true, UnlockAtriumAccess = true, UnlockBloodDoor = true,
                    UnlockSeneschalShop = true, DropEchoBag = true, KeepEchoBoons = true
                }),
                ("UnlockTrial1", new EchoTrialConfig
                {
                    AllowMultiplayer = true, UnlockTrial1 = false, DisableContentInstancing = true,
                    UnlockTrial2 = true, AllowCoopReentry = true, RestoreFoodHealingAndDisableTraceHeal = true,
                    DisableStageModifierChoices = true, UnlockAtriumAccess = true, UnlockBloodDoor = true,
                    UnlockSeneschalShop = true, DropEchoBag = true, KeepEchoBoons = true
                }),
                ("DisableContentInstancing", new EchoTrialConfig
                {
                    AllowMultiplayer = true, UnlockTrial1 = true, DisableContentInstancing = false,
                    UnlockTrial2 = true, AllowCoopReentry = true, RestoreFoodHealingAndDisableTraceHeal = true,
                    DisableStageModifierChoices = true, UnlockAtriumAccess = true, UnlockBloodDoor = true,
                    UnlockSeneschalShop = true, DropEchoBag = true, KeepEchoBoons = true
                }),
                ("UnlockTrial2", new EchoTrialConfig
                {
                    AllowMultiplayer = true, UnlockTrial1 = true, DisableContentInstancing = true,
                    UnlockTrial2 = false, AllowCoopReentry = true, RestoreFoodHealingAndDisableTraceHeal = true,
                    DisableStageModifierChoices = true, UnlockAtriumAccess = true, UnlockBloodDoor = true,
                    UnlockSeneschalShop = true, DropEchoBag = true, KeepEchoBoons = true
                }),
                ("AllowCoopReentry", new EchoTrialConfig
                {
                    AllowMultiplayer = true, UnlockTrial1 = true, DisableContentInstancing = true,
                    UnlockTrial2 = true, AllowCoopReentry = false, RestoreFoodHealingAndDisableTraceHeal = true,
                    DisableStageModifierChoices = true, UnlockAtriumAccess = true, UnlockBloodDoor = true,
                    UnlockSeneschalShop = true, DropEchoBag = true, KeepEchoBoons = true
                }),
                ("RestoreFoodHealingAndDisableTraceHeal", new EchoTrialConfig
                {
                    AllowMultiplayer = true, UnlockTrial1 = true, DisableContentInstancing = true,
                    UnlockTrial2 = true, AllowCoopReentry = true, RestoreFoodHealingAndDisableTraceHeal = false,
                    DisableStageModifierChoices = true, UnlockAtriumAccess = true, UnlockBloodDoor = true,
                    UnlockSeneschalShop = true, DropEchoBag = true, KeepEchoBoons = true
                }),
                ("DisableStageModifierChoices", new EchoTrialConfig
                {
                    AllowMultiplayer = true, UnlockTrial1 = true, DisableContentInstancing = true,
                    UnlockTrial2 = true, AllowCoopReentry = true, RestoreFoodHealingAndDisableTraceHeal = true,
                    DisableStageModifierChoices = false, UnlockAtriumAccess = true, UnlockBloodDoor = true,
                    UnlockSeneschalShop = true, DropEchoBag = true, KeepEchoBoons = true
                }),
                ("UnlockAtriumAccess", new EchoTrialConfig
                {
                    AllowMultiplayer = true, UnlockTrial1 = true, DisableContentInstancing = true,
                    UnlockTrial2 = true, AllowCoopReentry = true, RestoreFoodHealingAndDisableTraceHeal = true,
                    DisableStageModifierChoices = true, UnlockAtriumAccess = false, UnlockBloodDoor = true,
                    UnlockSeneschalShop = true, DropEchoBag = true, KeepEchoBoons = true
                }),
                ("UnlockBloodDoor", new EchoTrialConfig
                {
                    AllowMultiplayer = true, UnlockTrial1 = true, DisableContentInstancing = true,
                    UnlockTrial2 = true, AllowCoopReentry = true, RestoreFoodHealingAndDisableTraceHeal = true,
                    DisableStageModifierChoices = true, UnlockAtriumAccess = true, UnlockBloodDoor = false,
                    UnlockSeneschalShop = true, DropEchoBag = true, KeepEchoBoons = true
                }),
                ("UnlockSeneschalShop", new EchoTrialConfig
                {
                    AllowMultiplayer = true, UnlockTrial1 = true, DisableContentInstancing = true,
                    UnlockTrial2 = true, AllowCoopReentry = true, RestoreFoodHealingAndDisableTraceHeal = true,
                    DisableStageModifierChoices = true, UnlockAtriumAccess = true, UnlockBloodDoor = true,
                    UnlockSeneschalShop = false, DropEchoBag = true, KeepEchoBoons = true
                }),
                ("DropEchoBag", new EchoTrialConfig
                {
                    AllowMultiplayer = true, UnlockTrial1 = true, DisableContentInstancing = true,
                    UnlockTrial2 = true, AllowCoopReentry = true, RestoreFoodHealingAndDisableTraceHeal = true,
                    DisableStageModifierChoices = true, UnlockAtriumAccess = true, UnlockBloodDoor = true,
                    UnlockSeneschalShop = true, DropEchoBag = false, KeepEchoBoons = true
                }),
                ("KeepEchoBoons", new EchoTrialConfig
                {
                    AllowMultiplayer = true, UnlockTrial1 = true, DisableContentInstancing = true,
                    UnlockTrial2 = true, AllowCoopReentry = true, RestoreFoodHealingAndDisableTraceHeal = true,
                    DisableStageModifierChoices = true, UnlockAtriumAccess = true, UnlockBloodDoor = true,
                    UnlockSeneschalShop = true, DropEchoBag = true, KeepEchoBoons = false
                }),
                ("HeroModifierCap", new EchoTrialConfig
                {
                    AllowMultiplayer = true, UnlockTrial1 = true, DisableContentInstancing = true,
                    UnlockTrial2 = true, AllowCoopReentry = true, RestoreFoodHealingAndDisableTraceHeal = true,
                    DisableStageModifierChoices = true, UnlockAtriumAccess = true, UnlockBloodDoor = true,
                    UnlockSeneschalShop = true, DropEchoBag = true, KeepEchoBoons = true,
                    HeroModifierCap = ModifierCapPolicy.VanillaCap
                }),
            };

            Assert.Equal(13, variants.Length);
            foreach (var (name, cfg) in variants)
            {
                var info = CoopConfigParity.Compute(cfg);
                Assert.True(info.Hash != baseline.Hash, $"Flipping lockstep flag '{name}' did not change parity hash.");
                Assert.NotEqual(baseline.Flags, info.Flags);
            }
        }

        [Fact]
        public void LocalDiagnosticAndOfflineOnlyFlagsLeaveParityHashUnchanged()
        {
            var baseline = CoopConfigParity.Compute(BaselineCoop());
            var flippedLocal = new EchoTrialConfig
            {
                AllowMultiplayer = true,
                UnlockTrial1 = true,
                DisableContentInstancing = true,
                UnlockTrial2 = true,
                AllowCoopReentry = true,
                RestoreFoodHealingAndDisableTraceHeal = true,
                DisableStageModifierChoices = true,
                UnlockAtriumAccess = true,
                UnlockBloodDoor = true,
                UnlockSeneschalShop = true,
                DropEchoBag = true,
                KeepEchoBoons = true,
                // Every local / diagnostic / offline-only flag flipped:
                CoopDiagnostics = true,
                DiagnosticLogging = true,
                ReduceTrialEnemyStats = false,
                EnableOfferingsStock = false,
                AllowFreeOfferingFallback = true,
                EnableLoopGuards = false,
                OfferingRestockQuantity = 42,
                CircuitBreakerMaxErrors = 25,
                LogRateLimitMs = 9999,
                UnlockTrial3 = true,
                UnlockTrial4 = true,
                CoalesceModifierOverflow = false,
            };

            Assert.Equal(baseline, CoopConfigParity.Compute(flippedLocal));
            Assert.Equal(baseline, CoopConfigParity.Compute(flippedLocal.Cooperative));

            // Flip each local/diagnostic/offline flag individually as well.
            var singles = new[]
            {
                new EchoTrialConfig { AllowMultiplayer = true, UnlockTrial2 = true, AllowCoopReentry = true, DropEchoBag = true, KeepEchoBoons = true, CoopDiagnostics = true },
                new EchoTrialConfig { AllowMultiplayer = true, UnlockTrial2 = true, AllowCoopReentry = true, DropEchoBag = true, KeepEchoBoons = true, DiagnosticLogging = true },
                new EchoTrialConfig { AllowMultiplayer = true, UnlockTrial2 = true, AllowCoopReentry = true, DropEchoBag = true, KeepEchoBoons = true, ReduceTrialEnemyStats = false },
                new EchoTrialConfig { AllowMultiplayer = true, UnlockTrial2 = true, AllowCoopReentry = true, DropEchoBag = true, KeepEchoBoons = true, EnableOfferingsStock = false },
                new EchoTrialConfig { AllowMultiplayer = true, UnlockTrial2 = true, AllowCoopReentry = true, DropEchoBag = true, KeepEchoBoons = true, AllowFreeOfferingFallback = true },
                new EchoTrialConfig { AllowMultiplayer = true, UnlockTrial2 = true, AllowCoopReentry = true, DropEchoBag = true, KeepEchoBoons = true, EnableLoopGuards = false },
            };
            foreach (var cfg in singles)
                Assert.Equal(baseline, CoopConfigParity.Compute(cfg));
        }

        [Fact]
        public void SessionTrackerDeduplicatesParityPerSessionAndResetsAcrossMenuExit()
        {
            var tracker = new SessionLifecycleTracker();
            var hashA = CoopConfigParity.Compute(BaselineCoop()).Hash;
            var hashB = CoopConfigParity.Compute(new EchoTrialConfig { AllowMultiplayer = true, UnlockTrial2 = false }).Hash;

            Assert.False(tracker.TryMarkCoopParityLogged(null));
            Assert.False(tracker.TryMarkCoopParityLogged(string.Empty));

            tracker.EnterRealm();
            Assert.True(tracker.TryMarkCoopParityLogged(hashA));
            Assert.False(tracker.TryMarkCoopParityLogged(hashA));
            Assert.True(tracker.TryMarkCoopParityLogged(hashB));
            Assert.False(tracker.TryMarkCoopParityLogged(hashB));

            tracker.ExitToMenu();
            tracker.EnterRealm();
            Assert.True(tracker.TryMarkCoopParityLogged(hashA));
            Assert.False(tracker.TryMarkCoopParityLogged(hashA));
        }

        [Fact]
        public void ParityLogLineDoesNotInterfereWithTraceFormatOrMelonReportParser()
        {
            var parityLine = CoopConfigParity.Compute(BaselineCoop()).FormatLogLine();
            Assert.False(CoopTraceFormat.IsObservedEvent(parityLine));

            string melonLog = string.Join(Environment.NewLine, new[]
            {
                "[00:00:01.000] Game Name: NoRestForTheWicked",
                "[00:00:01.001] Unity Version: 6000.3.1f1",
                "[00:00:02.000] [Crucible_Restoration] Crucible Restoration v1.0.0 initializing",
                "[00:00:02.001] [Crucible_Restoration] Build: 1.0.0 | abc1234 (main, clean) | 2026-12-26 04:00 |",
                "[00:00:02.002] [Crucible_Restoration] Target: OpenBeta Build 27653031 | CLR=6.0.0 | x64=True",
                "[00:00:02.003] [Crucible_Restoration] Config: " + BaselineCoop().FormatSummary(),
                "[00:00:02.100] [Crucible_Restoration] [hooks] All OpenBeta CrucibleRestoration Harmony + NativeHook detours installed cleanly.",
                "[00:00:05.000] [Crucible_Restoration] " + parityLine,
                "[00:00:05.001] [Crucible_Restoration] [session-frame] epoch=1 frame=120 isOffline=False activePlayers=2 connectedPlayers=2 isInstanced=False isMatchmaking=False allowed=True reason=multiplayer-allowed",
            });

            var report = CoopReport.FromMelon(new StringReader(melonLog));
            Assert.False(report.HasLoss);
            Assert.DoesNotContain(report.Rows, r => r.Tag == "[unparsed]");
            Assert.Contains(report.Rows, r => r.Tag == "[session-frame]");
        }

        [Theory]
        [InlineData(81, 81, true, true, "6F846E13")]
        [InlineData(144, 144, true, true, "59EE45AB")]
        [InlineData(4096, 4096, true, true, "AA49BC3B")]
        [InlineData(4096, 81, true, true, "5EA6DB18")]
        [InlineData(4096, null, false, true, "D06B39A8")]
        [InlineData(4096, 4096, false, true, "7737F693")]
        [InlineData(4096, 4096, true, false, "85450813")]
        public void AllVerifiedParityHashVectorsMatchExpectedFnv1a(
            int requested, int? active, bool recovery, bool entrance, string expectedHash)
        {
            var cfg = new EchoTrialConfig
            {
                AllowMultiplayer = true,
                UnlockTrial1 = true,
                DisableContentInstancing = true,
                UnlockTrial2 = true,
                AllowCoopReentry = true,
                RestoreFoodHealingAndDisableTraceHeal = true,
                DisableStageModifierChoices = true,
                UnlockAtriumAccess = true,
                UnlockBloodDoor = true,
                UnlockSeneschalShop = true,
                DropEchoBag = true,
                KeepEchoBoons = true,
                HeroModifierCap = requested
            };
            var runtime = new CoopRuntimeStatus(requested, active, recovery, entrance);
            Assert.Equal(expectedHash, CoopConfigParity.ComputeRuntime(cfg, runtime).Hash);
        }

        [Fact]
        public void MissingRuntimeSnapshotHashMatchesExpectedFnv1a()
        {
            Assert.Equal("D16B3B3B", CoopConfigParity.ComputeRuntime(BaselineCoop(), null).Hash);
        }
    }
}
