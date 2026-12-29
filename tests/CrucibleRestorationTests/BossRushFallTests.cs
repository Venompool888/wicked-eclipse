using System;
using System.Runtime.InteropServices;
using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class BossRushFallTests
    {
        private const int Platform = 3655503;
        private const int X = -237043712;
        private const int Z = -99549184;

        [Theory]
        [InlineData(-236506144, -101679544)] // BossC spawn
        [InlineData(-236711808, -101159416)] // gate
        [InlineData(-236700000, -101080000)] // just inside the gate, still in its buffer
        [InlineData(-236800000, -101300000)] // approach
        public void SameFloorAndHeightCannotQualifyTheEntrance(int x, int z)
        {
            Assert.True(TrialFallPolicy.SameFloor(5, 6, false));
            Assert.True(TrialFallPolicy.IsLedge(Platform - 10 * 65536, x, Platform, z));
            Assert.False(BossRushFallPolicy.IsLedge(X, Platform - 10 * 65536, Z, x, Platform, z, false));
            Assert.False(BossRushFallPolicy.IsLedge(X, Platform - 10 * 65536, Z, x, Platform, z, true));
        }

        [Fact]
        public void OnlyTheArenaPlatformIsEligible()
        {
            Assert.True(BossRushFallPolicy.InArena(X, Platform, Z));
            Assert.False(BossRushFallPolicy.InArena(X, 0, Z));
            Assert.False(BossRushFallPolicy.InArena(X, long.MaxValue, Z));
            Assert.False(BossRushFallPolicy.InArena(long.MinValue, Platform, Z));
            Assert.False(BossRushFallPolicy.InArena(X, Platform, long.MaxValue));
            Assert.False(BossRushFallPolicy.InArena(X, Platform, -97000000));
        }

        [Fact]
        public void LatestStandingPointSurvivesAirborneFramesAndAnEntranceRewind()
        {
            var point = new RushGround();
            point.Observe(7, 51, 6, X, Platform, Z, true);
            point.Observe(7, 51, 6, X + 4567, Platform, Z + 123, true);
            point.Observe(7, 51, 6, X + 8000, Platform - 1024, Z + 200, false);
            point.Observe(7, 51, 6, -236711808, Platform, -101159416, true);
            Assert.True(point.Matches(7, 51, 6));
            Assert.Equal((X + 4567, Platform, Z + 123), (point.X, point.Y, point.Z));
        }

        [Theory]
        [InlineData(-236711808, Platform, -101159416)] // Gate
        [InlineData(-236506144, Platform, -101679544)] // Spawn
        public void OnlyTheCurrentFightRecordCanCorrectAnAlreadyReturnedBody(int x, int y, int z)
        {
            Assert.True(BossRushFallPolicy.IsLedge(x, y, z, X, Platform - 1, Z, true));
            Assert.False(BossRushFallPolicy.IsLedge(x, y, z, X, Platform - 1, Z, false));
            Assert.False(BossRushFallPolicy.IsLedge(x, int.MaxValue, z, X, Platform, Z, true));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void InArenaBothSourcesRequireRealDropHeight(bool recorded)
        {
            Assert.True(BossRushFallPolicy.IsLedge(X, Platform - 65536, Z, X, Platform, Z, recorded));
            Assert.False(BossRushFallPolicy.IsLedge(X, Platform - 1, Z, X, Platform, Z, recorded));
            Assert.False(BossRushFallPolicy.IsLedge(0, Platform, 0, X, Platform, Z, recorded));
        }

        [Fact]
        public void ReusedArenaNeverCarriesThePreviousCombatOrHero()
        {
            var point = new RushGround();
            for (int floor = 1; floor <= 7; floor++)
            {
                point.Observe(3, 50, floor, X, Platform, Z, true);
                Assert.True(point.Matches(3, 50, floor));
                Assert.False(point.Matches(4, 50, floor));
                Assert.False(point.Matches(3, 51, floor));
                Assert.False(point.Matches(3, 50, floor + 1));
                point.Observe(3, 50, floor + 1, X, Platform, Z, false);
                Assert.False(point.Matches(3, 50, floor));
                Assert.False(point.Matches(3, 50, floor + 1));
            }
            point.Observe(3, 50, 8, X, Platform, Z, true);
            Assert.False(point.Matches(3, 50, 8));
        }

        [Fact]
        public void FrameSnapshotKeepsFourHeroesSeparateAndRejectsBagsAndOtherRuns()
        {
            Assert.Equal(128, Marshal.SizeOf<RushGroundState>());
            var state = RushGroundState.Create(77);
            var slots = RushGroundState.Slots(ref state);
            for (int i = 0; i < 4; i++)
                slots[i].Observe(10 + i, (ulong)(50 + i), 6, X + i, Platform, Z, true);
            var copy = MemoryMarshal.Read<RushGroundState>(MemoryMarshal.AsBytes(
                MemoryMarshal.CreateReadOnlySpan(ref state, 1)));
            Assert.True(copy.Owned);
            for (int i = 3; i >= 0; i--)
            {
                Assert.True(copy.TryGet(77, 10 + i, (ulong)(50 + i), 6, out var point));
                Assert.Equal(X + i, point.X);
            }
            Assert.False(copy.TryGet(78, 10, 50, 6, out _));
            Assert.False(copy.TryGet(77, 10, 51, 6, out _));
            var bag = EchoRecoveryState.Create(77);
            Assert.False(MemoryMarshal.Cast<EchoRecoveryState, RushGroundState>(
                MemoryMarshal.CreateSpan(ref bag, 1))[0].Owned);
            Assert.False(MemoryMarshal.Cast<RushGroundState, EchoRecoveryState>(
                MemoryMarshal.CreateSpan(ref state, 1))[0].Owned);
        }

        [Theory]
        // Four gate vertices
        [InlineData(-237034208, -101052296)]
        [InlineData(-236964800, -101437120)]
        [InlineData(-236459936, -101335352)]
        [InlineData(-236561648, -100942072)]
        // Four gate edge midpoints (including exact collinear counterexamples)
        [InlineData(-236999504, -101244708)]
        [InlineData(-236712368, -101386236)]
        [InlineData(-236510792, -101138712)]
        [InlineData(-236797928, -100997184)]
        public void GateVerticesAndAllEdgeMidpointsAreRejected(int x, int z)
        {
            Assert.False(BossRushFallPolicy.InArena(x, Platform, z));
        }

        [Fact]
        public void RefreshSlotPreservesRecordAcrossTransientTeleportOrDeadTicksAndDropsOnLifecycleChange()
        {
            var previous = RushGroundState.Create(77);
            Assert.True(RushGroundState.TryRefreshSlot(ref previous, 77, 10, 50, 6,
                alive: true, teleporting: false, X, Platform, Z, standing: true, out var recorded));
            RushGroundState.Slots(ref previous)[0] = recorded;

            // Transient teleporting tick (e.g. native fall rewind) keeps old safe ledge.
            Assert.True(RushGroundState.TryRefreshSlot(ref previous, 77, 10, 50, 6,
                alive: true, teleporting: true, -236711808, Platform - 50000, -101159416, standing: false, out var duringTeleport));
            Assert.Equal((X, Platform, Z), (duringTeleport.X, duringTeleport.Y, duringTeleport.Z));

            // Transient dead tick before OnCharacterDied keeps old safe ledge.
            Assert.True(RushGroundState.TryRefreshSlot(ref previous, 77, 10, 50, 6,
                alive: false, teleporting: false, 0, 0, 0, standing: false, out var whileDead));
            Assert.Equal((X, Platform, Z), (whileDead.X, whileDead.Y, whileDead.Z));

            // Alive, non-teleporting standing tick updates coordinates.
            Assert.True(RushGroundState.TryRefreshSlot(ref previous, 77, 10, 50, 6,
                alive: true, teleporting: false, X + 500, Platform, Z - 200, standing: true, out var updated));
            Assert.Equal((X + 500, Platform, Z - 200), (updated.X, updated.Y, updated.Z));

            // Floor change, run change, and entity version replacement drop the record.
            Assert.False(RushGroundState.TryRefreshSlot(ref previous, 77, 10, 50, 7,
                alive: true, teleporting: true, 0, 0, 0, standing: false, out _));
            Assert.False(RushGroundState.TryRefreshSlot(ref previous, 78, 10, 50, 6,
                alive: false, teleporting: false, 0, 0, 0, standing: false, out _));
            Assert.False(RushGroundState.TryRefreshSlot(ref previous, 77, 10, 51, 6,
                alive: true, teleporting: true, 0, 0, 0, standing: false, out _));
        }

        [Fact]
        public void FallDeathScopeIsolatesNestedDeathsAndPreservesFailedFallForOuterHero()
        {
            var frame = new IntPtr(0x1234);
            var otherFrame = new IntPtr(0x5678);
            FallDeathScope current = default;
            Assert.False(current.IsFailedFall(frame, 10));

            // Outer hero 10 suffers a failed fall.
            var outerSaved = FallDeathScope.Suspend(ref current);
            current = FallDeathScope.Enter(frame, 10, FallDeathKind.FailedFall);
            Assert.True(current.IsFailedFall(frame, 10));
            Assert.False(current.IsFailedFall(frame, 20));
            Assert.False(current.IsFailedFall(otherFrame, 10));
            Assert.False(current.IsRelocatedFall(frame, 10));

            // Nested ordinary death for hero 20 suspends outer scope.
            var nestedOrdinarySaved = FallDeathScope.Suspend(ref current);
            Assert.False(current.IsFailedFall(frame, 10));

            // Nested relocated fall for hero 30 must not appear failed.
            var nestedRelocatedSaved = FallDeathScope.Suspend(ref current);
            current = FallDeathScope.Enter(frame, 30, FallDeathKind.RelocatedFall);
            Assert.True(current.IsRelocatedFall(frame, 30));
            Assert.False(current.IsFailedFall(frame, 30));
            Assert.False(current.IsFailedFall(frame, 10));

            // Finalizers restore in LIFO order.
            current = nestedRelocatedSaved;
            Assert.False(current.IsFailedFall(frame, 10));
            current = nestedOrdinarySaved;
            Assert.True(current.IsFailedFall(frame, 10));
            current = outerSaved;
            Assert.Equal(FallDeathKind.None, current.Kind);
        }
    }
}
