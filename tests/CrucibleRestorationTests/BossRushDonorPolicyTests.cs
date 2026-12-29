using System;
using System.Collections.Generic;
using CrucibleRestoration;
using Xunit;
using Role = CrucibleRestoration.BrokenVowPolicy.EncounterCombatantRole;

namespace CrucibleRestorationTests
{
    public sealed class BossRushDonorPolicyTests
    {
        [Fact]
        public void DonorSpecsMatchVerifiedOpenBetaGuidsAndDistinctFloorInstances()
        {
            Assert.Equal(2042228797887191147L, BossRushDonorPolicy.EmptyLootSourceGuid);

            var donorA = BossRushDonorPolicy.DonorA;
            Assert.Equal(4, donorA.Floor);
            Assert.Equal(4168046500656966451L, donorA.NuggetGuid);
            Assert.Equal(BossRushPolicy.BossNugget(4), donorA.NuggetGuid);
            Assert.Equal(3694620555907298265L, donorA.StorageGuid);
            Assert.Equal(220368044461660881L, donorA.StrategyGuid);
            Assert.Equal(-1626030785, donorA.ZoneGuid);
            Assert.Equal(-214597907, donorA.PrimaryInstanceId);
            Assert.Equal(BossRushPolicy.BossInstance(4), donorA.PrimaryInstanceId);
            Assert.Equal(4609827246441455822L, donorA.PrimaryNpcGuid);
            Assert.Equal(2232906608837135418L, donorA.PrimaryEntityDataGuid);
            Assert.Equal(60, donorA.BattleType);
            Assert.Equal(1521185991065581067L, donorA.CoordinatorGuid);
            Assert.False(donorA.HasSecondary);

            var donorB = BossRushDonorPolicy.DonorB;
            Assert.Equal(5, donorB.Floor);
            Assert.Equal(1895530167724632230L, donorB.NuggetGuid);
            Assert.Equal(BossRushPolicy.BossNugget(5), donorB.NuggetGuid);
            Assert.Equal(595790211067479912L, donorB.StorageGuid);
            Assert.Equal(584547528318145847L, donorB.StrategyGuid);
            Assert.Equal(-874381071, donorB.ZoneGuid);
            Assert.Equal(92273670, donorB.PrimaryInstanceId);
            Assert.Equal(BossRushPolicy.BossInstance(5), donorB.PrimaryInstanceId);
            Assert.Equal(3838432668754408337L, donorB.PrimaryNpcGuid);
            Assert.Equal(119919807426001402L, donorB.PrimaryEntityDataGuid);
            Assert.Equal(70, donorB.BattleType);
            Assert.Equal(122066081800613925L, donorB.CoordinatorGuid);
            Assert.True(donorB.HasSecondary);
            Assert.Equal(BossRushDonorPolicy.TuskInstanceId, donorB.SecondaryInstanceId);
            Assert.Equal(BossRushPolicy.SecondaryBossInstance(5), donorB.SecondaryInstanceId);
            Assert.Equal(862371538472989869L, donorB.SecondaryNpcGuid);
            Assert.Equal(2469098057792173322L, donorB.SecondaryEntityDataGuid);

            var allIds = new HashSet<int>();
            for (int floor = 1; floor < BossRushPolicy.LastRoom; floor++)
            {
                int primary = BossRushPolicy.BossInstance(floor);
                Assert.NotEqual(0, primary);
                Assert.True(allIds.Add(primary));
                int secondary = BossRushPolicy.SecondaryBossInstance(floor);
                if (secondary != 0) Assert.True(allIds.Add(secondary));
            }
            Assert.Equal(8, allIds.Count);
        }

        [Fact]
        public void TuskLateralSpawnOffsetSitsSquarelyInsideBossCArenaAboutFourMetersFromCaretaker()
        {
            long baseX = BossRushDonorPolicy.CaretakerSpawnXRaw;
            long baseY = BossRushDonorPolicy.CaretakerSpawnYRaw;
            long baseZ = BossRushDonorPolicy.CaretakerSpawnZRaw;
            Assert.True(BossRushDonorPolicy.IsValidArenaSpawn(baseX, baseY, baseZ));

            var tusk = BossRushDonorPolicy.ComputeTuskSpawnPosition(baseX, baseY, baseZ);
            Assert.True(BossRushDonorPolicy.IsValidArenaSpawn(tusk.X, tusk.Y, tusk.Z));
            Assert.Equal(baseY, tusk.Y);

            double dx = (tusk.X - baseX) / 65536.0;
            double dz = (tusk.Z - baseZ) / 65536.0;
            double distanceMeters = Math.Sqrt(dx * dx + dz * dz);
            Assert.InRange(distanceMeters, 3.95, 4.05);

            // Independently verify both Caretaker and Tusk spawns have generous margin inside the arena
            // (all 4 cardinal 5m probes around Tusk stay inside BossC arena & outside the BossGate).
            const long fiveMeters = 5L * 65536L;
            Assert.True(BossRushDonorPolicy.IsValidArenaSpawn(tusk.X + fiveMeters, tusk.Y, tusk.Z));
            Assert.True(BossRushDonorPolicy.IsValidArenaSpawn(tusk.X - fiveMeters, tusk.Y, tusk.Z));
            Assert.True(BossRushDonorPolicy.IsValidArenaSpawn(tusk.X, tusk.Y, tusk.Z + fiveMeters));
            Assert.True(BossRushDonorPolicy.IsValidArenaSpawn(tusk.X, tusk.Y, tusk.Z - fiveMeters));
        }

        [Fact]
        public void FloorFiveHealthScalingAppliesOnlyToBossRushCaretakerAndTusk()
        {
            Assert.True(BossRushDonorPolicy.TryGetFloor5HealthCompoundRaw(true, Role.Caretaker, out long caretakerRaw));
            Assert.Equal(114688L, caretakerRaw);
            Assert.Equal(2.75m, 1m + caretakerRaw / 65536m);

            Assert.True(BossRushDonorPolicy.TryGetFloor5HealthCompoundRaw(true, Role.Tusk, out long tuskRaw));
            Assert.Equal(81920L, tuskRaw);
            Assert.Equal(2.25m, 1m + tuskRaw / 65536m);

            Assert.False(BossRushDonorPolicy.TryGetFloor5HealthCompoundRaw(false, Role.Caretaker, out long offCaretaker));
            Assert.Equal(0L, offCaretaker);
            Assert.False(BossRushDonorPolicy.TryGetFloor5HealthCompoundRaw(false, Role.Tusk, out long offTusk));
            Assert.Equal(0L, offTusk);
            Assert.False(BossRushDonorPolicy.TryGetFloor5HealthCompoundRaw(true, Role.Executioner, out _));
            Assert.False(BossRushDonorPolicy.TryGetFloor5HealthCompoundRaw(true, Role.BulwarkShield, out _));
            Assert.False(BossRushDonorPolicy.TryGetFloor5HealthCompoundRaw(true, Role.None, out _));
        }

        [Theory]
        [InlineData(true, true, true, true)]
        [InlineData(false, true, true, false)]
        [InlineData(true, false, true, false)]
        [InlineData(true, true, false, false)]
        [InlineData(false, false, false, false)]
        public void AggregateReadinessRequiresBrokenVowAndBothDonors(
            bool brokenVow, bool donorA, bool donorB, bool expected) =>
            Assert.Equal(expected, BossRushDonorPolicy.AreBossRushContentAssetsReady(brokenVow, donorA, donorB));
    }
}
