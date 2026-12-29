using System.Runtime.InteropServices;

namespace DarakDualBoss;

// Deterministic frame-resident duo combo state machine for Darak body + head.
// Zero allocations, zero process-wide state, rollback-safe inside UnboundPolicy.State.
internal static class ComboPolicy
{
    internal enum Kind : byte
    {
        None = 0,
        BurrowPinch = 1,   // Body BurrowTentacles / BurrowAoE / BurrowAoEMulti -> Head Leap (<=12m) or ranged Swipe (>12m)
        CrossLeap = 2,     // Body Leap / LeapMulti -> Head staggered Leap + guaranteed Ring on landing
        BarrelVolley = 3,  // Body GrabAndThrowBarrel -> Head forced-ranged Swipe volley
        SlamSupport = 4,   // Body MultiSlam / SlamCombo -> Head forced-ranged Swipe (>=3.5m) + predicted Spike
        EvadeRelay = 5     // Body EvadeAttack (Retreat) -> Head immediate pursuit Leap
    }

    internal enum HeadResponse : byte
    {
        None = 0,
        Leap = 1,
        RangedSwipe = 2,
        SpikeOnly = 3
    }

    internal readonly record struct Launch(Kind Kind, HeadResponse Response, bool BonusRing, bool BonusSpike);

    internal const int CounterRespiteFrames = 300; // 5.0s respite after parry-countering a combo
    internal const int LaunchWindowFrames = 60;    // 1.0s grace window if Head is busy

    internal const long BurrowTentacles = 1932887713015578970L;
    internal const long BurrowAoE = 4431415237083293205L;
    internal const long BurrowAoEMulti = 2340037538773007170L;
    internal const long BodyLeap = 4515534079262293995L;
    internal const long LeapMulti = 1077944737909933319L;
    internal const long MultiSlam = 4453579955353901846L;
    internal const long SlamCombo = 1658283699865572079L;

    internal static Kind ClassifyBodyMove(long bodyAction)
    {
        if (bodyAction is BurrowTentacles or BurrowAoE or BurrowAoEMulti) return Kind.BurrowPinch;
        if (bodyAction is BodyLeap or LeapMulti) return Kind.CrossLeap;
        if (MovesPolicy.IsBarrel(bodyAction)) return Kind.BarrelVolley;
        if (bodyAction is MultiSlam or SlamCombo) return Kind.SlamSupport;
        if (bodyAction == MovesPolicy.Retreat) return Kind.EvadeRelay;
        return Kind.None;
    }

    internal static int DelayFrames(Kind kind) => kind switch
    {
        Kind.BurrowPinch => 24,  // 0.40s
        Kind.CrossLeap => 30,    // 0.50s
        Kind.BarrelVolley => 27, // 0.45s
        Kind.SlamSupport => 36,  // 0.60s
        Kind.EvadeRelay => 15,   // 0.25s
        _ => 0
    };

    internal static int CooldownFrames(bool balanced, int cooldownPercent, bool phase2B = false)
    {
        int baseFrames = balanced ? 480 : 270;
        if (phase2B) baseFrames = baseFrames * 80 / 100;
        return UnboundPolicy.Scale(baseFrames, cooldownPercent);
    }

    internal static UnboundPolicy.Plane LateralSpikeOffset(UnboundPolicy.Plane aim,
        UnboundPolicy.Plane fallbackForward, int side)
    {
        int sign = side < 0 ? -1 : 1;
        var dir = aim.Length >= UnboundPolicy.One / 20 ? aim : fallbackForward;
        long len = dir.Length;
        if (len == 0) return default;
        const long offset = 3 * UnboundPolicy.One / 2; // 1.5m perpendicular offset
        return new UnboundPolicy.Plane(-sign * dir.Z * offset / len, sign * dir.X * offset / len);
    }

    internal static Launch ResolveLaunch(Kind kind, long distance, bool phase2B = false) => kind switch
    {
        Kind.BurrowPinch => distance > 12 * UnboundPolicy.One
            ? new Launch(kind, HeadResponse.RangedSwipe, false, BonusSpike: phase2B)
            : new Launch(kind, HeadResponse.Leap, false, BonusSpike: phase2B),
        Kind.CrossLeap => new Launch(kind, HeadResponse.Leap, BonusRing: true, BonusSpike: phase2B),
        Kind.BarrelVolley => new Launch(kind, HeadResponse.RangedSwipe, false, false),
        Kind.SlamSupport => distance >= 7 * UnboundPolicy.One / 2
            ? new Launch(kind, HeadResponse.RangedSwipe, false, BonusSpike: true)
            : new Launch(kind, HeadResponse.SpikeOnly, false, BonusSpike: true),
        Kind.EvadeRelay => new Launch(kind, HeadResponse.Leap, false, false),
        _ => default
    };

