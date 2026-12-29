using DarakDualBoss;
using Xunit;

namespace DarakDualBossTests;

public sealed class DiagPolicyTests
{
    [Fact]
    public void ActionName_MapsKnownActionsAndFallsBackToNumericId()
    {
        Assert.Equal("none", DiagPolicy.ActionName(0));
        Assert.Equal("idle", DiagPolicy.ActionName(1189771447171337914L));
        Assert.Equal("idle", DiagPolicy.ActionName(1834594309650242252L));
        Assert.Equal("swipe", DiagPolicy.ActionName(MovesPolicy.Swipe));
        Assert.Equal("leap", DiagPolicy.ActionName(MovesPolicy.Leap));
        Assert.Equal("throw", DiagPolicy.ActionName(EncounterPolicy.Throw));
        Assert.Equal("transform", DiagPolicy.ActionName(MovesPolicy.TransformAttack));
        Assert.Equal("backAttack", DiagPolicy.ActionName(MovesPolicy.BackAttack));
        Assert.Equal("retreat", DiagPolicy.ActionName(MovesPolicy.Retreat));
        Assert.Equal("bodyLeap", DiagPolicy.ActionName(ComboPolicy.BodyLeap));
        Assert.Equal("leapMulti", DiagPolicy.ActionName(ComboPolicy.LeapMulti));
        Assert.Equal("burrowAoE", DiagPolicy.ActionName(ComboPolicy.BurrowAoE));
        Assert.Equal("burrowTentacles", DiagPolicy.ActionName(ComboPolicy.BurrowTentacles));
        Assert.Equal("burrowMulti", DiagPolicy.ActionName(ComboPolicy.BurrowAoEMulti));
        Assert.Equal("multiSlam", DiagPolicy.ActionName(ComboPolicy.MultiSlam));
        Assert.Equal("slamCombo", DiagPolicy.ActionName(ComboPolicy.SlamCombo));
        Assert.Equal("fanSlam", DiagPolicy.ActionName(BlindPolicy.FanSlam));
        Assert.Equal("potShot", DiagPolicy.ActionName(BlindPolicy.PotShot));
        Assert.Equal("thrust", DiagPolicy.ActionName(BlindPolicy.Thrust));
        Assert.Equal("stagger", DiagPolicy.ActionName(EncounterPolicy.BodyStagger));
        Assert.Equal("heavyHit", DiagPolicy.ActionName(EncounterPolicy.HeadStagger));
        Assert.Equal("medHit", DiagPolicy.ActionName(EncounterPolicy.HeadMediumHit));
        Assert.Equal("lightHit", DiagPolicy.ActionName(EncounterPolicy.HeadLightHit));
        Assert.Equal("death", DiagPolicy.ActionName(EncounterPolicy.BodyDeath));
        Assert.Equal("death", DiagPolicy.ActionName(EncounterPolicy.HeadDeath));
        for (int i = 0; i < MovesPolicy.Throws.Length; i++)
            Assert.Equal($"barrel{i}", DiagPolicy.ActionName(MovesPolicy.Throws[i]));
        Assert.Equal("turnl90", DiagPolicy.ActionName(MovesPolicy.Turns[0].Id));
        Assert.Equal("turnr90", DiagPolicy.ActionName(MovesPolicy.Turns[1].Id));
        Assert.Equal("turnl180", DiagPolicy.ActionName(MovesPolicy.Turns[2].Id));
        for (int i = 0; i < MovesPolicy.Native.Length; i++)
        {
            long id = MovesPolicy.Native[i];
            string name = DiagPolicy.ActionName(id);
            Assert.False(string.IsNullOrEmpty(name));
            Assert.DoesNotMatch(@"^\d+$", name);
            Assert.DoesNotMatch(@"^native\d+$", name);
        }
        Assert.Equal("9876543210123", DiagPolicy.ActionName(9876543210123L));
    }

    [Fact]
    public void ThrottleGate_RespectsIntervalKeyChangeRollbackAndReset()
    {
        var gate = new DiagPolicy.ThrottleGate();
        Assert.True(gate.ShouldLog(100, 1, 30));
        Assert.False(gate.ShouldLog(110, 1, 30));
        Assert.False(gate.ShouldLog(129, 1, 30));
        Assert.True(gate.ShouldLog(130, 1, 30));
        Assert.True(gate.ShouldLog(131, 2, 30));
        Assert.True(gate.ShouldLog(100, 2, 30));
        Assert.False(gate.ShouldLog(105, 2, 30));
        gate.Reset();
        Assert.True(gate.ShouldLog(105, 2, 30));
    }

