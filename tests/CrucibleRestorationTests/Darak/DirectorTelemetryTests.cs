using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using DarakDualBoss;
using Xunit;
using static DarakDualBoss.ComboPolicy;
using static DarakDualBoss.MovesPolicy;
using static DarakDualBoss.PairRhythmPolicy;
using static DarakDualBoss.UnboundPolicy;

namespace DarakDualBossTests;

public sealed class DirectorTelemetryTests
{
    private const long Tick = One / 60;
    private const ulong BodyId = 1001;
    private const ulong HeadId = 1002;
    private const ulong HeroId = 2001;

    [Fact]
    public unsafe void StructSizesStayWithinQuantumBudget()
    {
        Assert.Equal(128, sizeof(State));
        Assert.Equal(128, Marshal.SizeOf<State>());
        Assert.True(sizeof(BlindPolicy.Memory) <= 96, $"Memory was {sizeof(BlindPolicy.Memory)} bytes");
        Assert.True(sizeof(Rhythm) <= 12, $"Rhythm was {sizeof(Rhythm)} bytes");
        Assert.True(sizeof(BlindPolicy.HeadChase) <= 8, $"HeadChase was {sizeof(BlindPolicy.HeadChase)} bytes");
    }

    [Fact]
    public void Simulated120sDualCombat_TelemetryProvesAllDirectorGoals()
    {
        const int totalFrames = 120 * 60;
        var head = State.Create(HeadId, BodyId);
        var body = State.Create(BodyId, HeadId);
        var logState = new DiagPolicy.TempoLogState();

        int headEnd = 0, headCast = 0;
        int bodyEnd = 0, bodyCast = 0;
        long headClip = 0, bodyClip = 0;
        bool headFreshHitThisSwing = false;
        int handoffCount = 0;
        Phase prevStage = head.Rhythm.Stage;
        int loggedLines = 0;
        int longestHeadIdleInFinishAndOpening = 0;
        int currentHeadIdle = 0;
        int longestBodyIdle = 0;
        int currentBodyIdle = 0;
        int peakBodyIdleFrame = 0;
        Phase peakBodyIdleStage = Phase.Ready;
        int openingFrames = 0;
        bool openingTickedDuringReaction = false;

        var bodyMoves = new Dictionary<long, int>();
        var duoCombos = new HashSet<Kind>();

        // Deterministic distance cycle covering close (4m), mid (7.5m), and far (12m).
        long[] distances = { 12 * One, 7 * One + One / 2, 4 * One, 11 * One, 6 * One, 3 * One + One / 2 };

        for (int f = 1; f <= totalFrames; f++)
        {
            long now = f * Tick;
            // Realistic 8-second skirmish distance bands (far kiting, mid dueling, close brawling).
            long dist = distances[(f / 480) % distances.Length];
            bool phase2B = f >= totalFrames / 2;
            if (phase2B)
            {
                head.SynapseFlags |= SynapsePhase2B;
                body.SynapseFlags |= SynapsePhase2B;
            }

            // Simulate occasional brief native stagger reactions (never inside normal combo launch).
            bool headReacting = f is (>= 2100 and < 2125) or (>= 5040 and < 5070);
            bool bodyReacting = f is (>= 3600 and < 3620);

            if (f == 2100 || f == 5040)
            {
                head.Rhythm.Parried();
                head.Duo.CancelByParry(f);
                body.Senses.BlindOut(now);
            }

            if (f >= headEnd)
            {
                headClip = 0;
                headFreshHitThisSwing = false;
            }
            if (f >= bodyEnd) bodyClip = 0;

            // Head lands a fresh direct Relay cue ~halfway through many swings (outside parry/BlindOut).
            if (headClip != 0 && !headFreshHitThisSwing && !headReacting && f == headEnd - 30)
            {
                bool shouldHit = (headCast % 2 == 0) || (headCast % 5 == 1);
                if (shouldHit && !body.Senses.IsBlinded(now))
                {
                    var heroAt = new BlindPolicy.Point(dist, 0, 0);
                    body.Senses.Hit(now, 7 * One, relay: true, HeroId, heroAt);
                    headFreshHitThisSwing = true;
                }
            }

            // Body occasionally lands melee Contact on close swings so whiff exhaustion isn't constant.
            if (bodyClip is BodyLeap or BlindPolicy.Thrust or SlamCombo or BlindPolicy.FanSlam &&
                dist <= 6 * One && f == bodyEnd - 25 && bodyCast % 2 == 0)
            {
                body.Senses.Hit(now, 7 * One, relay: false, HeroId, new BlindPolicy.Point(dist, 0, 0));
            }

            bool clueKnown = body.Senses.Known(now) != BlindPolicy.Signal.None;
            bool freshClue = body.Senses.HasFreshClue(now);

            var gates = head.Rhythm.Step(f, Tick, headClip, headCast, bodyClip, clueKnown,
                headReacting, bodyReacting, freshClue, phase2B, body.Senses.RelayEventSeq);

            if (head.Rhythm.Stage == Phase.Handoff && prevStage != Phase.Handoff)
                handoffCount++;
            prevStage = head.Rhythm.Stage;

            if (head.Rhythm.Stage == Phase.Opening)
            {
                openingFrames++;
                if (headReacting || bodyReacting) openingTickedDuringReaction = true;
            }

            if (head.Rhythm.Stage is Phase.Finish or Phase.Opening && headClip == 0 && !headReacting)
            {
                currentHeadIdle++;
                if (currentHeadIdle > longestHeadIdleInFinishAndOpening)
                    longestHeadIdleInFinishAndOpening = currentHeadIdle;
            }
            else
            {
                currentHeadIdle = 0;
            }

            if (bodyClip == 0 && !bodyReacting && !headReacting)
            {
                currentBodyIdle++;
                if (currentBodyIdle > longestBodyIdle)
                {
                    longestBodyIdle = currentBodyIdle;
                    peakBodyIdleFrame = f;
                    peakBodyIdleStage = head.Rhythm.Stage;
                }
            }
            else
            {
                currentBodyIdle = 0;
            }

            // Log telemetry with realistic rolling frame + 2 gate.
            int headGate = gates.HeadGate(f, 0);
            int bodyGate = gates.HoldBody ? f + 2 : 0;
            if (logState.ShouldLog(f, true, bodyClip, headClip, true, true, bodyGate, headGate))
                loggedLines++;

            // Duo combo orchestration (respects BlockCombo so combos fire during Handoff/Finish, never Opening).
            if (!gates.BlockCombo)
            {
                bool headBusy = headClip != 0;
                var launch = head.Duo.Step(f, bodyClip, bodyCast, headBusy, headReacting, dist,
                    balanced: true, cooldownPercent: 100, phase2B: phase2B);
                if (launch.Kind != Kind.None)
                {
                    Assert.NotEqual(Phase.Opening, head.Rhythm.Stage);
                    duoCombos.Add(launch.Kind);
                    if (launch.Response is HeadResponse.Leap or HeadResponse.RangedSwipe && !headBusy && !headReacting)
                    {
                        headClip = launch.Response == HeadResponse.Leap ? Leap : Swipe;
                        headCast++;
                        headEnd = f + (headClip == Leap ? 78 : 66);
                        headFreshHitThisSwing = false;
                    }
                }
            }
            else
            {
                head.Duo.Rest(bodyClip, bodyCast, headClip != 0);
            }

            // Body planner (uses real BlindPolicy.Memory + anti-repetition + Relay consumption).
            if (body.Senses.Ready(now, bodyClip == 0) && !gates.HoldBody && !bodyReacting)
            {
                var origin = new BlindPolicy.Point(0, 0, 0);
                var partner = new BlindPolicy.Point(dist / 2, 0, 0);
                bool hadClue = body.Senses.Known(now) != BlindPolicy.Signal.None;
                var plan = body.Senses.Plan(now, BodyId, origin, partner);
                bodyClip = plan.Clip;
                bodyCast++;
                body.Senses.Launched(now, true, bodyClip, bodyCast);

                if (hadClue)
                    Assert.Equal(BlindPolicy.Signal.None, body.Senses.Known(now));

                bodyMoves[bodyClip] = bodyMoves.TryGetValue(bodyClip, out int c) ? c + 1 : 1;
                bodyEnd = f + SimulatedBodyDurationFrames(bodyClip);
            }

            // Head pursuit fallback using paired HeadChase (0.55s delay).
            if (!headReacting && headClip == 0)
            {
                var move = gates.FollowUp(head.Chase.Step(now, 0, headClip, gates.HoldHead,
                    headGate <= f, dist, paired: true, enraged: false), dist);
                if (move != 0)
                {
                    headClip = move;
                    headCast++;
                    headEnd = f + (move == Leap ? 78 : 66);
                    headFreshHitThisSwing = false;
                }
            }
        }

        Assert.False(openingTickedDuringReaction, "Opening must never tick during headReacting || bodyReacting");
        Assert.True(openingFrames > 0, "Expected shared Opening windows across 120s simulation");
        Assert.True(handoffCount >= 4, $"Expected >= 4 Phase.Handoff triggers in 120s, got {handoffCount}");
        Assert.True(bodyMoves.Count >= 5, $"Expected >= 5 distinct Body moves, got {bodyMoves.Count}");

        int totalBodyLaunches = bodyMoves.Values.Sum();
        int maxSingleMove = bodyMoves.Values.Max();
        Assert.True(maxSingleMove * 100 < totalBodyLaunches * 55,
            $"Body move distribution collapsed: top move {maxSingleMove}/{totalBodyLaunches}");

        string moveSummary = string.Join(", ", bodyMoves
            .OrderByDescending(kv => kv.Value)
            .Select(kv => $"{DiagPolicy.ActionName(kv.Key)}={kv.Value}"));
        Assert.True(duoCombos.Count >= 3,
            $"Expected >= 3 distinct Duo Combos, got {duoCombos.Count}: {string.Join(", ", duoCombos)} (handoffs={handoffCount}, openingFrames={openingFrames}, moves=[{moveSummary}])");

        Assert.True(loggedLines < totalFrames / 10,
            $"Expected TempoLogState < 10% of 60Hz flood (< {totalFrames / 10}), got {loggedLines}");

        Assert.True(longestHeadIdleInFinishAndOpening <= 90,
            $"Head sat idle for {longestHeadIdleInFinishAndOpening} frames (> 1.5s)");
        Assert.True(longestBodyIdle <= 120,
            $"Body sat idle for {longestBodyIdle} frames (> 2.0s) at f={peakBodyIdleFrame} stage={peakBodyIdleStage}");
    }

