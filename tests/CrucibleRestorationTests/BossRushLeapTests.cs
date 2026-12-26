using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class BossRushLeapTests
    {
        private static readonly LeapPoint Story = new(9481093, 2752512, 6336020);
        private static readonly LeapPoint Arena = new(-236912640, 3017716, -100106240);

        private static bool Redirect(LeapPoint actor, LeapPoint target, bool direct = true,
            long action = 2591609858920008649L, long coordinator = 3137259840216040318L) =>
            BossRushLeapPolicy.ShouldRedirect(action, coordinator, direct, target, actor);

        [Fact]
        public void EveryReplayCorrectsOnlyTheScriptedTransitionAndKeepsTheCorrectedTarget()
        {
            foreach (var actor in new[] { Arena, Arena with { X = Arena.X + 65536 }, Arena })
            {
                Assert.True(Redirect(actor, Story));
                Assert.False(Redirect(actor, actor));
                Assert.False(Redirect(actor, Story, false));
                Assert.False(Redirect(actor, Story, action: 1));
                Assert.False(Redirect(actor, Story, coordinator: 1));
                Assert.False(Redirect(actor, Story with { X = Story.X - 1 }));
                Assert.False(Redirect(actor, Story with { Y = Story.Y + 1 }));
                Assert.False(Redirect(actor, Story with { Z = Story.Z - 1 }));
            }
        }

        [Fact]
        public void NoOtherZoneOrUninitializedPositionCanBeAffected()
        {
            Assert.False(Redirect(Story, Story));
            Assert.False(Redirect(default, Story));
            Assert.False(Redirect(new LeapPoint(-267929744, 2890503, -140248992), Story));
            Assert.False(Redirect(Arena with { X = long.MaxValue }, Story));
            Assert.False(Redirect(Arena with { Y = long.MinValue }, Story));
            Assert.False(Redirect(Arena with { Z = long.MinValue }, Story));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(1)]
        public void OnlyCoordinatesInsideTheBossChunkAreValid(int side)
        {
            var edge = new LeapPoint(Arena.X + side * 4259840, Arena.Y + side * 3025496, Arena.Z + side * 5668864);
            Assert.True(Redirect(edge, Story));
            Assert.False(Redirect(edge with { X = edge.X + side }, Story));
            Assert.False(Redirect(edge with { Y = edge.Y + side }, Story));
            Assert.False(Redirect(edge with { Z = edge.Z + side }, Story));
        }
    }
}
