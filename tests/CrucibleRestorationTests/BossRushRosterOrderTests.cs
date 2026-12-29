using System;
using System.Runtime.InteropServices;
using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class BossRushRosterOrderTests
    {
        private static RushGroundState Observe(int floor, RushGroundState previous, params int[] order)
        {
            var next = RushGroundState.Create(42);
            foreach (var owner in order)
            {
                // Alive players stand at distinct positions. Others keep their last safe point.
                bool alive = owner != 2 || !previous.Owned;
                bool moving = owner == 3 && previous.Owned;
                if (RushGroundState.TryRefreshSlot(ref previous, 42, owner, (ulong)(10 + owner),
                    floor, alive, moving, -237043712 + owner, 3655503, -99549184, true, out var point))
                    next.Record(point);
            }
            return next;
        }

        private static byte[] Bytes(RushGroundState state) =>
            MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref state, 1)).ToArray();

        [Fact]
        public void ReorderedPlayersProduceIdenticalGroundSnapshotsOnEveryFloor()
        {
            for (int floor = 1; floor <= 7; floor++)
            {
                var first = Observe(floor, default, 1, 2, 3);
                var second = Observe(floor, default, 3, 2, 1);
                var third = Observe(floor, default, 2, 3, 1);
                Assert.Equal(Bytes(first), Bytes(second));
                Assert.Equal(Bytes(first), Bytes(third));
                Assert.Equal(Bytes(first), Bytes(Observe(floor, second, 3, 1, 2)));
                var left = Observe(floor, third, 2, 1);
                Assert.False(left.TryGet(42, 3, 13, floor, out _));
                Assert.True(left.TryGet(42, 2, 12, floor, out _));
                Assert.Equal(Bytes(Observe(floor, third, 1, 2)), Bytes(left));
                Assert.False(left.TryGet(43, 2, 12, floor, out _));
            }
        }

        [Theory]
        [InlineData(true, true, 2)]
        [InlineData(false, false, 2)]
        [InlineData(true, false, 2)]
        [InlineData(false, true, 3)]
        public void ReturningPlayerChoosesTheSameSurvivorInEitherOrder(bool startedA, bool startedB, int expected)
        {
            for (int floor = 1; floor <= 7; floor++)
            {
                var a = new ReentryMember(2, true, true, false, floor, floor - 1, startedA);
                var b = a with { Character = 3, Started = startedB };
                Assert.Equal(ReentryDecision.Return, CoopReentryPolicy.FindSurvivor(1, floor, new[] { a, b }, out var ab));
                Assert.Equal(ReentryDecision.Return, CoopReentryPolicy.FindSurvivor(1, floor, new[] { b, a }, out var ba));
                Assert.Equal(ab, ba);
                Assert.Equal(expected, ab.Character);
                var waiting = b with { InTransit = true };
                Assert.Equal(ReentryDecision.Transition, CoopReentryPolicy.FindSurvivor(
                    1, floor, new[] { a, waiting }, out var unavailable));
                Assert.Equal(default, unavailable);
            }
        }

        [Fact]
        public void AllFourPlayerPermutationsIncludeTheSamePointsWithNoDuplicateOwner()
        {
            var reference = Observe(6, default, 2, 5, 7, 13);
            int arrangements = 0;
            int[] ids = { 13, 2, 7, 5 };
            foreach (var a in ids)
            foreach (var b in ids)
            foreach (var c in ids)
            foreach (var d in ids)
            {
                if (a == b || a == c || a == d || b == c || b == d || c == d) continue;
                var candidate = Observe(6, default, a, b, c, b, d);
                Assert.Equal(Bytes(reference), Bytes(candidate));
                Assert.True(candidate.HasPoints);
                foreach (int owner in ids)
                    Assert.True(candidate.TryGet(42, owner, (ulong)owner + 10, 6, out _));
                arrangements++;
            }
            Assert.Equal(24, arrangements);
            Assert.False(RushGroundState.Create(42).HasPoints);
        }
    }
}
