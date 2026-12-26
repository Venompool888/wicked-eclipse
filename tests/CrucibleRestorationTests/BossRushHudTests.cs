using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class BossRushHudTests
    {
        private const int Zone = 1129824205;

        [Theory]
        [InlineData(Zone, 0, false, null, true)]
        [InlineData(Zone, 0, false, Zone, true)]
        [InlineData(0, 0, false, null, false)]
        [InlineData(Zone, 1, false, Zone, false)]
        [InlineData(Zone, 0, true, Zone, false)]
        [InlineData(Zone, 0, false, 12, false)]
        [InlineData(12, 0, false, Zone, false)]
        public void OnlyTheLocalFinalBattleQualifies(int zone, long bounty, bool duel, int? view, bool expected)
        {
            Assert.Equal(expected, BossRushHudPolicy.Matches(zone, bounty, duel, view));
            Assert.Equal(7, BossRushHudPolicy.Room);
            Assert.Equal(-1736484318, BossRushPolicy.BossInstance(BossRushHudPolicy.Room));
        }

        [Theory]
        [InlineData("颠覆者达拉克", "背誓人")]
        [InlineData("福斯泰德達拉克", "破誓人")]
        [InlineData("Falstead Darak", "Broken Vow")]
        [InlineData("Darak", "Darak")]
        [InlineData("custom label", "custom label")]
        [InlineData(null, null)]
        public void AReusedLabelIsCorrectedOnlyHereAndOnlyOnce(string original, string expected)
        {
            Assert.Equal(original, BossRushHudPolicy.ResolveName(0, original));
            var actual = BossRushHudPolicy.ResolveName(Zone, original);
            Assert.Equal(expected, actual);
            Assert.Equal(actual, BossRushHudPolicy.ResolveName(Zone, actual));
        }
    }
}
