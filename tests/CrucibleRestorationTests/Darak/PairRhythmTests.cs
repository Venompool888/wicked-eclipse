using System.Runtime.InteropServices;
using DarakDualBoss;
using Xunit;
using static DarakDualBoss.PairRhythmPolicy;
using static DarakDualBoss.MovesPolicy;
using static DarakDualBoss.UnboundPolicy;

namespace DarakDualBossTests;

public class PairRhythmTests
{
    private const long Tick = One / 60;
    private const long Slam = ComboPolicy.MultiSlam;

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(120)]
    public void RealCastsFinishBeforeTheSharedOpening(int hz)
    {
        long dt = One / hz;
        var r = new Rhythm();
        r.Step(1, dt, Leap, 5, Slam, true);
        for (int i = 2; i < 2 * hz; i++)
            Assert.False(r.Step(i, dt, Leap, 5, Slam, true).HoldHead);
        Assert.Equal(Phase.Press, r.Stage);
        var last = r.Step(2 * hz, dt, Leap, 6, Slam, true);
        Assert.True(last.HoldBody && last.HoldHead);
        Assert.Equal(Phase.Finish, r.Stage);
        r.Step(4 * hz, dt, 0, 0, Slam, true);
        Assert.Equal(Phase.Finish, r.Stage);
        int start = 5 * hz;
        r.Step(start, dt, 0, 0, 0, true);
        Assert.Equal(Phase.Opening, r.Stage);
        var snapshot = r;
        int openFrames = (9 * hz + 19) / 20; // ceiling of 0.45s
        for (int i = 1; i < openFrames; i++)
        {
            var gates = r.Step(start + i, dt, 0, 0, 0, true);
            Assert.True(gates.HoldBody && gates.HoldHead);
            Assert.True(gates.BlockCombo);
        }
        int release = start + openFrames;
        var next = r.Step(release, dt, 0, 0, 0, true);
        Assert.False(next.HoldHead);
        Assert.True(next.HoldBody);
        Assert.False(next.BlockCombo);
        Assert.Equal(next, snapshot.Step(release, dt, 0, 0, 0, true));
        int soloLead = (hz + 3) / 4; // ceiling of 0.25s
        Assert.False(r.Step(release + soloLead, dt, 0, 0, 0, true).HoldBody);
    }

    [Fact]
    public void FirstAttackHasASoloLeadEvenWhenBothControllersAreReady()
    {
        var r = new Rhythm();
        var first = r.Step(1000, Tick, Leap, 17, 0, false);
        Assert.True(first.HoldBody);
        Assert.False(first.HoldHead);
        Assert.True(r.Step(1014, Tick, Leap, 17, 0, false).HoldBody);
        Assert.False(r.Step(1015, Tick, Leap, 17, 0, false).HoldBody);

        // When Move 1 lands a fresh hit, Body stays held up to 1.10s (66 ticks at 60 Hz).
        var marked = new Rhythm();
        Assert.True(marked.Step(1000, Tick, Leap, 17, 0, true, false, false, true, false).HoldBody);
        Assert.True(marked.Step(1015, Tick, Leap, 17, 0, true, false, false, true, false).HoldBody);
        Assert.True(marked.Step(1065, Tick, Leap, 17, 0, true, false, false, true, false).HoldBody);
        Assert.False(marked.Step(1066, Tick, Leap, 17, 0, true, false, false, true, false).HoldBody);
    }

    [Fact]
    public void OnlyLiveCluesEarnOneHandoffAndRejectedRequestsDoNotConsumeIt()
    {
        var r = new Rhythm();
        r.Step(1, Tick, Leap, 7, 0, false);
        var miss = r;
        miss.Step(130, Tick, Swipe, 7, 0, false);
        Assert.Equal(Phase.Finish, miss.Stage);
        var handoff = r.Step(130, Tick, Swipe, 7, 0, true);
        Assert.True(handoff.HoldHead);
        Assert.False(handoff.HoldBody);
        Assert.Equal(Phase.Handoff, r.Stage);
        Assert.False(r.Step(142, Tick, Swipe, 7, 0, true).HoldBody);
        var rejected = r;
        // 0.55s handoff window = 33 ticks at 60 Hz (130..162).
        Assert.False(rejected.Step(162, Tick, Swipe, 7, 0, true).HoldBody);
        Assert.True(rejected.Step(163, Tick, Swipe, 7, 0, true).HoldBody);
        var expired = r;
        Assert.True(expired.Step(143, Tick, Swipe, 7, 0, false).HoldBody);
        Assert.True(r.Step(143, Tick, Swipe, 7, Slam, true).HoldBody);
        Assert.Equal(Phase.Finish, r.Stage);
        Assert.True(r.Step(180, Tick, Swipe, 7, 0, true).HoldBody);
        r.Step(235, Tick, 0, 0, 0, false);
        Assert.Equal(Phase.Opening, r.Stage);
    }

    [Fact]
    public void LastHitCanStillTriggerOneHandoffButNeverAfterParryOrDuringTheOpening()
    {
        var r = new Rhythm();
        r.Step(1, Tick, Leap, 1, 0, false);
        Assert.True(r.Step(120, Tick, Swipe, 2, 0, false).HoldBody);
        var parry = r;
        parry.Parried();
        Assert.True(parry.Step(141, Tick, Swipe, 2, 0, true).HoldBody);
        var miss = r;
        miss.Step(240, Tick, 0, 0, 0, false);
        Assert.Equal(Phase.Opening, miss.Stage);
        Assert.True(miss.Step(241, Tick, 0, 0, 0, true).HoldBody);
        var late = r.Step(156, Tick, Swipe, 2, 0, true);
        Assert.False(late.HoldBody);
        Assert.True(late.HoldHead);
        r.Step(157, Tick, Swipe, 2, Slam, true);
        Assert.True(r.Step(220, Tick, Swipe, 2, 0, true).HoldBody);
        r.Step(230, Tick, 0, 0, 0, true);
        Assert.Equal(Phase.Opening, r.Stage);
    }

    [Fact]
    public void SixSecondLimitAndStuckActionCannotLockThePartnerForever()
    {
        var r = new Rhythm();
        r.Step(30, Tick, Swipe, 5, 0, false);
        Assert.False(r.Step(389, Tick, 0, 0, 0, false).HoldHead);
        Assert.True(r.Step(390, Tick, 0, 0, Slam, false).HoldHead);
        Assert.Equal(Phase.Finish, r.Stage);
        Assert.False(r.Step(930, Tick, 0, 0, Slam, false).HoldHead);
        Assert.Equal(Phase.Ready, r.Stage);
    }

    [Fact]
    public void ParryWaitsForReactionsThenGivesCrispGraceOpening()
    {
        var r = new Rhythm();
        r.Step(1, Tick, Leap, 4, 0, true, false, false, true, false);
        r.Parried();
        // While Head is still staggering, NEVER enter Opening.
        var stagger = r.Step(25, Tick, EncounterPolicy.HeadStagger, 0, 0, true, true, false, false, false);
        Assert.True(stagger.HoldBody && stagger.HoldHead);
        Assert.Equal(Phase.Finish, r.Stage);
        r.Step(80, Tick, 0, 0, EncounterPolicy.BodyStagger, true, false, true, false, false);
        Assert.Equal(Phase.Finish, r.Stage);
        // Once both reactions clear, enter Opening for 0.35s (21 ticks at 60 Hz).
        r.Step(100, Tick, 0, 0, 0, true, false, false, false, false);
        Assert.Equal(Phase.Opening, r.Stage);
        Assert.True(r.Step(120, Tick, 0, 0, 0, true, false, false, false, false).HoldHead);
        var after = r.Step(121, Tick, 0, 0, 0, true, false, false, false, false);
        Assert.False(after.HoldHead);
        Assert.True(after.HoldBody);
        Assert.Equal(Phase.Ready, r.Stage);
    }

    [Fact]
    public void FreshHitOnMove1TriggersPinchHandoffWhileCleanDodgePressesMove2()
    {
        // Fresh hit during Move 1 -> after Move 1 finishes, immediately Handoff.
        var hit = new Rhythm();
        hit.Step(1, Tick, Leap, 1, 0, false, false, false, false, false);
        hit.Step(40, Tick, Leap, 1, 0, true, false, false, true, false);
        var handoff = hit.Step(90, Tick, 0, 0, 0, true, false, false, true, false);
        Assert.Equal(Phase.Handoff, hit.Stage);
        Assert.True(handoff.HoldHead);
        Assert.False(handoff.HoldBody);
        Assert.False(handoff.BlockCombo);
        Assert.False(hit.Step(122, Tick, 0, 0, 0, true, false, false, false, false).HoldBody);
        hit.Step(123, Tick, 0, 0, 0, true, false, false, false, false);
        // When Handoff expires with both actors idle, fall through straight to Opening.
        Assert.Equal(Phase.Opening, hit.Stage);

        // Clean dodge during Move 1 -> Head presses Move 2, no premature handoff.
        var dodge = new Rhythm();
        dodge.Step(1, Tick, Leap, 1, 0, false, false, false, false, false);
        var press2 = dodge.Step(90, Tick, 0, 0, 0, false, false, false, false, false);
        Assert.Equal(Phase.Press, dodge.Stage);
        Assert.False(press2.HoldHead);
        Assert.True(press2.AfterLeap);
    }

    [Fact]
    public void LongBodyWaitTrimsOpeningAndPhase2BShortensNormalOpening()
    {
        // Phase 2B normal opening is 0.30s (18 ticks at 60 Hz).
        var p2b = new Rhythm();
        p2b.Step(1, Tick, Leap, 1, Slam, false, false, false, false, true);
        p2b.Step(30, Tick, Swipe, 2, Slam, false, false, false, false, true);
        p2b.Step(31, Tick, 0, 0, 0, false, false, false, false, true);
        Assert.Equal(Phase.Opening, p2b.Stage);
        Assert.True(p2b.Step(48, Tick, 0, 0, 0, false, false, false, false, true).HoldHead);
        Assert.False(p2b.Step(49, Tick, 0, 0, 0, false, false, false, false, true).HoldHead);

        // Head sitting idle >= 0.60s (36 ticks at 60 Hz) during Finish trims Opening to 0.20s (12 ticks).
        var longWait = new Rhythm();
        longWait.Step(1, Tick, Leap, 1, Slam, false, false, false, false, false);
        longWait.Step(10, Tick, Swipe, 2, Slam, false, false, false, false, false);
        for (int f = 11; f <= 46; f++)
            longWait.Step(f, Tick, 0, 0, Slam, false, false, false, false, false);
        longWait.Step(47, Tick, 0, 0, 0, false, false, false, false, false);
        Assert.Equal(Phase.Opening, longWait.Stage);
        Assert.True(longWait.Step(58, Tick, 0, 0, 0, false, false, false, false, false).HoldHead);
        Assert.False(longWait.Step(59, Tick, 0, 0, 0, false, false, false, false, false).HoldHead);
    }

    [Fact]
    public void ReactionDuringOpeningResetsToFinishUntilCleared()
    {
        var r = new Rhythm();
        r.Step(1, Tick, Leap, 1, 0, false, false, false, false, false);
        r.Step(20, Tick, Swipe, 2, 0, false, false, false, false, false);
        r.Step(21, Tick, 0, 0, 0, false, false, false, false, false);
        Assert.Equal(Phase.Opening, r.Stage);
        var held = r.Step(30, Tick, 0, 0, 0, false, true, false, false, false);
        Assert.Equal(Phase.Finish, r.Stage);
        Assert.True(held.HoldHead && held.HoldBody);
        r.Step(60, Tick, 0, 0, 0, false, false, false, false, false);
        Assert.Equal(Phase.Opening, r.Stage);
        // Ordinary stagger (no parry) preserves full 0.45s Opening (27 ticks at 60 Hz), not 0.35s parry grace.
        Assert.True(r.Step(86, Tick, 0, 0, 0, false, false, false, false, false).HoldHead);
        Assert.False(r.Step(87, Tick, 0, 0, 0, false, false, false, false, false).HoldHead);
    }

    [Fact]
    public void StaleRelayFromPreviousRoundDoesNotTriggerMove1OrMove2Handoff()
    {
        var r = new Rhythm();
        // Stale relay seq=3 from previous round sits unconsumed before Move 1 launches.
        r.Step(1, Tick, Leap, 1, 0, true, false, false, true, false, relaySeq: 3);
        // Move 1 misses (seq stays 3): Body releases at 0.25s (frame 16, check at 20) and no handoff fires.
        Assert.False(r.Step(20, Tick, Leap, 1, 0, true, false, false, true, false, relaySeq: 3).HoldBody);
        r.Step(90, Tick, 0, 0, 0, true, false, false, true, false, relaySeq: 3);
        Assert.Equal(Phase.Press, r.Stage);
        // Move 2 also misses (seq stays 3): enters Finish without triggering Handoff.
        r.Step(110, Tick, Swipe, 2, 0, true, false, false, true, false, relaySeq: 3);
        Assert.NotEqual(Phase.Handoff, r.Stage);

        // Fresh relay seq=4 arriving mid-Move 1 DOES hold Body past 0.25s up to 1.10s (check at 50) and triggers Handoff.
        var fresh = new Rhythm();
        fresh.Step(1, Tick, Leap, 1, 0, true, false, false, true, false, relaySeq: 3);
        Assert.True(fresh.Step(50, Tick, Leap, 1, 0, true, false, false, true, false, relaySeq: 4).HoldBody);
        fresh.Step(90, Tick, 0, 0, 0, true, false, false, true, false, relaySeq: 4);
        Assert.Equal(Phase.Handoff, fresh.Stage);

        // Direct Move 1 -> Move 2 transition re-baselines RelayEventSeq to Move 2 start.
        var chain = new Rhythm();
        chain.Step(1, Tick, Leap, 1, 0, true, false, false, true, false, relaySeq: 3);
        chain.Step(30, Tick, Leap, 1, 0, true, false, false, true, false, relaySeq: 4);
        // Move 2 starts immediately with seq=4 still unconsumed: must NOT handoff before Move 2 connects.
        chain.Step(40, Tick, Swipe, 2, 0, true, false, false, true, false, relaySeq: 4);
        Assert.Equal(Phase.Finish, chain.Stage);
        // Move 2 itself lands seq=5: NOW triggers Handoff.
        chain.Step(55, Tick, Swipe, 2, 0, true, false, false, true, false, relaySeq: 5);
        Assert.Equal(Phase.Handoff, chain.Stage);
    }

    [Fact]
    public void OnlyAFallbackAfterALeapChangesAtVolleyRange()
    {
        var r = new Rhythm();
        r.Step(1, Tick, Leap, 1, 0, false);
        var follow = r.Step(100, Tick, 0, 0, 0, false);
        Assert.Equal(Swipe, follow.FollowUp(Leap, 8 * One));
        Assert.Equal(Leap, follow.FollowUp(Leap, 4 * One));
        Assert.Equal(Leap, follow.FollowUp(Leap, 16 * One));
        Assert.Equal(0, follow.FollowUp(0, 8 * One));
        Assert.Equal(Leap, default(Gates).FollowUp(Leap, 8 * One));
        var rest = r.Step(130, Tick, Leap, 2, 0, false);
        Assert.Equal(0, rest.FollowUp(Leap, 8 * One));
        Assert.Equal(132, rest.HeadGate(130, 0));
        Assert.Equal(200, rest.HeadGate(130, 200));
        Assert.Equal(0, default(Gates).HeadGate(130, 0));
    }

    [Fact]
    public void RestSkipsQueuedSpikeButPreservesCommittedEffectsAndParryTimer()
    {
        var combo = new ComboPolicy.DuoState();
        combo.Step(1, Slam, 1, false, false, One, true, 100);
        Assert.True(combo.IsArmedOrActive);
        combo.Rest(Slam, 1, false);
        Assert.False(combo.IsArmedOrActive);
        combo.Step(37, Slam, 1, false, false, One, true, 100);
        Assert.False(combo.IsArmedOrActive);
        combo.Step(38, ComboPolicy.BodyLeap, 2, false, false, One, true, 100);
        combo.Step(68, ComboPolicy.BodyLeap, 2, false, false, One, true, 100);
        combo.Rest(Slam, 3, true);
        Assert.True(combo.BonusRing);
        combo.Rest(Slam, 3, false);
        Assert.False(combo.IsArmedOrActive);
        Assert.Equal(68, combo.LastComboFrame);
        combo.CancelByParry(100);
        combo.Rest(Slam, 4, false);
        Assert.Equal(400, combo.CancelledUntil);
    }

    [Fact]
    public void RepeatedMidrangeFallbacksLeaveAnOpeningEvenUnderContinuousHitCues()
    {
        // Exercise the fallback path for 90 seconds with both actors
        // constantly requesting attacks. Durations are simulation fixtures.
        var head = State.Create(1, 2);
        var senses = new BlindPolicy.Memory();
        int headEnd = 0, bodyEnd = 0, cast = 0, windows = 0, began = 0, burst = 0;
        long clip = 0;
        for (int f = 1; f <= 90 * 60; f++)
        {
            long now = f * Tick;
            if (f >= headEnd) clip = 0;
            long body = f < bodyEnd ? ComboPolicy.BodyLeap : 0;
            senses.Hit(now, 7 * One, true, 3, new BlindPolicy.Point(10 * One, 0, 0));
            var gates = head.Rhythm.Step(f, Tick, clip, cast, body, senses.Known(now) != BlindPolicy.Signal.None);
            if (head.Rhythm.Stage == Phase.Opening)
            {
                if (began == 0) began = f;
                Assert.True(gates.HoldHead && gates.HoldBody);
                Assert.Equal(0, body);
                Assert.Equal(0, clip);
            }
            else if (began != 0)
            {
                // 0.20s (12f) when a fighter waited in Finish; 0.45s (27f) otherwise.
                Assert.Contains(f - began, new[] { 12, 27 });
                Assert.InRange(burst, 1, 3);
                burst = began = 0;
                windows++;
            }
            if (senses.Ready(now, body == 0) && !gates.HoldBody)
            {
                senses.Launched(now, true, ComboPolicy.BodyLeap);
                bodyEnd = f + 165;
            }
            var move = gates.FollowUp(head.Chase.Step(now, 0, clip, gates.HoldHead,
                gates.HeadGate(f, 0) <= f, 8 * One), 8 * One);
            if (move == 0) continue;
            burst++;
            if (burst == 1)
                Assert.Equal(Leap, move);
            else if (head.Rhythm.Stage == Phase.Press)
                Assert.Equal(Swipe, move);
            else
                Assert.Equal(Leap, move); // FinishHeadRelease unfreezes Head during long BodyLeap.
            clip = move;
            cast++;
            headEnd = f + (move == Leap ? 114 : 90);
        }
        Assert.InRange(windows, 12, 45);
    }

    [Fact]
    public void BodyPainReflexBreaksHoldInReadyAndPressButNeverDuringOpeningOrStagger()
    {
        var r = new Rhythm();
        // Press Move 1 solo lead would hold Body, but bodyHurt releases immediately.
        var hurtPress = r.Step(1, Tick, Leap, 1, 0, true, false, false, false, false, relaySeq: 0, bodyHurt: true);
        Assert.False(hurtPress.HoldBody);
        Assert.False(hurtPress.HoldHead);
        Assert.False(hurtPress.BlockCombo);

        // During Opening, earned punish window stays locked even if Body takes hits.
        r.Step(10, Tick, Swipe, 2, 0, false, false, false, false, false, relaySeq: 0, bodyHurt: false);
        var open = r.Step(11, Tick, 0, 0, 0, false, false, false, false, false, relaySeq: 0, bodyHurt: true);
        Assert.Equal(Phase.Opening, r.Stage);
        Assert.True(open.HoldBody && open.HoldHead && open.BlockCombo);

        // Once Opening ends into Ready (11 + 27 = 38), pain reflex immediately lets Body retaliate without solo lead wait.
        var ready = r.Step(38, Tick, 0, 0, 0, false, false, false, false, false, relaySeq: 0, bodyHurt: true);
        Assert.Equal(Phase.Ready, r.Stage);
        Assert.False(ready.HoldBody);

        // During body stagger reaction, HoldBody stays true even when bodyHurt is set.
        var stagger = r.Step(44, Tick, Leap, 3, EncounterPolicy.BodyStagger, true, false, true, false, false, relaySeq: 0, bodyHurt: true);
        Assert.True(stagger.HoldBody && stagger.BlockCombo);

        // In Finish while Head swings, bodyHurt immediately breaks HoldBody (never during Parry or Body stagger).
        var fin = new Rhythm();
        fin.Step(1, Tick, Leap, 1, 0, false, false, false, false, false);
        fin.Step(10, Tick, Swipe, 2, 0, false, false, false, false, false);
        Assert.Equal(Phase.Finish, fin.Stage);
        Assert.True(fin.Step(11, Tick, Swipe, 2, 0, false, false, false, false, false, relaySeq: 0, bodyHurt: false).HoldBody);
        var finHurt = fin.Step(12, Tick, Swipe, 2, 0, false, false, false, false, false, relaySeq: 0, bodyHurt: true);
        Assert.False(finHurt.HoldBody);
        Assert.True(finHurt.HoldHead);
        Assert.False(finHurt.BlockCombo);

        // Stagger still holds Body even inside Finish with bodyHurt.
        Assert.True(fin.Step(13, Tick, Swipe, 2, EncounterPolicy.BodyStagger, false, false, true, false, false, relaySeq: 0, bodyHurt: true).HoldBody);

        // ParryOpening keeps Body held during Finish even with bodyHurt.
        fin.Parried();
        Assert.True(fin.Step(14, Tick, Swipe, 2, 0, false, false, false, false, false, relaySeq: 0, bodyHurt: true).HoldBody);
    }

    [Fact]
    public void FinishReleasesHeadAfterIdleLimitDuringLongBodyMove()
    {
        var r = new Rhythm();
        r.Step(1, Tick, Leap, 1, Slam, false, false, false, false, false);
        r.Step(10, Tick, Swipe, 2, Slam, false, false, false, false, false);
        Assert.Equal(Phase.Finish, r.Stage);
        // 0.90s = 54 ticks at 60 Hz; stays held through frame 63, releases at 64.
        for (int f = 11; f < 64; f++)
            Assert.True(r.Step(f, Tick, 0, 0, Slam, false, false, false, false, false).HoldHead);
        var released = r.Step(64, Tick, 0, 0, Slam, false, false, false, false, false);
        Assert.False(released.HoldHead);
        Assert.False(released.BlockCombo);
        // 9-second stuck-action watchdog still fires at frame 10 + 540 = 550.
        var watchdog = r.Step(550, Tick, 0, 0, Slam, false, false, false, false, false);
        Assert.Equal(Phase.Ready, r.Stage);
        Assert.False(watchdog.HoldHead || watchdog.HoldBody);
    }

    [Fact]
    public void BodyWaitInFinishTrimsOpeningAndDoesNotBleedIntoHeadCounter()
    {
        // Body waits 0.50s (30 ticks) while Head swings in Finish -> trims Opening to 0.20s (12 ticks).
        var bodyWait = new Rhythm();
        bodyWait.Step(1, Tick, Leap, 1, 0, false, false, false, false, false);
        bodyWait.Step(10, Tick, Swipe, 2, 0, false, false, false, false, false);
        Assert.Equal(Phase.Finish, bodyWait.Stage);
        for (int f = 11; f <= 40; f++)
            bodyWait.Step(f, Tick, Swipe, 2, 0, false, false, false, false, false);
        bodyWait.Step(41, Tick, 0, 0, 0, false, false, false, false, false);
        Assert.Equal(Phase.Opening, bodyWait.Stage);
        Assert.True(bodyWait.Step(52, Tick, 0, 0, 0, false, false, false, false, false).HoldHead);
        Assert.False(bodyWait.Step(53, Tick, 0, 0, 0, false, false, false, false, false).HoldHead);

        // Switching from Body waiting (bit 7 set) to Head waiting resets counter cleanly so
        // Head does NOT inherit Body's 50 ticks and trigger FinishHeadRelease prematurely.
        var switchTest = new Rhythm();
        switchTest.Step(1, Tick, Leap, 1, 0, false, false, false, false, false);
        switchTest.Step(10, Tick, Swipe, 2, 0, false, false, false, false, false);
        for (int f = 11; f <= 60; f++)
            switchTest.Step(f, Tick, Swipe, 2, 0, false, false, false, false, false);
        // Now Head stops and Body starts Slam: Head counter starts from 1, stays held through 53 ticks (61..113).
        for (int f = 61; f < 114; f++)
            Assert.True(switchTest.Step(f, Tick, 0, 0, Slam, false, false, false, false, false).HoldHead);
        Assert.False(switchTest.Step(114, Tick, 0, 0, Slam, false, false, false, false, false).HoldHead);
    }

    [Fact]
    public void UnspentMove1RelayTriggersHandoffAsSoonAsOverlappingBodyMoveFinishes()
    {
        var r = new Rhythm();
        // Move 1 starts at relaySeq=3 with Body idle.
        r.Step(1, Tick, Leap, 1, 0, true, false, false, false, false, relaySeq: 3);
        // Body starts overlapping swing before Head lands fresh relaySeq=4.
        r.Step(30, Tick, Leap, 1, Slam, true, false, false, true, false, relaySeq: 4);
        // Head finishes Move 1 while Body is still busy -> enters Finish while keeping CanHandoff + seq=3.
        r.Step(60, Tick, 0, 0, Slam, true, false, false, true, false, relaySeq: 4);
        Assert.Equal(Phase.Finish, r.Stage);
        // Body stays busy for 15 more frames; stays in Finish.
        for (int f = 61; f <= 75; f++)
            Assert.Equal(Phase.Finish, r.Step(f, Tick, 0, 0, Slam, true, false, false, true, false, relaySeq: 4).HoldHead ? r.Stage : Phase.Ready);
        // As soon as Body finishes with the unspent fresh Relay still active, Handoff fires immediately.
        var handoff = r.Step(76, Tick, 0, 0, 0, true, false, false, true, false, relaySeq: 4);
        Assert.Equal(Phase.Handoff, r.Stage);
        Assert.True(handoff.HoldHead);
        Assert.False(handoff.HoldBody);
        // After Handoff ends into Finish (busy then free again), it must NOT trigger a second Handoff.
        r.Step(80, Tick, 0, 0, Slam, true, false, false, true, false, relaySeq: 4);
        Assert.Equal(Phase.Finish, r.Stage);
        r.Step(95, Tick, 0, 0, 0, true, false, false, true, false, relaySeq: 4);
        Assert.Equal(Phase.Opening, r.Stage);
    }

    [Fact]
    public unsafe void RhythmStaysInsideHeadStorageAndIsIndependentOfChaseAndCombo()
    {
        Assert.Equal(128, sizeof(State));
        Assert.Equal(128, Marshal.SizeOf<State>());
        Assert.True(sizeof(Rhythm) <= 12);
        Assert.True(sizeof(BlindPolicy.HeadChase) <= 8);
        var head = State.Create(1, 2);
        head.Duo.BodyCast = 42;
        head.Chase.Step(1, 0, 0, false, true, 8 * One);
        head.Rhythm.Step(1, Tick, Leap, 1, 0, false);
        Assert.Equal(42, head.Duo.BodyCast);
        Assert.Equal(Leap, head.Chase.Step(One, 0, 0, false, true, 8 * One));
        Assert.Equal(Phase.Press, head.Rhythm.Stage);
    }
}
