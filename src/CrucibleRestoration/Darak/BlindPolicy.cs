using System;
using static DarakDualBoss.UnboundPolicy;
using static DarakDualBoss.ComboPolicy;

namespace DarakDualBoss;

// All time and space values are Q16 simulation units. The planner never
// receives a hero transform, target direction, velocity or live distance.
internal static class BlindPolicy
{
    internal const long Ground = 1189771447171337914L;
    internal const long FanSlam = 2989022521730199783L;
    internal const long PotShot = 740461826271644184L;
    internal const long Thrust = 4208534601512120577L;
    internal enum Signal : byte { None, Noise, Relay, Contact }
    internal readonly record struct Point(long X, long Y, long Z);
    internal readonly record struct Attack(long Clip, Point At, Signal Cue);

    internal static long Duration(float seconds) =>
        float.IsFinite(seconds) ? (long)Math.Round(Math.Clamp(seconds, 3f, 10f) * One) : 7 * One;

    // The upper half has no walk cycle. Its only gap closer is Leap.
    // Keep the ranged, anti-heal and reaction conditions on their native entries.
    internal static Move Pursuit(Move move)
    {
        bool leap = move.Clip == MovesPolicy.Leap;
        if (!leap && move.From > 0) return move;
        return move with
        {
            Weight = leap ? move.Weight * 2 : move.Weight,
            Cooldown = move.Cooldown * (leap ? .60m : .80m),
            Combo = move.Combo > 0 ? Math.Max(.65m, move.Combo) : 0
        };
    }

    internal static int PursuitWait(int original, long delta) =>
        delta > 0 ? Math.Min(original, (int)((3 * One / 20 + delta - 1) / delta)) : original;

    internal static bool Idle(long lower, long upper, bool blocked, bool exclusive) =>
        !blocked && !exclusive && lower is 0 or Ground && upper is 0 or Ground;

    internal static bool Audible(bool sprinting, bool rolling, long distanceSquared)
    {
        long range = sprinting ? 22 * One : rolling ? 12 * One : 0;
        return range > 0 && distanceSquared >= 0 && distanceSquared <= range * range;
    }

    internal static long HeadSpeed(long clip, long time, bool frenzy)
    {
        if (clip is not (MovesPolicy.Leap or MovesPolicy.Swipe)) return One;
        bool recovery = time >= (clip == MovesPolicy.Leap ? LeapImpactTime : SpitReleaseTime);
        return One * (recovery ? (frenzy ? 150 : 140) : (frenzy ? 130 : 120)) / 100;
    }

    internal static long Speed(bool frenzy, Signal cue) =>
        One * (frenzy ? (cue == Signal.None ? 108 : 112) : 100) / 100;

    // Split the wave to either side of the remembered point instead of
    // stacking three one-metre hitboxes on a single victim.
    internal static Point SpikePoint(Point target, Plane facing, int index)
    {
        int side = index == 2 ? -1 : index == 3 ? 1 : 0;
        return new(target.X + side * facing.Z * 5 / 2, target.Y, target.Z - side * facing.X * 5 / 2);
    }

    private static readonly Plane[] Directions =
    {
        new(0, One), new(46341, 46341), new(One, 0), new(46341, -46341),
        new(0, -One), new(-46341, -46341), new(-One, 0), new(-46341, 46341)
    };

    // Distance-tiered clue pools and blind search pool (no 6s MultiSlam while blind).
    private static readonly long[] MidCluePool =
        { BodyLeap, Thrust, SlamCombo, BodyLeap, Thrust, SlamCombo, MultiSlam };
    private static readonly long[] CloseCluePool =
        { PotShot, FanSlam, SlamCombo, Thrust, PotShot, FanSlam, SlamCombo, Thrust, MovesPolicy.Retreat };
    private static readonly long[] SearchPool =
        { MovesPolicy.Turns[0].Id, MovesPolicy.Turns[1].Id, MovesPolicy.Turns[2].Id, FanSlam, PotShot, SlamCombo };

