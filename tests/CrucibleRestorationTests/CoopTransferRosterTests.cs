using System;
using CrucibleRestoration;
using Il2CppQuantum;
using Xunit;
using static CrucibleRestoration.EchoTrialHooks;

namespace CrucibleRestorationTests;

public unsafe class CoopTransferRosterTests
{
    private const long Rush = BossRushPolicy.Playlist;
    private static readonly int[][] Orders =
    {
        new[] { 1, 2, 3 }, new[] { 1, 3, 2 }, new[] { 2, 1, 3 },
        new[] { 2, 3, 1 }, new[] { 3, 1, 2 }, new[] { 3, 2, 1 }
    };

    private static Frame Party(CombatActor* actors, int[] order, int floor)
    {
        new Span<CombatActor>(actors, 4).Clear();
        var f = new Frame { Actors = actors, Order = (int[])order.Clone() };
        for (int n = 1; n <= 3; ++n)
        {
            actors[n].Alive = true;
            actors[n].Battle = n == 1 ? 0 : floor;
            f.Roster.Add(new(new(n), n != 1, floor - 1, n != 1));
        }
        return f;
    }

    private static bool Exit(Frame f, long source = Rush) => CanTransferParty(f, new(2), source);

    private static ReentryDecision Return(Frame f, int floor, long source = Rush)
    {
        var decision = FindReturnAnchor(f, new(1), f.Roster, floor, source, out var anchor, out bool moving);
        if (decision != ReentryDecision.Return) return decision;
        Assert.Equal(floor, anchor.Floor);
        return CoopReentryPolicy.CheckLanding(moving, true);
    }

    [Theory]
    [InlineData("slot")]
    [InlineData("invalid")]
    [InlineData("player")]
    [InlineData("replaced")]
    [InlineData("count")]
    public void ExitAndReturnBothWaitForTheThirdActiveMember(string missing)
    {
        var actors = stackalloc CombatActor[4];
        foreach (var order in Orders)
        for (int floor = 1; floor <= 7; ++floor)
        {
            var f = Party(actors, order, floor);
            switch (missing)
            {
                case "slot": f.Roster.RemoveAt(2); break;
                case "invalid": f.Order[Array.IndexOf(f.Order, 3)] = 0; break;
                case "player": f.MissingPlayer = 3; break;
                case "replaced": f.MismatchedPlayer = 3; break;
                case "count": f.Order = Array.FindAll(f.Order, n => n != 3); break;
            }
            Assert.NotEqual(ReentryDecision.Return, Return(f, floor));
            Assert.False(Exit(f));

            // The third player has now left. Stale progress outside the
            // active list cannot keep two remaining players in the arena.
            f.Order = Array.FindAll(order, n => n != 3);
            f.ActivePlayerCount = 2;
            Assert.Equal(ReentryDecision.Return, Return(f, floor));
            Assert.True(Exit(f));
        }
    }

    [Fact]
    public void DoNotSendTheGroupFromAnUnrepresentedExitInitiator()
    {
        var actors = stackalloc CombatActor[4];
        var f = Party(actors, new[] { 1, 3 }, 3);
        f.ActivePlayerCount = 2;
        Assert.False(Exit(f));
    }

    [Fact]
    public void AConfirmedReturnBlocksAllSevenExitsUntilTeleportFinishes()
    {
        var actors = stackalloc CombatActor[4];
        foreach (var order in Orders)
        for (int floor = 1; floor <= 7; ++floor)
        {
            var f = Party(actors, order, floor);
            Assert.Equal(ReentryDecision.Return, Return(f, floor));
            f.Roster[0] = new(new(1), true, floor - 1, true);
            actors[1].Teleporting = true;
            Assert.False(Exit(f));
            actors[1].Battle = floor;
            Assert.False(Exit(f));
            actors[1].Teleporting = false;
            Assert.True(Exit(f));
        }
    }

    [Fact]
    public void FirstTrialKeepsItsExistingMissingSlotFallback()
    {
        var actors = stackalloc CombatActor[4];
        var f = Party(actors, Orders[2], 3);
        f.Roster.RemoveAt(2);
        Assert.True(Exit(f, CoopTrialPolicy.FirstPlaylist));
        Assert.Equal(ReentryDecision.Return, Return(f, 3, CoopTrialPolicy.FirstPlaylist));
    }

    [Fact]
    public void EachDoorAndReturnResumesOnlyAfterTheCompetingTransferEnds()
    {
        var actors = stackalloc CombatActor[4];
        foreach (var order in Orders)
        for (int floor = 1; floor <= 7; ++floor)
        {
            var f = Party(actors, order, floor);
            f.HoldingExit = 2;
            Assert.Equal(ReentryDecision.Transition, Return(f, floor));
            f.HoldingExit = 0;
            Assert.Equal(ReentryDecision.Return, Return(f, floor));
            actors[3].Teleporting = true;
            Assert.False(Exit(f));
            Assert.Equal(ReentryDecision.Transition, Return(f, floor));
            actors[3].Teleporting = false;
            Assert.True(Exit(f));
            Assert.Equal(ReentryDecision.Return, Return(f, floor));
            actors[3].Alive = false;
            Assert.True(Exit(f));
            Assert.Equal(ReentryDecision.Return, Return(f, floor));
            f.Roster[2] = new(new(3), false, floor - 1, false);
            f.MissingPlayer = 3;
            Assert.True(Exit(f));
            Assert.Equal(ReentryDecision.Return, Return(f, floor));
        }
    }
}
