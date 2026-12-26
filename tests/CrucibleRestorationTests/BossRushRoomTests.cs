using System;
using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class BossRushRoomTests
    {
        private const long Chunk = BossRushPolicy.BossChunk;
        private const long Bucket = BossRushPolicy.BossBucket;
        private const long Darak = 4088593489119459626L;
        private const long Twins = 347037536032162506L;

        [Fact]
        public void CrossingBetweenBossesUsesTeleportIndexUntilAllPlayersCatchUp()
        {
            Assert.Equal(-1, BossRushRoomPolicy.CurrentFloor(new[] { 4, 3 }));
            Assert.Equal(-1, BossRushRoomPolicy.CurrentFloor(new[] { 3, 4 }));
            Assert.Equal(Twins, Select(5, new RoomNugget(Bucket, Twins)));
            Assert.Equal(0, Select(5, new RoomNugget(Bucket, Darak)));
            Assert.Equal(0, Select(8, new RoomNugget(Bucket, Twins)));
            Assert.Equal(5, BossRushRoomPolicy.CurrentFloor(new[] { 4, 4 }));
        }

        [Fact]
        public void LateJoinsAndReplaysUseOnlyTheCurrentRoster()
        {
            foreach (int index in new[] { 5, 6, 2, 5, 7, 1, 3, 4 })
            {
                long expected = BossRushPolicy.BossNugget(index);
                var candidates = new[] { new RoomNugget(Bucket, expected) };
                foreach (int players in new[] { 1, 4, 2, 1, 3 })
                {
                    var roster = new int[players];
                    Array.Fill(roster, index - 1);
                    int current = BossRushRoomPolicy.CurrentFloor(roster);
                    Assert.Equal(index, current);
                    Assert.Equal(expected, Select(current, candidates));
                }
            }
        }

        [Fact]
        public void MissingInvalidAndTransitionalProgressNeverGuessAFloor()
        {
            Assert.Equal(-1, BossRushRoomPolicy.CurrentFloor(Array.Empty<int>()));
            Assert.Equal(-1, BossRushRoomPolicy.CurrentFloor(new[] { -1 }));
            Assert.Equal(-1, BossRushRoomPolicy.CurrentFloor(new[] { int.MaxValue }));
            Assert.Equal(-1, BossRushRoomPolicy.CurrentFloor(new[] { 8 }));
            Assert.Equal(-1, BossRushRoomPolicy.CurrentFloor(new[] { 4, 4, 4, 0 }));
            Assert.Equal(0, Select(-1, new RoomNugget(Bucket, Darak)));
            Assert.Equal(0, Select(0, new RoomNugget(Bucket, Darak)));
            Assert.Equal(0, Select(8, new RoomNugget(Bucket, Darak)));
            Assert.Equal(0, Select(9, new RoomNugget(Bucket, Darak)));
        }

        [Fact]
        public void OnlyOneUnambiguousEntryInTheBossBucketCanWin()
        {
            var right = new RoomNugget(Bucket, Twins);
            var other = new RoomNugget(100, 101);
            var wrong = new RoomNugget(Bucket, Darak);
            Assert.Equal(Twins, Select(5, other, right));
            Assert.Equal(Twins, Select(5, right, other));
            Assert.Equal(0, Select(5, right, right));
            Assert.Equal(0, Select(5, wrong, right));
            Assert.Equal(0, Select(5, right, wrong));
            Assert.Equal(0, Select(5, other));
            Assert.Equal(0, Select(5));
            Assert.Equal(0, Select(5, new RoomNugget(0, Twins), right));
            Assert.Equal(0, Select(5, new RoomNugget(Bucket, 0)));
            Assert.Equal(0, BossRushRoomPolicy.SelectBossNugget(5, 10, new[] { right }));
        }

        [Fact]
        public void AnUnresolvedOrStableBindingBelongsToNativeClearLogic()
        {
            Assert.False(BossRushRoomPolicy.ShouldRebind(1, 40, 41, true));
            Assert.False(BossRushRoomPolicy.ShouldRebind(Chunk, -1, 41, true));
            Assert.False(BossRushRoomPolicy.ShouldRebind(Chunk, 40, -1, true));
            Assert.False(BossRushRoomPolicy.ShouldRebind(Chunk, 40, 41, false));
            Assert.True(BossRushRoomPolicy.ShouldRebind(Chunk, 40, 41, true));
            Assert.False(BossRushRoomPolicy.ShouldRebind(Chunk, 41, 41, true));
        }

        [Fact]
        public void DeadTeammateInRespawnWindowDoesNotBlockLivingPartyFloorTracking()
        {
            for (int completed = 1; completed < BossRushPolicy.LastRoom; completed++)
            {
                var living = new BossRushMember(InRun: true, Alive: true, Completed: completed);
                var deadPrevious = new BossRushMember(InRun: true, Alive: false, Completed: completed - 1);
                var respawnedAtrium = new BossRushMember(InRun: false, Alive: true, Completed: 0);

                // 2p: P1 advanced to N+1 while P2 is dead in Boss N awaiting respawn.
                Assert.Equal(completed + 1, BossRushRoomPolicy.CurrentFloor(new[] { living, deadPrevious }));
                Assert.Equal(completed + 1, BossRushRoomPolicy.CurrentFloor(new[] { deadPrevious, living }));

                // 4p: living teammates in N+1 + dead peer in N + respawned peer in Atrium.
                Assert.Equal(completed + 1, BossRushRoomPolicy.CurrentFloor(
                    new[] { deadPrevious, living, respawnedAtrium, living }));

                // Two living teammates mid-transition still return -1.
                var livingPrevious = new BossRushMember(InRun: true, Alive: true, Completed: completed - 1);
                Assert.Equal(-1, BossRushRoomPolicy.CurrentFloor(new[] { living, livingPrevious }));
                Assert.Equal(-1, BossRushRoomPolicy.CurrentFloor(new[] { livingPrevious, living }));
            }
        }

        [Fact]
        public void FullWipeAndInvalidLivingProgressReturnMinusOne()
        {
            var dead1 = new BossRushMember(InRun: true, Alive: false, Completed: 2);
            var dead2 = new BossRushMember(InRun: true, Alive: false, Completed: 3);
            var atrium = new BossRushMember(InRun: false, Alive: true, Completed: 0);

            Assert.Equal(-1, BossRushRoomPolicy.CurrentFloor(Array.Empty<BossRushMember>()));
            Assert.Equal(-1, BossRushRoomPolicy.CurrentFloor(new[] { dead1 }));
            Assert.Equal(-1, BossRushRoomPolicy.CurrentFloor(new[] { dead1, dead2 }));
            Assert.Equal(-1, BossRushRoomPolicy.CurrentFloor(new[] { dead1, atrium }));
            Assert.Equal(-1, BossRushRoomPolicy.CurrentFloor(new[] { new BossRushMember(true, true, -1) }));
            Assert.Equal(-1, BossRushRoomPolicy.CurrentFloor(new[] { new BossRushMember(true, true, BossRushPolicy.LastRoom) }));
        }

        private static long Select(int index, params RoomNugget[] candidates) =>
            BossRushRoomPolicy.SelectBossNugget(index, Chunk, candidates);
    }
}