    private static byte MoveCode(long clip)
    {
        if (clip == BodyLeap) return 1;
        if (clip == BurrowAoE) return 2;
        if (clip == MultiSlam) return 3;
        if (clip == SlamCombo) return 4;
        if (clip == Thrust) return 5;
        if (clip == PotShot) return 6;
        if (clip == FanSlam) return 7;
        if (clip == MovesPolicy.Retreat) return 8;
        if (clip == MovesPolicy.Turns[0].Id) return 9;
        if (clip == MovesPolicy.Turns[1].Id) return 10;
        if (clip == MovesPolicy.Turns[2].Id) return 11;
        return 0;
    }

    // OpenBeta baked forward motion ends at 13.76/13.83m for the body
    // leap/multi-slam and 6.30m for a head leap. Scale only the forward axis.
    internal static long Stride(long clip, long distance) => clip switch
    {
        BodyLeap or MultiSlam => Math.Clamp(distance / 14, 2 * One / 5, 11 * One / 10),
        MovesPolicy.Leap => Math.Clamp(distance * 10 / 63, 3 * One / 5, 3 * One / 2),
        _ => One
    };

    internal struct HeadChase
    {
        private const long HeadGround = 1834594309650242252L;
        private long _due;

        // Native AI sometimes idles two more seconds after its gate opens.
        // Give paired Head AI 0.38s to choose from its 9-move kit first;
        // keep solo enraged Head fast (0.30s).
        internal long Step(long now, long lower, long upper, bool reserved, bool allowed, long distance,
            bool paired = false, bool enraged = false)
        {
            if (reserved || lower is not (0 or HeadGround) || upper is not (0 or HeadGround) ||
                distance < 0 || distance > 60 * One)
            {
                _due = 0;
                return 0;
            }
            long delay = paired && !enraged ? 3 * One / 20
                : enraged ? 3 * One / 20
                : One / 3;
            if (_due == 0) _due = now + delay;
            if (!allowed || now < _due) return 0;
            _due = now + One / 4;
            return distance <= 7 * One / 2 ? MovesPolicy.Swipe : MovesPolicy.Leap;
        }
    }

    // Packed to exactly 96 bytes inside UnboundPolicy.State (offset 32..127).
    internal struct Memory
    {
        private const byte FlagRecover = 1 << 0;
        private const byte FlagWaking = 1 << 1;
        private const byte FlagBurrowing = 1 << 2;
        private const byte FlagFresh = 1 << 3;
        private const byte FlagContactDuringCast = 1 << 4;
        private const byte FlagClueLunge = 1 << 5;
        private const byte FlagRelaySound = 1 << 6;
        private const byte FlagExhausted = 1 << 7;
        private const byte WakeElapsed = 0x10;
        private const byte CounterRelayAlreadyBlocked = 0x40;
        private const byte CounterLastContact = 0x80;

        private const long WhiffExhaustionDelay = 7 * One / 20; // +0.35s
        private const long BlindDuration = 4 * One;
        private const int RelaySoundThrottleScaled = (int)((2 * One) >> 8); // 2.0s at 1/256s

        private Point _point;
        private long _at;
        private ulong _victim;
        private long _homeX, _homeZ, _nextAction, _blindUntil;
        private int _duration;
        private uint _random;
        internal int EnrageFrame;
        private int _burrowCast;
        private int _lastRelaySound;
        private Signal _cue;
        private byte _flags;
        private byte _counters; // bits 0..1: untilBurrow, 2..3: spike, 4: wake elapsed, 6: overlapping blind, 7: last contact
        private byte _lastMove; // bits 0..3: last move code (0..11), bits 4..7: unthrottled RelayEventSeq (0..15)

        private readonly int UntilBurrow => _counters & 0x03;
        private void SetUntilBurrow(int v) => _counters = (byte)((_counters & ~0x03) | (Math.Clamp(v, 0, 3) & 0x03));
        private readonly int SpikeCount => (_counters >> 2) & 0x03;
        private void SetSpikeCount(int v) => _counters = (byte)((_counters & ~0x0C) | ((Math.Clamp(v, 0, 3) & 0x03) << 2));
        private readonly byte LastMove => (byte)(_lastMove & 0x0F);
        private void SetLastMove(byte code) => _lastMove = (byte)((_lastMove & 0xF0) | (code & 0x0F));
        internal readonly byte RelayEventSeq => (byte)(_lastMove >> 4);
        private void ShiftRelayEventSeq(int delta) => _lastMove = (byte)((_lastMove & 0x0F) | ((((_lastMove >> 4) + delta) & 0x0F) << 4));
        private readonly bool Recover => (_flags & FlagRecover) != 0;
        private readonly bool Waking => (_flags & FlagWaking) != 0;
        private readonly bool Burrowing => (_flags & FlagBurrowing) != 0;
        private readonly bool Fresh => (_flags & FlagFresh) != 0;
        private readonly bool Exhausted => (_flags & FlagExhausted) != 0;

