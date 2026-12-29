using DarakDualBoss;
using Xunit;
using static DarakDualBoss.BlindPolicy;
using static DarakDualBoss.ComboPolicy;
using static DarakDualBoss.UnboundPolicy;

namespace DarakDualBossTests;

public class BlindFrenzyTests
{
    private static readonly Point Far = new(12 * One, 0, 0);
    private static readonly Point Close = new(0, 0, 2 * One);

    [Fact]
    public void DamageDuringTheThrowCannotStartAnEarlyAttack()
    {
        Memory m = default;
        m.Spawn(One);
        m.Hit(2 * One, 7 * One, false, 2, Far);
        long end = One + EncounterPolicy.ThrowDuration;
        Assert.False(m.Ready(end - 1, true));
        Assert.False(m.Ready(end, false));
        Assert.True(m.Ready(end, true));
        Assert.Equal(BodyLeap, m.Plan(end, 4, default).Clip);
    }

    [Fact]
    public void DeathDropsOnlyTheRelayAndDoesNotRepeatOrLeakAcrossEncounters()
    {
        var state = State.Create(1, 2);
        state.Senses.Hit(0, 7 * One, true, 3, Far);
        Assert.False(state.Senses.Hear(One, 3, Far));
        Assert.True(state.StartEnrage(true, true, false));
        state.Senses.LoseHead(120);
        Assert.False(state.StartEnrage(true, true, false));
        state.Senses.LoseHead(125);
        Assert.Equal(120, state.Senses.EnrageFrame);
        Assert.Equal(Signal.None, state.Senses.Known(2 * One));
        Assert.False(state.Senses.Hit(2 * One, One, true, 3, Close));
        // Return to the fight before diving if separated at the transition.
        Assert.Equal(BodyLeap, state.Senses.Plan(2 * One, 1, default).Clip);
        Assert.Equal(BurrowAoE, state.Senses.Plan(5 * One, 1, Far).Clip);

        var retry = State.Create(1, 2);
        Assert.False(retry.Senses.Frenzy);
        Assert.False(retry.Senses.Listening(3 * One));
        Assert.Equal(0, retry.Senses.EnrageFrame);
        Assert.False(retry.StartEnrage(false, true, false));
    }

    [Fact]
    public void OwnContactSurvivesPartnerDeathAndOutranksNoise()
    {
        Memory m = default;
        m.Hit(0, 7 * One, false, 3, Far);
        m.LoseHead(18);
        Assert.False(m.Hear(One, 4, Close));
        Assert.Equal(new Attack(BodyLeap, Far, Signal.Contact), m.Plan(One, 1, default));
        m.Launched(One, true, BodyLeap);
        Assert.True(m.Hit(4 * One, 7 * One, false, 4, Close));
        var follow = m.Plan(5 * One, 1, default);
        Assert.Equal(Close, follow.At);
        Assert.Equal(Signal.Contact, follow.Cue);
        Assert.Contains(follow.Clip, new[] { PotShot, FanSlam, SlamCombo, Thrust, MovesPolicy.Retreat });
        Assert.True(m.Listening(11 * One));
    }

    [Fact]
    public void SlowWalkingIsSilentAndRollsAreQuieterThanSprints()
    {
        Assert.False(Audible(false, false, 0));
        Assert.False(Audible(true, true, -1));
        Assert.True(Audible(false, true, 144 * One * One));
        Assert.False(Audible(false, true, 144 * One * One + 1));
        Assert.True(Audible(true, false, 484 * One * One));
        Assert.False(Audible(true, false, 484 * One * One + 1));
    }

    [Fact]
    public void ContinuousNoiseOnlyGivesOneSamplePerTwoSecondsAndHitsCanReplaceIt()
    {
        Memory m = default;
        Assert.False(m.Hear(0, 1, Far));
        m.LoseHead(120);
        Assert.True(m.Hear(2 * One, 1, Far));
        Assert.False(m.Hear(3 * One, 1, Close));
        Assert.Equal(new Attack(BodyLeap, Far, Signal.Noise), m.Plan(4 * One, 5, default));
        Assert.Equal(Signal.None, m.Known(5 * One));
        Assert.False(m.Hear(4 * One - 1, 1, Close));
        Assert.True(m.Hear(4 * One, 1, Close));
        Assert.True(m.Hit(6 * One, 7 * One, false, 2, Far));
        Assert.Equal(new Attack(BodyLeap, Far, Signal.Contact), m.Plan(7 * One, 5, default));
        Assert.False(m.Hear(8 * One, 1, Close));
        Assert.True(m.Hear(9 * One, 1, Close));
    }

