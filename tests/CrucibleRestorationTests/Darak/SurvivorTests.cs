using System;
using DarakDualBoss;
using Xunit;
using static DarakDualBoss.SurvivorPolicy;
using static DarakDualBoss.UnboundPolicy;

namespace DarakDualBossTests;

public class SurvivorTests
{
    [Theory]
    [InlineData(false, false, 4000, 1600)]
    [InlineData(true, false, 5000, 1800)]
    [InlineData(false, true, 4000, 1840)]
    [InlineData(true, true, 5000, 2070)]
    public void HeadStatsMatchUnbound(bool plague, bool enraged, int hp, int damage)
    {
        Assert.Equal(hp, Scale(Stat.Health, 1000, true, plague, enraged));
        Assert.Equal(damage, Scale(Stat.Damage, 1000, true, plague, enraged));
        Assert.Equal(1750, Scale(Stat.Buildup, 1000, true, plague, enraged));
        Assert.Equal(One + 1000, Scale(Stat.PoiseDefense, 1000, true, plague, enraged));
        Assert.Equal(22938, Scale(Stat.PoiseDamage, 0, true, plague, enraged));
    }

    [Fact]
    public void BodyOnlyReceivesSurvivorDamage()
    {
        foreach (var stat in Enum.GetValues<Stat>())
        {
            Assert.Equal(1000, Scale(stat, 1000, false, true, false, 400, 300));
            Assert.Equal(stat == Stat.Damage ? 1150 : 1000, Scale(stat, 1000, false, true, true, 400, 300));
        }
    }

    [Fact]
    public void PreferenceBoundsRoundingAndSentinels()
    {
        Assert.Equal(100, Percent(float.NaN, 5));
        Assert.Equal(100, Percent(float.PositiveInfinity, 4));
        Assert.Equal(25, Percent(-4, 5));
        Assert.Equal(500, Percent(10, 5));
        Assert.Equal(400, Percent(10, 4));
        Assert.Equal(0, Scale(Stat.Health, 0, true, true, true));
        Assert.Equal(-1, Scale(Stat.Damage, -1, true, true, true));
        Assert.Equal(1, Scale(Stat.Damage, 1, true, false, false, 100, 25));
        Assert.Equal(10500, Scale(Stat.Health, 2100, true, false, false, 125));
        Assert.Equal(920, Scale(Stat.Damage, 1000, true, false, true, 125, 50));
        Assert.Equal(long.MaxValue, Scale(Stat.Health, long.MaxValue, true, true, true));
    }

    [Theory]
    [InlineData(true, true, true, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(false, true, false, false)]
    [InlineData(true, true, false, true)]
    public void OnlySurvivingAgentBurstsOncePerTimeline(bool enabled, bool alive, bool otherAlive, bool expected)
    {
        var current = State.Create(1, 2);
        var replay = current;
        Assert.Equal(expected, current.StartEnrage(enabled, alive, otherAlive));
        Assert.Equal(expected, current.Enraged);
        Assert.False(current.StartEnrage(enabled, alive, otherAlive));
        Assert.Equal(expected, replay.StartEnrage(enabled, alive, otherAlive));
        Assert.False(State.Create(3, 4).Enraged);
    }

    [Fact]
    public void BlindSideRequiresDistanceAndDoesNotStackWithRage()
    {
        var aim = new Plane(3 * One, 0);
        Assert.False(Flank(aim, aim.Length, -One, 0));
        Assert.False(Flank(aim, aim.Length, 0, 0));
        Assert.False(Flank(new Plane(One, 0), One, One, 0));
        Assert.True(Flank(aim, aim.Length, One, 0));
        Assert.True(Flank(aim, aim.Length, 0, One));
        Assert.Equal(One, Speed(false, false, true));
        Assert.Equal(73400, Speed(true, false, true));
        Assert.Equal(83886, Speed(true, true, true));
        Assert.Equal(72090, Speed(false, true, false));
    }
}