        internal readonly bool Frenzy => EnrageFrame > 0;
        internal readonly bool IsBlinded(long now) => now < _blindUntil;
        internal readonly bool HasFreshClue(long now) => Fresh && Known(now) != Signal.None;
        internal readonly bool IsExhausted(long now) => Exhausted && now < _nextAction;
        internal readonly bool IsWaking(long now) => Waking && now < _nextAction;
        internal readonly long SpawnTime => Waking ? _nextAction - EncounterPolicy.ThrowDuration : -1;
        // Once the body can act, its timer is reused for combat. A late head
        // needs only the fact that the minimum duration has already elapsed.
        internal readonly long LaunchBound(long now) => Waking ? SpawnTime :
            (_counters & WakeElapsed) != 0 && now >= EncounterPolicy.ThrowDuration
                ? now - EncounterPolicy.ThrowDuration : -1;
        internal readonly long NextActionDelay(long now) => _nextAction > now ? _nextAction - now : 0;
        internal readonly long BlindRemaining(long now) => _blindUntil > now ? _blindUntil - now : 0;

        internal void Spawn(long now)
        {
            _counters &= unchecked((byte)~WakeElapsed);
            _flags |= FlagWaking;
            _nextAction = now + EncounterPolicy.ThrowDuration;
        }

        internal void FinishWake()
        {
            _flags &= unchecked((byte)~FlagWaking);
            _counters |= WakeElapsed;
            _nextAction = 0;
        }

        internal void LoseHead(int frame)
        {
            if (Frenzy) return;
            EnrageFrame = Math.Max(1, frame);
            if (_cue == Signal.Relay)
            {
                _cue = Signal.None;
                _duration = 0;
            }
            if (_cue == Signal.Contact) _flags |= FlagFresh;
            else _flags &= unchecked((byte)~FlagFresh);
        }

        // On the parry tick a different hero can actually take damage too.
        // Record that sample in either order, without granting a relay cue.
        internal readonly bool CanSampleRelay(long now) =>
            !Frenzy && (!IsBlinded(now) || (BlindRemaining(now) == BlindDuration &&
                (_counters & CounterRelayAlreadyBlocked) == 0));

        internal void BlindOut(long now)
        {
            // Refreshing a blind that already blocked relays at tick start
            // cannot reopen that tick. A repeated callback on the same tick
            // must preserve the original decision.
            if (!IsBlinded(now)) _counters &= unchecked((byte)~CounterRelayAlreadyBlocked);
            else if (BlindRemaining(now) < BlindDuration) _counters |= CounterRelayAlreadyBlocked;
            _blindUntil = now > long.MaxValue - BlindDuration ? long.MaxValue : now + BlindDuration;
            // Direct contact sensed by the body still works while blinded.
            if (_at == now && _cue == Signal.Contact) return;
            if (_at == now && _cue == Signal.Relay)
            {
                if (_duration > 0) ShiftRelayEventSeq(-1);
            }
            else _cue = Signal.None;
            _duration = 0;
            _flags &= unchecked((byte)~FlagFresh);
        }

        internal bool AllowRelaySound(long now)
        {
            int scaled = ScaleTime(now);
            if ((_flags & FlagRelaySound) != 0 && scaled >= _lastRelaySound &&
                scaled - _lastRelaySound < RelaySoundThrottleScaled)
                return false;
            _flags |= FlagRelaySound;
            _lastRelaySound = scaled;
            return true;
        }

        private static int ScaleTime(long raw) => (int)Math.Clamp(raw >> 8, 0, int.MaxValue);

        internal readonly Signal Known(long now) =>
            _duration > 0 && now >= _at && now - _at < _duration ? _cue : Signal.None;

