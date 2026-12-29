using System.Runtime.InteropServices;
using DarakDualBoss;
using Xunit;
using static DarakDualBoss.ComboPolicy;
using static DarakDualBoss.UnboundPolicy;

namespace DarakDualBossTests;

public sealed class SoloHeadTests
{
    private static State Trigger(long clip, long distance, bool fire, bool half)
    {
        var s = State.Create(102, 101);
        s.Duo.Step(1000, clip, 1, false, false, distance, true, 100, half);
        Assert.True(s.Duo.IsArmedOrActive);
        if (fire)
        {
            var launch = s.Duo.Step(1000 + DelayFrames(s.Duo.ActiveKind), clip, 1,
                false, false, distance, true, 100, half);
            Assert.NotEqual(HeadResponse.None, launch.Response);
        }
        return s;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheLastPairedVolleyCanFireOnlyOnceAndCannotLeakToTheNextMeleeSwipe(bool released)
    {
        var s = Trigger(BurrowTentacles, 14 * One, true, true);
        Assert.True(s.Duo.ForcedRanged);
        const long near = 2 * One;
        var first = s.Advance(MovesPolicy.Swipe, 2, released ? SpitReleaseTime : 0,
            1024, near, false, true, s.Duo.ForcedRanged);
        var snapshot = s;
        s.SoloHead();
        Assert.True(s.StartEnrage(true, true, false));
        var next = s.Advance(MovesPolicy.Swipe, 2, SpitReleaseTime,
            1074, near, true, true, s.Duo.ForcedRanged);
        Assert.Equal(released ? Effect.Spit : Effect.None, first);
        Assert.Equal(released ? Effect.None : Effect.Spit, next);
        for (int i = 3; i < 12; ++i)
        {
            s.SoloHead();
            Assert.Equal(Effect.None, s.Advance(MovesPolicy.Swipe, i, SpitReleaseTime,
                1000 + i * 50, near, true, true, s.Duo.ForcedRanged));
        }
        Assert.Equal(Effect.Spit, s.Advance(MovesPolicy.Swipe, 12, SpitReleaseTime, 1600, 8 * One, true));
        Assert.True(snapshot.Duo.ForcedRanged);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EveryArmedOrLaunchedFamilyReleasesItsHoldsOnPartnerDeath(bool half)
    {
        foreach (long move in new[] { BurrowAoE, BodyLeap, MovesPolicy.Throws[0], MultiSlam, MovesPolicy.Retreat })
        foreach (long distance in new[] { 2 * One, 8 * One, 14 * One })
        foreach (bool fire in new[] { false, true })
        {
            var s = Trigger(move, distance, fire, half);
            var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref s, 1)).ToArray();
            s.SoloHead();
            Assert.Equal(default, s.Duo);
            Assert.Equal(default, s.Rhythm);
            Assert.False(s.Duo.ForcedRanged || s.Duo.BonusRing || s.Duo.IsArmedOrActive);
            var restored = MemoryMarshal.Read<State>(bytes);
            restored.SoloHead();
            Assert.Equal(s, restored);
            Assert.Equal(Kind.None, s.Duo.CancelByParry(1100));
        }
    }
}
