using System;
using DarakDualBoss;
using Xunit;
using static DarakDualBoss.SurvivorPolicy;
using static DarakDualBoss.UnboundPolicy;

namespace DarakDualBossTests;

public class BlindPursuitTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UpperHalfClosesGapsWithoutRemovingRangedChoicesOrTheirConditions(bool balanced)
    {
        foreach (var move in Moves(balanced))
        {
            var changed = BlindPolicy.Pursuit(move);
            Assert.Equal(move, changed with { Weight = move.Weight, Cooldown = move.Cooldown, Combo = move.Combo });
            if (move.Clip == MovesPolicy.Leap)
            {
                Assert.Equal(move.Weight * 2, changed.Weight);
                Assert.Equal(move.Cooldown * .60m, changed.Cooldown);
            }
            else if (move.From == 0) Assert.Equal(move.Cooldown * .8m, changed.Cooldown);
            else Assert.Equal(move, changed);
            Assert.InRange(changed.Combo, move.Combo, .75m);
            if (move.Combo == 0) Assert.Equal(0, changed.Combo);
        }
    }

    [Fact]
    public void IdleWaitCapScalesWithSimulationStepAndPreservesFasterSettings()
    {
        Assert.InRange(BlindPolicy.PursuitWait(90, One / 60), 9, 10);
        Assert.InRange(BlindPolicy.PursuitWait(90, One / 30), 4, 5);
        Assert.Equal(0, BlindPolicy.PursuitWait(0, One / 60));
        Assert.Equal(6, BlindPolicy.PursuitWait(6, 0));
    }

    [Theory]
    [InlineData(false, 340, 400)]
    [InlineData(true, 475, 500)]
    public void HealthChangesAreRelativeToTheExistingKit(bool plague, int head, int original)
    {
        Assert.Equal(original, Scale(Stat.Health, 100, true, plague, false));
        Assert.Equal(head, Scale(Stat.Health, 100, true, plague, false, blindBody: true));
        Assert.Equal(2 * head, Scale(Stat.Health, 100, true, plague, true, 200, blindBody: true));
        Assert.Equal(115, Scale(Stat.Health, 100, false, plague, true, blindBody: true));
        Assert.Equal(100, Scale(Stat.Health, 100, false, plague, true));
        Assert.Equal(long.MaxValue, Scale(Stat.Health, long.MaxValue, false, plague, true, blindBody: true));
        foreach (Stat stat in Enum.GetValues<Stat>())
        {
            if (stat == Stat.Health) continue;
            foreach (bool upper in new[] { true, false })
                Assert.Equal(Scale(stat, One, upper, plague, true), Scale(stat, One, upper, plague, true, blindBody: true));
        }
    }
}