        // A fresh wound outranks noise, but a later sprint can give away a
        // new position. Enforce cooldown against _at even after Launched() consumes _cue.
        internal readonly bool Listening(long now)
        {
            if (!Frenzy) return false;
            if (_victim == 0) return true;
            long cooldown = (_counters & CounterLastContact) != 0 ? 5 * One / 2 : 2 * One;
            return now < _at || now - _at >= cooldown;
        }

        internal bool Hear(long now, ulong hero, Point point)
        {
            if (hero == 0 || !Listening(now)) return false;
            // Burrow occupies ~6.3s. Queue one cue through recovery, with a
            // hard expiry even if the body is interrupted or stays staggered.
            Remember(now, (Recover ? 7 : 3) * One, Signal.Noise, hero, point);
            return true;
        }

        internal bool Hit(long now, long duration, bool relay, ulong hero, Point point, bool hurt = false)
        {
            if (hero == 0 || duration <= 0 || (relay && !CanSampleRelay(now))) return false;
            Signal cue = relay ? Signal.Relay : Signal.Contact;
            // A successful lunge still connected if a simultaneous hurt cue
            // from a lower entity wins the memory slot.
            if (!relay && !hurt && (_flags & FlagClueLunge) != 0) _flags |= FlagContactDuringCast;
            // A simultaneous AoE must give the same answer in either roster order.
            if (now == _at && (_cue > cue || (_cue == cue &&
                (_victim < hero || (_victim == hero && !Earlier(point, _point)))))) return false;
            if (relay && IsBlinded(now))
            {
                // Same result as recording the damage just before BlindOut:
                // preserve only the last area, never a usable clue or a combo.
                Remember(now, 0, cue, hero, point);
                _flags &= unchecked((byte)~FlagFresh);
                return false;
            }
            // Roster-order invariance for RelayEventSeq on simultaneous hits:
            // bump at most once per tick for Relay, and revert if Contact supersedes on the same tick.
            if (relay)
            {
                if (now != _at || _cue != Signal.Relay) ShiftRelayEventSeq(1);
            }
            else if (now == _at && _cue == Signal.Relay && _duration > 0)
            {
                ShiftRelayEventSeq(-1);
            }
            Remember(now, duration, cue, hero, point);
            return true;
        }

        // One character can hit and be hit on different sides of knockback
        // in one tick. Resolve the tie on raw Q16 coordinates, without floats.
        private static bool Earlier(Point a, Point b) =>
            a.X != b.X ? a.X < b.X : a.Y != b.Y ? a.Y < b.Y : a.Z < b.Z;

        private void Remember(long now, long duration, Signal cue, ulong hero, Point point)
        {
            _at = now;
            _duration = (int)Math.Min(duration, int.MaxValue);
            _point = point;
            _homeX = point.X;
            _homeZ = point.Z;
            _cue = cue;
            _victim = hero;
            _flags |= FlagFresh;
            if (cue == Signal.Contact) _counters |= CounterLastContact;
            else _counters &= unchecked((byte)~CounterLastContact);
            if (!Recover && !Waking && !Exhausted) _nextAction = now;
        }

        internal bool Ready(long now, bool idle)
        {
            if (!idle) return false;
            if (Waking && now >= _nextAction) FinishWake();
            if (Exhausted && now >= _nextAction) _flags &= unchecked((byte)~FlagExhausted);
            if (Recover)
            {
                _flags &= unchecked((byte)~FlagRecover);
                bool whiffed = (_flags & FlagClueLunge) != 0 && (_flags & FlagContactDuringCast) == 0;
                _flags &= unchecked((byte)~(FlagClueLunge | FlagContactDuringCast));
                long baseDelay = Frenzy ? One / 8 : Known(now) == Signal.None ? One / 4 : One / 6;
                if (whiffed) _flags |= FlagExhausted;
                _nextAction = now + baseDelay + (whiffed ? WhiffExhaustionDelay : 0);
            }
            return now >= _nextAction;
        }

