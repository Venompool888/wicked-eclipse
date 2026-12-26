using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class TrialFallTests
    {
        private const long One = 1L << 16;

        [Theory]
        [InlineData(true, false, false, false, true, true)]
        [InlineData(true, false, false, false, false, true)] // Impact after landing
        [InlineData(false, true, false, false, true, true)]
        [InlineData(false, false, true, false, true, true)]
        [InlineData(false, true, false, false, false, false)]
        [InlineData(false, false, true, false, false, false)]
        [InlineData(false, false, false, false, true, false)] // Hit while jumping
        [InlineData(true, true, true, true, true, false)]
        public void OnlyFallDeathsQualify(bool fall, bool zone, bool bounds, bool swimming, bool airborne, bool expected)
        {
            Assert.Equal(expected, TrialFallPolicy.IsFall(fall, zone, bounds, swimming, airborne));
        }

        [Fact]
        public void GroundMustBeUsableAboveDeathAndOnThisFloor()
        {
            Assert.False(TrialFallPolicy.IsLedge(-20 * One, 0, 0, 0));
            Assert.False(TrialFallPolicy.IsLedge(0, 1, One - 1, 1));
            Assert.False(TrialFallPolicy.IsLedge(0, 1, -One, 1));
            Assert.False(TrialFallPolicy.IsLedge(0, long.MaxValue, 2 * One, 0));
            Assert.False(TrialFallPolicy.IsLedge(0, 0, long.MaxValue, 0));
            Assert.False(TrialFallPolicy.IsLedge(0, 0, 3 * One, long.MinValue));
            Assert.True(TrialFallPolicy.IsLedge(-One, -12 * One, 0, 9 * One));
            Assert.True(TrialFallPolicy.SameFloor(1, 2, false));
            Assert.False(TrialFallPolicy.SameFloor(1, 2, true));
            Assert.False(TrialFallPolicy.SameFloor(1, 1, false));
            Assert.False(TrialFallPolicy.SameFloor(1, 3, false));
            Assert.False(TrialFallPolicy.SameFloor(-1, 0, false));
        }
    }
}
