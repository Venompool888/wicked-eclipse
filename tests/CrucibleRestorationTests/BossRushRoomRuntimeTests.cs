using System;
using CrucibleRestoration;
using Il2CppQuantum;
using Xunit;
using static CrucibleRestoration.BossRushPolicy;
using static CrucibleRestoration.EchoTrialHooks;

namespace CrucibleRestorationTests;

public unsafe class BossRushRoomRuntimeTests
{
    private static Frame Enter(CombatActor* actors, int floor)
    {
        new Span<CombatActor>(actors, 4).Clear();
        var f = new Frame { Number = 44802, Actors = actors, Rooms = new RoomFrame { Loaded = BossNugget(floor) } };
        for (int n = 1; n <= 3; ++n)
        {
            actors[n].Alive = true;
            f.Roster.Add(new(new(n), true, floor - 1, true));
        }
        return f;
    }

    [Fact]
    public void EveryStreamingAndClearCallbackChecksTheCurrentRoomAndFrame()
    {
        var actors = stackalloc CombatActor[4];
        for (int floor = 1; floor <= 8; ++floor)
        for (int loaded = 0; loaded <= 8; ++loaded)
        for (int flags = 0; flags < 32; ++flags)
        {
            var f = Enter(actors, floor);
            var r = f.Rooms;
            if ((flags & 1) != 0) ++f.Number;
            r.Integrated = (flags & 2) != 0;
            r.Stable = (flags & 4) != 0;
            r.Busy = (flags & 8) != 0;
            r.Finished = (flags & 16) != 0;
            r.Loaded = Room(loaded).Nugget;
            SimulateRoomUpdate(f);
            SimulateRoomUpdate(f);
            Assert.Equal(f.IsVerified ? BossNugget(floor) : 0, r.Selected);
            bool rebind = flags == 6 && floor <= 7 && loaded == floor;
            Assert.Equal(rebind ? 1 : 0, r.Rebinds);
            Assert.Equal(rebind ? floor : 0, r.BoundFloor);
        }
    }

    [Fact]
    public void NativeTransferChoosesTheNextFightEvenWithLaggingOrDeadMembers()
    {
        var actors = stackalloc CombatActor[4];
        for (int next = 2; next <= 8; ++next)
        for (int mask = 1; mask < 8; ++mask)
        {
            var f = Enter(actors, next - 1);
            var r = f.Rooms;
            r.MissingMask = true;
            SimulateTeleport(f, next);
            Assert.Equal(0, r.Selected);
            r.MissingMask = false;
            SimulateTeleport(f, next);
            Assert.Equal(BossNugget(next), r.Selected);
            for (int i = 0; i < 3; ++i)
            {
                if ((mask & 1 << i) != 0)
                    f.Roster[i] = f.Roster[i] with { CompletedFloors = next - 1 };
            }
            SimulateRoomUpdate(f);
            Assert.Equal(BossNugget(next), r.Selected);
            Assert.Equal(0, r.Rebinds);
            for (int i = 0; i < 3; ++i) actors[i + 1].Alive = (mask & 1 << i) != 0;
            r.Loaded = Room(next).Nugget;
            SimulateRoomUpdate(f);
            Assert.Equal(next == LastRoom ? 0 : 1, r.Rebinds);
            Assert.Equal(BossNugget(next), r.Selected);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void DoNotResetKillCountersWhenTheGeneratedRoomAndLoadedBossDisagree(int count)
    {
        var actors = stackalloc CombatActor[4];
        for (int floor = 1; floor <= 7; ++floor)
        {
            var f = Enter(actors, floor);
            var r = f.Rooms;
            var content = r.Entries[floor].Nuggets;
            var expected = content[0];
            content.Clear();
            if (count == 1) content.Add(new(new(BossNugget(floor % 7 + 1))));
            if (count == 2) { content.Add(expected); content.Add(expected); }
            SimulateRoomUpdate(f);
            Assert.Equal(0, r.Selected);
            Assert.Equal(0, r.Rebinds);
            content.Clear();
            content.Add(expected);
            SimulateRoomUpdate(f);
            SimulateRoomUpdate(f);
            Assert.Equal(1, r.Rebinds);
            Assert.Equal(floor, r.BoundFloor);
        }
    }

    [Fact]
    public void UnresolvedOrUnrelatedDirectorStorageIsNeverReset()
    {
        var actors = stackalloc CombatActor[4];
        for (int floor = 1; floor <= 7; ++floor)
        for (int fault = 0; fault < 10; ++fault)
        {
            var f = Enter(actors, floor);
            var r = f.Rooms;
            switch (fault)
            {
                case 0: r.DirectorIds.Clear(); break;
                case 1: r.DirectorIds[0] = new(Rule - 1); break;
                case 2: r.States[0].CurrentFloorChunkId = new(EntranceChunk); break;
                case 3: r.States[0].ChunkIntegrationId = -1; break;
                case 4: r.Actual = -1; break;
                case 5: r.Actual = r.States[0].ChunkIntegrationId; break;
                case 6: r.Bucket = r.Bucket with { Parent = null }; break;
                case 7: r.Bucket = null; break;
                case 8: r.Entries[floor] = null; break;
                case 9: r.Entries[floor] = r.Entries[LastRoom]; break;
            }
            SimulateClearProbe(f);
            Assert.Equal(0, r.Rebinds);
            Assert.Equal(0, r.Selected);
        }
    }

    [Fact]
    public void AReadOnlyClearProbeWaitsForAResolvableMaskWithoutReissuingTheTransfer()
    {
        var actors = stackalloc CombatActor[4];
        for (int floor = 1; floor <= 7; ++floor)
        {
            var f = Enter(actors, floor);
            f.Rooms.MissingMask = true;
            SimulateClearProbe(f);
            Assert.Equal(0, f.Rooms.Rebinds);
            f.Rooms.MissingMask = false;
            SimulateClearProbe(f);
            SimulateClearProbe(f);
            Assert.Equal(1, f.Rooms.Rebinds);
            Assert.Equal(0, f.Rooms.Selected);
        }
    }

    [Fact]
    public void AReconnectingMemberCannotMoveTheSharedBucketOrResetKillsAlone()
    {
        var actors = stackalloc CombatActor[4];
        for (int floor = 1; floor <= 7; ++floor)
        {
            var f = Enter(actors, floor);
            f.Order = new[] { 1 };
            SimulateRoomUpdate(f);
            Assert.Equal(0, f.Rooms.Selected);
            Assert.Equal(0, f.Rooms.Rebinds);
            f.Order = new[] { 2, 3, 1 };
            f.Roster.RemoveAt(2);
            SimulateRoomUpdate(f);
            Assert.Equal(0, f.Rooms.Selected);
            Assert.Equal(0, f.Rooms.Rebinds);
            f.ActivePlayerCount = 2;
            f.Order = new[] { 1, 2 };
            SimulateRoomUpdate(f);
            Assert.Equal(BossNugget(floor), f.Rooms.Selected);
            Assert.Equal(1, f.Rooms.Rebinds);
        }
    }
}