    private static int SimulatedBodyDurationFrames(long clip)
    {
        if (clip == MultiSlam) return 210;
        if (clip == BodyLeap) return 120;
        if (clip == BurrowAoE) return 180;
        if (clip == SlamCombo) return 110;
        if (clip == BlindPolicy.Thrust) return 95;
        if (clip == BlindPolicy.FanSlam) return 100;
        if (clip == BlindPolicy.PotShot) return 90;
        if (clip == Retreat) return 75;
        return 60; // Turn clips
    }

    [Fact]
    public void OpeningNeverTicksDownDuringStaggerOrParryReactions()
    {
        var r = new Rhythm();
        r.Step(1, Tick, Leap, 1, 0, true, false, false, true, false);
        r.Step(60, Tick, 0, 0, 0, false, false, false, false, false);
        r.Step(61, Tick, 0, 0, 0, false, false, false, false, false);
        Assert.Equal(Phase.Opening, r.Stage);

        // Stagger hits Head -> immediately pulls out of Opening into Finish.
        var duringHeadStagger = r.Step(70, Tick, EncounterPolicy.HeadStagger, 0, 0, false,
            headReacting: true, bodyReacting: false, freshClue: false, phase2B: false);
        Assert.NotEqual(Phase.Opening, r.Stage);
        Assert.True(duringHeadStagger.HoldHead && duringHeadStagger.HoldBody);

        // Remain in Finish while Body is reacting too.
        for (int f = 71; f <= 120; f++)
        {
            r.Step(f, Tick, 0, 0, 0, false, headReacting: f < 100, bodyReacting: f >= 90,
                freshClue: false, phase2B: false);
            Assert.NotEqual(Phase.Opening, r.Stage);
        }

        // Once both clear after an ordinary stagger, preserve the full 0.45s (27f) opening.
        r.Step(121, Tick, 0, 0, 0, false, false, false, false, false);
        Assert.Equal(Phase.Opening, r.Stage);
        Assert.True(r.Step(147, Tick, 0, 0, 0, false, false, false, false, false).HoldHead);
        Assert.False(r.Step(148, Tick, 0, 0, 0, false, false, false, false, false).HoldHead);

        // Actual parry during Press/Finish waits through reactions, then gives the crisp 0.35s (21f) grace window.
        var p = new Rhythm();
        p.Step(1, Tick, Leap, 1, 0, true, false, false, true, false);
        p.Parried();
        for (int f = 2; f <= 40; f++)
        {
            p.Step(f, Tick, EncounterPolicy.HeadStagger, 0, 0, false,
                headReacting: true, bodyReacting: false, freshClue: false, phase2B: false);
            Assert.NotEqual(Phase.Opening, p.Stage);
        }
        p.Step(41, Tick, 0, 0, 0, false, false, false, false, false);
        Assert.Equal(Phase.Opening, p.Stage);
        Assert.True(p.Step(61, Tick, 0, 0, 0, false, false, false, false, false).HoldHead);
        Assert.False(p.Step(62, Tick, 0, 0, 0, false, false, false, false, false).HoldHead);
    }

