using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class BossRushPolicyTests
    {
        [Fact]
        public void SecondStatueRequiresOptInAndTheInRealmPool()
        {
            Assert.False(BossRushPolicy.Enabled(null));
            Assert.True(BossRushPolicy.Enabled(EchoTrialConfig.CreateDefault()));
            Assert.False(BossRushPolicy.Enabled(new EchoTrialConfig { UnlockTrial2 = false }));
            var disabled = new EchoTrialConfig { UnlockTrial2 = true, DisableContentInstancing = false };
            Assert.False(QuestGateEvaluator.IsCompletedStepEnabled(QuestGateEvaluator.Step012Unlock2ndTrial, disabled, introComplete: true));
            var enabled = new EchoTrialConfig { UnlockTrial2 = true }.Normalize();
            Assert.False(QuestGateEvaluator.IsCompletedStepEnabled(QuestGateEvaluator.Step012Unlock2ndTrial, enabled));
            Assert.True(QuestGateEvaluator.IsCompletedStepEnabled(QuestGateEvaluator.Step012Unlock2ndTrial, enabled, introComplete: true));
            Assert.False(QuestGateEvaluator.IsCompletedStepEnabled(QuestGateEvaluator.Step014Unlock4thTrial, enabled, introComplete: true));
        }

        [Fact]
        public void AllSevenBossesHaveOneFixedEntryInTheBossRushOrder()
        {
            long[] expected =
            {
                0,
                738488087421578882L,  // F1: Warrick
                347037536032162506L,  // F2: Riven Twins
                4088593489119459626L, // F3: Sewer Darak
                4168046500656966451L, // F4: Lost Huntress (Donor A)
                1895530167724632230L, // F5: Caretaker + Tusk (Donor B)
                4566086479376758879L, // F6: Echo Knight
                494262534656620643L,  // F7: Broken Vow
                0
            };
            Assert.Equal(8, BossRushPolicy.LastRoom);
            Assert.Equal(9, BossRushPolicy.LastRoom + 1);
            Assert.Equal(2, BossRushPolicy.RosterRevision);
            Assert.Equal(default, BossRushPolicy.Room(0));
            Assert.Equal(default, BossRushPolicy.Room(9));
            Assert.Equal(347037536032162506L, BossRushPolicy.BossNugget(2));
            Assert.Equal(4088593489119459626L, BossRushPolicy.BossNugget(3));
            Assert.Equal(4168046500656966451L, BossRushPolicy.BossNugget(4));
            Assert.Equal(1895530167724632230L, BossRushPolicy.BossNugget(5));
            Assert.Equal(4566086479376758879L, BossRushPolicy.BossNugget(6));
            Assert.Equal(494262534656620643L, BossRushPolicy.BossNugget(7));
            for (int index = 1; index < expected.Length; ++index)
            {
                var room = BossRushPolicy.Room(index);
                Assert.Equal(expected[index], BossRushPolicy.BossNugget(index));
                if (expected[index] == 0) continue;
                Assert.Equal(new RushRoom(402881206395237272L, 6, 2924819513664309194L,
                    3520999958539599033L, expected[index]), room);
            }
            Assert.Equal(new RushRoom(1761522270753473358L, 4, 4357950812996533142L, 1770080150265468370L,
                2272854189133140808L), BossRushPolicy.Room(8));
        }

        [Fact]
        public void ConsecutiveBossTransitionsShareBossChunkWithoutCheckpoint()
        {
            const long bossChunk = 2924819513664309194L;
            Assert.Equal(bossChunk, BossRushPolicy.BossChunk);

            for (int from = 1; from <= 6; ++from)
            {
                var current = BossRushPolicy.Room(from);
                var next = BossRushPolicy.Room(from + 1);
                Assert.Equal(bossChunk, current.Chunk);
                Assert.Equal(bossChunk, next.Chunk);
                Assert.Equal(current.Chunk, next.Chunk);
                Assert.NotEqual(0L, BossRushPolicy.BossNugget(from));
                Assert.NotEqual(0L, BossRushPolicy.BossNugget(from + 1));
            }

            // Riven Twins (2) transitions directly to Sewer Darak (3), and Lost Huntress (4) to Caretaker + Tusk (5).
            Assert.Equal(347037536032162506L, BossRushPolicy.Room(2).Nugget);
            Assert.Equal(4088593489119459626L, BossRushPolicy.Room(3).Nugget);
            Assert.Equal(4168046500656966451L, BossRushPolicy.Room(4).Nugget);
            Assert.Equal(1895530167724632230L, BossRushPolicy.Room(5).Nugget);
            Assert.Equal(BossRushPolicy.Room(2).Chunk, BossRushPolicy.Room(3).Chunk);
            Assert.Equal(BossRushPolicy.Room(4).Chunk, BossRushPolicy.Room(5).Chunk);
        }

        [Fact]
        public void MissingOrSubstitutedRoomsDoNotPermitPoolEntry()
        {
            for (int i = 1; i <= BossRushPolicy.LastRoom; ++i)
            {
                var room = BossRushPolicy.Room(i);
                long spawn = i == 8 ? 2674669725237112112L : 2668302819646313143L;
                Assert.True(BossRushPolicy.ValidDestination(i, room.Floor, room.Chunk, spawn));
                Assert.False(BossRushPolicy.ValidDestination(i, room.Floor, room.Chunk, 0));
                Assert.False(BossRushPolicy.ValidDestination(i, room.Floor, room.Chunk, spawn + 1));
                Assert.False(BossRushPolicy.ValidDestination(i, room.Floor, room.Chunk + 1, spawn));
                Assert.False(BossRushPolicy.ValidDestination(i, room.Floor + 1, room.Chunk, spawn));
            }
            Assert.False(BossRushPolicy.ValidDestination(0, 0, 0, 12));
            Assert.False(BossRushPolicy.ValidDestination(9, 0, 0, 12));
        }

        [Theory]
        [InlineData(TrialPhase.Locked, true)]
        [InlineData(TrialPhase.Open, true)]
        [InlineData(TrialPhase.Resetting, false)]
        [InlineData(TrialPhase.Generating, false)]
        [InlineData(TrialPhase.Finished, false)]
        public void BossRoomHooksCannotClaimAnotherStatueOrTheOldGuid(TrialPhase phase, bool expected)
        {
            var cfg = new EchoTrialConfig { UnlockTrial2 = true };
            const long key = QuestGateEvaluator.Step012Unlock2ndTrial;
            Assert.Equal(expected, BossRushPolicy.Active(cfg, phase, key, 5973112006018325L));
            Assert.False(BossRushPolicy.Active(cfg, phase, key, 1509816363606571268L));
            Assert.False(BossRushPolicy.Active(cfg, phase, key, CoopTrialPolicy.FirstPlaylist));
            Assert.False(BossRushPolicy.Active(cfg, phase, QuestGateEvaluator.Step011Unlock1stTrial, BossRushPolicy.Playlist));
            Assert.False(BossRushPolicy.Active(new EchoTrialConfig { UnlockTrial2 = false }, phase, key, BossRushPolicy.Playlist));
        }
    }
}
