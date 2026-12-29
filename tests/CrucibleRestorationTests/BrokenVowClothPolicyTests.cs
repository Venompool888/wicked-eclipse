using System;
using Xunit;
using static CrucibleRestoration.BrokenVowClothPolicy;

namespace CrucibleRestoration.Tests
{
    public sealed class BrokenVowClothPolicyTests
    {
        private static readonly IntPtr PlatesPtr = new(0x1000);
        private static readonly IntPtr FabricPtr = new(0x2000);
        private static readonly IntPtr OtherFabricPtr = new(0x3000);

        [Fact]
        public void EachSimulationCanBecomeReadyIndependentlyAfterRebind()
        {
            var state = new ResetWindow();
            for (int i = 0; i < MaxTicks * 2; ++i) Assert.False(state.Tick(false));
            Assert.True(state.Tick(true));
            Assert.True(state.Needs(Part.Plates, PlatesPtr, 10));
            state.Applied(Part.Plates, PlatesPtr, 10);
            Assert.True(state.Tick(true));
            Assert.False(state.Needs(Part.Plates, PlatesPtr, 10));
            Assert.True(state.Needs(Part.Fabric, FabricPtr, 20));
            state.Applied(Part.Fabric, FabricPtr, 20);
            Assert.False(state.Tick(true));
            Assert.True(new ResetWindow().Needs(Part.Fabric, FabricPtr, 20));
        }

        [Fact]
        public void RecreatedSimulationIdOrComponentRequiresResetAgain()
        {
            var state = new ResetWindow();
            state.Applied(Part.Plates, PlatesPtr, 10);
            state.Applied(Part.Fabric, FabricPtr, 20);
            Assert.False(state.Needs(Part.Plates, PlatesPtr, 10));
            Assert.False(state.Needs(Part.Fabric, FabricPtr, 20));
            Assert.True(state.Needs(Part.Plates, PlatesPtr, 11));
            Assert.True(state.Needs(Part.Fabric, OtherFabricPtr, 20));
            Assert.False(state.Needs(Part.Fabric, FabricPtr, -1));
            Assert.False(state.Needs(Part.Fabric, IntPtr.Zero, 21));
        }

        [Fact]
        public void MissingSimulationDoesNotPollForeverOnceRegistryIsReady()
        {
            var state = new ResetWindow();
            for (int i = 0; i < MaxTicks; ++i) Assert.True(state.Tick(true));
            Assert.False(state.Tick(true));
        }

        [Fact]
        public void UninitializedRegistryDoesNotBurnReadinessTicks()
        {
            var state = new ResetWindow();
            for (int i = 0; i < MaxTicks * 3; ++i) Assert.False(state.Tick(false));
            Assert.True(state.Pending);
            Assert.True(state.Tick(true));
        }

        [Theory]
        [InlineData("MoonCloth", "root_JNT", true, 1)]
        [InlineData("body_MDL", "spineC1_mainJoint1_JNT", true, 2)]
        [InlineData("body_MDL", "root_JNT", true, 0)]
        [InlineData("MoonCloth", "root_JNT", false, 0)]
        [InlineData("executionerShieldRig", "root_JNT", true, 0)]
        public void OnlyTheTwoOwnedExecutionerSimulationsMatch(string node, string root, bool owner, int expected)
        {
            Assert.Equal((Part)expected, Identify(node, root, owner));
        }
    }
}
