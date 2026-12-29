using DarakDualBoss;
using Xunit;

namespace DarakDualBossTests;

public class BlindDamageTests
{
    [Fact]
    public void OnlyRealHealthLossOnTheResolvedVictimGivesAPosition()
    {
        Assert.Equal(7UL, BlindDamagePolicy.Victim(true, 1, 7, 7));
        Assert.Equal(7UL, BlindDamagePolicy.Victim(true, 1, 7, 0));
        Assert.Equal(7UL, BlindDamagePolicy.Victim(true, 1, 0, 7));
        Assert.Equal(0UL, BlindDamagePolicy.Victim(true, 0, 7, 7));
        Assert.Equal(0UL, BlindDamagePolicy.Victim(true, -1, 7, 7));
        Assert.Equal(0UL, BlindDamagePolicy.Victim(false, 1, 7, 7));
        Assert.Equal(0UL, BlindDamagePolicy.Victim(true, 1, 7, 8));
    }

    [Fact]
    public void DeadHeadCannotRelayButSurvivingBodyCanStillFeelItsOwnHits()
    {
        Assert.True(BlindDamagePolicy.CanSense(true, 2, 1, 2, true, true));
        Assert.False(BlindDamagePolicy.CanSense(true, 2, 1, 2, true, false));
        Assert.True(BlindDamagePolicy.CanSense(false, 1, 1, 2, true, false));
        Assert.False(BlindDamagePolicy.CanSense(true, 2, 1, 2, false, true));
        Assert.False(BlindDamagePolicy.CanSense(true, 3, 1, 2, true, true));
        Assert.False(BlindDamagePolicy.CanSense(false, 1, 1, 0, true, false));
        Assert.False(BlindDamagePolicy.CanSense(true, 1, 1, 1, true, true));
    }

    [Fact]
    public void PoisonPuddleCascadesAreExcludedWhileRingEruptionsAreAllowed()
    {
        Assert.True(BlindDamagePolicy.IsExcludedCascade(SessionPolicy.Pool));
        Assert.True(BlindDamagePolicy.IsExcludedCascade(SessionPolicy.SludgeCascade));
        Assert.False(BlindDamagePolicy.IsExcludedCascade(SessionPolicy.Ring));
        Assert.False(BlindDamagePolicy.IsExcludedCascade(SessionPolicy.TentacleCascade));
        Assert.False(BlindDamagePolicy.IsExcludedCascade(0));

        Assert.True(BlindDamagePolicy.IsExcludedPoolCascade(SessionPolicy.Pool, 0));
        Assert.True(BlindDamagePolicy.IsExcludedPoolCascade(0, BlindDamagePolicy.PoolCascadeDuration));
        Assert.False(BlindDamagePolicy.IsExcludedPoolCascade(0, 163840L)); // Ring duration
        Assert.False(BlindDamagePolicy.IsExcludedPoolCascade(SessionPolicy.Ring, BlindDamagePolicy.PoolCascadeDuration));
    }

    [Fact]
    public void BlindBodyCanSenseLivingAttackerWhoHurtsIt()
    {
        Assert.True(BlindDamagePolicy.CanSenseHurt(true, true, 1, 2, 9));
        Assert.False(BlindDamagePolicy.CanSenseHurt(false, true, 1, 2, 9));
        Assert.False(BlindDamagePolicy.CanSenseHurt(true, false, 1, 2, 9));
        Assert.False(BlindDamagePolicy.CanSenseHurt(true, true, 1, 0, 9));
        Assert.False(BlindDamagePolicy.CanSenseHurt(true, true, 1, 2, 0));
        Assert.False(BlindDamagePolicy.CanSenseHurt(true, true, 1, 2, 1));
    }
}