    [Fact]
    public void ConsumingClueOnLaunchDoesNotBypassHearingCooldown()
    {
        Memory m = default;
        m.LoseHead(120);
        Assert.True(m.Hear(5 * One, 1, Far));
        m.Launched(5 * One + One / 10, true, BodyLeap);
        Assert.Equal(Signal.None, m.Known(5 * One + One / 10));
        // Still inside 2.0s noise cooldown from t=5.0s.
        Assert.False(m.Hear(6 * One, 1, Close));
        Assert.True(m.Hear(7 * One, 1, Close));

        // Contact enforces 2.5s cooldown even after Launched() consumes _cue.
        Assert.True(m.Hit(10 * One, 7 * One, false, 1, Close));
        m.Launched(10 * One + One / 10, true, SlamCombo);
        Assert.Equal(Signal.None, m.Known(10 * One + One / 10));
        Assert.False(m.Hear(12 * One, 1, Far));
        Assert.True(m.Hear(12 * One + One / 2, 1, Far));
    }

    [Fact]
    public void FrenzyAlternatesDiveWithThreeOtherAttacksAndShortensRecovery()
    {
        Memory m = default;
        m.LoseHead(10);
        for (int i = 0; i < 12; i++)
        {
            long now = i * 8 * One;
            var plan = m.Plan(now, 3, default);
            Assert.Equal(i % 4 == 0, plan.Clip == BurrowAoE);
            Assert.NotEqual(BurrowTentacles, plan.Clip);
            m.Launched(now, true, plan.Clip, i);
            Assert.False(m.Ready(now + 7 * One, true));
            Assert.True(m.Ready(now + 7 * One + One / 8, true));
        }
        Assert.True(Speed(true, Signal.Contact) > Speed(true, Signal.None));
        Assert.True(Speed(true, Signal.None) > Speed(false, Signal.Contact));
        Assert.Equal(One, Speed(false, Signal.None));
        Assert.Equal(One, Speed(false, Signal.Contact));
    }

    [Fact]
    public void SpikesWaitUntilAfterTheParryWindowAndReplayExactlyOnceEach()
    {
        Memory m = default;
        m.LoseHead(321);
        m.Launched(0, true, BurrowAoE, 8);
        Assert.Equal(0, m.Spike(BurrowAoE, 8, 360448, false));
        var saved = m;
        for (int repeat = 0; repeat < 2; repeat++)
        {
            var copy = saved;
            for (int i = 0; i < 3; ++i)
            {
                long due = (111 + 7 * i) * One / 20;
                Assert.Equal(0, copy.Spike(BurrowAoE, 8, due - 1, false));
                Assert.Equal(i + 1, copy.Spike(BurrowAoE, 8, due, false));
                Assert.Equal(0, copy.Spike(BurrowAoE, 8, due, false));
            }
            Assert.Equal(0, copy.Spike(BurrowAoE, 8, 7 * One, false));
        }
        var forward = new Plane(0, One);
        Assert.Equal(Close, SpikePoint(Close, forward, 1));
        Assert.Equal(Close with { X = -5 * One / 2 }, SpikePoint(Close, forward, 2));
        Assert.Equal(Close with { X = 5 * One / 2 }, SpikePoint(Close, forward, 3));
    }

    [Theory]
    [InlineData(BurrowAoE, 2, true)]
    [InlineData(BurrowAoE, 3, false)]
    [InlineData(EncounterPolicy.BodyStagger, 2, false)]
    public void ParryOrInterruptedDiveDropsRemainingSpikes(long clip, int cast, bool parried)
    {
        Memory m = default;
        m.LoseHead(7);
        m.Launched(0, true, BurrowAoE, 2);
        Assert.Equal(0, m.Spike(clip, cast, 5 * One, parried));
        Assert.Equal(0, m.Spike(BurrowAoE, 2, 6 * One, false));
    }
}
