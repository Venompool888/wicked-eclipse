using System;
using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class BossRushCoopTests
    {
        private const long Key = QuestGateEvaluator.Step012Unlock2ndTrial;
        private const long Source = BossRushPolicy.Playlist;
        private const long First = CoopTrialPolicy.FirstPlaylist;

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void InPlaceRevivalRequiresALockedSharedRushButNotPoolReentry(bool reentry)
        {
            var shared = Shared(true, 2, 2, reentry);
            foreach (TrialPhase phase in System.Enum.GetValues<TrialPhase>())
                Assert.Equal(phase == TrialPhase.Locked, CoopTrialPolicy.AllowBossRescue(shared, phase, Key, Source));

            Assert.False(CoopTrialPolicy.AllowBossRescue(Shared(false, 2, 2), TrialPhase.Locked, Key, Source));
            Assert.False(CoopTrialPolicy.AllowBossRescue(shared with { IsCoop = false }, TrialPhase.Locked, Key, Source));
            Assert.False(CoopTrialPolicy.AllowBossRescue(shared, TrialPhase.Locked, Key, First));
            Assert.False(CoopTrialPolicy.AllowBossRescue(shared, TrialPhase.Locked, QuestGateEvaluator.Step011Unlock1stTrial, Source));
            Assert.False(CoopTrialPolicy.AllowBossRescue(shared, TrialPhase.Locked, 0, 0));
        }

        [Fact]
        public void RevivedHeroKeepsOnlyTheirCurrentFightInTheReusedArena()
        {
            for (int floor = 0; floor <= BossRushPolicy.LastRoom; floor++)
            {
                var room = BossRushPolicy.Room(floor);
                long spawn = BossRushPolicy.Spawn(floor);
                for (int completed = -1; completed <= BossRushPolicy.LastRoom; completed++)
                {
                    bool expected = floor is >= 1 and <= 7 && completed == floor - 1;
                    Assert.Equal(expected, BossRushRoomPolicy.IsRescueRoom(floor, completed, room.Floor, room.Chunk, spawn));
                }
                Assert.False(BossRushRoomPolicy.IsRescueRoom(floor, floor - 1, 0, room.Chunk, spawn));
                Assert.False(BossRushRoomPolicy.IsRescueRoom(floor, floor - 1, room.Floor, 0, spawn));
                Assert.False(BossRushRoomPolicy.IsRescueRoom(floor, floor - 1, room.Floor, room.Chunk, 0));
            }
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        [InlineData(7)]
        public void RescueRequiresTheSameFightEvenWhenBothPlayersAreOnBossC(int downedFloor)
        {
            for (int allyFloor = 1; allyFloor <= BossRushPolicy.LastRoom; allyFloor++)
            {
                var room = BossRushPolicy.Room(allyFloor);
                long spawn = BossRushPolicy.Spawn(allyFloor);
                Assert.Equal(downedFloor == allyFloor, BossRushRoomPolicy.IsRescueRoom(
                    allyFloor, allyFloor - 1, room.Floor, room.Chunk, spawn, downedFloor));
                // Matching positions alone cannot qualify a peer still transferring.
                Assert.False(BossRushRoomPolicy.IsRescueRoom(
                    downedFloor, downedFloor, room.Floor, room.Chunk, spawn, downedFloor));
            }
        }

        [Theory]
        [InlineData(TrialPhase.Open)]
        [InlineData(TrialPhase.Locked)]
        public void PoolPositionCanResolveEntranceBeforeTheFirstFight(TrialPhase phase)
        {
            const long floor = 1492637227369307384L, chunk = 2273908412218907354L;
            const long second = 641656453459156268L, first = 3534522145510822470L;
            Assert.Equal(TrialCheck.Proceed, CoopTrialPolicy.CheckEntry(2, 2, phase, Source, Source));
            Assert.True(BossRushPolicy.ValidPoolProbe(0, floor, chunk, second));
            Assert.False(BossRushPolicy.ValidPoolProbe(0, floor, chunk, first));
            Assert.False(BossRushPolicy.ValidPoolProbe(0, floor, BossRushPolicy.BossChunk, second));
            Assert.False(BossRushPolicy.ValidPoolProbe(0, BossRushPolicy.BossFloor, chunk, second));
            Assert.False(BossRushPolicy.ValidPoolProbe(1, floor, chunk, second));
            Assert.False(BossRushPolicy.ValidDestination(0, floor, chunk, second));
        }

        [Fact]
        public void PoolProbeDoesNotGrantDirectTravelPastTheFirstFight()
        {
            for (int i = -1; i <= 10; ++i)
            {
                var room = BossRushPolicy.Room(i);
                Assert.Equal(i == 1, BossRushPolicy.ValidPoolProbe(i, room.Floor, room.Chunk, BossRushPolicy.Spawn(i)));
            }
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void StaggeredArrivalCannotRestartAnOngoingOrClearedFirstFight(bool reentry, bool died)
        {
            var expected = died && !reentry ? ReentryDecision.Unavailable : ReentryDecision.Return;
            var live = CoopReentryPolicy.PlanJoin(reentry, true, died);
            Assert.Equal(expected, live);
            Assert.Equal(PoolAction.Stay, CoopReentryPolicy.PlanInteraction(live, false));
            Assert.Equal(died && !reentry ? PoolAction.Stay : PoolAction.Teleport,
                CoopReentryPolicy.PlanInteraction(live, true));
            Assert.Equal(died ? expected : ReentryDecision.Native, CoopReentryPolicy.PlanJoin(reentry, false, died));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FirstArrivalWaitsForAPresentLivingPeerAndIntegratedRoom(bool swapped)
        {
            var one = new ReentryMember(2, true, true, false, 1, 0, true);
            var two = one with { Character = 3, Started = false };
            var party = swapped ? new[] { two, one } : new[] { one, two };
            Assert.Equal(ReentryDecision.Return, CoopReentryPolicy.FindSurvivor(1, 1, party, out var anchor));
            Assert.Equal(one, anchor);
            Assert.Equal(ReentryDecision.Transition, CoopReentryPolicy.CheckLanding(true, true));
            Assert.Equal(ReentryDecision.Transition, CoopReentryPolicy.CheckLanding(false, false));
            Assert.Equal(ReentryDecision.Return, CoopReentryPolicy.CheckLanding(false, true));
            Assert.Equal(ReentryDecision.NoSurvivor, CoopReentryPolicy.FindSurvivor(1, 1,
                new[] { one with { Alive = false }, two with { InRun = false } }, out _));
        }

        private static PolicyDecision Shared(bool enabled, int active, int connected, bool reentry = true) =>
            EchoTrialPolicy.EvaluateGameplayOverrides(SessionSafetySnapshot.FromFrame(false, active, connected, false, false),
                new EchoTrialConfig
                {
                    AllowMultiplayer = true, UnlockTrial2 = enabled, AllowCoopReentry = reentry,
                    AllowFreeOfferingFallback = true, EnableOfferingsStock = true, UnlockTrial4 = true
                }.Normalize());

        [Theory]
        [InlineData(1, 1)]
        [InlineData(2, 2)]
        [InlineData(3, 3)]
        [InlineData(4, 4)]
        public void SamePlaylistAndNativePaymentForAllOfferingTiers(int active, int connected)
        {
            var policy = Shared(true, active, connected);
            var cfg = policy.Config;
            Assert.True(policy.IsCoop);
            Assert.False(QuestGateEvaluator.IsCompletedStepEnabled(Key, cfg));
            Assert.True(QuestGateEvaluator.IsCompletedStepEnabled(Key, cfg, introComplete: true));
            Assert.False(cfg.UnlockTrial4 || cfg.AllowFreeOfferingFallback || cfg.EnableOfferingsStock || cfg.EnableLoopGuards);
            long expected = CoopTrialPolicy.Expected(cfg, Key);
            Assert.Equal(Source, expected);
            foreach (var offering in EchoTrialPolicy.AllOfferings)
            {
                Assert.InRange(offering.TierRank, 1, 4);
                Assert.Equal(TrialCheck.Proceed, CoopTrialPolicy.CheckOffering(active, connected,
                    TrialPhase.Open, 0, Source, false, expected));
                Assert.Equal(TrialCheck.AlreadyOffered, CoopTrialPolicy.CheckOffering(active, connected,
                    TrialPhase.Open, Key, Source, false, expected));
                Assert.Equal(TrialCheck.AlreadyOffered, CoopTrialPolicy.CheckOffering(active, connected,
                    TrialPhase.Open, 0, Source, true, expected));
                Assert.Equal(TrialCheck.WrongPlaylist, CoopTrialPolicy.CheckOffering(active, connected,
                    TrialPhase.Open, 0, First, false, expected));
            }
        }

        [Theory]
        [InlineData(1, 2)]
        [InlineData(2, 1)]
        [InlineData(3, 4)]
        [InlineData(4, 3)]
        public void ChangesInThePartyDelayPaymentAndTravelButDoNotChangeTheRule(int active, int connected)
        {
            var policy = Shared(true, active, connected);
            var expected = CoopTrialPolicy.Expected(policy.Config, Key);
            Assert.Equal(Source, expected);
            Assert.Equal(TrialCheck.PlayersChanging, CoopTrialPolicy.CheckOffering(active, connected,
                TrialPhase.Open, 0, Source, false, expected));
            Assert.Equal(TrialCheck.PlayersChanging, CoopTrialPolicy.CheckEntry(active, connected,
                TrialPhase.Locked, Source, expected));
            Assert.Same(policy.Config, policy.TrialRules(false, TrialPhase.Locked, Key, Source));
            Assert.Equal(TrialCheck.Proceed, CoopTrialPolicy.CheckEntry(connected, connected,
                TrialPhase.Locked, Source, expected));
        }

        [Fact]
        public void FirstAndSecondStatuesCannotExchangeTheirSources()
        {
            var policy = Shared(true, 2, 2);
            foreach (long key in new[] { 0L, Key, QuestGateEvaluator.Step011Unlock1stTrial, QuestGateEvaluator.Step014Unlock4thTrial })
            foreach (long source in new[] { 0L, Source, First, 1509816363606571268L })
            {
                bool matched = key == Key && source == Source ||
                    key == QuestGateEvaluator.Step011Unlock1stTrial && source == First;
                Assert.Equal(matched, CoopTrialPolicy.Matches(policy.Config, key, source));
                Assert.Equal(matched, policy.TrialRules(false, TrialPhase.Locked, key, source) != null);
                Assert.Equal(matched, CoopReentryPolicy.Enabled(policy, TrialPhase.Locked, key, source));
                // A missing key must not let a predicted callback reintegrate shared content.
                Assert.Equal(source == First || source == Source, CoopTrialPolicy.SkipPredictedPoolTrigger(policy, false, source));
                Assert.Equal(source == Source, CoopTrialPolicy.SkipPredictedRushTransfer(policy, false, source));
                Assert.Equal(matched, CoopTrialPolicy.CheckEntry(2, 2, TrialPhase.Open, source,
                    CoopTrialPolicy.Expected(policy.Config, key)) == TrialCheck.Proceed);
            }
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(false, false)]
        public void RepeatedPredictionCannotAdvanceOneHeroOrPublishSharedContent(bool enabled, bool reentry)
        {
            var policy = Shared(enabled, 2, 2, reentry);
            foreach (bool verified in new[] { false, false, true, false, true, true })
            {
                bool defer = enabled && !verified;
                Assert.Equal(defer, CoopTrialPolicy.SkipPredictedPoolTrigger(policy, verified, Source));
                Assert.Equal(defer, CoopTrialPolicy.SkipPredictedRushTransfer(policy, verified, Source));
                Assert.Equal(defer, CoopTrialPolicy.SkipPredictedStreaming(policy, verified, true, Source));
                Assert.False(CoopTrialPolicy.SkipPredictedStreaming(policy, verified, false, Source));
                Assert.False(CoopTrialPolicy.SkipPredictedStreaming(policy with { IsCoop = false }, verified, true, Source));
            }
            Assert.Equal(enabled && reentry, CoopReentryPolicy.Enabled(policy, TrialPhase.Locked, Key, Source));
            Assert.False(CoopReentryPolicy.Enabled(policy, TrialPhase.Resetting, Key, Source));
            Assert.False(CoopReentryPolicy.Enabled(policy, TrialPhase.Generating, Key, Source));
        }

        [Fact]
        public void LiveIdentityIsIndependentFromTheRequestedRoom()
        {
            int[] instances = { 0, -195804871, -151632346, 877923870, -214597907, 92273670, 1078548516, -1736484318, 0 };
            for (int i = 0; i < instances.Length; i++)
            {
                Assert.Equal(instances[i], BossRushPolicy.BossInstance(i));
                Assert.Equal(BossRushPolicy.BossNugget(i) != 0, instances[i] != 0);
                Assert.Equal(i == 5 ? BossRushDonorPolicy.TuskInstanceId : 0, BossRushPolicy.SecondaryBossInstance(i));
                if (instances[i] != 0)
                {
                    Assert.True(BossRushPolicy.MatchesBossInstance(i, instances[i]));
                    Assert.Equal(i, BossRushPolicy.FindBossFloor(instances[i]));
                }
            }
            Assert.True(BossRushPolicy.MatchesBossInstance(5, BossRushDonorPolicy.TuskInstanceId));
            Assert.False(BossRushPolicy.MatchesBossInstance(4, BossRushDonorPolicy.TuskInstanceId));
            Assert.Equal(5, BossRushPolicy.FindBossFloor(BossRushDonorPolicy.TuskInstanceId));
            Assert.Equal(0, BossRushPolicy.FindBossFloor(0));
            Assert.Equal(0, BossRushPolicy.BossInstance(9));
        }

        [Fact]
        public void RespawnDuringBossTransitionFollowsTheSurvivorAndWaitsForTheGroup()
        {
            var survivor = new ReentryMember(2, true, true, false, 5, 4, true);
            var moving = new ReentryMember(3, true, true, true, 4, 3, false);
            Assert.Equal(ReentryDecision.Transition, CoopReentryPolicy.FindSurvivor(1, 3, new[] { survivor, moving }, out _));
            Assert.Equal(ReentryDecision.Return, CoopReentryPolicy.FindSurvivor(1, 3, new[] { survivor }, out var target));
            Assert.Equal(1895530167724632230L, BossRushPolicy.BossNugget(target.Floor));
            Assert.Equal(ReentryDecision.NoSurvivor, CoopReentryPolicy.FindSurvivor(1, 3,
                new[] { survivor with { Alive = false } }, out _));
        }

        [Theory]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        public void OverlappingAndStaggeredBossRushDivesStartOnceAndJoinSafely(int players)
        {
            var policy = Shared(true, players, players);
            Assert.True(CoopTrialPolicy.UseFirstRoomGroup(policy, Source, players));
            Assert.True(CoopTrialPolicy.UseFirstRoomGroup(policy, First, players));
            Assert.False(CoopTrialPolicy.UseFirstRoomGroup(Shared(true, 1, 1), Source, 1));
            Assert.False(CoopTrialPolicy.UseFirstRoomGroup(Shared(false, players, players), Source, players));
            Assert.False(CoopTrialPolicy.UseFirstRoomGroup(policy with { IsCoop = false }, Source, players));
            Assert.False(CoopTrialPolicy.UseFirstRoomGroup(policy, 0, players));

            foreach (bool reverse in new[] { false, true })
            foreach (var latePhase in new[] { TrialPhase.Open, TrialPhase.Locked })
            {
                var participating = new bool[players];
                var started = new bool[players];
                OpenEntryRoster Snapshot(int self, int completed = 0)
                {
                    var roster = new OpenEntryRoster();
                    for (int i = 0; i < players; i++)
                    {
                        int member = reverse ? players - 1 - i : i;
                        roster.Include(member == self, participating[member], completed, started[member]);
                    }
                    return roster;
                }

                // Leader enters while Open; native StartRunForCharacter runs once.
                Assert.Equal(OpenEntryAction.Start, Snapshot(0).Plan(false, 0, TrialPhase.Open));
                participating[0] = true;

                // Overlapping/staggered teammates arrive while leader is in transit or already fighting.
                for (int hero = 1; hero < players; hero++)
                {
                    started[0] = latePhase == TrialPhase.Locked;
                    var group = Snapshot(hero);
                    Assert.Equal(OpenEntryAction.Join, group.Plan(false, 0, latePhase));
                    Assert.Equal(started[0], group.PeerStarted);
                    participating[hero] = true;
                    Assert.Equal(OpenEntryAction.Wait, Snapshot(hero).Plan(true, 0, latePhase));
                }

                // A stranded participant retries transfer without re-running StartRunForCharacter.
                Assert.Equal(OpenEntryAction.Retry, Snapshot(1).Plan(false, 0, latePhase));
                Assert.Equal(OpenEntryAction.Wait, Snapshot(1).Plan(false, 1, latePhase));

                // Floor advance blocks fresh room-1 joins; a clean post-wipe Open roster starts again.
                Assert.Equal(OpenEntryAction.Wait, Snapshot(players - 1, completed: 1).Plan(false, 0, TrialPhase.Locked));
                var fresh = new OpenEntryRoster();
                Assert.Equal(OpenEntryAction.Start, fresh.Plan(false, 0, TrialPhase.Open));
            }
        }

        [Fact]
        public void BossRushPostDeathReentryDoesNotRequireCurrentShopWhileTrialOneStillDoes()
        {
            Assert.False(CoopReentryPolicy.UsesBoonShop(Source));
            Assert.True(CoopReentryPolicy.UsesBoonShop(First));

            // Boss Rush: post-death reentry succeeds without a boon shop.
            Assert.True(CoopReentryPolicy.HasRequiredShop(Source, diedInTrial: true, hasShop: false));
            Assert.True(CoopReentryPolicy.HasRequiredShop(Source, diedInTrial: true, hasShop: true));
            Assert.True(CoopReentryPolicy.HasRequiredShop(Source, diedInTrial: false, hasShop: false));

            // Trial 1 non-regression: post-death reentry still requires CurrentShop.
            Assert.False(CoopReentryPolicy.HasRequiredShop(First, diedInTrial: true, hasShop: false));
            Assert.True(CoopReentryPolicy.HasRequiredShop(First, diedInTrial: true, hasShop: true));
            Assert.True(CoopReentryPolicy.HasRequiredShop(First, diedInTrial: false, hasShop: false));
        }

        [Fact]
        public void BossRushRewardRoomIsNotAReentryDestinationWhileCombatRoomsAndTrialOneRemainAllowed()
        {
            Assert.False(CoopReentryPolicy.CanReenterFloor(Source, 0));
            for (int floor = 1; floor < BossRushPolicy.LastRoom; floor++)
                Assert.True(CoopReentryPolicy.CanReenterFloor(Source, floor));
            Assert.False(CoopReentryPolicy.CanReenterFloor(Source, BossRushPolicy.LastRoom));
            Assert.False(CoopReentryPolicy.CanReenterFloor(Source, BossRushPolicy.LastRoom + 1));

            // Trial 1 non-regression: all 10 floors remain valid reentry destinations.
            Assert.False(CoopReentryPolicy.CanReenterFloor(First, 0));
            for (int floor = 1; floor <= 10; floor++)
                Assert.True(CoopReentryPolicy.CanReenterFloor(First, floor));
        }

        [Fact]
        public void SourceOwnsThePredictionBarrierEvenWhenStatueIsBeingReset()
        {
            var policy = Shared(true, 3, 2);
            foreach (long key in new[] { 0L, QuestGateEvaluator.Step011Unlock1stTrial, Key })
            {
                Assert.True(CoopTrialPolicy.SkipPredictedStreaming(policy, false, true, Source));
                Assert.Equal(key == Key, CoopTrialPolicy.Matches(policy.Config, key, Source));
                Assert.False(CoopTrialPolicy.ExecutePredictedRushTransferGuard(policy, false, () => Source));
                Assert.True(CoopTrialPolicy.ExecutePredictedRushTransferGuard(policy, true, () => Source));
            }
        }

        [Fact]
        public void AFailedDiagnosticCannotAuthorizeAPredictedTransferOrBlockConfirmedReplay()
        {
            var policy = Shared(true, 3, 3);
            int failures = 0;
            long Read() => throw new InvalidOperationException("source unavailable");
            void Report(Exception error)
            {
                failures++;
                throw new ObjectDisposedException("recorder");
            }
            Assert.False(CoopTrialPolicy.ExecutePredictedRushTransferGuard(policy, false, Read, Report));
            Assert.True(CoopTrialPolicy.ExecutePredictedRushTransferGuard(policy, true, Read, Report));
            Assert.False(CoopTrialPolicy.ExecutePredictedRushTransferGuard(policy, false, () => Source, Report));
            Assert.Equal(1, failures);
        }

        [Fact]
        public void PredictedSharedBossRushDefersOnLateExceptionWhileOfflineAndOtherSourcesPassThrough()
        {
            var coopEnabled = Shared(true, 2, 2);
            var coopDisabled = Shared(false, 2, 2);
            var offline = EchoTrialPolicy.EvaluateGameplayOverrides(
                SessionSafetySnapshot.FromFrame(true, 1, 1, false, false),
                EchoTrialConfig.CreateDefault());

            Exception captured = null;
            // The source read itself may fail when the trial is being torn down.
            bool allowOnException = CoopTrialPolicy.ExecutePredictedRushTransferGuard(
                coopEnabled,
                verified: false,
                () => throw new InvalidOperationException("source unavailable"),
                ex => captured = ex);
            Assert.False(allowOnException);
            Assert.IsType<InvalidOperationException>(captured);

            // A verified, offline or disabled transfer must not depend on a source read.
            int readerCalls = 0;
            int errorCallbacks = 0;
            long NeverRead() { readerCalls++; throw new InvalidOperationException("should not read"); }
            void NoError(Exception _) => errorCallbacks++;

            Assert.True(CoopTrialPolicy.ExecutePredictedRushTransferGuard(
                offline, verified: false, NeverRead, NoError));
            Assert.True(CoopTrialPolicy.ExecutePredictedRushTransferGuard(
                coopDisabled, verified: false, NeverRead, NoError));
            Assert.True(CoopTrialPolicy.ExecutePredictedRushTransferGuard(
                coopEnabled, verified: true, NeverRead, NoError));
            Assert.True(CoopTrialPolicy.ExecutePredictedRushTransferGuard(
                coopEnabled, verified: false, () => 0, NoError));
            Assert.True(CoopTrialPolicy.ExecutePredictedRushTransferGuard(
                coopEnabled, verified: false, () => 1509816363606571268L, NoError));
            Assert.True(CoopTrialPolicy.ExecutePredictedRushTransferGuard(
                coopEnabled, verified: false, () => First, NoError));
            Assert.Equal(0, readerCalls);
            Assert.Equal(0, errorCallbacks);
        }
    }
}
