using Xunit;
using static CrucibleRestoration.BrokenVowClothPolicy;

namespace CrucibleRestoration.Tests
{
    public sealed class BrokenVowClothPolicyTests
    {
        [Fact]
        public void EachSimulationCanBecomeReadyIndependentlyAfterRebind()
        {
            var state = new ResetWindow();
            for (int i = 0; i < MaxTicks * 2; ++i) Assert.False(state.Tick(false));
            Assert.True(state.Tick(true));
            Assert.True(state.Needs(Part.Plates));
            state.Applied(Part.Plates);
            Assert.True(state.Tick(true));
            Assert.False(state.Needs(Part.Plates));
            Assert.True(state.Needs(Part.Fabric));
            state.Applied(Part.Fabric);
            Assert.False(state.Tick(true));
            Assert.True(new ResetWindow().Needs(Part.Fabric));
        }

        [Fact]
        public void MissingSimulationDoesNotPollForever()
        {
            var state = new ResetWindow();
            for (int i = 0; i < MaxTicks; ++i) Assert.True(state.Tick(true));
            Assert.False(state.Tick(true));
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
