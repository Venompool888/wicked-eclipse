using System;
using CrucibleRestoration;
using Xunit;
using static CrucibleRestoration.BossRushRoomPolicy;
using static CrucibleRestoration.BossRushPolicy;

namespace CrucibleRestorationTests;

public sealed class BossRushProgressTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void NoRoomInferenceUntilAllActiveCharactersHaveProgress(int players)
    {
        for (int floor = 1; floor <= LastRoom; ++floor)
        {
            var roster = new BossRushMember[players];
            Array.Fill(roster, new BossRushMember(true, true, floor - 1));
            Assert.Equal(floor, CurrentFloor(roster, players));
            for (int visible = 1; visible < players; visible++)
            {
                // One or more characters, or just their individual slots,
                // are still missing from the incoming verified state.
                Assert.Equal(-1, CurrentFloor(roster.AsSpan(0, visible), players));
                Assert.Equal(-1, CurrentFloor(roster, visible));
                // Once the departure is final, the remaining players proceed.
                Assert.Equal(floor, CurrentFloor(roster.AsSpan(0, visible), visible));
            }
            roster[0] = default; // a known atrium non-participant is accounted for
            Assert.Equal(floor, CurrentFloor(roster, players));
        }
    }

    [Fact]
    public void RejoiningMidTransferNeverRepinsThePreviousArena()
    {
        for (int next = 2; next <= LastRoom; ++next)
        {
            var previous = new BossRushMember(true, true, next - 2);
            var arrived = new BossRushMember(true, true, next - 1);
            var dead = new BossRushMember(true, false, next - 2);
            Assert.Equal(-1, CurrentFloor(new[] { previous, dead }, 3));
            Assert.Equal(-1, CurrentFloor(new[] { previous, arrived, dead }, 3));
            Assert.Equal(next, CurrentFloor(new[] { arrived, arrived, dead }, 3));
            Assert.Equal(next, CurrentFloor(new[] { arrived, dead }, 2));
            Assert.Equal(-1, CurrentFloor(new[] { arrived, dead }, 3));
            Assert.Equal(next, CurrentFloor(new[] { default, arrived, dead }, 3));
        }
    }
}
