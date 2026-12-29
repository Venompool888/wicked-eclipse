using System;
using System.Collections.Generic;
using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class BossRushMusicPolicyTests
    {
        private const long Trial2Key = QuestGateEvaluator.Step012Unlock2ndTrial;
        private const long Trial2Source = BossRushPolicy.Playlist;

        [Fact]
        public void BossMusicGroupDescriptorMatchesVerifiedGuidAndWwiseId()
        {
            Assert.Equal("A7FE8B94-A5BE-4556-8CF5-D1043081C5E8", BossRushMusicPolicy.BossMusicGroupGuidText);
            Assert.Equal(4996363074894990228UL, BossRushMusicPolicy.BossMusicGroupData1);
            Assert.Equal(16772954430450562444UL, BossRushMusicPolicy.BossMusicGroupData2);
            Assert.Equal(2935806393u, BossRushMusicPolicy.BossMusicGroupId);

            AssertGuidMatchesUint64Pair(
                BossRushMusicPolicy.BossMusicGroupGuidText,
                BossRushMusicPolicy.BossMusicGroupData1,
                BossRushMusicPolicy.BossMusicGroupData2);
        }

        [Theory]
        [InlineData(1, "Warrick", 1379353382702939381L, 71944678000728249L, "DF8CA81D-F954-40C4-9A88-C60ADBCB6566", 4667129256785782813UL, 7378527706155485338UL, 1558041638u)]
        [InlineData(2, "RivenTwins", 3484702256751323333L, 3165564968491659905L, "ABE71A4D-178E-4FD7-9CE2-7A32C62C6DE3", 5753092950525942349UL, 16387803848833163932UL, 1941444726u)]
        [InlineData(3, "SewerDarak", 3966694298083862108L, 1856272989380713448L, "631BF9B5-6EF8-42AD-A0AB-691F691D4B0F", 4804618390567909813UL, 1102006871158008736UL, 2485388143u)]
        [InlineData(4, "PlagueBear", 220368044461660881L, 2269303412806068251L, "39BC62EC-E26C-4163-BC6A-74869BE21834", 4711858589612663532UL, 3753999447016893116UL, 3449407729u)]
        [InlineData(5, "Caretaker", 584547528318145847L, 193589286115033219L, "295C0FDA-9566-4369-A2C7-9008C8352AC2", 4857577939108892634UL, 13991054325633304482UL, 3860983935u)]
        public void FloorsOneThroughFiveMapToExactStoryBossWwiseStates(
            int expectedFloor,
            string expectedLabel,
            long bossCStrategyGuid,
            long expectedStoryStrategyGuid,
            string expectedGuidText,
            ulong expectedData1,
            ulong expectedData2,
            uint expectedStateId)
        {
            Assert.True(BossRushMusicPolicy.TryResolveStoryBossMusic(true, bossCStrategyGuid, out var target));

            Assert.Equal(expectedFloor, target.Floor);
            Assert.Equal(expectedLabel, target.BossLabel);
            Assert.Equal(bossCStrategyGuid, target.BossCStrategyGuid);
            Assert.Equal(expectedStoryStrategyGuid, target.StoryStrategyGuid);
            Assert.Equal(expectedGuidText, target.StateGuidText);
            Assert.Equal(expectedData1, target.StateGuidData1);
            Assert.Equal(expectedData2, target.StateGuidData2);
            Assert.Equal(expectedStateId, target.StateId);

            Assert.Equal(BossRushMusicPolicy.BossMusicGroupGuidText, target.GroupGuidText);
            Assert.Equal(BossRushMusicPolicy.BossMusicGroupData1, target.GroupGuidData1);
            Assert.Equal(BossRushMusicPolicy.BossMusicGroupData2, target.GroupGuidData2);
            Assert.Equal(BossRushMusicPolicy.BossMusicGroupId, target.GroupId);

            AssertGuidMatchesUint64Pair(target.StateGuidText, target.StateGuidData1, target.StateGuidData2);
            Assert.True(BossRushMusicPolicy.IsResolvedStateValid(target, expectedStateId, BossRushMusicPolicy.BossMusicGroupId));
            Assert.False(BossRushMusicPolicy.IsResolvedStateValid(target, 0u, BossRushMusicPolicy.BossMusicGroupId));
            Assert.False(BossRushMusicPolicy.IsResolvedStateValid(target, expectedStateId, 0u));
            Assert.False(BossRushMusicPolicy.IsResolvedStateValid(target, 970093893u, BossRushMusicPolicy.BossMusicGroupId));
        }

        [Fact]
        public void AllFiveMappedTargetsHaveDistinctStrategiesStateGuidsAndStateIds()
        {
            long[] strategies =
            {
                BossRushMusicPolicy.Floor1WarrickStrategyGuid,
                BossRushMusicPolicy.Floor2RivenTwinsStrategyGuid,
                BossRushMusicPolicy.Floor3SewerDarakStrategyGuid,
                BossRushMusicPolicy.Floor4LostHuntressDonorAStrategyGuid,
                BossRushMusicPolicy.Floor5CaretakerDonorBStrategyGuid,
            };

            var floors = new HashSet<int>();
            var stateIds = new HashSet<uint>();
            var stateGuids = new HashSet<(ulong, ulong)>();
            var storyStrategies = new HashSet<long>();

            foreach (long strategy in strategies)
            {
                Assert.True(BossRushMusicPolicy.TryResolveStoryBossMusic(true, strategy, out var target));
                Assert.True(floors.Add(target.Floor));
                Assert.True(stateIds.Add(target.StateId));
                Assert.True(stateGuids.Add((target.StateGuidData1, target.StateGuidData2)));
                Assert.True(storyStrategies.Add(target.StoryStrategyGuid));
            }
        }

        [Theory]
        [InlineData(2948154980826799008L)] // F6 Echo Knight (already plays 970093893)
        [InlineData(3763531183571783452L)] // F7 Broken Vow (untouched)
        [InlineData(0L)]
        [InlineData(-1L)]
        [InlineData(71944678000728249L)]   // Story Warrick strategy (not BossC)
        [InlineData(1324814929607073867L)] // Story Bridge Darak strategy
        [InlineData(999999999999999999L)]  // Unknown strategy
        public void FloorSixFloorSevenZeroAndUnknownStrategiesPassThrough(long strategyGuid)
        {
            Assert.False(BossRushMusicPolicy.TryResolveStoryBossMusic(true, strategyGuid, out var target));
            Assert.Equal(default, target);
        }

        [Theory]
        [InlineData(BossRushMusicPolicy.Floor1WarrickStrategyGuid)]
        [InlineData(BossRushMusicPolicy.Floor2RivenTwinsStrategyGuid)]
        [InlineData(BossRushMusicPolicy.Floor3SewerDarakStrategyGuid)]
        [InlineData(BossRushMusicPolicy.Floor4LostHuntressDonorAStrategyGuid)]
        [InlineData(BossRushMusicPolicy.Floor5CaretakerDonorBStrategyGuid)]
        public void NonBossRushSessionsAlwaysPassThrough(long strategyGuid)
        {
            Assert.False(BossRushMusicPolicy.TryResolveStoryBossMusic(false, strategyGuid, out var target));
            Assert.Equal(default, target);
        }

        [Theory]
        [InlineData(true, TrialPhase.Open, Trial2Key, Trial2Source, true)]
        [InlineData(true, TrialPhase.Locked, Trial2Key, Trial2Source, true)]
        [InlineData(false, TrialPhase.Open, Trial2Key, Trial2Source, false)]
        [InlineData(true, TrialPhase.Generating, Trial2Key, Trial2Source, false)]
        [InlineData(true, TrialPhase.Resetting, Trial2Key, Trial2Source, false)]
        [InlineData(true, TrialPhase.Finished, Trial2Key, Trial2Source, false)]
        [InlineData(true, TrialPhase.Open, QuestGateEvaluator.Step011Unlock1stTrial, Trial2Source, false)]
        [InlineData(true, TrialPhase.Open, Trial2Key, CoopTrialPolicy.FirstPlaylist, false)]
        public void SessionScopedResolverEnforcesActiveTrial2BossRushMode(
            bool isBossRushMode,
            TrialPhase phase,
            long playlistKey,
            long sourcePlaylist,
            bool expectedMatch)
        {
            var config = EchoTrialConfig.CreateDefault();
            bool resolved = BossRushMusicPolicy.TryResolveStoryBossMusic(
                config,
                phase,
                playlistKey,
                sourcePlaylist,
                isBossRushMode,
                BossRushMusicPolicy.Floor4LostHuntressDonorAStrategyGuid,
                out var target);

            Assert.Equal(expectedMatch, resolved);
            if (expectedMatch)
                Assert.Equal(3449407729u, target.StateId);
            else
                Assert.Equal(default, target);
        }

        [Fact]
        public void DisabledOrNullConfigRejectsSessionScopedOverride()
        {
            Assert.False(BossRushMusicPolicy.TryResolveStoryBossMusic(
                null,
                TrialPhase.Open,
                Trial2Key,
                Trial2Source,
                true,
                BossRushMusicPolicy.Floor1WarrickStrategyGuid,
                out _));

            Assert.False(BossRushMusicPolicy.TryResolveStoryBossMusic(
                new EchoTrialConfig { UnlockTrial2 = false },
                TrialPhase.Open,
                Trial2Key,
                Trial2Source,
                true,
                BossRushMusicPolicy.Floor1WarrickStrategyGuid,
                out _));

            Assert.False(BossRushMusicPolicy.TryResolveStoryBossMusic(
                new EchoTrialConfig { DisableContentInstancing = false },
                TrialPhase.Open,
                Trial2Key,
                Trial2Source,
                true,
                BossRushMusicPolicy.Floor1WarrickStrategyGuid,
                out _));
        }

        [Fact]
        public void RetryTrackerEnforcesCooldownAndLatchesAfterMaxAttempts()
        {
            var tracker = new BossRushMusicPolicy.StrategyResolveRetryTracker(maxAttempts: 3, cooldownMs: 1000L);
            long f4 = BossRushMusicPolicy.Floor4LostHuntressDonorAStrategyGuid;
            long f5 = BossRushMusicPolicy.Floor5CaretakerDonorBStrategyGuid;

            Assert.True(tracker.CanAttempt(f4, 0L));
            Assert.False(tracker.IsLatched(f4));

            // Attempt 1 fails at t=1000ms -> blocked during cooldown, allowed at t=2000ms.
            Assert.False(tracker.RecordFailure(f4, 1000L, out int count));
            Assert.Equal(1, count);
            Assert.False(tracker.IsLatched(f4));
            Assert.False(tracker.CanAttempt(f4, 1500L));
            Assert.False(tracker.CanAttempt(f4, 1999L));
            Assert.True(tracker.CanAttempt(f4, 2000L));

            // Independent strategy is unaffected by F4 failures.
            Assert.True(tracker.CanAttempt(f5, 1000L));

            // Attempt 2 fails at t=2000ms -> still retries after cooldown.
            Assert.False(tracker.RecordFailure(f4, 2000L, out count));
            Assert.Equal(2, count);
            Assert.False(tracker.IsLatched(f4));
            Assert.False(tracker.CanAttempt(f4, 2999L));
            Assert.True(tracker.CanAttempt(f4, 3000L));

            // Attempt 3 fails at t=3000ms -> permanently latched until Clear().
            Assert.True(tracker.RecordFailure(f4, 3000L, out count));
            Assert.Equal(3, count);
            Assert.True(tracker.IsLatched(f4));
            Assert.False(tracker.CanAttempt(f4, 10_000L));
            Assert.False(tracker.CanAttempt(f4, 1_000_000L));

            // Session reset clears the latch and cooldown.
            tracker.Clear();
            Assert.False(tracker.IsLatched(f4));
            Assert.True(tracker.CanAttempt(f4, 3001L));
        }

        [Fact]
        public void RetryTrackerSuccessClearsTransientFailuresAndRejectsInvalidStrategyGuid()
        {
            var tracker = new BossRushMusicPolicy.StrategyResolveRetryTracker();
            long f1 = BossRushMusicPolicy.Floor1WarrickStrategyGuid;

            Assert.False(tracker.CanAttempt(0L, 0L));
            Assert.False(tracker.CanAttempt(-1L, 0L));
            Assert.False(tracker.RecordFailure(0L, 0L, out int zeroCount));
            Assert.Equal(0, zeroCount);

            Assert.False(tracker.RecordFailure(f1, 100L, out int count));
            Assert.Equal(1, count);
            Assert.False(tracker.CanAttempt(f1, 200L));

            tracker.RecordSuccess(f1);
            Assert.False(tracker.IsLatched(f1));
            Assert.True(tracker.CanAttempt(f1, 200L));
        }

        [Theory]
        [InlineData(BossRushMusicPolicy.Floor1WarrickZoneId, 414716789)]
        [InlineData(BossRushMusicPolicy.Floor2RivenTwinsZoneId, 1994980528)]
        [InlineData(BossRushMusicPolicy.Floor3SewerDarakZoneId, -1457271000)]
        [InlineData(BossRushMusicPolicy.Floor4PlagueBearDonorAZoneId, -1626030785)]
        [InlineData(BossRushMusicPolicy.Floor5CaretakerDonorBZoneId, -874381071)]
        public void ShouldSuppressZoneMusicAnimatorSuppressesFloorsOneThroughFiveInBossRush(int zoneId, int expectedConstant)
        {
            Assert.Equal(expectedConstant, zoneId);
            Assert.True(BossRushMusicPolicy.ShouldSuppressZoneMusicAnimator(
                isBossRush: true,
                groupId: BossRushMusicPolicy.BossMusicGroupId,
                zoneId: zoneId));
        }

        [Theory]
        [InlineData(true, BossRushMusicPolicy.BossMusicGroupId, BossRushMusicPolicy.Floor6EchoKnightZoneId)]  // F6 Echo Knight (-908706334)
        [InlineData(true, BossRushMusicPolicy.BossMusicGroupId, BossRushMusicPolicy.Floor7BrokenVowZoneId)]   // F7 Broken Vow (1129824205)
        [InlineData(true, BossRushMusicPolicy.BossMusicGroupId, 0)]                                            // Unknown zone 0
        [InlineData(true, BossRushMusicPolicy.BossMusicGroupId, 123456789)]                                    // Arbitrary Story zone
        [InlineData(false, BossRushMusicPolicy.BossMusicGroupId, BossRushMusicPolicy.Floor1WarrickZoneId)]     // Non-BossRush F1
        [InlineData(false, BossRushMusicPolicy.BossMusicGroupId, BossRushMusicPolicy.Floor3SewerDarakZoneId)]  // Non-BossRush F3
        [InlineData(false, BossRushMusicPolicy.BossMusicGroupId, BossRushMusicPolicy.Floor4PlagueBearDonorAZoneId)]
        [InlineData(false, BossRushMusicPolicy.BossMusicGroupId, BossRushMusicPolicy.Floor5CaretakerDonorBZoneId)]
        [InlineData(true, 0u, BossRushMusicPolicy.Floor3SewerDarakZoneId)]                                     // Zero groupId
        [InlineData(true, 4044581370u, BossRushMusicPolicy.Floor3SewerDarakZoneId)]                            // musicBossPhase group
        [InlineData(true, 3867951668u, BossRushMusicPolicy.Floor4PlagueBearDonorAZoneId)]                      // musicAreas group
        public void ShouldSuppressZoneMusicAnimatorLeavesF6F7NonBossRushWrongGroupAndUnknownZonesUntouched(
            bool isBossRush,
            uint groupId,
            int zoneId)
        {
            Assert.Equal(-908706334, BossRushMusicPolicy.Floor6EchoKnightZoneId);
            Assert.Equal(1129824205, BossRushMusicPolicy.Floor7BrokenVowZoneId);
            Assert.False(BossRushMusicPolicy.ShouldSuppressZoneMusicAnimator(isBossRush, groupId, zoneId));
        }

        [Fact]
        public void FloorMusicCacheResetTrackerResetsOncePerFloorTransitionAcrossF1ToF7()
        {
            var tracker = new BossRushMusicPolicy.FloorMusicCacheResetTracker();
            const long coreA = 0x1001L;

            (long Strategy, bool ExpectedResetType, bool ExpectedResetPhase)[] floors =
            {
                (BossRushMusicPolicy.Floor1WarrickStrategyGuid, true, true),
                (BossRushMusicPolicy.Floor2RivenTwinsStrategyGuid, true, true),
                (BossRushMusicPolicy.Floor3SewerDarakStrategyGuid, true, true),
                (BossRushMusicPolicy.Floor4LostHuntressDonorAStrategyGuid, true, true),
                (BossRushMusicPolicy.Floor5CaretakerDonorBStrategyGuid, true, true),
                (BossRushMusicPolicy.Floor6EchoKnightStrategyGuid, true, true),
                (BossRushMusicPolicy.Floor7BrokenVowStrategyGuid, false, true),
            };

            foreach (var (strategy, expectedResetType, expectedResetPhase) in floors)
            {
                Assert.True(BossRushMusicPolicy.IsBossRushFloorStrategy(strategy));

                // First tick on each floor resets cache once (F7 preserves m_bossTypeId).
                var first = tracker.Evaluate(coreA, strategy, waitForDeathCadence: false);
                Assert.Equal((expectedResetType, expectedResetPhase), first);

                // Steady-state repeat ticks never reset again.
                Assert.Equal((false, false), tracker.Evaluate(coreA, strategy, waitForDeathCadence: false));
                Assert.Equal((false, false), tracker.Evaluate(coreA, strategy, waitForDeathCadence: false));
            }
        }

        [Fact]
        public void FloorMusicCacheResetTrackerResetsWhenDeathCadenceEndsAndPreservesF7TypeId()
        {
            var tracker = new BossRushMusicPolicy.FloorMusicCacheResetTracker();
            const long coreA = 0x2002L;
            long f3 = BossRushMusicPolicy.Floor3SewerDarakStrategyGuid;
            long f7 = BossRushMusicPolicy.Floor7BrokenVowStrategyGuid;

            // Enter F3 -> initial reset.
            Assert.Equal((true, true), tracker.Evaluate(coreA, f3, waitForDeathCadence: false));
            Assert.Equal((false, false), tracker.Evaluate(coreA, f3, waitForDeathCadence: false));

            // Entering death cadence (false -> true) does not reset.
            Assert.Equal((false, false), tracker.Evaluate(coreA, f3, waitForDeathCadence: true));
            Assert.Equal((false, false), tracker.Evaluate(coreA, f3, waitForDeathCadence: true));

            // Exiting death cadence (true -> false) triggers a single reset.
            Assert.Equal((true, true), tracker.Evaluate(coreA, f3, waitForDeathCadence: false));
            Assert.Equal((false, false), tracker.Evaluate(coreA, f3, waitForDeathCadence: false));

            // Fast-warp to F7 while WaitForDeathCadence is still true -> initial F7 reset preserves typeId.
            Assert.Equal((false, true), tracker.Evaluate(coreA, f7, waitForDeathCadence: true));
            Assert.Equal((false, false), tracker.Evaluate(coreA, f7, waitForDeathCadence: true));

            // Death cadence finishes on F7 (true -> false) -> resets phaseId only, preserves typeId.
            Assert.Equal((false, true), tracker.Evaluate(coreA, f7, waitForDeathCadence: false));
            Assert.Equal((false, false), tracker.Evaluate(coreA, f7, waitForDeathCadence: false));
        }

        [Fact]
        public void FloorMusicCacheResetTrackerHandlesCoreReplacementClearAndNonBossRushStrategies()
        {
            var tracker = new BossRushMusicPolicy.FloorMusicCacheResetTracker();
            const long coreA = 0x3003L;
            const long coreB = 0x4004L;
            long f1 = BossRushMusicPolicy.Floor1WarrickStrategyGuid;

            // Invalid coreKey or non-BossC strategy GUIDs are ignored.
            Assert.Equal((false, false), tracker.Evaluate(0L, f1, waitForDeathCadence: false));
            Assert.Equal((false, false), tracker.Evaluate(coreA, 0L, waitForDeathCadence: false));
            Assert.Equal((false, false), tracker.Evaluate(coreA, BossRushMusicPolicy.StoryWarrickStrategyGuid, waitForDeathCadence: false));
            Assert.False(BossRushMusicPolicy.IsBossRushFloorStrategy(BossRushMusicPolicy.StoryWarrickStrategyGuid));

            // First valid evaluation on coreA resets.
            Assert.Equal((true, true), tracker.Evaluate(coreA, f1, waitForDeathCadence: false));
            Assert.Equal((false, false), tracker.Evaluate(coreA, f1, waitForDeathCadence: false));

            // New PlayerMusicManager instance (coreB) resets once even on same floor.
            Assert.Equal((true, true), tracker.Evaluate(coreB, f1, waitForDeathCadence: false));
            Assert.Equal((false, false), tracker.Evaluate(coreB, f1, waitForDeathCadence: false));

            // Clear() resets tracker state for session reset / Uninstall().
            tracker.Clear();
            Assert.Equal((true, true), tracker.Evaluate(coreB, f1, waitForDeathCadence: false));
            Assert.Equal((false, false), tracker.Evaluate(coreB, f1, waitForDeathCadence: false));
        }

        private static void AssertGuidMatchesUint64Pair(string guidText, ulong expectedData1, ulong expectedData2)
        {
            byte[] bytes = Guid.Parse(guidText).ToByteArray();
            ulong actualData1 = BitConverter.ToUInt64(bytes, 0);
            ulong actualData2 = BitConverter.ToUInt64(bytes, 8);
            Assert.Equal(expectedData1, actualData1);
            Assert.Equal(expectedData2, actualData2);
        }
    }
}