    [Fact]
    public void PuddleTicksExcludedAndRelayConsumedOnLaunch()
    {
        Assert.True(BlindDamagePolicy.IsExcludedCascade(SessionPolicy.Pool));
        Assert.True(BlindDamagePolicy.IsExcludedCascade(SessionPolicy.SludgeCascade));
        Assert.False(BlindDamagePolicy.IsExcludedCascade(SessionPolicy.Ring));
        Assert.False(BlindDamagePolicy.IsExcludedCascade(SessionPolicy.TentacleCascade));
        Assert.False(BlindDamagePolicy.IsExcludedCascade(SessionPolicy.TentaclePopup));
        Assert.False(BlindDamagePolicy.IsExcludedCascade(SessionPolicy.Orb));
        Assert.False(BlindDamagePolicy.IsExcludedCascade(SessionPolicy.SludgeProjectile));
        Assert.False(BlindDamagePolicy.IsExcludedCascade(0));

        var mem = new BlindPolicy.Memory();
        long t0 = 10 * One;
        var mark = new BlindPolicy.Point(12 * One, 0, 4 * One);
        Assert.True(mem.Hit(t0, 7 * One, relay: true, HeroId, mark));
        Assert.Equal(BlindPolicy.Signal.Relay, mem.Known(t0));

        mem.Launched(t0 + Tick, started: true, clip: BodyLeap, cast: 7);
        Assert.Equal(BlindPolicy.Signal.None, mem.Known(t0 + Tick));
        Assert.False(mem.HasFreshClue(t0 + Tick));

        // Subsequent blind search stays anchored around the remembered area (12m, 4m), not origin.
        var blindPlan = mem.Plan(t0 + 2 * One, BodyId, new BlindPolicy.Point(0, 0, 0));
        Assert.Equal(BlindPolicy.Signal.None, blindPlan.Cue);
        Assert.True(blindPlan.At.X >= 8 * One && blindPlan.At.X <= 16 * One,
            $"Expected preserved home X near 12m, got {blindPlan.At.X / (double)One:F2}m");
    }

