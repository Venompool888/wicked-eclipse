using DarakDualBoss;
using Xunit;

namespace DarakDualBossTests;

public class EncounterTests
{
    [Theory]
    [InlineData(4509566759746115499L, true)]
    [InlineData(2477050474038556132L, true)]
    [InlineData(1792616620072187003L, true)]
    [InlineData(0, false)]
    [InlineData(EncounterPolicy.Head, false)]
    public void OnlyDarakCoordinators(long guid, bool expected) =>
        Assert.Equal(expected, EncounterPolicy.IsDarak(guid));

    [Fact]
    public void OnlyInterceptHeadInsideItsOwnTransform()
    {
        Assert.True(EncounterPolicy.CanReplace(EncounterPolicy.Head, 7, 7, true));
        Assert.False(EncounterPolicy.CanReplace(EncounterPolicy.Body, 7, 7, true));
        Assert.False(EncounterPolicy.CanReplace(EncounterPolicy.PlaguedBody, 7, 7, true));
        Assert.False(EncounterPolicy.CanReplace(EncounterPolicy.Head, 0, 0, true));
        Assert.False(EncounterPolicy.CanReplace(EncounterPolicy.Head, 8, 7, true));
        Assert.False(EncounterPolicy.CanReplace(EncounterPolicy.Head, 7, 7, false));
    }

    [Fact]
    public void NativeBodySurvivesBindingAndAnotherAgentCannotBeEvicted()
    {
        Assert.True(EncounterPolicy.CanBind(2, 11, 12, 0));
        Assert.True(EncounterPolicy.CanBind(2, 11, 12, 12));
        Assert.False(EncounterPolicy.CanBind(2, 11, 12, 13));
        Assert.False(EncounterPolicy.CanBind(2, 11, 11, 0));
        Assert.False(EncounterPolicy.CanBind(2, 11, 0, 0));
        Assert.False(EncounterPolicy.CanBind(1, 11, 12, 0));
    }

    [Theory]
    [InlineData(0, 0, true, false)]
    [InlineData(EncounterPolicy.Throw, 0, false, false)]
    [InlineData(0, EncounterPolicy.Throw, false, false)]
    [InlineData(0, 0, false, true)]
    public void PreserveBothFlightLayers(long lower, long upper, bool spawning, bool expected) =>
        Assert.Equal(expected, EncounterPolicy.CanWake(lower, upper, spawning));

    [Theory]
    [InlineData(true, true, true, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, true)]
    public void BothMustFallAndNativeConditionsStillApply(bool native, bool body, bool head, bool expected) =>
        Assert.Equal(expected, EncounterPolicy.CanFinish(native, body, head));

    [Fact]
    public void DoNotWakeInsideEmptyCommandGapOrWhileEitherLayerIsAirborne()
    {
        const long spawn = 154 * 65536L;
        for (int rate = 30; rate <= 120; rate *= 2)
        {
            long dt = 65536 / rate;
            for (int tick = 0; tick < rate * 7; tick++)
            {
                long elapsed = tick * dt;
                Assert.False(EncounterPolicy.FlightFinished(EncounterPolicy.Throw, 0, false, false, spawn + elapsed, spawn, dt));
                Assert.False(EncounterPolicy.FlightFinished(0, EncounterPolicy.Throw, false, false, spawn + elapsed, spawn, dt));
                Assert.Equal(elapsed + dt >= 323310, EncounterPolicy.FlightFinished(0, 0, tick == 0,
                    false, spawn + elapsed, spawn, dt));
            }
        }
        Assert.True(EncounterPolicy.FlightFinished(0, 0, false, true, 0, 0, 1092));
    }

    [Fact]
    public void ReacquireUsesDistanceThenStableEntityIdRegardlessOfRosterOrder()
    {
        foreach (var order in new[] { new ulong[] { 20, 12, 5, 0, 1 }, new ulong[] { 0, 1, 5, 12, 20 } })
        {
            ulong best = 0;
            long distance = 0;
            foreach (var candidate in order)
            {
                long d = candidate switch { 1 => 61, 20 => 9, 0 => 1, _ => 4 };
                long squared = d * d * 65536 * 65536;
                if (EncounterPolicy.PreferTarget(candidate, squared, best, distance))
                    (best, distance) = (candidate, squared);
            }
            Assert.Equal(5UL, best);
        }
    }

    [Fact]
    public void CornerTurnDoesNotSteerThroughAnAttackOrAcrossTheTarget()
    {
        const long m = 65536;
        Assert.True(EncounterPolicy.NeedsTurn(0, 0, 2*m, 4*m*m, -m));
        Assert.True(EncounterPolicy.NeedsTurn(0, 0, 2*m, 4*m*m, 0));
        Assert.False(EncounterPolicy.NeedsTurn(0, 0, 2*m, 4*m*m, m));
        Assert.False(EncounterPolicy.NeedsTurn(0, 0, m, 4*m*m, -m));
        Assert.False(EncounterPolicy.NeedsTurn(0, 0, 3*m, 0, -m));
        Assert.False(EncounterPolicy.NeedsTurn(MovesPolicy.Leap, 0, 3*m, 4*m*m, -m));
        Assert.False(EncounterPolicy.NeedsTurn(0, MovesPolicy.Swipe, 3*m, 4*m*m, -m));
        Assert.False(EncounterPolicy.NeedsTurn(EncounterPolicy.Throw, 0, 3*m, 4*m*m, -m));
    }

