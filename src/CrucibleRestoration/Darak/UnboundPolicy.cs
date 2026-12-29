using System;
using System.Runtime.InteropServices;
using static DarakDualBoss.MovesPolicy;

namespace DarakDualBoss;

// wicked-unbound T-183 / T-194. Nine selections share the two shipped head
// clips. Ranged swipes emit a volley, leaving the native hit windows intact.
internal static class UnboundPolicy
{
    internal const long One = 65536;
    internal const long VolleyRange = 22 * One / 5; // 4.4 m
    // Strictly after native RecoveryStartTime (Swipe: 50244 = 0.767s; Leap: 73181 = 1.117s)
    // so parrying anywhere in the active hitbox window interrupts the move before any AoE/pool/spit spawns.
    internal const long SpitReleaseTime = 51773; // 0.79 s
    internal const long LeapImpactTime = 74711;  // 1.14 s
    internal const long LeapPoolTime = 76677;    // 1.17 s
    internal static long Raw(decimal value) => (long)(value * One);

    internal enum Reaction { None, Hit, Healing, Kited, LowHealth, Idle }
    internal readonly record struct Move(string Name, long Clip, decimal From, decimal To, int Angle,
        decimal Cooldown, int Weight, decimal Combo = 0, Reaction When = Reaction.None, bool Retaliate = false)
    {
        internal long FollowRange => Raw(Clip == Swipe || When == Reaction.LowHealth ? 4.6m : 4.4m);
        internal long FollowDelay => Clip == Swipe ? One / 4 : 0;
        // OpenBeta Darak uses bits 0+1 for a bounded distance, including the 7..18 m barrel group.
        internal static int DistanceBits(long from) => from > 0 ? 3 : 2;
    }

    internal static readonly Move[] Kit =
    {
        new("Double Swipe", Swipe, 0, 4.6m, 360, .70m, 10, .75m),
        new("Counter Swipe", Swipe, 0, 4.8m, 360, 1.0m, 18, .75m, Reaction.Hit),
        new("Plague Leap Slam", Leap, 2.6m, 60, 360, .95m, 11, .70m, Retaliate: true),
        new("Plague Spit Volley", Swipe, 4.4m, 38, 360, 1.7m, 9, Retaliate: true),
        new("Heal Punish Leap", Leap, 2.8m, 38, 360, 1.35m, 20, When: Reaction.Healing),
        new("Anti Kite Spit", Swipe, 8, 50, 360, 1.35m, 18, When: Reaction.Kited),
        new("Execution Leap", Leap, 2.6m, 40, 360, 1.1m, 16, .75m, Reaction.LowHealth),
        new("Pressure Leap", Leap, 2.4m, 60, 360, .75m, 16, .70m, Reaction.Idle),
        new("Pursuit Leap", Leap, 9, 60, 360, .65m, 22, .70m, Retaliate: true)
    };

    // Balanced default Unbound preset: full 9-move kit with wide trigger cones,
    // simultaneous dual-boss fighting, and slightly eased cooldowns/combos.
    internal static readonly Move[] BalancedKit =
    {
        new("Double Swipe", Swipe, 0, 4.5m, 360, 1.8m, 10, .45m),
        new("Counter Swipe", Swipe, 0, 4.8m, 360, 2.4m, 16, .50m, Reaction.Hit),
        new("Plague Leap Slam", Leap, 2.8m, 60, 360, 2.2m, 10, .40m, Retaliate: true),
        new("Plague Spit Volley", Swipe, 4.4m, 36, 360, 3.2m, 9, Retaliate: true),
        new("Heal Punish Leap", Leap, 3.0m, 36, 360, 2.8m, 18, When: Reaction.Healing),
        new("Anti Kite Spit", Swipe, 9, 48, 360, 2.8m, 16, When: Reaction.Kited),
        new("Execution Leap", Leap, 2.8m, 38, 360, 2.4m, 15, .50m, Reaction.LowHealth),
        new("Pressure Leap", Leap, 2.5m, 60, 360, 2.0m, 15, .40m, Reaction.Idle),
        new("Pursuit Leap", Leap, 10, 60, 360, 1.6m, 20, .40m, Retaliate: true)
    };

    internal static Move[] Moves(bool balanced) => balanced ? BalancedKit : Kit;

    internal static int CooldownPercent(float value) =>
        float.IsFinite(value) ? (int)Math.Round(100 * Math.Clamp(value, .5f, 3f)) : 100;

    internal static int Scale(int time, int percent) => (time * percent + 50) / 100;

    internal static bool Erupts(int landing, bool enraged, bool balanced) =>
        landing > 0 && (enraged || landing % 2 == 0);

    internal static bool Ambush(long distance, int frame, int last, bool enraged, bool balanced)
    {
        if (distance < 0 || (!enraged && distance < (balanced ? 8 * One : 15 * One / 2))) return false;
        int cooldown = balanced ? (enraged ? 240 : 540) : (enraged ? 0 : 450);
        return last == 0 || frame - last >= cooldown;
    }