    [Fact]
    public void TempoLogStateRollingFramePlusTwoEmitsUnderTenPercent()
    {
        var logState = new DiagPolicy.TempoLogState();
        const int frames = 120 * 60;
        int emitted = 0;
        for (int f = 1; f <= frames; f++)
        {
            if (logState.ShouldLog(f, true, MultiSlam, 0, true, true, f + 2, f + 2))
                emitted++;
        }
        Assert.True(emitted < frames / 10, $"Expected < {frames / 10} lines (10%), got {emitted}");
        Assert.Equal(frames / 30, emitted); // exact 30-frame heartbeat
    }

    [Fact]
    public void Phase2BShortensCooldownAndGrantsBonusSpike()
    {
        Assert.Equal(480, CooldownFrames(balanced: true, cooldownPercent: 100, phase2B: false));
        Assert.Equal(384, CooldownFrames(balanced: true, cooldownPercent: 100, phase2B: true));
        Assert.Equal(270, CooldownFrames(balanced: false, cooldownPercent: 100, phase2B: false));
        Assert.Equal(216, CooldownFrames(balanced: false, cooldownPercent: 100, phase2B: true));

        Assert.False(ResolveLaunch(Kind.BurrowPinch, 8 * One, phase2B: false).BonusSpike);
        Assert.True(ResolveLaunch(Kind.BurrowPinch, 8 * One, phase2B: true).BonusSpike);
        Assert.True(ResolveLaunch(Kind.BurrowPinch, 14 * One, phase2B: true).BonusSpike);

        Assert.False(ResolveLaunch(Kind.CrossLeap, 8 * One, phase2B: false).BonusSpike);
        Assert.True(ResolveLaunch(Kind.CrossLeap, 8 * One, phase2B: true).BonusSpike);

        Assert.True(IsHalfHealthOrBelow(50, 100, infinite: false));
        Assert.False(IsHalfHealthOrBelow(51, 100, infinite: false));
        Assert.False(IsHalfHealthOrBelow(10, 100, infinite: true));
    }

