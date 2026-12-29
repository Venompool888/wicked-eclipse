using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class EchoTrialPolicyTests
    {
        [Fact]
        public void EvaluateEnvironment_AcceptsOpenBetaUnity6000_3_x64()
        {
            var env = EchoTrialPolicy.EvaluateEnvironment("6000.3.30f1", is64BitProcess: true, il2CppInteropAvailable: true);
            Assert.True(env.IsSupported);
            Assert.True(env.IsExactTargetUnity);
            Assert.Contains("6000.3.30f1", env.Summary);
        }

        [Fact]
        public void EvaluateEnvironment_WarnsOnOtherUnity6_Rejects32BitOrLegacyUnity()
        {
            var otherUnity6 = EchoTrialPolicy.EvaluateEnvironment("6000.1.15f1", is64BitProcess: true, il2CppInteropAvailable: true);
            Assert.True(otherUnity6.IsSupported);
            Assert.False(otherUnity6.IsExactTargetUnity);
            Assert.Contains("WARN", otherUnity6.Summary);

            var x86 = EchoTrialPolicy.EvaluateEnvironment("6000.3.30f1", is64BitProcess: false, il2CppInteropAvailable: true);
            Assert.False(x86.IsSupported);

            var noInterop = EchoTrialPolicy.EvaluateEnvironment("6000.3.30f1", is64BitProcess: true, il2CppInteropAvailable: false);
            Assert.False(noInterop.IsSupported);

            var legacy = EchoTrialPolicy.EvaluateEnvironment("2022.3.10f1", is64BitProcess: true, il2CppInteropAvailable: true);
            Assert.False(legacy.IsSupported);
        }

        [Fact]
        public void EvaluateGameplayOverrides_AllowsSoloPrivateRealmDespite4SlotCapacityAndPtrOnline()
        {
            var defaultCfg = EchoTrialConfig.CreateDefault();
            Assert.True(defaultCfg.AllowMultiplayer);
            Assert.True(defaultCfg.UnlockTrial2);

            var soloOffline = new SessionSafetySnapshot(
                InActiveRealm: true,
                SessionConnectivityMode.OfflineSingleplayer,
                ActiveConnectedPlayers: 1,
                IsPrivateRealm: true,
                IsMatchmaking: false,
                IsInstancedRealm: false);
            Assert.True(EchoTrialPolicy.EvaluateGameplayOverrides(soloOffline, defaultCfg).Allowed);

            var soloPtrOnline = new SessionSafetySnapshot(
                InActiveRealm: true,
                SessionConnectivityMode.OnlineCoopOrPrivate,
                ActiveConnectedPlayers: 1,
                IsPrivateRealm: true,
                IsMatchmaking: false,
                IsInstancedRealm: false);
            var ptrDecision = EchoTrialPolicy.EvaluateGameplayOverrides(soloPtrOnline, defaultCfg);
            Assert.True(ptrDecision.Allowed);
            Assert.Equal("solo-private-realm-online", ptrDecision.Reason);
        }

        [Fact]
        public void EvaluateGameplayOverrides_GatesActualCoopOnlineNonPrivateAndInstancedRealms()
        {
            var defaultCfg = EchoTrialConfig.CreateDefault();
            var soloOnlyCfg = new EchoTrialConfig { AllowMultiplayer = false };

            var menu = new SessionSafetySnapshot(InActiveRealm: false, SessionConnectivityMode.OfflineSingleplayer, ActiveConnectedPlayers: 0);
            Assert.False(EchoTrialPolicy.EvaluateGameplayOverrides(menu, defaultCfg).Allowed);

            var instanced = new SessionSafetySnapshot(
                InActiveRealm: true,
                SessionConnectivityMode.OfflineSingleplayer,
                ActiveConnectedPlayers: 1,
                IsPrivateRealm: false,
                IsMatchmaking: false,
                IsInstancedRealm: true);
            var instancedDecision = EchoTrialPolicy.EvaluateGameplayOverrides(instanced, defaultCfg);
            Assert.False(instancedDecision.Allowed);
            Assert.Equal("instanced-realm-skipped", instancedDecision.Reason);

            var coopPeers = new SessionSafetySnapshot(
                InActiveRealm: true,
                SessionConnectivityMode.OnlineMultiplayer,
                ActiveConnectedPlayers: 2,
                IsPrivateRealm: true,
                IsMatchmaking: false,
                IsInstancedRealm: false);
            var gatedPeers = EchoTrialPolicy.EvaluateGameplayOverrides(coopPeers, soloOnlyCfg);
            Assert.False(gatedPeers.Allowed);
            Assert.Equal("multiplayer-safe-gated", gatedPeers.Reason);

            var matchmaking = new SessionSafetySnapshot(
                InActiveRealm: true,
                SessionConnectivityMode.OnlineMultiplayer,
                ActiveConnectedPlayers: 1,
                IsPrivateRealm: true,
                IsMatchmaking: true,
                IsInstancedRealm: false);
            Assert.False(EchoTrialPolicy.EvaluateGameplayOverrides(matchmaking, defaultCfg).Allowed);

            var sharedRealm = new SessionSafetySnapshot(
                InActiveRealm: true,
                SessionConnectivityMode.OnlineCoopOrPrivate,
                ActiveConnectedPlayers: 1,
                IsPrivateRealm: false,
                IsMatchmaking: false,
                IsInstancedRealm: false);
            Assert.False(EchoTrialPolicy.EvaluateGameplayOverrides(sharedRealm, soloOnlyCfg).Allowed);

            var allowedMp = EchoTrialPolicy.EvaluateGameplayOverrides(coopPeers, defaultCfg);
            Assert.True(allowedMp.Allowed);
            Assert.Equal("multiplayer-allowed", allowedMp.Reason);
            Assert.True(EchoTrialPolicy.EvaluateGameplayOverrides(sharedRealm, defaultCfg).Allowed);
        }

        [Fact]
        public void DefaultConfig_EnablesStageModifierRemovalAndFoodHealingRestore()
        {
            var cfg = EchoTrialConfig.CreateDefault();
            Assert.True(cfg.DisableStageModifierChoices);
            Assert.True(cfg.RestoreFoodHealingAndDisableTraceHeal);

            Assert.True(EchoTrialPolicy.ShouldDisableStageModifierChoices(cfg, overridesAllowed: true));
            Assert.False(EchoTrialPolicy.ShouldDisableStageModifierChoices(cfg, overridesAllowed: false));

            var soloAllowed = new PolicyDecision(cfg, "offline-or-solo-private-realm", IsCoop: false);
            var coopAllowed = new PolicyDecision(cfg, "multiplayer-allowed", IsCoop: true);
            var denied = new PolicyDecision(null, "disabled", IsCoop: false);
            var atriumOffCfg = new EchoTrialConfig { UnlockAtriumAccess = false };
            Assert.False(EchoTrialPolicy.ShouldMutateOrumMasonryDirector(cfg, soloAllowed));
            Assert.False(EchoTrialPolicy.ShouldMutateOrumMasonryDirector(cfg, coopAllowed));
            Assert.False(EchoTrialPolicy.ShouldMutateOrumMasonryDirector(cfg, denied));
            Assert.False(EchoTrialPolicy.ShouldMutateOrumMasonryDirector(atriumOffCfg, new PolicyDecision(atriumOffCfg, "solo", IsCoop: false)));

            Assert.True(EchoTrialPolicy.ShouldRestoreFoodHealing(cfg, overridesAllowed: true));
            Assert.False(EchoTrialPolicy.ShouldRestoreFoodHealing(cfg, overridesAllowed: false));
            Assert.True(EchoTrialPolicy.ShouldOverrideFoodWheel(EchoTrialPolicy.FoodWheelKind, cfg, overridesAllowed: true));
            Assert.False(EchoTrialPolicy.ShouldOverrideFoodWheel(0, cfg, overridesAllowed: true));
            Assert.False(EchoTrialPolicy.ShouldOverrideFoodWheel(2, cfg, overridesAllowed: true));
            Assert.False(EchoTrialPolicy.ShouldOverrideFoodWheel(EchoTrialPolicy.FoodWheelKind, cfg, overridesAllowed: false));

            // CruciblePlayerControllerPlugin suppresses trace heal when Interact is NOT pressed,
            // but MUST pass through when Interact IS pressed so [E] room exit still works.
            Assert.True(EchoTrialPolicy.ShouldSuppressCruciblePluginAction(interactWasPressed: false, cfg, overridesAllowed: true));
            Assert.False(EchoTrialPolicy.ShouldSuppressCruciblePluginAction(interactWasPressed: true, cfg, overridesAllowed: true));

            var disabledCfg = new EchoTrialConfig
            {
                DisableStageModifierChoices = false,
                RestoreFoodHealingAndDisableTraceHeal = false,
            };
            Assert.False(EchoTrialPolicy.ShouldDisableStageModifierChoices(disabledCfg, overridesAllowed: true));
            Assert.False(EchoTrialPolicy.ShouldRestoreFoodHealing(disabledCfg, overridesAllowed: true));
            Assert.False(EchoTrialPolicy.ShouldSuppressCruciblePluginAction(interactWasPressed: false, disabledCfg, overridesAllowed: true));
        }

        [Theory]
        [InlineData(2, 0)]
        [InlineData(4, 1)]
        [InlineData(6, 2)]
        [InlineData(8, 3)]
        public void StageChoicesOnlyConsumeVerifiedDataOncePerRewardStep(int floor, int earlierRewards)
        {
            Assert.Equal(StageRoll.Skip, EchoTrialPolicy.PlanStageRoll(false, false, floor, earlierRewards));
            Assert.Equal(StageRoll.Skip, EchoTrialPolicy.PlanStageRoll(false, true, floor, earlierRewards));
            Assert.Equal(StageRoll.Skip, EchoTrialPolicy.PlanStageRoll(true, false, floor, earlierRewards));
            Assert.Equal(StageRoll.RewardOnly, EchoTrialPolicy.PlanStageRoll(true, true, floor, earlierRewards));
            Assert.Equal(StageRoll.Skip, EchoTrialPolicy.PlanStageRoll(true, true, floor, earlierRewards + 1));
            // A replay from the original state must make the identical choice.
            Assert.Equal(StageRoll.RewardOnly, EchoTrialPolicy.PlanStageRoll(true, true, floor, earlierRewards));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(5)]
        [InlineData(9)]
        [InlineData(10)]
        public void NonChoiceRoomsAreLeftAlone(int floor)
        {
            Assert.Equal(StageRoll.Native, EchoTrialPolicy.PlanStageRoll(true, true, floor, 0));
        }

        [Fact]
        public void TrySelectFirstRewardModifier_SelectsFirstNonZeroRewardGuid()
        {
            Assert.False(EchoTrialPolicy.TrySelectFirstRewardModifier(null, out _));
            Assert.False(EchoTrialPolicy.TrySelectFirstRewardModifier(new long[] { 0L, 0L }, out _));
            Assert.True(EchoTrialPolicy.TrySelectFirstRewardModifier(new long[] { 0L, 123456L, 789L }, out long picked));
            Assert.Equal(123456L, picked);
        }

        [Fact]
        public void IsAtriumStreamingReady_RequiresVerifiedFrameActivePlayerAndAllCaches()
        {
            Assert.True(EchoTrialPolicy.IsAtriumStreamingReady(true, 1, true, true, true, true, true));
            Assert.False(EchoTrialPolicy.IsAtriumStreamingReady(false, 1, true, true, true, true, true));
            Assert.False(EchoTrialPolicy.IsAtriumStreamingReady(true, 0, true, true, true, true, true));
            Assert.False(EchoTrialPolicy.IsAtriumStreamingReady(true, 1, false, true, true, true, true));
            Assert.False(EchoTrialPolicy.IsAtriumStreamingReady(true, 1, true, false, true, true, true));
            Assert.False(EchoTrialPolicy.IsAtriumStreamingReady(true, 1, true, true, false, true, true));
            Assert.False(EchoTrialPolicy.IsAtriumStreamingReady(true, 1, true, true, true, false, true));
            Assert.False(EchoTrialPolicy.IsAtriumStreamingReady(true, 1, true, true, true, true, false));
        }

        [Fact]
        public void IsPvpTeam_MatchesConfiguredPvpTeamIdsOnly()
        {
            long[] pvpTeams = { 1001L, 2002L };
            Assert.False(EchoTrialPolicy.IsPvpTeam(0L, pvpTeams));
            Assert.False(EchoTrialPolicy.IsPvpTeam(1001L, null));
            Assert.True(EchoTrialPolicy.IsPvpTeam(2002L, pvpTeams));
            Assert.False(EchoTrialPolicy.IsPvpTeam(3003L, pvpTeams));
        }

        [Fact]
        public void IsMainMenuScene_MatchesTrueMainMenusOnly_RejectsInGameUiScenes()
        {
            Assert.True(EchoTrialPolicy.IsMainMenuScene("mainMenu"));
            Assert.True(EchoTrialPolicy.IsMainMenuScene("MainMenu"));
            Assert.True(EchoTrialPolicy.IsMainMenuScene("Assets/Scenes/mainMenu.unity"));
            Assert.True(EchoTrialPolicy.IsMainMenuScene("startMenu"));
            Assert.True(EchoTrialPolicy.IsMainMenuScene("title"));
            Assert.True(EchoTrialPolicy.IsMainMenuScene("titleScreen"));

            Assert.False(EchoTrialPolicy.IsMainMenuScene("playerMenu"));
            Assert.False(EchoTrialPolicy.IsMainMenuScene("pauseMenu"));
            Assert.False(EchoTrialPolicy.IsMainMenuScene("inventoryMenu"));
            Assert.False(EchoTrialPolicy.IsMainMenuScene("hud"));
            Assert.False(EchoTrialPolicy.IsMainMenuScene(""));
            Assert.False(EchoTrialPolicy.IsMainMenuScene(null));
        }

        [Fact]
        public void OfferingsAndVendorsCatalog_MatchAllVerifiedGuids()
        {
            Assert.Equal(4, EchoTrialPolicy.AllOfferings.Count);
            Assert.True(EchoTrialPolicy.TryGetOffering(401081939122295075L, out var common));
            Assert.Equal("Common", common.TierName);
            Assert.True(EchoTrialPolicy.TryGetOffering(3405961436601501249L, out var rare));
            Assert.Equal("Rare", rare.TierName);
            Assert.True(EchoTrialPolicy.TryGetOffering(2765678211782482100L, out var plagued));
            Assert.Equal("Plagued", plagued.TierName);
            Assert.True(EchoTrialPolicy.TryGetOffering(4361616036775203623L, out var unique));
            Assert.Equal("Unique", unique.TierName);
            Assert.False(EchoTrialPolicy.TryGetOffering(12345L, out _));

            Assert.Equal(6, EchoTrialPolicy.GrinnichRestockActivityGuids.Count);
            foreach (long grinnichGuid in EchoTrialPolicy.GrinnichRestockActivityGuids)
            {
                Assert.True(EchoTrialPolicy.IsTargetOfferingVendorActivity(grinnichGuid, out string vendor));
                Assert.Equal("Grinnich", vendor);
            }

            Assert.True(EchoTrialPolicy.IsTargetOfferingVendorActivity(657434733410973867L, out string seneschal));
            Assert.Equal("Seneschal", seneschal);
            Assert.False(EchoTrialPolicy.IsTargetOfferingVendorActivity(999999L, out _));
        }

        [Fact]
        public void SessionLifecycleTracker_ResetsFlagsCleanlyAcrossRealmReentry()
        {
            var tracker = new SessionLifecycleTracker();
            Assert.False(tracker.InRealm);
            Assert.Equal(0, tracker.SessionEpoch);

            long e1 = tracker.EnterRealm();
            Assert.Equal(1, e1);
            Assert.True(tracker.InRealm);
            Assert.True(tracker.TryMarkFrameDiagnosticsLogged());
            Assert.False(tracker.TryMarkFrameDiagnosticsLogged());
            Assert.True(tracker.TryMarkAtriumApplied());
            Assert.False(tracker.TryMarkAtriumApplied());
            Assert.True(tracker.TryMarkVendorStockApplied());
            Assert.True(tracker.TryMarkPoolCleared());
            Assert.False(tracker.TryMarkPoolCleared());
            tracker.ResetPoolCleared();
            Assert.True(tracker.TryMarkPoolCleared());
            Assert.True(tracker.TryBeginMultiplayerGateNotice());
            Assert.False(tracker.TryBeginMultiplayerGateNotice());

            tracker.ExitToMenu();
            Assert.False(tracker.InRealm);

            long e2 = tracker.EnterRealm();
            Assert.Equal(2, e2);
            Assert.True(tracker.InRealm);
            Assert.True(tracker.TryMarkFrameDiagnosticsLogged());
            Assert.True(tracker.TryMarkAtriumApplied());
            Assert.True(tracker.TryMarkVendorStockApplied());
            Assert.True(tracker.TryMarkPoolCleared());
            Assert.True(tracker.TryBeginMultiplayerGateNotice());
        }

        [Fact]
        public void ConfigNormalize_ClampsOutOfRangeValues()
        {
            var raw = new EchoTrialConfig
            {
                CircuitBreakerMaxErrors = -5,
                LogRateLimitMs = 999999,
                OfferingRestockQuantity = 0,
            };

            var norm = raw.Normalize();
            Assert.Equal(1, norm.CircuitBreakerMaxErrors);
            Assert.Equal(60_000, norm.LogRateLimitMs);
            Assert.Equal(1, norm.OfferingRestockQuantity);

            var high = new EchoTrialConfig { OfferingRestockQuantity = 500 }.Normalize();
            Assert.Equal(99, high.OfferingRestockQuantity);
        }

        [Fact]
        public void ShouldDisableMidRunSeneschalRoom_RequiresAllowedOverrideAndTrial1Enabled()
        {
            var defaultCfg = EchoTrialConfig.CreateDefault();
            var coopCfg = new EchoTrialConfig
            {
                AllowMultiplayer = true,
                UnlockTrial1 = true,
                DisableContentInstancing = true,
            }.Cooperative;
            var trial1Disabled = new EchoTrialConfig { UnlockTrial1 = false };

            Assert.True(EchoTrialPolicy.ShouldDisableMidRunSeneschalRoom(defaultCfg, true));
            Assert.True(EchoTrialPolicy.ShouldDisableMidRunSeneschalRoom(coopCfg, true));
            Assert.False(EchoTrialPolicy.ShouldDisableMidRunSeneschalRoom(defaultCfg, false));
            Assert.False(EchoTrialPolicy.ShouldDisableMidRunSeneschalRoom(null, true));
            Assert.False(EchoTrialPolicy.ShouldDisableMidRunSeneschalRoom(trial1Disabled, true));
        }

        [Fact]
        public void MidRunSeneschalRoom_PolicyDecision_MatchesSoloAndCoopLockstepRules()
        {
            var soloCfg = EchoTrialConfig.CreateDefault();
            var soloOffline = SessionSafetySnapshot.FromFrame(offline: true, active: 1, connected: 1, matchmaking: false, instanced: false);
            var soloDecision = EchoTrialPolicy.EvaluateGameplayOverrides(soloOffline, soloCfg);

            // Offline outside Crucible (no active playlist/statue) MUST NOT enable trial rules.
            Assert.Null(soloDecision.TrialRules(localHookReady: true, TrialPhase.Open, 0, 0));

            var soloRules = soloDecision.TrialRules(
                localHookReady: true,
                TrialPhase.Open,
                QuestGateEvaluator.Step011Unlock1stTrial,
                CoopTrialPolicy.FirstPlaylist);
            Assert.True(EchoTrialPolicy.ShouldDisableMidRunSeneschalRoom(soloRules, soloRules != null));

            var soloTripped = soloDecision.TrialRules(
                localHookReady: false,
                TrialPhase.Open,
                QuestGateEvaluator.Step011Unlock1stTrial,
                CoopTrialPolicy.FirstPlaylist);
            Assert.False(EchoTrialPolicy.ShouldDisableMidRunSeneschalRoom(soloTripped, soloTripped != null));

            var coopCfg = new EchoTrialConfig
            {
                AllowMultiplayer = true,
                UnlockTrial1 = true,
                UnlockTrial2 = false,
                DisableContentInstancing = true,
            };
            var coopSession = SessionSafetySnapshot.FromFrame(offline: false, active: 2, connected: 2, matchmaking: false, instanced: false);
            var coopDecision = EchoTrialPolicy.EvaluateGameplayOverrides(coopSession, coopCfg);

            // Co-op Trial 1 Open/Locked suppresses even if local breaker reports tripped.
            foreach (var phase in new[] { TrialPhase.Open, TrialPhase.Locked })
            {
                var coopRules = coopDecision.TrialRules(
                    localHookReady: false,
                    phase,
                    QuestGateEvaluator.Step011Unlock1stTrial,
                    CoopTrialPolicy.FirstPlaylist);
                Assert.True(EchoTrialPolicy.ShouldDisableMidRunSeneschalRoom(coopRules, coopRules != null));
            }

            // Finished phase, disabled Trial 2, or unsupported/mismatched playlist passes through to native.
            var finishedRules = coopDecision.TrialRules(
                localHookReady: true,
                TrialPhase.Finished,
                QuestGateEvaluator.Step011Unlock1stTrial,
                CoopTrialPolicy.FirstPlaylist);
            Assert.False(EchoTrialPolicy.ShouldDisableMidRunSeneschalRoom(finishedRules, finishedRules != null));

            var trial2DisabledRules = coopDecision.TrialRules(
                localHookReady: true,
                TrialPhase.Locked,
                QuestGateEvaluator.Step012Unlock2ndTrial,
                BossRushPolicy.Playlist);
            Assert.False(EchoTrialPolicy.ShouldDisableMidRunSeneschalRoom(trial2DisabledRules, trial2DisabledRules != null));

            var trial3Rules = coopDecision.TrialRules(
                localHookReady: true,
                TrialPhase.Locked,
                QuestGateEvaluator.Step013Unlock3rdTrial,
                639508639263583194L);
            Assert.False(EchoTrialPolicy.ShouldDisableMidRunSeneschalRoom(trial3Rules, trial3Rules != null));

            var mismatchedRules = coopDecision.TrialRules(
                localHookReady: true,
                TrialPhase.Locked,
                QuestGateEvaluator.Step012Unlock2ndTrial,
                CoopTrialPolicy.FirstPlaylist);
            Assert.False(EchoTrialPolicy.ShouldDisableMidRunSeneschalRoom(mismatchedRules, mismatchedRules != null));

            // Matchmaking, instanced realms, and AllowMultiplayer=false online realms pass through.
            var matchmaking = SessionSafetySnapshot.FromFrame(offline: false, active: 2, connected: 2, matchmaking: true, instanced: false);
            var instanced = SessionSafetySnapshot.FromFrame(offline: false, active: 2, connected: 2, matchmaking: false, instanced: true);
            Assert.False(EchoTrialPolicy.EvaluateGameplayOverrides(matchmaking, coopCfg).Allowed);
            Assert.False(EchoTrialPolicy.EvaluateGameplayOverrides(instanced, coopCfg).Allowed);
            Assert.True(EchoTrialPolicy.EvaluateGameplayOverrides(coopSession, soloCfg).Allowed);
            Assert.False(EchoTrialPolicy.EvaluateGameplayOverrides(coopSession, new EchoTrialConfig { AllowMultiplayer = false }).Allowed);
        }

        [Theory]
        [InlineData(TrialPhase.Open, QuestGateEvaluator.Step011Unlock1stTrial, CoopTrialPolicy.FirstPlaylist, true)]
        [InlineData(TrialPhase.Locked, QuestGateEvaluator.Step011Unlock1stTrial, CoopTrialPolicy.FirstPlaylist, true)]
        [InlineData(TrialPhase.Open, QuestGateEvaluator.Step012Unlock2ndTrial, BossRushPolicy.Playlist, true)]
        [InlineData(TrialPhase.Locked, QuestGateEvaluator.Step012Unlock2ndTrial, BossRushPolicy.Playlist, true)]
        [InlineData(TrialPhase.Open, 0L, 0L, false)]
        [InlineData(TrialPhase.Locked, 0L, 0L, false)]
        [InlineData(TrialPhase.Generating, QuestGateEvaluator.Step011Unlock1stTrial, CoopTrialPolicy.FirstPlaylist, false)]
        [InlineData(TrialPhase.Resetting, QuestGateEvaluator.Step011Unlock1stTrial, CoopTrialPolicy.FirstPlaylist, false)]
        [InlineData(TrialPhase.Finished, QuestGateEvaluator.Step011Unlock1stTrial, CoopTrialPolicy.FirstPlaylist, false)]
        [InlineData(TrialPhase.Finished, QuestGateEvaluator.Step012Unlock2ndTrial, BossRushPolicy.Playlist, false)]
        [InlineData(TrialPhase.Locked, QuestGateEvaluator.Step012Unlock2ndTrial, CoopTrialPolicy.FirstPlaylist, false)]
        [InlineData(TrialPhase.Locked, QuestGateEvaluator.Step011Unlock1stTrial, BossRushPolicy.Playlist, false)]
        [InlineData(TrialPhase.Locked, QuestGateEvaluator.Step013Unlock3rdTrial, 639508639263583194L, false)]
        public void OfflineTrialRules_ScopeClosedOutsideActiveTrial_PreservesTrial1AndTrial2(
            TrialPhase phase, long statue, long source, bool expected)
        {
            var cfg = EchoTrialConfig.CreateDefault();
            var offline = SessionSafetySnapshot.FromFrame(offline: true, active: 1, connected: 1, matchmaking: false, instanced: false);
            var decision = EchoTrialPolicy.EvaluateGameplayOverrides(offline, cfg);
            Assert.False(decision.IsCoop);

            var rules = decision.TrialRules(localHookReady: true, phase, statue, source);
            Assert.Equal(expected, rules != null);
            Assert.Equal(expected, EchoTrialPolicy.ShouldRestoreFoodHealing(rules, rules != null));
            Assert.Equal(expected, EchoTrialPolicy.ShouldDisableStageModifierChoices(rules, rules != null));

            // Offline local circuit breaker tripping still disables rules cleanly.
            Assert.Null(decision.TrialRules(localHookReady: false, phase, statue, source));
        }

        [Fact]
        public void OfflineTrialRules_RespectsTrial2DisableFlag()
        {
            var cfg = new EchoTrialConfig { UnlockTrial1 = true, UnlockTrial2 = false, DisableContentInstancing = true };
            var offline = SessionSafetySnapshot.FromFrame(offline: true, active: 1, connected: 1, matchmaking: false, instanced: false);
            var decision = EchoTrialPolicy.EvaluateGameplayOverrides(offline, cfg);

            Assert.NotNull(decision.TrialRules(true, TrialPhase.Locked, QuestGateEvaluator.Step011Unlock1stTrial, CoopTrialPolicy.FirstPlaylist));
            Assert.Null(decision.TrialRules(true, TrialPhase.Locked, QuestGateEvaluator.Step012Unlock2ndTrial, BossRushPolicy.Playlist));
        }

        [Theory]
        [InlineData(true, true, true, true, true, false, true)]
        [InlineData(false, true, true, true, true, false, false)]
        [InlineData(true, false, true, true, true, false, false)]
        [InlineData(true, true, false, true, true, false, false)]
        [InlineData(true, true, true, false, true, false, false)]
        [InlineData(true, true, true, true, false, false, false)]
        [InlineData(true, true, false, false, true, false, false)]
        // Co-op lockstep: process-wide missing hook fails open on all peers, while a
        // single-peer local breaker trip preserves lockstep retry across peers.
        [InlineData(true, true, false, true, true, true, false)]
        [InlineData(true, true, true, false, true, true, true)]
        [InlineData(true, true, true, true, false, true, true)]
        [InlineData(true, true, true, false, false, true, true)]
        public void ShouldBlockTraceHeal_FailsOpenOfflineAndPreservesCoopLockstep(
            bool restoreEnabled,
            bool overridesAllowed,
            bool foodBagHookInstalled,
            bool foodBagBreakerReady,
            bool traceHealBreakerReady,
            bool isCoop,
            bool expected)
        {
            var cfg = new EchoTrialConfig { RestoreFoodHealingAndDisableTraceHeal = restoreEnabled };
            Assert.Equal(expected, EchoTrialPolicy.ShouldBlockTraceHeal(
                cfg,
                overridesAllowed,
                foodBagHookInstalled,
                foodBagBreakerReady,
                traceHealBreakerReady,
                isCoop));
        }

        [Fact]
        public void ShouldSuppressCruciblePluginAction_FailsOpenWhenFoodBagUnlockNotReady()
        {
            var cfg = EchoTrialConfig.CreateDefault();
            Assert.True(EchoTrialPolicy.ShouldSuppressCruciblePluginAction(interactWasPressed: false, cfg, overridesAllowed: true, foodBagUnlockReady: true));
            Assert.False(EchoTrialPolicy.ShouldSuppressCruciblePluginAction(interactWasPressed: false, cfg, overridesAllowed: true, foodBagUnlockReady: false));
            Assert.False(EchoTrialPolicy.ShouldSuppressCruciblePluginAction(interactWasPressed: true, cfg, overridesAllowed: true, foodBagUnlockReady: true));
        }

        [Theory]
        [InlineData(true, true, true, true, true, false, true)]
        [InlineData(false, true, true, true, true, false, false)]
        [InlineData(true, false, true, true, true, false, false)]
        [InlineData(true, true, false, true, true, false, false)]
        [InlineData(true, true, true, false, true, false, false)]
        [InlineData(true, true, true, true, false, false, false)]
        [InlineData(false, true, true, true, true, true, false)]
        [InlineData(true, false, true, true, true, true, true)]
        [InlineData(true, true, false, true, true, true, true)]
        [InlineData(true, true, true, false, true, true, true)]
        [InlineData(true, true, true, true, false, true, true)]
        public void CanUseFoodReplacement_EnforcesAllFourBreakersSoloAndLockstepCoop(
            bool hookInstalled,
            bool foodBagBreaker,
            bool traceHealBreaker,
            bool pluginBreaker,
            bool foodHudBreaker,
            bool isCoop,
            bool expected)
        {
            Assert.Equal(expected, EchoTrialPolicy.CanUseFoodReplacement(
                hookInstalled, foodBagBreaker, traceHealBreaker, pluginBreaker, foodHudBreaker, isCoop));
        }

        [Fact]
        public void BoonScreenHealControlTracker_CapturesAndRestoresOriginalVisibilityOnce()
        {
            var tracker = new BoonScreenHealControlTracker();
            var screen = new System.IntPtr(0xBEEF);

            Assert.True(tracker.Capture(screen, true, true, true, false, true, true));
            Assert.False(tracker.Capture(screen, true, false, true, false, true, false));
            Assert.Equal(1, tracker.TrackedCount);

            Assert.True(tracker.TryTakeRestore(screen, out var restored));
            Assert.True(restored.ButtonActive);
            Assert.False(restored.CostActive);
            Assert.True(restored.ScaleActive);
            Assert.Equal(0, tracker.TrackedCount);
            Assert.False(tracker.TryTakeRestore(screen, out _));
        }

        [Fact]
        public void SessionLifecycleTracker_DetectsSessionReplacementWithoutMenu()
        {
            var tracker = new SessionLifecycleTracker();
            long epoch1 = tracker.EnterRealm(1001L);
            Assert.False(tracker.TryDetectSessionReplacement(1001L));
            Assert.False(tracker.TryDetectSessionReplacement(0L));
            Assert.True(tracker.TryMarkCoopParityLogged("hash-1"));
            Assert.True(tracker.TryDetectSessionReplacement(2002L));
            Assert.Equal(epoch1 + 1, tracker.SessionEpoch);
            Assert.False(tracker.IsCoopParityLogged("hash-1"));
        }
    }
}