    [Fact]
    public void TempoLogState_LogsOnChangesRollbackHeartbeatAndReset()
    {
        var state = new DiagPolicy.TempoLogState();
        Assert.True(state.ShouldLog(10, true, 0, 0, true, true, 0, 0));
        Assert.False(state.ShouldLog(20, true, 0, 0, true, true, 0, 0));
        Assert.False(state.ShouldLog(39, true, 0, 0, true, true, 0, 0));
        Assert.True(state.ShouldLog(40, true, 0, 0, true, true, 0, 0));

        // Action change logs immediately.
        Assert.True(state.ShouldLog(41, true, MovesPolicy.Swipe, 0, true, true, 0, 0));
        Assert.False(state.ShouldLog(45, true, MovesPolicy.Swipe, 0, true, true, 0, 0));

        // Gate change logs immediately.
        Assert.True(state.ShouldLog(46, true, MovesPolicy.Swipe, 0, true, true, 80, 0));

        // Target change logs immediately.
        Assert.True(state.ShouldLog(47, true, MovesPolicy.Swipe, 0, true, false, 80, 0));

        // Paired change logs immediately.
        Assert.True(state.ShouldLog(48, false, MovesPolicy.Swipe, 0, true, false, 80, 0));

        // Rollback logs immediately.
        Assert.True(state.ShouldLog(12, false, MovesPolicy.Swipe, 0, true, false, 80, 0));

        state.Reset();
        Assert.True(state.ShouldLog(12, false, MovesPolicy.Swipe, 0, true, false, 80, 0));
    }

    [Fact]
    public void TempoLogState_SuppressesRollingHoldGateFlood()
    {
        var state = new DiagPolicy.TempoLogState();
        int logged = 0;
        for (int frame = 100; frame < 700; frame++)
        {
            if (state.ShouldLog(frame, true, 0, 0, true, true, frame + 2, frame + 2))
                logged++;
        }
        // 600 frames at 30-frame heartbeat => 20 lines (3.3%, well under 10%).
        Assert.Equal(20, logged);

        // Releasing rolling hold logs immediately.
        Assert.True(state.ShouldLog(700, true, 0, 0, true, true, 0, 0));
        Assert.False(state.ShouldLog(701, true, 0, 0, true, true, 0, 0));
        // Entering rolling hold logs immediately.
        Assert.True(state.ShouldLog(702, true, 0, 0, true, true, 704, 0));
        Assert.False(state.ShouldLog(703, true, 0, 0, true, true, 705, 0));
        // Expired non-zero gate is normalized to ready (0), no spurious log.
        Assert.False(state.ShouldLog(704, true, 0, 0, true, true, 706, 650));
    }

    [Fact]
    public void IdleWatch_TriggersAtThresholdThrottlesAndResetsProperly()
    {
        var watch = new DiagPolicy.IdleWatch();
        for (int f = 100; f < 160; f++)
            Assert.Equal(0, watch.Update(f, true));
        Assert.Equal(60, watch.Update(160, true));
        for (int f = 161; f < 220; f++)
            Assert.Equal(0, watch.Update(f, true));
        Assert.Equal(120, watch.Update(220, true));

        // Breaking idle clears streak.
        Assert.Equal(0, watch.Update(221, false));
        for (int f = 222; f < 282; f++)
            Assert.Equal(0, watch.Update(f, true));
        Assert.Equal(60, watch.Update(282, true));

        // Frame rollback restarts streak.
        for (int f = 50; f < 110; f++)
            Assert.Equal(0, watch.Update(f, true));
        Assert.Equal(60, watch.Update(110, true));

        // Gap > 2 frames restarts streak.
        for (int f = 115; f < 175; f++)
            Assert.Equal(0, watch.Update(f, true));
        Assert.Equal(60, watch.Update(175, true));

        watch.Reset();
        Assert.Equal(0, watch.Update(176, true));
    }

    [Fact]
    public void StageWatch_TracksDurationsAndSingleFinishHeadRelease()
    {
        var watch = new DiagPolicy.StageWatch();
        Assert.Equal(0, watch.OnStageChange(100));
        Assert.Equal(45, watch.CurrentStageFrames(145));
        Assert.False(watch.ShouldLogFinishRelease(145, PairRhythmPolicy.Phase.Press, false));
        Assert.Equal(45, watch.OnStageChange(145));
        Assert.False(watch.ShouldLogFinishRelease(160, PairRhythmPolicy.Phase.Finish, true));
        Assert.True(watch.ShouldLogFinishRelease(165, PairRhythmPolicy.Phase.Finish, false));
        Assert.False(watch.ShouldLogFinishRelease(166, PairRhythmPolicy.Phase.Finish, false));

        // Stage change clears FinishHeadRelease flag.
        Assert.Equal(55, watch.OnStageChange(200));
        Assert.True(watch.ShouldLogFinishRelease(210, PairRhythmPolicy.Phase.Finish, false));

        watch.Reset();
        Assert.Equal(0, watch.CurrentStageFrames(220));
        Assert.True(watch.ShouldLogFinishRelease(220, PairRhythmPolicy.Phase.Finish, false));
    }