    [Fact]
    public void WindupTurnOnlyRunsInsideSwipeAndLeapWindupWindows()
    {
        Assert.Equal(460, EncounterPolicy.WindupTurnSpeedDeg(MovesPolicy.Swipe, 0));
        Assert.Equal(460, EncounterPolicy.WindupTurnSpeedDeg(MovesPolicy.Swipe, EncounterPolicy.SwipeWindupEnd));
        Assert.Equal(0, EncounterPolicy.WindupTurnSpeedDeg(MovesPolicy.Swipe, EncounterPolicy.SwipeWindupEnd + 1));
        Assert.Equal(0, EncounterPolicy.WindupTurnSpeedDeg(MovesPolicy.Swipe, -1));

        Assert.Equal(420, EncounterPolicy.WindupTurnSpeedDeg(MovesPolicy.Leap, 0));
        Assert.Equal(420, EncounterPolicy.WindupTurnSpeedDeg(MovesPolicy.Leap, EncounterPolicy.LeapWindupEnd));
        Assert.Equal(0, EncounterPolicy.WindupTurnSpeedDeg(MovesPolicy.Leap, EncounterPolicy.LeapWindupEnd + 1));
        Assert.Equal(0, EncounterPolicy.WindupTurnSpeedDeg(MovesPolicy.Leap, -1));

        Assert.Equal(0, EncounterPolicy.WindupTurnSpeedDeg(0, 0));
        Assert.Equal(0, EncounterPolicy.WindupTurnSpeedDeg(1834594309650242252L, 0));
        Assert.Equal(0, EncounterPolicy.WindupTurnSpeedDeg(EncounterPolicy.Throw, 0));
    }

    [Fact]
    public void SympatheticParryStaggerAndHeadResolverPolicyAreDeterministic()
    {
        Assert.True(EncounterPolicy.IsHitReaction(EncounterPolicy.BodyStagger));
        Assert.True(EncounterPolicy.IsHitReaction(EncounterPolicy.HeadStagger));
        Assert.True(EncounterPolicy.IsHitReaction(EncounterPolicy.HeadMediumHit));
        Assert.True(EncounterPolicy.IsHitReaction(EncounterPolicy.HeadLightHit));
        Assert.True(EncounterPolicy.IsHitReaction(EncounterPolicy.BodyDeath));
        Assert.True(EncounterPolicy.IsHitReaction(EncounterPolicy.HeadDeath));
        Assert.False(EncounterPolicy.IsHitReaction(0));
        Assert.False(EncounterPolicy.IsHitReaction(MovesPolicy.Swipe));
        Assert.False(EncounterPolicy.IsHitReaction(EncounterPolicy.Throw));

        Assert.Equal(EncounterPolicy.HeadStagger, EncounterPolicy.SympatheticStaggerReaction(true));
        Assert.Equal(EncounterPolicy.BodyStagger, EncounterPolicy.SympatheticStaggerReaction(false));

        Assert.True(EncounterPolicy.CanSympatheticStagger(true, 0, 0));
        Assert.True(EncounterPolicy.CanSympatheticStagger(true, MovesPolicy.Swipe, 0));
        Assert.True(EncounterPolicy.CanSympatheticStagger(true, EncounterPolicy.HeadMediumHit, 0));
        Assert.False(EncounterPolicy.CanSympatheticStagger(false, 0, 0));
        Assert.False(EncounterPolicy.CanSympatheticStagger(true, EncounterPolicy.Throw, 0));
        Assert.False(EncounterPolicy.CanSympatheticStagger(true, 0, EncounterPolicy.Throw));
        Assert.False(EncounterPolicy.CanSympatheticStagger(true, EncounterPolicy.BodyDeath, 0));
        Assert.False(EncounterPolicy.CanSympatheticStagger(true, 0, EncounterPolicy.HeadDeath));
        Assert.False(EncounterPolicy.CanSympatheticStagger(true, EncounterPolicy.BodyStagger, 0));
        Assert.False(EncounterPolicy.CanSympatheticStagger(true, 0, EncounterPolicy.HeadStagger));

        Assert.Equal(SessionPolicy.Prefix + 12, SessionPolicy.HeadResolver);
        Assert.Equal(SessionPolicy.HeadResolver, SessionPolicy.Prefab(SessionPolicy.HeadResolver));

        Assert.True(EncounterPolicy.IsParryReaction(true, false, false));
        Assert.True(EncounterPolicy.IsParryReaction(false, true, false));
        Assert.True(EncounterPolicy.IsParryReaction(true, true, false));
        Assert.False(EncounterPolicy.IsParryReaction(false, false, false));
        Assert.False(EncounterPolicy.IsParryReaction(true, true, true));
    }

    [Fact]
    public void ClearDormantFlagsOnlyOnInitialLandingPromotion()
    {
        Assert.True(EncounterPolicy.ShouldClearDormantFlags(true));
        Assert.False(EncounterPolicy.ShouldClearDormantFlags(false));
    }

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, true, true)]
    [InlineData(false, false, false, true)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, false)]
    public void ProtectAirborneHeadOnlyUntilLandingPromotion(bool justSpawned, bool promoted, bool flightFinished, bool expected) =>
        Assert.Equal(expected, EncounterPolicy.ShouldProtectAirborneHead(justSpawned, promoted, flightFinished));

    [Fact]
    public void RestoreHeadDamageReceiversOnlyOnInitialLandingPromotion()
    {
        Assert.True(EncounterPolicy.ShouldRestoreHeadDamageReceivers(true));
        Assert.False(EncounterPolicy.ShouldRestoreHeadDamageReceivers(false));
    }
}