    internal static int MaxIdleWaitFrames(bool head, bool balanced, bool enraged) =>
        head ? (!balanced ? 0 : enraged ? 42 : 90) : (!balanced ? 4 : enraged ? 36 : 75);

    internal static long ScaleBodyCooldown(long raw, bool balanced, int cooldownPercent)
    {
        if (raw <= 0) return raw;
        int modePercent = balanced ? 80 : 45;
        long scaled = (raw * modePercent + 50) / 100;
        scaled = (scaled * cooldownPercent + 50) / 100;
        long floor = balanced ? 3 * One / 2 : 3 * One / 4;
        return Math.Max(floor, scaled);
    }

    [Flags]
    internal enum Effect { None = 0, Spit = 1, Pool = 2, Ring = 4, Spike = 8 }

    internal static bool IsHalfHealthOrBelow(long amount, long maxAmount, bool infinite) =>
        !infinite && amount > 0 && maxAmount > 0 && amount <= maxAmount / 2;

    internal const byte SynapsePhase2B = 1 << 0;
    internal const byte SynapseRoarPending = 1 << 1;
    internal const byte ExtraBodyPainReflex = 1 << 0;
    private const byte HeadInFlight = 1 << 1;
    private const byte HeadReceiversPending = 1 << 2;
    private const byte HeadAiPending = 1 << 3;
    private const byte HeadAttachmentsReady = 1 << 4;
    private const byte LaunchTimeEstimated = 1 << 5;

    // Stored on the private NPC controller in the Quantum frame.
    // No cast, cooldown or target history lives in a process-wide collection.
    [StructLayout(LayoutKind.Explicit, Size = 128)]
    internal struct State
    {
        // Both controllers have one 128-byte frame block. Only the head
        // runs the effect/combo cursors, only the body stores blind memory.
        private const ulong Tag = 0x444152414B000003;
        [FieldOffset(0)] private ulong _tag;
        [FieldOffset(8)] private ulong _owner;
        [FieldOffset(16)] internal ulong Partner;
        [FieldOffset(24), MarshalAs(UnmanagedType.U1)] internal bool Plague;
        [FieldOffset(25), MarshalAs(UnmanagedType.U1)] internal bool Enraged;
        [FieldOffset(26)] internal BlindPolicy.Signal BodyCue;
        [FieldOffset(27)] internal byte RelaySeq;
        [FieldOffset(28)] internal byte NoiseSeq;
        [FieldOffset(29)] internal byte CounterSeq;
        [FieldOffset(30)] internal byte SynapseFlags;
        [FieldOffset(31)] internal byte ExtraFlags;
        [FieldOffset(32)] internal BlindPolicy.Memory Senses;
        internal static State Create(ulong owner, ulong partner) => new() { _tag = Tag, _owner = owner, Partner = partner };
        internal readonly bool OwnedBy(ulong owner) => owner != 0 && _tag == Tag && _owner == owner;
        [FieldOffset(32)] internal long Clip;
        [FieldOffset(40)] internal int Cast;
        [FieldOffset(44)] internal int Landings;
        [FieldOffset(48)] internal int LastSpike;
        [FieldOffset(52), MarshalAs(UnmanagedType.U1)] internal bool Ranged;
        [FieldOffset(53), MarshalAs(UnmanagedType.U1)] internal bool Eruption;
        [FieldOffset(54), MarshalAs(UnmanagedType.U1)] private bool _released;
        [FieldOffset(55), MarshalAs(UnmanagedType.U1)] private bool _landed;
        [FieldOffset(56)] internal TempoPolicy.Recovery Recovery;
        [FieldOffset(88)] internal ComboPolicy.DuoState Duo;
        [FieldOffset(108)] internal PairRhythmPolicy.Rhythm Rhythm;
        [FieldOffset(120)] internal BlindPolicy.HeadChase Chase;

        // Chase cannot run during the throw. Reuse its eight bytes until the
        // first landing and clear them before allowing pursuit to start.
        [FieldOffset(120)] private long _launchTime;
        internal readonly bool Airborne => (ExtraFlags & HeadInFlight) != 0;
        internal readonly bool RestoreReceivers => (ExtraFlags & HeadReceiversPending) != 0;
        internal readonly bool WakeAi => (ExtraFlags & HeadAiPending) != 0;
        internal readonly bool AttachmentsReady => (ExtraFlags & HeadAttachmentsReady) != 0;
        internal void MarkAttachmentsReady() => ExtraFlags |= HeadAttachmentsReady;
        internal readonly bool EstimatedLaunch => (ExtraFlags & LaunchTimeEstimated) != 0;
        internal void EstimateLaunch() => ExtraFlags |= LaunchTimeEstimated;
        internal void ConfirmLaunch(long start, bool head)
        {
            if (!EstimatedLaunch) return;
            ExtraFlags &= unchecked((byte)~LaunchTimeEstimated);
            if (head)
            {
                if (Airborne && start > 0 && start < _launchTime) _launchTime = start;
            }
            else if (start > 0 && start < Senses.SpawnTime) Senses.Spawn(start);
        }
        internal readonly long FlightStart(long native) => Airborne ? _launchTime : native;