    [StructLayout(LayoutKind.Sequential)]
    internal struct DuoState
    {
        internal int BodyCast;
        internal int TriggerFrame;
        internal int LastComboFrame;
        internal int CancelledUntil;
        internal Kind ActiveKind;
        internal byte Phase;      // 0=idle, 1=armed, 2=active (Head executing combo move)
        internal byte BonusFlags; // bit 0 = ForcedRanged, bit 1 = BonusRing, bit 2 = head cast observed

        internal readonly bool IsArmedOrActive => Phase is 1 or 2 && ActiveKind != Kind.None;
        internal readonly bool ForcedRanged => Phase == 2 && (BonusFlags & 1) != 0;
        internal readonly bool BonusRing => Phase == 2 && (BonusFlags & 2) != 0;

        // A native follow-up can replace a busy attack without an idle frame.
        // Only the first matching request is the combo. Preserve the body cast
        // and cooldown so the interrupted move cannot arm again.
        internal void ObserveHead(long clip, bool sameCast)
        {
            if (Phase != 2) return;
            const byte observed = 4;
            if (clip == (ForcedRanged ? MovesPolicy.Swipe : MovesPolicy.Leap) &&
                ((BonusFlags & observed) == 0 || sameCast))
            {
                BonusFlags |= observed;
                return;
            }
            ActiveKind = Kind.None;
            Phase = 0;
            BonusFlags = 0;
        }

        // Consume skipped body casts even without a valid target. Keep a
        // launched attack's bonus through recovery, leave BurrowPinch / EvadeRelay
        // available across brief rhythm holds, and leave parry timers alone.
        internal void Rest(long bodyAction, int bodyCast, bool headBusy)
        {
            var kind = ClassifyBodyMove(bodyAction);
            if (kind != Kind.None && kind is not (Kind.BurrowPinch or Kind.EvadeRelay))
                BodyCast = bodyCast;
            if (Phase == 2 && headBusy) return;
            if (Phase == 1 && ActiveKind is Kind.BurrowPinch or Kind.EvadeRelay) return;
            ActiveKind = Kind.None;
            Phase = 0;
            BonusFlags = 0;
        }

        internal Launch Step(int frame, long bodyAction, int bodyCast, bool headBusy, bool headHitReacting,
            long distance, bool balanced, int cooldownPercent, bool phase2B = false)
        {
            if (frame < 0) return default;
            // Rollback guard: if frame jumped backward before TriggerFrame/LastComboFrame, reset safely.
            if (LastComboFrame > frame) LastComboFrame = 0;
            if (CancelledUntil > frame + CounterRespiteFrames) CancelledUntil = 0;

            if (Phase == 2)
            {
                if (!headBusy || headHitReacting || frame - TriggerFrame > 360)
                {
                    ActiveKind = Kind.None;
                    Phase = 0;
                    BonusFlags = 0;
                }
                return default;
            }

            if (Phase == 1)
            {
                if (headHitReacting || frame < CancelledUntil)
                {
                    ActiveKind = Kind.None;
                    Phase = 0;
                    BonusFlags = 0;
                    return default;
                }
                int due = TriggerFrame + DelayFrames(ActiveKind);
                if (frame < due) return default;
                if (frame > due + LaunchWindowFrames)
                {
                    ActiveKind = Kind.None;
                    Phase = 0;
                    BonusFlags = 0;
                    return default;
                }
                if (headBusy) return default;

                var launch = ResolveLaunch(ActiveKind, distance, phase2B);
                LastComboFrame = frame;
                if (launch.Response is HeadResponse.None or HeadResponse.SpikeOnly)
                {
                    ActiveKind = Kind.None;
                    Phase = 0;
                    BonusFlags = 0;
                    return launch;
                }
                Phase = 2;
                BonusFlags = (byte)((launch.Response == HeadResponse.RangedSwipe ? 1 : 0) | (launch.BonusRing ? 2 : 0));
                return launch;
            }

            // Phase == 0: watch for a new Body combo trigger move.
            if (headHitReacting || frame < CancelledUntil) return default;
            if (LastComboFrame > 0 && frame - LastComboFrame < CooldownFrames(balanced, cooldownPercent, phase2B)) return default;
            var kind = ClassifyBodyMove(bodyAction);
            if (kind == Kind.None || bodyCast == BodyCast) return default;

            BodyCast = bodyCast;
            TriggerFrame = frame;
            ActiveKind = kind;
            Phase = 1;
            BonusFlags = 0;
            return default;
        }

        // Called when EITHER boss is parried while a duo combo is armed or active.
        // Returns the cancelled combo kind (Kind.None if no combo was active).
        internal Kind CancelByParry(int frame)
        {
            var prev = IsArmedOrActive ? ActiveKind : Kind.None;
            ActiveKind = Kind.None;
            Phase = 0;
            BonusFlags = 0;
            CancelledUntil = frame + CounterRespiteFrames;
            return prev;
        }
    }
}
