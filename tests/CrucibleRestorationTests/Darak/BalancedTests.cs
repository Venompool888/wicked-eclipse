using System;
using System.Linq;
using Xunit;
using DarakDualBoss;
using static DarakDualBoss.UnboundPolicy;
using static DarakDualBoss.TempoPolicy;
using static DarakDualBoss.MovesPolicy;

namespace DarakDualBossTests;

public class BalancedTests
{
    [Fact]
    public void BalancedKeepsFullFrenziedKitAndShorterAggressivePreset()
    {
        var moves = Moves(true);
        Assert.Equal(9, moves.Length);
        Assert.Contains(moves, m => m.When == Reaction.Idle);
        Assert.Equal(6, moves.Count(m => m.Combo > 0));
        Assert.Equal(10m, moves.Max(m => m.From));
        Assert.All(moves, m =>
        {
            var aggressive = Moves(false).Single(a => a.Name == m.Name);
            Assert.True(m.Cooldown >= aggressive.Cooldown);
            Assert.Equal(360, m.Angle);
            Assert.Equal(360, aggressive.Angle);
            if (m.Combo > 0)
            {
                Assert.InRange(m.Combo, .40m, .50m);
                Assert.Equal(aggressive.FollowRange, m.FollowRange);
            }
        });
        for (int dm = 0; dm <= 600; ++dm)
            Assert.Contains(moves, m => m.When == Reaction.None && m.From <= dm / 10m && dm / 10m <= m.To);
    }

    [Theory]
    [InlineData(0, 50)]
    [InlineData(1, 100)]
    [InlineData(2.5, 250)]
    [InlineData(5, 300)]
    [InlineData(float.NaN, 100)]
    public void CooldownBounds(float value, int percent) => Assert.Equal(percent, CooldownPercent(value));

    [Fact]
    public void EnrageUnlocksFiveOrbFanAndFrenziedSpeedsScaleBothBosses()
    {
        Assert.Equal(3, Fan(false, true).Length);
        Assert.Equal(5, Fan(true, true).Length);
        Assert.Equal(5, Fan(true, false).Length);
        Assert.Equal(One, SurvivorPolicy.FrenziedSpeed(true, false, false, true));
        Assert.Equal(70779, SurvivorPolicy.FrenziedSpeed(true, false, true, true));
        Assert.Equal(77332, SurvivorPolicy.FrenziedSpeed(true, true, true, true));
        Assert.Equal(One, SurvivorPolicy.FrenziedSpeed(false, false, false, true));
        Assert.Equal(73400, SurvivorPolicy.FrenziedSpeed(false, true, false, true));
        Assert.Equal(74711, SurvivorPolicy.FrenziedSpeed(true, false, false, false));
        Assert.Equal(78643, SurvivorPolicy.FrenziedSpeed(true, false, true, false));
        Assert.Equal(85197, SurvivorPolicy.FrenziedSpeed(true, true, true, false));
        Assert.Equal(74711, SurvivorPolicy.FrenziedSpeed(false, false, false, false));
        Assert.Equal(79954, SurvivorPolicy.FrenziedSpeed(false, true, false, false));
        Assert.Equal(72090, new Plane(One, 0).Lead(20 * One, One / 60, false, true).X);
        for (int n = 1; n <= 24; n++)
        {
            Assert.Equal(n % 2 == 0, Erupts(n, false, true));
            Assert.True(Erupts(n, true, true));
        }
    }

    [Fact]
    public void BalancedSpikesRequireAnEruptionAndHaveIndependentCooldowns()
    {
        var state = State.Create(10, 20);
        Effect Land(int n, bool rage = false) => state.Advance(Leap, n, 80000, 140 * n, 8 * One, rage, true);
        const Effect all = Effect.Ring | Effect.Pool | Effect.Spike;
        Assert.Equal(Effect.Pool, Land(1));
        Assert.Equal(all, Land(2));
        Assert.Equal(Effect.Pool, Land(3));
        Assert.Equal(Effect.Ring | Effect.Pool, Land(4));
        Assert.Equal(Effect.Pool, Land(5));
        Assert.Equal(all, Land(6));
        Assert.Equal(Effect.Ring | Effect.Pool, Land(7, true));
        Assert.Equal(all, Land(8, true));
        Assert.False(Ambush(8 * One - 1, 680, 140, false, true));
        Assert.True(Ambush(8 * One, 680, 140, false, true));
        Assert.False(Ambush(0, 379, 140, true, true));
        Assert.True(Ambush(0, 380, 140, true, true));
    }