    [Fact]
    public void ParryBreakTriggersBlindOutSuppressingRelayForFourSeconds()
    {
        var duo = new DuoState();
        var mem = new BlindPolicy.Memory();
        long t0 = 5 * One;

        duo.Step(300, BodyLeap, 1, false, false, 7 * One, true, 100);
        mem.Hit(t0, 7 * One, relay: true, HeroId, new BlindPolicy.Point(6 * One, 0, 0));

        var cancelled = duo.CancelByParry(310);
        Assert.Equal(Kind.CrossLeap, cancelled);

        mem.BlindOut(t0);
        Assert.True(mem.IsBlinded(t0));
        Assert.Equal(BlindPolicy.Signal.None, mem.Known(t0));

        // Relay suppressed for the full 4.0s window.
        Assert.False(mem.Hit(t0 + One, 7 * One, relay: true, HeroId, new BlindPolicy.Point(6 * One, 0, 0)));
        Assert.False(mem.Hit(t0 + 4 * One - 1, 7 * One, relay: true, HeroId, new BlindPolicy.Point(6 * One, 0, 0)));
        Assert.True(mem.IsBlinded(t0 + 4 * One - 1));

        // Direct melee Contact still lands while blinded.
        Assert.True(mem.Hit(t0 + 2 * One, 7 * One, relay: false, HeroId, new BlindPolicy.Point(2 * One, 0, 0)));
        Assert.Equal(BlindPolicy.Signal.Contact, mem.Known(t0 + 2 * One));

        // After 4.0s, BlindOut expires and Relay resumes.
        Assert.False(mem.IsBlinded(t0 + 4 * One));
        Assert.True(mem.Hit(t0 + 4 * One, 7 * One, relay: true, HeroId, new BlindPolicy.Point(8 * One, 0, 0)));
    }

    [Fact]
    public void WhiffExhaustionAdds350msAfterMissedClueLunge()
    {
        long t0 = 10 * One;
        long[] lunges = { BodyLeap, MultiSlam, BlindPolicy.Thrust, SlamCombo };

        foreach (long lunge in lunges)
        {
            var whiff = new BlindPolicy.Memory();
            whiff.Hit(t0, 7 * One, relay: true, HeroId, new BlindPolicy.Point(7 * One, 0, 0));
            whiff.Launched(t0, started: true, clip: lunge, cast: 1);

            var hit = new BlindPolicy.Memory();
            hit.Hit(t0, 7 * One, relay: true, HeroId, new BlindPolicy.Point(7 * One, 0, 0));
            hit.Launched(t0, started: true, clip: lunge, cast: 1);
            hit.Hit(t0 + One, 7 * One, relay: false, HeroId, new BlindPolicy.Point(6 * One, 0, 0));

            long end = t0 + 2 * One;
            Assert.False(whiff.Ready(end, idle: true));
            Assert.False(hit.Ready(end, idle: true));

            // Base delay without Contact during lunge is 1/4s (blind after consuming cue) or 1/6s (with fresh cue).
            // Compare exact recovery instants after clearing the one-shot Recover flag.
            long whiffReady = FirstReadyTime(ref whiff, end);
            long hitReady = FirstReadyTime(ref hit, end);
            Assert.True(whiffReady - hitReady >= 7 * One / 20,
                $"Expected whiff exhaustion >= +0.35s for {lunge}, got {(whiffReady - hitReady) / (double)One:F3}s");

            // Taking incoming damage from a hero during a missed lunge must NOT clear whiff exhaustion.
            var hurtWhileWhiffing = new BlindPolicy.Memory();
            hurtWhileWhiffing.Hit(t0, 7 * One, relay: true, HeroId, new BlindPolicy.Point(7 * One, 0, 0));
            hurtWhileWhiffing.Launched(t0, started: true, clip: lunge, cast: 1);
            hurtWhileWhiffing.Hit(t0 + One, 7 * One, relay: false, HeroId, new BlindPolicy.Point(2 * One, 0, 0), hurt: true);
            Assert.False(hurtWhileWhiffing.Ready(end, idle: true));
            // Has fresh Contact cue -> base One/6, plus full +0.35s (7*One/20) whiff exhaustion.
            Assert.False(hurtWhileWhiffing.Ready(end + One / 6 + 7 * One / 20 - 1, idle: true));
            Assert.True(hurtWhileWhiffing.Ready(end + One / 6 + 7 * One / 20, idle: true));
        }
    }