        internal void BeginThrow(long now)
        {
            _launchTime = now;
            ExtraFlags |= HeadInFlight | HeadReceiversPending | HeadAiPending;
        }

        internal void MarkLanded()
        {
            if (!Airborne) return;
            _launchTime = 0;
            ExtraFlags &= unchecked((byte)~(HeadInFlight | LaunchTimeEstimated));
        }

        internal void ReceiversRestored() => ExtraFlags &= unchecked((byte)~HeadReceiversPending);
        internal void AiWoken() => ExtraFlags &= unchecked((byte)~HeadAiPending);

        internal bool SenseHit(long now, long duration, bool relay, ulong hero, BlindPolicy.Point point,
            bool hurt, out bool relaySound)
        {
            relaySound = false;
            if (hero == 0 || duration <= 0 || (relay && !Senses.CanSampleRelay(now))) return false;
            // These bytes are part of the replicated controller, even when local
            // sound is off. Count each valid hit independently of which target
            // wins the same-tick tie. View-side playback has its own throttle.
            if (hurt)
            {
                ExtraFlags |= ExtraBodyPainReflex;
                unchecked { NoiseSeq++; }
            }
            if (relay) relaySound = Senses.AllowRelaySound(now);
            return Senses.Hit(now, duration, relay, hero, point, hurt);
        }

        internal void SoloHead()
        {
            // The current cast already latched its release in Ranged/_released.
            // Retire the pair's commands before the next independent swipe.
            Duo = default;
            Rhythm = default;
        }

        internal bool StartEnrage(bool enabled, bool alive, bool partnerAlive)
        {
            if (Enraged || !SurvivorPolicy.Enrage(enabled, alive, partnerAlive)) return false;
            Enraged = true;
            return true;
        }

        internal Effect Advance(long clip, int cast, long time, int frame, long distance, bool enraged,
            bool balanced = false, bool forcedRanged = false, bool bonusRing = false)
        {
            if (Cast != cast || Clip != clip)
            {
                Cast = cast;
                Clip = clip;
                _released = _landed = false;
                Ranged = clip == Swipe && (forcedRanged || distance >= VolleyRange);
                Eruption = clip == Leap && (bonusRing || Erupts(Landings + 1, enraged, balanced));
            }

            if (clip == Swipe && !_released && time >= SpitReleaseTime)
            {
                // Consume the release window even on a miss. A later target
                // may be a newly returned player, already past the telegraph.
                _released = true;
                return distance >= 0 && (Ranged || forcedRanged || distance >= 4 * One)
                    ? Effect.Spit : Effect.None;
            }

            if (clip != Leap) return Effect.None;
            Effect due = Effect.None;
            if (!_landed && time >= LeapImpactTime)
            {
                _landed = true;
                Landings++;
                Eruption = bonusRing || Erupts(Landings, enraged, balanced);
                if (Eruption) due |= Effect.Ring;
                if (Eruption && Ambush(distance, frame, LastSpike, enraged, balanced))
                {
                    due |= Effect.Spike;
                    LastSpike = frame;
                }
            }
            if (!_released && time >= LeapPoolTime)
            {
                due |= Effect.Pool;
                _released = true;
            }
            return due;
        }
    }

    // Integer geometry keeps the original lead limits and fan angles without
    // platform-specific trigonometry or a previous-target cache on either peer.
    internal readonly record struct Plane(long X, long Z)
    {
        internal long Length
        {
            get
            {
                long n = X * X + Z * Z;
                if (n <= 1) return n;
                long root = 1L << ((System.Numerics.BitOperations.Log2((ulong)n) + 2) / 2);
                for (long next = (root + n / root) / 2; next < root; next = (root + n / root) / 2) root = next;
                return root;
            }
        }

        internal Plane Lead(long distance, long delta, bool spike, bool balanced = false)
        {
            long len = Length;
            if (delta <= 0 || len == 0) return default;
            long speed = Math.Min(17 * One / 2, len * One / delta);
            if (speed < 9830) return default;
            long time = spike ? One / 4 : Math.Clamp(distance * 2 / 27, 3932, balanced ? 11796 : 22938);
            long offset = Math.Min(speed * time / One, spike ? 104858 : balanced ? 72090 : 157286);
            return new Plane(X * offset / len, Z * offset / len);
        }
    }

    // Q16 (sin, cos) at -16/0/16 and -28/-14/0/14/28 degrees.
    internal static Plane[] Fan(bool enraged, bool balanced) => enraged ? Furious : Normal;
    internal static readonly Plane[] Normal = { new(-18064, 62997), new(0, One), new(18064, 62997) };
    internal static readonly Plane[] Furious =
        { new(-30768, 57865), new(-15855, 63589), new(0, One), new(15855, 63589), new(30768, 57865) };
}
