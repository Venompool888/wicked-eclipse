using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class CoopQueuedDiveTests
    {
        private enum Peer { Outside, Arriving, Fighting, Down, HoldingExit, NextRoom }

        private static OpenEntryRoster OnLanding(Peer a, Peer b, bool reverse = false, bool retry = false)
        {
            var group = new OpenEntryRoster();
            foreach (var peer in reverse ? new[] { b, a } : new[] { a, b })
            {
                group.Include(false, peer != Peer.Outside, peer == Peer.NextRoom ? 1 : 0,
                    peer is Peer.Fighting or Peer.Down or Peer.HoldingExit,
                    alive: peer != Peer.Down, changingFloor: peer == Peer.HoldingExit);
            }
            group.Include(true, retry, 0, false);
            return group;
        }

        [Theory]
        [InlineData(TrialPhase.Open)]
        [InlineData(TrialPhase.Locked)]
        public void DeathDuringDiveCannotReopenTheRoomOrSupplyStartedState(TrialPhase phase)
        {
            Assert.Equal(OpenEntryAction.Wait, OnLanding(Peer.Down, Peer.Down).Plan(false, 0, phase));
            Assert.Equal(OpenEntryAction.Wait, OnLanding(Peer.Down, Peer.Outside).Plan(false, 0, phase));
            var live = OnLanding(Peer.Down, Peer.Arriving);
            Assert.Equal(OpenEntryAction.Join, live.Plan(false, 0, phase));
            Assert.False(live.PeerStarted);
            Assert.True(OnLanding(Peer.Down, Peer.Fighting).PeerStarted);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ExitBlocksLateEntryAndRetryOnlyUntilCancelled(bool retry)
        {
            Assert.Equal(OpenEntryAction.Wait,
                OnLanding(Peer.Fighting, Peer.HoldingExit, retry: retry).Plan(false, 0, TrialPhase.Locked));
            var cancelled = OnLanding(Peer.Fighting, Peer.Fighting, retry: retry);
            Assert.Equal(retry ? OpenEntryAction.Retry : OpenEntryAction.Join,
                cancelled.Plan(false, 0, TrialPhase.Locked));
            Assert.Equal(OpenEntryAction.Wait,
                OnLanding(Peer.Fighting, Peer.NextRoom, retry: retry).Plan(false, 0, TrialPhase.Locked));
        }

        [Fact]
        public void ReplayAllTwoPeerOutcomesInBothOrdersOnEveryPoolPhase()
        {
            foreach (TrialPhase phase in System.Enum.GetValues<TrialPhase>())
            foreach (Peer a in System.Enum.GetValues<Peer>())
            foreach (Peer b in System.Enum.GetValues<Peer>())
            foreach (bool retry in new[] { false, true })
            foreach (bool transferring in new[] { false, true })
            foreach (int floor in new[] { 0, 1 })
            {
                var first = OnLanding(a, b, false, retry);
                var second = OnLanding(a, b, true, retry);
                bool safe = phase is TrialPhase.Locked or TrialPhase.Open && !transferring && floor == 0 &&
                    a is not (Peer.HoldingExit or Peer.NextRoom) && b is not (Peer.HoldingExit or Peer.NextRoom);
                var expected = !safe ? OpenEntryAction.Wait
                    : retry ? OpenEntryAction.Retry
                    : a is Peer.Arriving or Peer.Fighting || b is Peer.Arriving or Peer.Fighting ? OpenEntryAction.Join
                    : a == Peer.Outside && b == Peer.Outside && phase == TrialPhase.Open ? OpenEntryAction.Start
                    : OpenEntryAction.Wait;
                Assert.Equal(expected, first.Plan(transferring, floor, phase));
                Assert.Equal(expected, second.Plan(transferring, floor, phase));
                Assert.Equal(first.PeerStarted, second.PeerStarted);
            }
        }
    }
}
