using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class CoopReentryTests
    {
        private static readonly EchoTrialConfig Enabled = new EchoTrialConfig
        {
            AllowMultiplayer = true, AllowCoopReentry = true
        }.Normalize();

        private static readonly ReentryMember Partner = new(2, true, true, false, 7, 6, true);

        [Fact]
        public void PoolHintFollowsAdmissionWithoutOverridingOtherPlayersLocks()
        {
            const long pool = EchoTrialPolicy.CrucibleEntrancePoolGuid;
            foreach (var decision in System.Enum.GetValues<ReentryDecision>())
            {
                Assert.False(CoopReentryPolicy.ShowReturnHint(0, true, decision));
                Assert.False(CoopReentryPolicy.ShowReturnHint(pool, false, decision));
                Assert.Equal(CoopReentryPolicy.PlanInteraction(decision, true) == PoolAction.Teleport,
                    CoopReentryPolicy.ShowReturnHint(pool, true, decision));
            }
        }

        [Fact]
        public void HintReappearsAtTheRimOnlyAfterTheTeammateLands()
        {
            bool Hint(ReentryMember peer) => CoopReentryPolicy.ShowReturnHint(EchoTrialPolicy.CrucibleEntrancePoolGuid,
                true, CoopReentryPolicy.FindSurvivor(1, 7, new[] { peer }, out _));
            Assert.True(Hint(Partner));
            Assert.False(Hint(Partner with { InTransit = true }));
            Assert.False(Hint(Partner with { Completed = 7 }));
            Assert.True(Hint(Partner with { Floor = 8, Completed = 7, Started = false }));
            Assert.False(Hint(Partner with { Alive = false }));
        }

        [Fact]
        public void ADeathOnAnyFloorCanRepopulateOnlyTheEmptyReturningShop()
        {
            var survivor = new long[] { 19, 0, 22, 28 };
            for (int floor = 1; floor <= 10; floor++)
            {
                Assert.True(CoopReentryPolicy.NeedsBoonSet(floor, System.Array.Empty<long>()));
                Assert.True(CoopReentryPolicy.NeedsBoonSet(floor, new long[4]));
                Assert.False(CoopReentryPolicy.NeedsBoonSet(floor, null));
                Assert.False(CoopReentryPolicy.NeedsBoonSet(floor, survivor));
            }
            Assert.False(CoopReentryPolicy.NeedsBoonSet(0, System.Array.Empty<long>()));
            Assert.Equal(new long[] { 19, 0, 22, 28 }, survivor);
        }

        [Fact]
        public void APartialShopOrNativeFirstFloorDealNeverGetsASecondRoll()
        {
            for (int mask = 1; mask < 16; mask++)
            {
                long[] cards = new long[4];
                for (int i = 0; i < cards.Length; i++)
                    if ((mask & (1 << i)) != 0) cards[i] = i + 1;
                Assert.False(CoopReentryPolicy.NeedsBoonSet(1, cards));
                Assert.False(CoopReentryPolicy.NeedsBoonSet(7, cards));
            }
        }

        [Fact]
        public void OnlyOrdinaryEntrantsCanStartThePoolDive()
        {
            foreach (var decision in System.Enum.GetValues<ReentryDecision>())
            foreach (bool verified in new[] { false, true })
            {
                var actual = CoopReentryPolicy.PlanInteraction(decision, verified);
                if (decision == ReentryDecision.Native) Assert.Equal(PoolAction.Native, actual);
                else if (decision == ReentryDecision.Return && verified) Assert.Equal(PoolAction.Teleport, actual);
                else Assert.Equal(PoolAction.Stay, actual);
            }
        }

        [Fact]
        public void PredictionNeverStartsADiveAndVerifiedInputUsesTheLatestRoom()
        {
            // In the failing sequence the party changed rooms 181 frames after input.
            var fifth = Partner with { Floor = 5, Completed = 4 };
            var sixth = Partner with { Floor = 6, Completed = 5, Started = false };
            var transit = sixth with { InTransit = true };
            for (int latency = 0; latency <= 240; latency++)
            {
                for (int i = 0; i < latency; i++)
                    Assert.Equal(PoolAction.Stay, CoopReentryPolicy.PlanInteraction(ReentryDecision.Return, false));
                var peer = latency < 181 ? fifth : latency < 210 ? transit : sixth;
                var decision = CoopReentryPolicy.FindSurvivor(1, 5, new[] { peer }, out var target);
                var action = CoopReentryPolicy.PlanInteraction(decision, true);
                Assert.Equal(latency is >= 181 and < 210 ? PoolAction.Stay : PoolAction.Teleport, action);
                if (action == PoolAction.Teleport) Assert.Equal(latency < 181 ? 5 : 6, target.Floor);
            }
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void NeitherAnActiveChannelNorAnUnloadedRoomIsALandingSite(bool changing, bool integrated)
        {
            var decision = CoopReentryPolicy.CheckLanding(changing, integrated);
            var plan = CoopReentryPolicy.PlanInteraction(decision, true);
            Assert.Equal(!changing && integrated ? PoolAction.Teleport : PoolAction.Stay, plan);
        }

        [Fact]
        public void BossRushLandingRequiresStableMatchingIntegratedNugget()
        {
            for (int floor = 1; floor < BossRushPolicy.LastRoom; floor++)
            {
                long expected = BossRushPolicy.BossNugget(floor);
                long other = BossRushPolicy.BossNugget(floor == 5 ? 4 : 5);
                Assert.Equal(ReentryDecision.Return, CoopReentryPolicy.CheckBossRushLanding(
                    changingFloor: false, chunkIntegrated: true, floor, expected, bucketActiveAndStable: true, bucketBusy: false));
                Assert.Equal(ReentryDecision.Transition, CoopReentryPolicy.CheckBossRushLanding(
                    changingFloor: true, chunkIntegrated: true, floor, expected, bucketActiveAndStable: true, bucketBusy: false));
                Assert.Equal(ReentryDecision.Transition, CoopReentryPolicy.CheckBossRushLanding(
                    changingFloor: false, chunkIntegrated: false, floor, expected, bucketActiveAndStable: true, bucketBusy: false));
                Assert.Equal(ReentryDecision.Transition, CoopReentryPolicy.CheckBossRushLanding(
                    changingFloor: false, chunkIntegrated: true, floor, other, bucketActiveAndStable: true, bucketBusy: false));
                Assert.Equal(ReentryDecision.Transition, CoopReentryPolicy.CheckBossRushLanding(
                    changingFloor: false, chunkIntegrated: true, floor, expected, bucketActiveAndStable: false, bucketBusy: false));
                Assert.Equal(ReentryDecision.Transition, CoopReentryPolicy.CheckBossRushLanding(
                    changingFloor: false, chunkIntegrated: true, floor, expected, bucketActiveAndStable: true, bucketBusy: true));
            }
            Assert.Equal(ReentryDecision.Transition, CoopReentryPolicy.CheckBossRushLanding(
                false, true, BossRushPolicy.LastRoom, BossRushPolicy.BossNugget(5), true, false));
        }

        [Fact]
        public void SameTickInputsSerializeInEitherOrderAndAllowLootingAfterClear()
        {
            // Return first. The next floor may start immediately after landing.
            Assert.Equal(ReentryDecision.Return, CoopReentryPolicy.CheckLanding(false, true));
            Assert.False(CoopReentryPolicy.CanBeginFloorChange(true, true));
            Assert.True(CoopReentryPolicy.CanBeginFloorChange(true, false));
            Assert.True(CoopReentryPolicy.CanBeginFloorChange(false, true));
            // Channel first. No teleport entity exists yet, and cancelling releases the pool.
            Assert.Equal(ReentryDecision.Transition, CoopReentryPolicy.CheckLanding(true, true));
            Assert.Equal(ReentryDecision.Return, CoopReentryPolicy.CheckLanding(false, true));
        }

        [Fact]
        public void ReentryIsOptInAndCannotEnableTheOtherSoloOnlyOverrides()
        {
            var session = SessionSafetySnapshot.FromFrame(false, 2, 2, false, false);
            var old = EchoTrialPolicy.EvaluateGameplayOverrides(session, new EchoTrialConfig { AllowMultiplayer = true, AllowCoopReentry = false });
            Assert.False(old.Config.AllowCoopReentry);
            var noRush = new EchoTrialConfig { AllowMultiplayer = true, AllowCoopReentry = true, UnlockTrial2 = false }.Normalize();
            var decision = EchoTrialPolicy.EvaluateGameplayOverrides(session, noRush);
            Assert.True(decision.Config.AllowCoopReentry);
            Assert.False(decision.Config.AllowFreeOfferingFallback || decision.Config.EnableLoopGuards ||
                decision.Config.EnableOfferingsStock || decision.Config.UnlockTrial2);
            Assert.False(CoopReentryPolicy.Enabled(old, TrialPhase.Locked, 2251363314814285506L, 1485587607739743779L));
            Assert.False(CoopReentryPolicy.Enabled(EchoTrialPolicy.EvaluateGameplayOverrides(
                SessionSafetySnapshot.FromFrame(true, 1, 1, false, false), Enabled),
                TrialPhase.Locked, 2251363314814285506L, 1485587607739743779L));
        }

        [Theory]
        [InlineData(TrialPhase.Locked, 2251363314814285506L, 1485587607739743779L, true)]
        [InlineData(TrialPhase.Open, 2251363314814285506L, 1485587607739743779L, false)]
        [InlineData(TrialPhase.Generating, 2251363314814285506L, 1485587607739743779L, false)]
        [InlineData(TrialPhase.Resetting, 2251363314814285506L, 1485587607739743779L, false)]
        [InlineData(TrialPhase.Finished, 2251363314814285506L, 1485587607739743779L, false)]
        [InlineData(TrialPhase.Locked, 0, 1485587607739743779L, false)]
        [InlineData(TrialPhase.Locked, 2251363314814285506L, 0, false)]
        public void NeverOverrideInitialEntryOtherTrialsOrAClosingRun(TrialPhase phase, long statue, long source, bool expected)
        {
            var decision = EchoTrialPolicy.EvaluateGameplayOverrides(
                SessionSafetySnapshot.FromFrame(false, 2, 2, false, false), Enabled);
            Assert.Equal(expected, CoopReentryPolicy.Enabled(decision, phase, statue, source));
        }

        [Theory]
        [InlineData(0L, false)]
        [InlineData(1099999999L, false)]
        [InlineData(1100000000L, false)]
        [InlineData(1100000001L, true)]
        [InlineData(1190000000L, true)]
        [InlineData(1200000000L, true)]
        [InlineData(1200000001L, false)]
        public void OnlyRespawnsAfterThisRunBeganQualify(long respawnTicks, bool expected)
        {
            // Session clock starts at 100 s. Trial starts on frame 600. Now is frame 1200.
            Assert.Equal(expected, CoopReentryPolicy.RespawnedDuringRun(77, 655200, 1092, 1200, 60,
                1200000000L, respawnTicks));
        }

        [Fact]
        public void FractionalFrameRatesUseSessionTicksWithoutFloatingPointDrift()
        {
            // Frame 1 and 2 at 60 Hz are truncated independently to 166666 and 333333 ticks.
            Assert.False(CoopReentryPolicy.RespawnedDuringRun(7, 1092, 1092, 2, 60, 10333333, 10166666));
            Assert.True(CoopReentryPolicy.RespawnedDuringRun(7, 1092, 1092, 2, 60, 10333333, 10166667));
        }

        [Theory]
        [InlineData(0, 655200, 1092, 1200, 60)]
        [InlineData(1, 0, 1092, 1200, 60)]
        [InlineData(1, 655200, 0, 1200, 60)]
        [InlineData(1, 655200, 1092, 1200, 0)]
        [InlineData(1, 655200, 1092, 599, 60)]
        [InlineData(1, 655201, 1092, 1200, 60)]
        public void InvalidSessionClockOrRunCannotAdmitSomeoneFromAnEarlierAttempt(int run, long start, long delta, int frame, int rate)
        {
            Assert.False(CoopReentryPolicy.RespawnedDuringRun((ulong)run, start, delta, frame, rate,
                1200000000L, 1190000000L));
        }

        [Fact]
        public void AnyFloorCanBeRejoinedRepeatedlyWithoutConsumingAnAttemptOrAdvancingTheParty()
        {
            for (int floor = 1; floor <= 10; floor++)
            {
                var member = Partner with { Floor = floor, Completed = floor - 1, Started = floor != 5 };
                for (int attempt = 0; attempt < 12; attempt++)
                {
                    var result = CoopReentryPolicy.FindSurvivor(1, 1, new[] { member }, out var anchor);
                    Assert.Equal(ReentryDecision.Return, result);
                    Assert.Equal(floor, anchor.Floor);
                    Assert.Equal(floor - 1, anchor.Completed);
                    Assert.Equal(floor != 5, anchor.Started);
                }
            }
        }

        [Fact]
        public void WipeOrLosingTheLastInRunTeammateBetweenPoolAndTriggerStopsTransfer()
        {
            var others = new[] { Partner, Partner with { Character = 3, Alive = false }, Partner with { Character = 4, InRun = false } };
            Assert.Equal(ReentryDecision.Return, CoopReentryPolicy.FindSurvivor(1, 7, others, out _));
            others[0] = Partner with { Alive = false };
            Assert.Equal(ReentryDecision.NoSurvivor, CoopReentryPolicy.FindSurvivor(1, 7, others, out _));
            others[0] = Partner with { InRun = false };
            Assert.Equal(ReentryDecision.NoSurvivor, CoopReentryPolicy.FindSurvivor(1, 7, others, out _));
            others[0] = Partner with { Character = 1 };
            Assert.Equal(ReentryDecision.NoSurvivor, CoopReentryPolicy.FindSurvivor(1, 7, others, out _));
        }

        [Fact]
        public void InvalidCharactersAndNonTrialDeathsDoNotQualify()
        {
            Assert.Equal(ReentryDecision.Unavailable, CoopReentryPolicy.FindSurvivor(0, 7, new[] { Partner }, out _));
            Assert.Equal(ReentryDecision.Unavailable, CoopReentryPolicy.FindSurvivor(1, 0, new[] { Partner }, out _));
            Assert.Equal(ReentryDecision.NoSurvivor, CoopReentryPolicy.FindSurvivor(1, 7,
                new[] { Partner with { Character = 0 } }, out _));
        }

        [Fact]
        public void FourPlayersChooseTheSameStartedRoomInEitherEnumerationOrder()
        {
            var atDoor = Partner with { Character = 3, Started = false };
            var down = Partner with { Character = 4, Alive = false, InTransit = true, Floor = 6 };
            var self = Partner with { Character = 1, Floor = 0 };
            Assert.Equal(ReentryDecision.Return, CoopReentryPolicy.FindSurvivor(1, 7,
                new[] { self, atDoor, down, Partner }, out var a));
            Assert.Equal(ReentryDecision.Return, CoopReentryPolicy.FindSurvivor(1, 7,
                new[] { Partner, down, atDoor, self }, out var b));
            Assert.Equal(Partner, a);
            Assert.Equal(a, b);
        }

        [Fact]
        public void ValidateAgainAtTheTriggerAndFollowTheSurvivorsCurrentFloor()
        {
            var advanced = Partner with { Character = 3, Floor = 8, Completed = 7 };
            Assert.Equal(ReentryDecision.Transition, CoopReentryPolicy.FindSurvivor(1, 7, new[] { Partner, advanced }, out _));
            Assert.Equal(ReentryDecision.Transition, CoopReentryPolicy.FindSurvivor(1, 7, new[] { advanced, Partner }, out _));
            Assert.Equal(ReentryDecision.Return, CoopReentryPolicy.FindSurvivor(1, 7,
                new[] { Partner with { Alive = false }, advanced }, out var anchor));
            Assert.Equal(8, anchor.Floor);
            Assert.Equal(7, anchor.Completed);
        }

        [Theory]
        [InlineData(0, 0, false, 1)]
        [InlineData(7, 6, true, 7)]
        [InlineData(7, 5, false, 7)]
        [InlineData(7, 6, false, 8)]
        public void LobbyTransfersAndInconsistentProgressAreNeverDestinations(int floor, int completed, bool moving, int deathFloor)
        {
            var peer = Partner with { Floor = floor, Completed = completed, InTransit = moving };
            Assert.Equal(ReentryDecision.Transition, CoopReentryPolicy.FindSurvivor(1, deathFloor, new[] { peer }, out _));
        }

        [Fact]
        public void FailedNestedRespawnCannotBorrowTheOuterHerosRescue()
        {
            var frame = new System.IntPtr(17);
            var current = HeroRespawnScope.Enter(frame, 42, 1);
            var saved = HeroRespawnScope.Suspend(ref current);
            // A failed native read returns before Enter, while the director still runs.
            Assert.False(current.TryMatch(frame, 42, out _));
            var interrupted = HeroRespawnScope.Suspend(ref current);
            current = HeroRespawnScope.Enter(frame, 42, 2);
            Assert.True(current.TryMatch(frame, 42, out int inner));
            Assert.Equal(2, inner);
            current = interrupted;
            Assert.False(current.TryMatch(frame, 42, out _));
            current = saved;
            Assert.True(current.TryMatch(frame, 42, out int outer));
            Assert.Equal(1, outer);
        }

        [Fact]
        public void HeroRespawnScope_MatchesOnlyActiveFrameAndHeroAndSupportsNesting()
        {
            var frameA = new System.IntPtr(0x1000);
            var frameB = new System.IntPtr(0x2000);

            HeroRespawnScope empty = default;
            Assert.False(empty.TryMatch(frameA, 42UL, out _));
            Assert.False(HeroRespawnScope.Enter(System.IntPtr.Zero, 42UL, 2).TryMatch(System.IntPtr.Zero, 42UL, out _));
            Assert.False(HeroRespawnScope.Enter(frameA, 0UL, 2).TryMatch(frameA, 0UL, out _));

            var outer = HeroRespawnScope.Enter(frameA, 42UL, 1);
            Assert.True(outer.TryMatch(frameA, 42UL, out int outerInfo));
            Assert.Equal(1, outerInfo);
            Assert.False(outer.TryMatch(frameB, 42UL, out _));
            Assert.False(outer.TryMatch(frameA, 99UL, out _));

            var inner = HeroRespawnScope.Enter(frameA, 99UL, 2);
            Assert.True(inner.TryMatch(frameA, 99UL, out int innerInfo));
            Assert.Equal(2, innerInfo);
            Assert.False(inner.TryMatch(frameA, 42UL, out _));

            // Restoring outer scope after inner finalizer resumes outer matching.
            Assert.True(outer.TryMatch(frameA, 42UL, out outerInfo));
            Assert.Equal(1, outerInfo);
        }
    }
}