    [Fact]
    public void FrenziedIdleCapsAndBodyCooldownScalingStayDeterministic()
    {
        Assert.Equal(90, MaxIdleWaitFrames(true, true, false));
        Assert.Equal(42, MaxIdleWaitFrames(true, true, true));
        Assert.Equal(0, MaxIdleWaitFrames(true, false, false));
        Assert.Equal(75, MaxIdleWaitFrames(false, true, false));
        Assert.Equal(36, MaxIdleWaitFrames(false, true, true));
        Assert.Equal(4, MaxIdleWaitFrames(false, false, false));

        Assert.Equal(0, ScaleBodyCooldown(0, true, 100));
        Assert.Equal(3 * One / 2, ScaleBodyCooldown(One, true, 100));
        Assert.Equal(3 * One / 4, ScaleBodyCooldown(One, false, 100));
        Assert.Equal((4 * One * 80 + 50) / 100, ScaleBodyCooldown(4 * One, true, 100));
        Assert.Equal((4 * One * 45 + 50) / 100, ScaleBodyCooldown(4 * One, false, 100));
        Assert.Equal((12 * One * 80 + 50) / 100, ScaleBodyCooldown(12 * One, true, 100));
        Assert.Equal(24 * One, ScaleBodyCooldown(30 * One, true, 100));
        Assert.Equal(((4 * One * 80 + 50) / 100 * 50 + 50) / 100, ScaleBodyCooldown(4 * One, true, 50));
    }

    [Fact]
    public void HeadBreatherAndStateSizeStayBounded()
    {
        Assert.Equal(128, System.Runtime.InteropServices.Marshal.SizeOf<State>());
        var recovery = new Recovery();
        Assert.Equal(0, recovery.HeadBreather(10, 1092, Swipe, false, 100));
        Assert.Equal(70, recovery.HeadBreather(10, 1092, 0, false, 100));
        Assert.Equal(0, recovery.HeadBreather(11, 1092, 0, false, 100));
        Assert.Equal(0, recovery.HeadBreather(20, 1092, Leap, true, 100));
        Assert.Equal(50, recovery.HeadBreather(20, 1092, 0, true, 100));
        Assert.Equal(0, recovery.HeadBreather(30, 1092, Swipe, false, 100));
        Assert.Equal(0, recovery.HeadBreather(30, 1092, EncounterPolicy.HeadStagger, false, 100));
        Assert.Equal(0, recovery.HeadBreather(40, 1092, Leap, false, 150));
        Assert.Equal(130, recovery.HeadBreather(40, 1092, 0, false, 150));
    }

    private static Fighter Attacker(long clip, int allowed = 0) => new(clip, 10, 0, allowed, true);

    [Fact]
    public void BreathersHandleInterruptedComboAndSoloEnrage()
    {
        var state = new Recovery();
        var active = state.Balance(50, 1092, default, Attacker(Swipe), 0, 1, true, false, 100, default);
        Assert.Equal(new Gates(116, 0), active);
        var snapshot = state;
        Assert.Equal(new Gates(0, 195), state.Balance(60, 1092, default, default, 0, 0, true, false, 100, default));
        Assert.Equal(default, state.Balance(61, 1092, default, default, 0, 0, true, false, 100, default));
        Assert.Equal(new Gates(0, 114), snapshot.Balance(60, 1092, default, default, 0, 0, false, true, 100, default));
    }

    [Fact]
    public void CapsReleaseStuckActionsWithoutShorteningNativeCooldown()
    {
        var state = new Recovery();
        Gates Gate(int frame, int cast) => state.Balance(frame, 1092, Attacker(BackAttack),
            Attacker(Leap), cast, cast, true, false, 100, default);
        Assert.Equal(new Gates(76, 94), Gate(10, 1));
        Assert.Equal(new Gates(0, 395), Gate(311, 1));
        Assert.Equal(default, Gate(371, 1));
        Assert.Equal(new Gates(438, 456), Gate(372, 2));
        Assert.Equal(new Gates(900, 900), state.Balance(390, 1092, Attacker(BackAttack, 900),
            Attacker(Leap, 900), 2, 2, true, false, 100, default));
    }

    [Fact]
    public void BarrelRecoveryAndHalfSpeedUseFrameDelta()
    {
        var state = new Recovery();
        Assert.Equal(155, state.Balance(50, 1092, Attacker(Throws[0]), default, 3, 0, true, false, 100, default).Head);
        Assert.Equal(92, state.Balance(50, 2185, Attacker(BackAttack), default, 4, 0, true, false, 100, default).Head);
        Assert.Equal(218, state.Balance(50, 1092, Attacker(BackAttack), default, 5, 0, true, false, 200, default).Head);
    }
}
