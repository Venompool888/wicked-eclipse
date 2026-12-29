using DarakDualBoss;
using Xunit;
using static DarakDualBoss.MovesPolicy;
using static DarakDualBoss.TempoPolicy;

namespace DarakDualBossTests;

public class TempoRecoveryTests
{
    private static readonly Fighter Idle = new(0, 0, 0, 0, true);
    private const long Tick = Second / 60;

    [Theory]
    [InlineData(Swipe, true)]
    [InlineData(Leap, true)]
    [InlineData(BackAttack, false)]
    [InlineData(3852926070321289537L, false)]
    [InlineData(1932887713015578970L, false)]
    public void StuckClipDoesNotPermanentlyDisablePartner(long clip, bool headStuck)
    {
        foreach (long dt in new[] { 546L, Tick, 2185L })
        {
            var stuck = Idle with { Action = clip, LastAttack = 60 };
            var partner = Idle;
            int first = 0;
            for (int f = 60; f * dt <= 60 * dt + 12 * Second; ++f)
            {
                var gate = Decide(f, dt * f, dt, dt, headStuck ? partner : stuck,
                    headStuck ? stuck : partner, true);
                stuck = stuck with { Allowed = headStuck ? gate.Head : gate.Body };
                partner = partner with { Allowed = headStuck ? gate.Body : gate.Head };
                if (partner.Allowed <= f) { first = f; break; }
            }
            Assert.InRange((first - 60) * dt, 5 * Second, 12 * Second);
        }
    }

    [Theory]
    [InlineData(2340037538773007170L, 415)]
    [InlineData(4453579955353901846L, 436)]
    [InlineData(1658283699865572079L, 426)]
    [InlineData(1932887713015578970L, 471)]
    [InlineData(4431415237083293205L, 415)]
    public void LongOpenBetaClipsKeepTheirWholeRecoveryEvenAtHalfCooldown(long clip, int ticks)
    {
        var state = new Recovery();
        var body = Idle with { Action = clip, LastAttack = 60 };
        var head = Idle;
        for (int i = 0; i <= ticks; i++)
        {
            int f = i + 60;
            var gate = state.Balance(f, Tick, body, head, 10, 0, true, false, 50, default);
            Assert.True(gate.Head > f);
            head = head with { Allowed = gate.Head };
        }
        Assert.True(head.Allowed >= ticks + 60 + 42);
        Assert.Equal(0, state.Balance(800, Tick, body, Idle, 10, 0, true, false, 50, default).Head);
    }

    [Fact]
    public void AStaleLayerCannotHideThePartnersNextCastOrTakeItsTurnAgain()
    {
        var body = Idle with { Action = Throws[0], LastAttack = 20 };
        var head = Idle with { Action = Leap, LastAttack = 950 };
        var active = Decide(1000, 1000 * Tick, Tick, Tick, body, head, true);
        // The old barrel must not give this leap a barrel recovery.
        Assert.Equal(Decide(1000, 1000 * Tick, Tick, Tick, Idle, head, true), active);
        Assert.True(active.Head > 1000);
        var ready = head with { Action = 0, Allowed = active.Head };
        Assert.Equal(new Gates(0, active.Head), Decide(1250, 1250 * Tick, Tick, Tick, body, ready, true));
        var next = ready with { Action = Leap, LastAttack = 1260 };
        Assert.True(Decide(1270, 1270 * Tick, Tick, Tick, body, next, true).Head > 1270);
    }

    [Fact]
    public void UnknownStartTimestampStillHasABoundedWait()
    {
        var stuck = Idle with { Action = Leap };
        Assert.True(Decide(30, 30 * Tick, Tick, 0, Idle, stuck, true).Body > 30);
        Assert.Equal(default, Decide(1500, 1500 * Tick, Tick, 0, Idle, stuck, true));
    }

    [Fact]
    public void ChangingLayersCanReuseAnExecutionNumberWithoutReusingTheOldStart()
    {
        // Execution IDs are per layer. The next clip can have the same ID.
        var state = new Recovery();
        state.Balance(10, Tick, Idle with { Action = 1932887713015578970L }, Idle,
            2, 0, true, false, 100, default);
        Assert.True(state.Balance(481, Tick, Idle with { Action = BackAttack }, Idle,
            2, 0, true, false, 100, default).Head > 481);
        Assert.True(state.Balance(500, Tick, Idle with { Action = BackAttack }, Idle,
            2, 0, true, false, 100, default).Head > 500);
        Assert.Equal(default, state.Balance(900, Tick, Idle with { Action = BackAttack }, Idle,
            2, 0, true, false, 100, default));
    }

    [Fact]
    public void RepeatCastsProtectEveryLeapAndReplayRestoresTheSameGates()
    {
        const long multi = 1077944737909933319L;
        var recovery = new Recovery();
        for (int cast = 1; cast <= 4; ++cast)
        {
            int start = 60 + (cast - 1) * 215;
            var body = Idle with { Action = multi, LastAttack = start };
            for (int frame = start; frame < start + 215; ++frame)
            {
                var gates = Decide(frame, frame * Tick, Tick, Tick, body, Idle, true);
                Assert.True(gates.Head > frame);
                var saved = recovery;
                int predicted = recovery.Balance(frame, Tick, body, Idle, cast, 0, true, false, 100, gates).Head;
                Assert.True(predicted > frame);
                Assert.Equal(predicted, saved.Balance(frame, Tick, body, Idle, cast, 0, true, false, 100, gates).Head);
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7200)]
    public void NonAttackingActionsCannotRenewOneSidesTurnForever(int delay)
    {
        var body = Idle with { LastAttack = 20 };
        var head = Idle with { Allowed = delay };
        int first = 0;
        for (int f = 60; f < 1000; ++f)
        {
            var gates = Decide(f, Tick * f, Tick, Tick, body with { LastEnd = Tick * f }, head, true);
            Assert.True(gates.Head >= delay);
            if (gates.Body <= f) { first = f; break; }
            body = body with { Allowed = gates.Body };
        }
        Assert.InRange(first, 60, 999);
    }

    [Fact]
    public void ReadyPartnerDoesNotWaitForAnUnavailableLeaderToFinishALongCooldown()
    {
        var body = Idle with { LastAttack = 100, LastEnd = Tick * 160 };
        var head = Idle with { Allowed = 7200 };
        Assert.Equal(new Gates(0, 7200), Decide(300, 300 * Tick, Tick, Tick, body, head, true));
        Assert.Equal(new Gates(7200, 0), Decide(300, 300 * Tick, Tick, Tick, head, body, true));
        Assert.Equal(new Gates(302, 7200), Decide(300, 300 * Tick, Tick, Tick,
            body with { HasTarget = false }, head, true));
    }
}
