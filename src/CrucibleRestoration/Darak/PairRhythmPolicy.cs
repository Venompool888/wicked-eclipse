using System;
using static DarakDualBoss.MovesPolicy;
using static DarakDualBoss.UnboundPolicy;

namespace DarakDualBoss;

// The upper half owns the clock. Only committed actions, never AI requests,
// count toward the burst. The body keeps its own blind memory throughout.
internal static class PairRhythmPolicy
{
    internal enum Phase : byte { Ready, Press, Handoff, Finish, Opening }

    internal readonly record struct Gates(bool HoldHead, bool HoldBody, bool AfterLeap, bool BlockCombo = false)
    {
        // Renew for one simulation step. A dead partner cannot leave a long lock.
        internal int HeadGate(int frame, int allowed) =>
            HoldHead ? Math.Max(allowed, (int)Math.Min(int.MaxValue, frame + 2L)) : allowed;

        // Native reactions and duo combos still choose their own actions.
        internal long FollowUp(long fallback, long distance) =>
            HoldHead ? 0 : AfterLeap && fallback == Leap && distance >= VolleyRange && distance <= 14 * One
                ? Swipe : fallback;
    }

    // Twelve bytes between Duo and Chase in the rollback frame.
    internal struct Rhythm
    {
        private const byte FlagFirstLeap = 1 << 0;
        private const byte FlagParried = 1 << 1;
        private const byte FlagCanHandoff = 1 << 2;
        private const byte FlagHeadLongWait = 1 << 3;
        private const byte FlagParryOpening = 1 << 4;
        private const byte FlagFreshInPress = 1 << 5;
        private const byte FlagMove1Done = 1 << 6;
        private const byte FlagTrackRelaySeq = 1 << 7;

        private const long SoloLeadDuration = One / 4;           // 0.25s staggered lead (down from 0.70s)
        private const long Move1HandoffHoldCap = 11 * One / 10;  // 1.10s cap for early Move 1 handoff (down from 2.05s)
        private const long HandoffWindow = 11 * One / 20;        // 0.55s handoff window (down from 0.80s)
        private const long ParryGraceDuration = 7 * One / 20;    // 0.35s post-parry grace (down from 0.45s)
        private const long NormalOpening = 9 * One / 20;         // 0.45s shared breather (down from 1.05s)
        private const long Phase2BOpening = 3 * One / 10;        // 0.30s Phase 2B breather (down from 0.85s)
        private const long TrimmedOpening = One / 5;             // 0.20s trimmed breather (down from 0.50s)
        private const long HeadIdleWaitLimit = 3 * One / 5;      // 0.60s Head wait in Finish trims Opening
        private const long BodyIdleWaitLimit = One / 2;          // 0.50s Body wait in Finish trims Opening
        private const long FinishHeadRelease = 9 * One / 10;     // 0.90s max Head wait during long Body move (down from 1.80s)

        private int _since, _firstCast;
        internal Phase Stage { get; private set; }
        private byte _flags;
        private byte _headIdleFrames;
        private byte _pressRelaySeq;

        internal void Parried() => _flags |= FlagParried;

        internal Gates Step(int frame, long delta, long head, int cast, long body, bool clue) =>
            StepCore(frame, delta, head, cast, body, clue, headReacting: false, bodyReacting: false,
                freshClue: clue, phase2B: false, trackSeq: false, relaySeq: 0, bodyHurt: false);

        internal Gates Step(int frame, long delta, long head, int cast, long body, bool clue,
            bool headReacting, bool bodyReacting, bool freshClue, bool phase2B) =>
            StepCore(frame, delta, head, cast, body, clue, headReacting, bodyReacting,
                freshClue, phase2B, trackSeq: false, relaySeq: 0, bodyHurt: false);

        internal Gates Step(int frame, long delta, long head, int cast, long body, bool clue,
            bool headReacting, bool bodyReacting, bool freshClue, bool phase2B, byte relaySeq, bool bodyHurt = false) =>
            StepCore(frame, delta, head, cast, body, clue, headReacting, bodyReacting,
                freshClue, phase2B, trackSeq: true, relaySeq: relaySeq, bodyHurt: bodyHurt);