    [Fact]
    public void ComboDiagWatch_DeduplicatesPerBodyCastAndResets()
    {
        var watch = new DiagPolicy.ComboDiagWatch();
        Assert.True(watch.ShouldLogBlocked(7));
        Assert.False(watch.ShouldLogBlocked(7));
        Assert.True(watch.ShouldLogBlocked(8));
        Assert.False(watch.ShouldLogBlocked(8));
        watch.Reset();
        Assert.True(watch.ShouldLogBlocked(8));
    }

    [Fact]
    public unsafe void BlindMemory_DiagnosticHelpersMatchStateWithoutSizeChange()
    {
        Assert.Equal(128, sizeof(UnboundPolicy.State));
        Assert.Equal(96, sizeof(BlindPolicy.Memory));
        Assert.Equal(12, sizeof(PairRhythmPolicy.Rhythm));
        Assert.Equal(8, sizeof(BlindPolicy.HeadChase));

        var mem = new BlindPolicy.Memory();
        long one = UnboundPolicy.One;
        mem.Spawn(10 * one);
        Assert.True(mem.IsWaking(10 * one));
        Assert.Equal(EncounterPolicy.ThrowDuration, mem.NextActionDelay(10 * one));

        long blindStart = 20 * one;
        mem.BlindOut(blindStart);
        Assert.Equal(4 * one, mem.BlindRemaining(blindStart));
        Assert.Equal(0, mem.BlindRemaining(blindStart + 4 * one));

        // Trigger whiff exhaustion: clue lunge launched without contact during cast.
        Assert.True(mem.Hit(30 * one, 7 * one, false, 1, new BlindPolicy.Point(5 * one, 0, 0)));
        Assert.True(mem.Ready(30 * one, true));
        mem.Launched(30 * one, true, ComboPolicy.BodyLeap, 1);
        Assert.False(mem.Ready(31 * one, true));
        Assert.True(mem.IsExhausted(31 * one));
        Assert.True(mem.NextActionDelay(31 * one) > 0);
        Assert.False(mem.IsExhausted(32 * one));
    }

    [Theory]
    [InlineData(0L, 0L, 0L, false)]
    [InlineData(28L * 65536L, -15L * 65536L, 70L * 65536L, false)]
    [InlineData(499L * 65536L, -499L * 65536L, 499L * 65536L, false)]
    [InlineData(500L * 65536L, 0L, 0L, true)]
    [InlineData(0L, -500L * 65536L, 0L, true)]
    [InlineData(0L, 0L, 500L * 65536L, true)]
    [InlineData(57730L * 65536L, 0L, 0L, true)]
    [InlineData(0L, -58388L * 65536L, 0L, true)]
    [InlineData(long.MinValue, 0L, 0L, true)]
    [InlineData(0L, long.MaxValue, 0L, true)]
    public void IsAbnormalProjectileVelocity_FlagsThresholdsAndExtremesWithoutOverflow(
        long vx, long vy, long vz, bool expected) =>
        Assert.Equal(expected, DiagPolicy.IsAbnormalProjectileVelocity(vx, vy, vz));

    [Theory]
    [InlineData(0L, 0L, 0L, false)]
    [InlineData(70L * 65536L, 0L, 0L, false)]
    [InlineData(500L * 65536L, 500L * 65536L, 500L * 65536L, false)]
    [InlineData(40000L * 65536L, 0L, 0L, false)]
    [InlineData(3037000499L, 0L, 0L, false)]
    [InlineData(3037000500L, 0L, 0L, true)]
    [InlineData(46341L * 65536L, 0L, 0L, true)]
    [InlineData(57730L * 65536L, 0L, 0L, true)]
    [InlineData(30000L * 65536L, 30000L * 65536L, 30000L * 65536L, true)]
    [InlineData(long.MinValue, 0L, 0L, true)]
    public void WillSqrMagnitudeOverflow_DetectsSingleAndMultiAxisOverflow(
        long vx, long vy, long vz, bool expected) =>
        Assert.Equal(expected, DiagPolicy.WillSqrMagnitudeOverflow(vx, vy, vz));
}