        internal void Launched(long now, bool started, long clip = 0, int cast = 0)
        {
            if (started) _flags |= FlagRecover;
            else _flags &= unchecked((byte)~FlagRecover);
            _nextAction = now + One / 5; // bound retries if the native request was refused
            if (!started) return;
            bool wasClue = Known(now) != Signal.None;
            _flags &= unchecked((byte)~FlagFresh);
            // Consume clue on attack launch while preserving _homeX/_homeZ for blind search.
            if (wasClue || _cue != Signal.None)
            {
                _cue = Signal.None;
                _duration = 0;
            }
            bool isLunge = clip is BodyLeap or MultiSlam or Thrust or SlamCombo;
            if (wasClue && isLunge)
            {
                _flags |= FlagClueLunge;
                _flags &= unchecked((byte)~FlagContactDuringCast);
            }
            else
            {
                _flags &= unchecked((byte)~(FlagClueLunge | FlagContactDuringCast));
            }
            if (clip != 0) SetLastMove(MoveCode(clip));
            if (!Frenzy) return;
            if (clip == BurrowAoE)
            {
                _flags |= FlagBurrowing;
                _burrowCast = cast;
                SetSpikeCount(0);
                SetUntilBurrow(3);
            }
            else
            {
                _flags &= unchecked((byte)~FlagBurrowing);
                if (UntilBurrow > 0) SetUntilBurrow(UntilBurrow - 1);
            }
        }

        // Native burrow is parryable through 5.50s. A stagger, interruption
        // or different cast clears the remaining wave, even after a rollback.
        internal int Spike(long clip, int cast, long elapsed, bool parried)
        {
            if (!Burrowing) return 0;
            if (clip != BurrowAoE || cast != _burrowCast || parried)
            {
                _flags &= unchecked((byte)~FlagBurrowing);
                return 0;
            }
            int spike = SpikeCount;
            if (spike >= 3 || elapsed < (111 + 7 * spike) * One / 20) return 0;
            SetSpikeCount(spike + 1);
            return spike + 1;
        }

        // Local xorshift cursor, independent of loot RNG and rolled back with this body.
        private uint Next()
        {
            _random ^= _random << 13;
            _random ^= _random >> 17;
            _random ^= _random << 5;
            return _random;
        }

        private long PickDistinct(long[] pool)
        {
            int n = pool.Length;
            int start = (int)(Next() % (uint)n);
            for (int i = 0; i < n; i++)
            {
                long candidate = pool[(start + i) % n];
                if (MoveCode(candidate) != LastMove) return candidate;
            }
            return pool[start];
        }

        internal Attack Plan(long now, ulong owner, Point origin, Point? partner = null)
        {
            if (_random == 0)
            {
                if (_victim == 0) (_homeX, _homeZ) = (origin.X, origin.Z);
                _random = (uint)(owner ^ (owner >> 32) ^ (ulong)now) | 1u;
            }
            Signal cue = Known(now);
            // A fresh contact gets a rush before the next scheduled burrow.
            bool dive = Frenzy && UntilBurrow == 0 && !(cue != Signal.None && Fresh);
            if (cue != Signal.None)
            {
                long d = new Plane(_point.X - origin.X, _point.Z - origin.Z).Length;
                long clip;
                if (d >= 10 * One)
                    clip = LastMove == MoveCode(BodyLeap) ? BurrowAoE : BodyLeap;
                else if (dive || (Frenzy && UntilBurrow == 0 && cue == Signal.Noise))
                    clip = BurrowAoE;
                else if (d >= 11 * One / 2)
                    clip = PickDistinct(MidCluePool);
                else
                    clip = PickDistinct(CloseCluePool);
                return new(clip, _point, cue);
            }

            // Keep the flailing near the other half, never read a hero here.
            // After separation the search stays near the last known area.
            if (partner is Point other) (_homeX, _homeZ) = (other.X, other.Z);
            var home = new Plane(_homeX - origin.X, _homeZ - origin.Z);
            long gap = home.Length;
            var dir = Directions[Next() % (uint)Directions.Length];
            int scatter = gap >= 6 * One ? 2 : 4;
            var at = new Point(_homeX + dir.X * scatter, origin.Y, _homeZ + dir.Z * scatter);
            long move = gap >= 10 * One ? BodyLeap
                : dive ? BurrowAoE
                : PickDistinct(SearchPool);
            return new(move, at, Signal.None);
        }

        // A buried body can hear the player before the first telegraph.
        // Freeze the whole wave at that point, including after a first hit.
        internal readonly Point WaveOrigin(long now, Point castPoint) =>
            Burrowing && SpikeCount == 1 && Fresh && Known(now) != Signal.None ? _point : castPoint;
    }
}