        private Gates StepCore(int frame, long delta, long head, int cast, long body, bool clue,
            bool headReacting, bool bodyReacting, bool freshClue, bool phase2B, bool trackSeq, byte relaySeq, bool bodyHurt)
        {
            if (delta <= 0 || frame < _since) { this = default; return default; }
            bool swinging = head is Leap or Swipe;
            bool busy = TempoPolicy.Attacking(body);
            bool reacting = headReacting || bodyReacting;
            bool hasClue = clue || freshClue;
            if ((_flags & FlagParried) != 0)
            {
                _flags &= unchecked((byte)~FlagParried);
                Enter(Phase.Finish, frame);
                _flags |= FlagParryOpening;
            }

            if (Stage == Phase.Opening)
            {
                // Never enter or tick Opening during hit reactions/staggers.
                // Only preserve ParryOpening when an actual parry triggered it.
                if (reacting)
                {
                    bool wasParry = (_flags & FlagParryOpening) != 0;
                    Enter(Phase.Finish, frame);
                    if (wasParry) _flags |= FlagParryOpening;
                }
                // A follow-up already queued by the native combo can still start.
                else if (swinging || busy) Enter(Phase.Finish, frame);
                else
                {
                    long duration = (_flags & FlagParryOpening) != 0 ? ParryGraceDuration
                        : (_flags & FlagHeadLongWait) != 0 ? TrimmedOpening
                        : phase2B ? Phase2BOpening
                        : NormalOpening;
                    if (Elapsed(frame, delta) < duration) return new(true, true, false, BlockCombo: true);
                    Enter(Phase.Ready, frame);
                }
            }
            if (Stage == Phase.Ready)
            {
                bool holdBody = reacting || (!bodyHurt && _since != 0 && Elapsed(frame, delta) < SoloLeadDuration);
                if (!swinging)
                    return new(false, holdBody, false, BlockCombo: reacting);
                Enter(Phase.Press, frame);
                _firstCast = cast;
                if (head == Leap) _flags |= FlagFirstLeap;
                if (trackSeq)
                {
                    // Anchor to the RelayEventSeq at Move 1 start so stale clues from
                    // previous rounds never trigger a false Move 1/Move 2 handoff.
                    _flags |= FlagTrackRelaySeq;
                    _pressRelaySeq = relaySeq;
                }
                else if (freshClue) _flags |= FlagFreshInPress;
            }
            if (Stage == Phase.Press)
            {
                bool freshThisPress = (_flags & FlagTrackRelaySeq) != 0
                    ? freshClue && relaySeq != _pressRelaySeq
                    : freshClue;
                if (freshThisPress) _flags |= FlagFreshInPress;
                bool firstLeap = (_flags & FlagFirstLeap) != 0;
                bool second = swinging && (cast != _firstCast || (head == Leap) != firstLeap);
                if (!swinging && !second) _flags |= FlagMove1Done;
                long elapsed = Elapsed(frame, delta);

                // Spotlight handoff when Head lands a fresh direct hit during Move 1 and finishes it.
                if (!second && (_flags & FlagMove1Done) != 0 && (_flags & FlagFreshInPress) != 0)
                {
                    if (!busy && !reacting && hasClue) Enter(Phase.Handoff, frame);
                    else
                    {
                        bool keepSeq = (_flags & FlagTrackRelaySeq) != 0;
                        byte seq = _pressRelaySeq;
                        Enter(Phase.Finish, frame);
                        if (keepSeq && !reacting)
                        {
                            _flags |= FlagTrackRelaySeq | FlagCanHandoff;
                            _pressRelaySeq = seq;
                        }
                    }
                }
                else if (!second && (_flags & FlagMove1Done) != 0 && reacting)
                {
                    // Enter Finish immediately only on reactions/staggers. When Body is simply
                    // mid-attack, keep Head free so it can follow up with Move 2 or a Duo Combo.
                    Enter(Phase.Finish, frame);
                }
                else if (!second && elapsed < 6 * One)
                {
                    bool holdBody = reacting || (!bodyHurt && (elapsed < SoloLeadDuration ||
                        ((_flags & FlagMove1Done) == 0 && (_flags & FlagFreshInPress) != 0 && elapsed < Move1HandoffHoldCap)));
                    return new(false, holdBody, firstLeap, BlockCombo: reacting);
                }
                else
                {
                    // A move already in progress counts as the handoff. Otherwise
                    // anchor to the current RelayEventSeq so Move 2 only earns a
                    // handoff from a fresh hit scored by Move 2 itself.
                    bool keepSeq = (_flags & FlagTrackRelaySeq) != 0;
                    Enter(Phase.Finish, frame);
                    if (keepSeq)
                    {
                        _flags |= FlagTrackRelaySeq;
                        _pressRelaySeq = relaySeq;
                        if (!reacting && (_flags & FlagParryOpening) == 0) _flags |= FlagCanHandoff;
                    }
                    else if (!busy && !reacting && (_flags & FlagParryOpening) == 0)
                    {
                        _flags |= FlagCanHandoff;
                    }
                }
            }
            if (Stage == Phase.Finish)
            {
                if ((_flags & FlagCanHandoff) != 0)
                {
                    bool track = (_flags & FlagTrackRelaySeq) != 0;
                    bool freshThisBurst = track
                        ? freshClue && relaySeq != _pressRelaySeq
                        : freshClue;
                    if (reacting || (_flags & FlagParryOpening) != 0 || (!track && busy))
                        _flags &= unchecked((byte)~FlagCanHandoff);
                    else if (!busy && freshThisBurst)
                        Enter(Phase.Handoff, frame);
                }
                if (Stage == Phase.Finish)
                {
                    if (!swinging && !headReacting && busy)
                    {
                        if ((_headIdleFrames & 0x80) != 0) _headIdleFrames = 0;
                        int count = Math.Min(127, (_headIdleFrames & 0x7F) + 1);
                        _headIdleFrames = (byte)count;
                        long idleTime = (long)count * delta + delta / 2;
                        if (idleTime >= HeadIdleWaitLimit)
                            _flags |= FlagHeadLongWait;
                        // Release Head if it has already waited long enough during a long Body move,
                        // while still allowing the 9-second stuck-action watchdog to reset Finish.
                        if (!bodyReacting && (_flags & FlagParryOpening) == 0 &&
                            idleTime >= FinishHeadRelease && Elapsed(frame, delta) < 9 * One)
                            return new(false, true, false, BlockCombo: false);
                    }
                    else if (swinging && !bodyReacting && !busy)
                    {
                        if ((_headIdleFrames & 0x80) == 0) _headIdleFrames = 0x80;
                        int count = Math.Min(127, (_headIdleFrames & 0x7F) + 1);
                        _headIdleFrames = (byte)(0x80 | count);
                        long idleTime = (long)count * delta + delta / 2;
                        if (idleTime >= BodyIdleWaitLimit)
                            _flags |= FlagHeadLongWait;
                        // Immediate pain reflex when hero hits idle Body during Head's Finish swing.
                        if (bodyHurt && !headReacting && (_flags & FlagParryOpening) == 0 &&
                            Elapsed(frame, delta) < 9 * One)
                            return new(true, false, false, BlockCombo: false);
                    }
                    else if (swinging && busy)
                    {
                        _headIdleFrames = 0;
                        _flags &= unchecked((byte)~FlagHeadLongWait);
                    }
                }
            }
            if (Stage == Phase.Handoff)
            {
                if (!busy && !reacting && hasClue && Elapsed(frame, delta) < HandoffWindow)
                    return new(true, false, false, BlockCombo: false);
                Enter(Phase.Finish, frame);
            }
            if (!swinging && !busy && !reacting)
            {
                bool longWait = (_flags & FlagHeadLongWait) != 0;
                bool parryOpen = (_flags & FlagParryOpening) != 0;
                Enter(Phase.Opening, frame);
                if (longWait) _flags |= FlagHeadLongWait;
                if (parryOpen) _flags |= FlagParryOpening;
                return new(true, true, false, BlockCombo: true);
            }
            else if (Elapsed(frame, delta) >= 9 * One)
            {
                // A stuck native action must not indefinitely freeze its partner.
                this = default;
                return default;
            }
            return new(true, true, false, BlockCombo: reacting || (_flags & FlagParryOpening) != 0);
        }

        // Round to the nearest simulation tick, including at 30 and 120 Hz.
        private readonly long Elapsed(int frame, long delta) => (frame - (long)_since) * delta + delta / 2;

        private void Enter(Phase phase, int frame)
        {
            Stage = phase;
            _since = frame;
            _flags = 0;
            _headIdleFrames = 0;
            _pressRelaySeq = 0;
        }
    }
}
