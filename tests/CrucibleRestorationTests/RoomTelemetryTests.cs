using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class RoomTelemetryTests
    {
        private static readonly RoomBufferState Allocated = new(true, true, 0, 0);
        private static readonly RoomBufferState Released = new(false, false, 0, 0);

        [Fact]
        public void NextRunReacquiresOnlyAfterBothListsWereReturned()
        {
            Assert.Equal(RoomRecordAction.Native, RoomBufferState.Decide(false, Allocated, Allocated));
            Assert.Equal(RoomRecordAction.Native, RoomBufferState.Decide(true, Allocated, Allocated));
            Assert.Equal(RoomRecordAction.Reacquire, RoomBufferState.Decide(false, Released, Released));
            Assert.Equal(RoomRecordAction.Native, RoomBufferState.Decide(true, new(true, true, 1, 1), Allocated));
        }

        [Fact]
        public void ActiveRunIsNeverReplacedEvenIfBothBuffersHaveGoneAway()
        {
            Assert.Equal(RoomRecordAction.SkipUnavailable, RoomBufferState.Decide(true, Released, Released));
            Assert.Equal(RoomRecordAction.Native, RoomBufferState.Decide(true, Allocated, Allocated));
        }

        [Theory]
        [InlineData(true, false, 0, 0)]
        [InlineData(false, true, 0, 0)]
        [InlineData(false, false, 1, 0)]
        [InlineData(false, false, 0, 1)]
        [InlineData(true, true, 1, 64)]
        public void PartialReleaseAndRemainingEntriesNeverInvalidateTheCache(
            bool pool, bool blocks, int blockCount, int count)
        {
            var other = new RoomBufferState(pool, blocks, blockCount, count);
            foreach (bool active in new[] { false, true })
            {
                Assert.Equal(RoomRecordAction.Native, RoomBufferState.Decide(active, other, Released));
                Assert.Equal(RoomRecordAction.Native, RoomBufferState.Decide(active, Released, other));
            }
        }
    }
}
