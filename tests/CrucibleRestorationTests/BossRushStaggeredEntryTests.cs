using System;
using System.Linq;
using CrucibleRestoration;
using DarakDualBossTests;
using Il2CppQuantum;
using Xunit;
using static CrucibleRestoration.BossRushPolicy;
using static CrucibleRestoration.EchoTrialHooks;

namespace CrucibleRestorationTests;

public unsafe class BossRushStaggeredEntryTests
{
    // Relative intervals from the affected party's first pool attempt.
    // Positions, combat decisions, loading and lost packets are scripted.
    private const int Travel = 181, Second = 2271, Third = 4875, Split = 6128;
    private static readonly int[] Dives = { 0, 48, 85 };
    private static readonly int[][] Orders =
    {
        new[] { 1, 2, 3 }, new[] { 1, 3, 2 }, new[] { 2, 1, 3 },
        new[] { 2, 3, 1 }, new[] { 3, 1, 2 }, new[] { 3, 2, 1 }
    };

    [Theory]
    [InlineData(85, 31, 0)]
    [InlineData(2132, 31, 1)]
    [InlineData(140, 31, 2)]
    [InlineData(531, 39, 0)]
    [InlineData(283, 39, 1)]
    [InlineData(523, 39, 2)]
    public void LateJoinsAndAnAirborneRosterGapCannotRestartTheFight(int seed, int cut, int order)
    {
        var plan = new DarakSchedule(seed);
        Assert.False(plan.Plague);
        Assert.Equal(cut, plan.Cut);
        Assert.Equal(order, plan.Order);
        foreach (var active in Orders)
        foreach (var progress in Orders)
            Replay(plan, active, progress);
    }

    private static void Replay(DarakSchedule plan, int[] active, int[] progress)
    {
        CombatActor* actors = stackalloc CombatActor[4];
        new Span<CombatActor>(actors, 4).Clear();
        var rooms = new RoomFrame();
        var f = new Frame { Actors = actors, Order = active, Rooms = rooms, Verified = true };
        foreach (int member in progress)
        {
            actors[member].Alive = true;
            f.Roster.Add(new(new(member), false, 0, false));
        }
        var two = active.Where(member => member != 3).ToArray();
        var fight = new DarakScenario(plan, active[0] - 1);
        long expected = CoopTrialPolicy.Expected(EchoTrialConfig.CreateDefault(), RushJourney.Key);

        for (int tick = 0; tick < Split + plan.End; ++tick)
        {
            f.Number = 44802 - Split + tick;
            if (Array.IndexOf(Dives, tick) >= 0)
                Assert.Equal(TrialCheck.Proceed, CoopTrialPolicy.CheckEntry(3, 3, TrialPhase.Open, Playlist, expected));

            int arrival = Array.IndexOf(Dives, tick - Travel);
            if (arrival >= 0)
            {
                var roster = new OpenEntryRoster();
                foreach (var p in f.Roster)
                    roster.Include(p.Character.Raw == arrival + 1, p.IsInActiveRun, p.CompletedFloors, p.FloorStartedFlag);
                var phase = arrival == 2 ? TrialPhase.Locked : TrialPhase.Open;
                Assert.Equal(arrival == 0 ? OpenEntryAction.Start : OpenEntryAction.Join, roster.Plan(false, 0, phase));
                int slot = Array.IndexOf(progress, arrival + 1);
                f.Roster[slot] = f.Roster[slot] with { IsInActiveRun = true, FloorStartedFlag = true };
                actors[arrival + 1].Battle = 1;
            }

            int floor = tick >= Third ? 3 : tick >= Second ? 2 : tick >= Travel ? 1 : 0;
            int since = tick - (floor == 3 ? Third : floor == 2 ? Second : Travel);
            if (since == 0) Transfer(f, floor);
            if (since == 2) rooms.Loaded = BossNugget(floor);

            if (tick >= Split)
            {
                int t = tick - Split;
                f.Connected = plan.Connected(t);
                // ActivePlayerCount can lag the enumerated characters. A
                // temporarily incomplete roster cannot start a new transfer.
                f.Order = f.Connected == 2 ? two : active;
                if (t == plan.Cut) Assert.False(CanTransferParty(f, new(1), Playlist));
                if (t == plan.Resume) Assert.True(CanTransferParty(f, new(1), Playlist));
                fight.Confirm();
                rooms.Finished = fight.Current.Finishes != 0;
            }
            SimulateRoomUpdate(f);
            if (rooms.Selected != BossNugget(floor) || rooms.Rebinds != (since < 2 && floor > 0 ? floor - 1 : floor))
                Assert.Fail($"Room or clear count changed at {tick}, seed={plan.Seed}, floor={floor}");
        }
        fight.CheckEnd();
        Assert.True(rooms.Finished);
        Assert.Equal(3, rooms.BoundFloor);
        ++f.Number;
        Transfer(f, 4);
        rooms.Loaded = BossNugget(4);
        SimulateRoomUpdate(f);
        Assert.Equal(4, rooms.BoundFloor);
        Assert.Equal(4, rooms.Rebinds);
    }

    private static void Transfer(Frame f, int floor)
    {
        if (floor > 1) Assert.True(CanTransferParty(f, new(1), Playlist));
        SimulateTeleport(f, floor);
        Assert.Equal(BossNugget(floor), f.Rooms.Selected);
        f.Rooms.Finished = false;
        if (floor == 1) return;
        ++f.Rooms.Actual;
        for (int i = 0; i < f.Roster.Count; ++i)
        {
            f.Roster[i] = f.Roster[i] with { CompletedFloors = floor - 1 };
            f.Actors[f.Roster[i].Character.Raw].Battle = floor;
        }
    }
}