    private static long FirstReadyTime(ref BlindPolicy.Memory mem, long start)
    {
        long step = One / 120;
        for (long t = start + step; t <= start + 2 * One; t += step)
            if (mem.Ready(t, idle: true)) return t;
        return -1;
    }

    [Fact]
    public void HeadChaseWaits380msPairedVs300msSoloEnraged()
    {
        long t0 = 10 * One;

        var paired = new BlindPolicy.HeadChase();
        Assert.Equal(0, paired.Step(t0, 0, 0, false, true, 8 * One, paired: true, enraged: false));
        Assert.Equal(0, paired.Step(t0 + 3 * One / 20 - 1, 0, 0, false, true, 8 * One, paired: true, enraged: false));
        Assert.Equal(Leap, paired.Step(t0 + 3 * One / 20, 0, 0, false, true, 8 * One, paired: true, enraged: false));

        var soloEnraged = new BlindPolicy.HeadChase();
        Assert.Equal(0, soloEnraged.Step(t0, 0, 0, false, true, 8 * One, paired: false, enraged: true));
        Assert.Equal(0, soloEnraged.Step(t0 + 3 * One / 20 - 1, 0, 0, false, true, 8 * One, paired: false, enraged: true));
        Assert.Equal(Leap, soloEnraged.Step(t0 + 3 * One / 20, 0, 0, false, true, 8 * One, paired: false, enraged: true));

        var defaultChase = new BlindPolicy.HeadChase();
        Assert.Equal(0, defaultChase.Step(t0, 0, 0, false, true, 8 * One));
        Assert.Equal(0, defaultChase.Step(t0 + One / 3 - 1, 0, 0, false, true, 8 * One));
        Assert.Equal(Leap, defaultChase.Step(t0 + One / 3, 0, 0, false, true, 8 * One));
    }

    [Fact]
    public void NoFiveSecondAfkHeadStatueDuringFinishAndOpening()
    {
        var r = new Rhythm();
        // Head finishes Move 1 while Body stays locked in a 3.0s MultiSlam.
        // Without a Move 2, Press keeps Head free until Finish releases it at 1.80s (no 5s AFK statue).
        r.Step(1, Tick, Leap, 1, MultiSlam, false, false, false, false, false);
        var afterMove1 = r.Step(2, Tick, 0, 0, MultiSlam, false, false, false, false, false);
        Assert.False(afterMove1.HoldHead);
        Assert.Equal(Phase.Press, r.Stage);

        // Once Move 2 also finishes while Body stays in MultiSlam, Head waits max 0.90s (54f) then releases.
        r.Step(10, Tick, Swipe, 2, MultiSlam, false, false, false, false, false);
        Assert.Equal(Phase.Finish, r.Stage);
        for (int f = 11; f <= 63; f++)
            Assert.True(r.Step(f, Tick, 0, 0, MultiSlam, false, false, false, false, false).HoldHead);
        Assert.False(r.Step(64, Tick, 0, 0, MultiSlam, false, false, false, false, false).HoldHead);

        // Body finishes; Head has waited >= 0.60s, so Opening trims down to 0.20s (12 frames).
        r.Step(181, Tick, 0, 0, 0, false, false, false, false, false);
        Assert.Equal(Phase.Opening, r.Stage);
        Assert.True(r.Step(192, Tick, 0, 0, 0, false, false, false, false, false).HoldHead);
        Assert.False(r.Step(193, Tick, 0, 0, 0, false, false, false, false, false).HoldHead);
    }
}
