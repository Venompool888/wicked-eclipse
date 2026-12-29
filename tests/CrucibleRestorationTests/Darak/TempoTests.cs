using System;
using System.Linq;
using DarakDualBoss;
using Xunit;
using static DarakDualBoss.TempoPolicy;

namespace DarakDualBossTests;

public class TempoTests
{
    private static readonly Fighter Idle = new(0, 0, 0, 0, true);

    [Theory]
    [InlineData(1092)]
    [InlineData(2185)]
    [InlineData(546)]
    public void EveryAttackLeavesARealOpening(int step)
    {
        var all = MovesPolicy.Native.Concat(MovesPolicy.Throws)
            .Concat(MovesPolicy.Turns.Select(t => t.Id)).Append(MovesPolicy.TransformAttack);
        foreach (long action in all)
        {
            var gate = Decide(300, 300L * step, step, 0, Idle with { Action = action }, Idle, true);
            Assert.Equal(gate.Head, gate.Body);
            long expected = MovesPolicy.IsBarrel(action) ? 7 * Second / 4 : 5 * Second / 4;
            Assert.InRange((gate.Head - 301L) * step, expected, expected + step - 1);
        }
    }

    [Theory]
    [InlineData(MovesPolicy.Swipe)]
    [InlineData(MovesPolicy.Leap)]
    public void HeadAttackDefersBodyAndPreservesLongerNativeCooldown(long id)
    {
        var gates = Decide(100, 10 * Second, 1092, 0, Idle, Idle with { Action = id, Allowed = 500 }, true);
        Assert.Equal(500, gates.Head);
        Assert.True(gates.Body > 170);
    }

    [Fact]
    public void EvenIfBothReadyOnlyOneGetsTheFirstOpportunity()
    {
        var body = Idle with { LastAttack = 10, LastEnd = Second };
        var head = Idle with { LastAttack = 20, LastEnd = 3 * Second };
        var first = Decide(300, 5 * Second, 1092, 0, body, head, true);
        Assert.Equal(new Gates(0, 302), first);
        var second = Decide(300, 5 * Second, 1092, 0, head, body, true);
        Assert.Equal(new Gates(302, 0), second);
    }

    [Fact]
    public void BlockedLeadCanYieldAndUntargetedPartnerDoesNotReserveTheTurn()
    {
        var body = Idle with { LastAttack = 100, LastEnd = 2 * Second };
        Assert.Equal(new Gates(0, 242), Decide(240, 4 * Second, 1092, 0,
            body, Idle with { HasTarget = false }, true));
        Assert.Equal(new Gates(0, 422), Decide(420, 7 * Second, 1092, 0, body, Idle, true));
    }

    [Fact]
    public void NoPairedDelayAfterKillOrDuringAPause()
    {
        var body = Idle with { Action = MovesPolicy.BackAttack, Allowed = 10 };
        Assert.Equal(new Gates(10, 0), Decide(300, 5 * Second, 1092, 0, body, Idle, false));
        Assert.Equal(new Gates(10, 0), Decide(300, 5 * Second, 0, 0, body, Idle, true));
        Assert.True(Attacking(MovesPolicy.Retreat));
        Assert.False(Attacking(EncounterPolicy.Throw));
        Assert.False(Attacking(3616052996108672836L)); // death reaction
    }

    [Fact]
    public void SimulatedLongFightAlternatesAcrossLongThrowsAndShortSwipes()
    {
        const long tick = 1092;
        var body = Idle;
        var head = Idle;
        int end = 0, attacks = 0;
        bool lastBody = true;
        long opening = 0;
        for (int frame = 1; frame < 7200; frame++)
        {
            if (frame == end)
            {
                if (lastBody) body = body with { Action = 0, LastEnd = tick * frame };
                else head = head with { Action = 0, LastEnd = tick * frame };
            }
            var gates = Decide(frame, tick * frame, tick, 0, body, head, true);
            body = body with { Allowed = gates.Body };
            head = head with { Allowed = gates.Head };
            Assert.False(gates.Body <= frame && gates.Head <= frame);
            if (gates.Body > frame && gates.Head > frame) continue;
            bool nextBody = gates.Body <= frame;
            Assert.NotEqual(lastBody, nextBody);
            Assert.True((frame - end) * tick >= opening);
            lastBody = nextBody;
            attacks++;
            if (nextBody)
                body = body with { Action = MovesPolicy.Throws[attacks % 4], LastAttack = frame };
            else
                head = head with { Action = MovesPolicy.Swipe, LastAttack = frame };
            end = frame + (nextBody ? 298 : 119);
            opening = (nextBody ? 7 : 5) * Second / 4;
        }
        Assert.InRange(attacks, 20, 30);
    }
}
