using System;

namespace DarakDualBoss;

// Only the simulated frame supplies state. Gates are absolute Quantum frame
// numbers. A replay may repeat the same choice without extending its duration.
internal static class TempoPolicy
{
    internal const long Second = 65536;
    private const long Response = 5 * Second / 4;
    private const long LongResponse = 7 * Second / 4;
    private const long LeadWindow = 3 * Second;

    // Build 27544212. Burrow, multi-slam and slam combo last 415 to 471
    // ticks at 60 Hz. A six-second timeout interrupts their recovery window.
    private const long LongCast = 9 * Second;
    private static long CastLimit(long action) => action switch
    {
        MovesPolicy.Swipe or MovesPolicy.Leap => 5 * Second,
        2340037538773007170L or 4453579955353901846L or 1658283699865572079L or
            1932887713015578970L or 4431415237083293205L => LongCast,
        _ => 6 * Second
    };

    internal readonly record struct Fighter(long Action, int LastAttack, long LastEnd, int Allowed, bool HasTarget);
    internal readonly record struct Gates(int Body, int Head);

    // OpenBeta balanced pacing. Keep the native allowed-frame values as
    // lower bounds. A stuck animation stops delaying the partner after its cap.
    internal struct Recovery
    {
        private long _headClip, _bodyClip;
        private int _headStart, _bodyStart, _headCast, _bodyCast;

        internal Gates Balance(int frame, long delta, Fighter body, Fighter head, int bodyCast, int headCast,
            bool paired, bool enraged, int percent, Gates idle)
        {
            bool main = paired && Attacking(body.Action);
            bool second = head.Action is MovesPolicy.Swipe or MovesPolicy.Leap;
            if (main && (_bodyClip != body.Action || bodyCast != _bodyCast || frame < _bodyStart)) _bodyStart = frame;
            if (second && (_headClip != head.Action || headCast != _headCast || frame < _headStart)) _headStart = frame;
            int a = body.Allowed, b = head.Allowed;
            if (!main && !second && paired)
            {
                a = Math.Max(a, idle.Body);
                b = Math.Max(b, idle.Head);
            }

            // Durations in the native port are expressed in 60 Hz ticks.
            int Until(int ticks) => Later(frame, (UnboundPolicy.Scale(ticks, percent) * Second + 30 * delta) / (60 * delta));
            if (delta > 0)
            {
                if (_headClip != 0 && !second) b = Math.Max(b, Until(enraged ? 54 : 135));
                if (main && (frame - _bodyStart) * delta <= CastLimit(body.Action))
                    b = Math.Max(b, Until(MovesPolicy.IsBarrel(body.Action) ? 105 : 84));
                if (paired && second && (frame - _headStart) * delta <= CastLimit(head.Action))
                    a = Math.Max(a, Until(66));
            }
            _headClip = second ? head.Action : 0;
            _bodyClip = main ? body.Action : 0;
            _headCast = headCast;
            _bodyCast = bodyCast;
            return new Gates(a, b);
        }

        internal int HeadBreather(int frame, long delta, long headAction, bool enraged, int percent)
        {
            bool attacking = headAction is MovesPolicy.Swipe or MovesPolicy.Leap;
            int defer = 0;
            if (delta > 0 && _headClip != 0 && !attacking && !EncounterPolicy.IsHitReaction(headAction))
            {
                int ticks = enraged ? 30 : 60;
                defer = Later(frame, (UnboundPolicy.Scale(ticks, percent) * Second + 30 * delta) / (60 * delta));
            }
            _headClip = attacking ? headAction : 0;
            return defer;
        }
    }

    internal static bool Attacking(long id)
    {
        // Evade is a damaging retreat with nine weapon colliders in OpenBeta.
        if (id == 0) return false;
        if (id is MovesPolicy.Swipe or MovesPolicy.Leap or MovesPolicy.TransformAttack ||
            MovesPolicy.IsBarrel(id) || Array.IndexOf(MovesPolicy.Native, id) >= 0) return true;
        foreach (var turn in MovesPolicy.Turns) if (turn.Id == id) return true;
        return false;
    }

    internal static Gates Decide(int frame, long now, long delta, long spawned,
        Fighter body, Fighter head, bool paired)
    {
        var original = new Gates(body.Allowed, head.Allowed);
        if (!paired || delta <= 0 || now < spawned || frame < 0) return original;

        // The native combo task runs to completion. Defer fresh selections
        // until after recovery, including a longer exit for the thrown barrel.
        bool main = Attacking(body.Action);
        bool second = Attacking(head.Action);
        if (main || second)
        {
            // Classic and aggressive have no balanced Recovery cursor. Use
            // native timestamps so a frozen clip cannot refresh both gates
            // indefinitely. A new swing of the same combo renews its window.
            bool current = main && WithinCast(body);
            if (!current && !(second && WithinCast(head))) return original;
            long delay = current && MovesPolicy.IsBarrel(body.Action) ? LongResponse : Response;
            int resume = Later(frame, 1 + (delay + delta - 1) / delta);
            return new Gates(Math.Max(body.Allowed, resume), Math.Max(head.Allowed, resume));
        }

        // Hand the next opportunity to the partner. If they cannot reach the
        // target or have no available move, the initiative rotates back.
        bool headLeads = body.LastAttack >= head.LastAttack;
        long ended = Math.Max(spawned, Math.Max(body.LastEnd, head.LastEnd));
        long elapsed = now - Math.Min(now, ended);
        // LastActionTimestamp also covers non-attacks. Bound the wait when
        // orientation, hit reactions or other actions keep moving it forward.
        int last = Math.Max(0, Math.Max(body.LastAttack, head.LastAttack));
        long sinceAttack = Math.Min(now - spawned, (frame - last) * delta);
        elapsed = Math.Max(elapsed, sinceAttack - LongCast);
        if ((Math.Max(0, elapsed - Response) / LeadWindow & 1) != 0) headLeads = !headLeads;

        int wait = Later(frame, 2);
        if (body.HasTarget != head.HasTarget) headLeads = head.HasTarget;
        else if (body.HasTarget && elapsed >= LongResponse)
        {
            // A one-frame delay can be our own previous turn gate. Only a
            // genuine longer cooldown should forfeit the leader's window.
            if (body.Allowed > wait && head.Allowed <= wait) headLeads = true;
            if (head.Allowed > wait && body.Allowed <= wait) headLeads = false;
        }
        return headLeads
            ? new Gates(Math.Max(body.Allowed, wait), head.Allowed)
            : new Gates(body.Allowed, Math.Max(head.Allowed, wait));

        bool WithinCast(Fighter fighter)
        {
            long start = Math.Max(spawned, fighter.LastEnd);
            // Allow a startup grace period when no native marker is available.
            if (start <= 0 && fighter.LastAttack <= 0) return now <= LongCast + LeadWindow;
            long age = now - start;
            if (fighter.LastAttack > 0) age = Math.Min(age, (frame - fighter.LastAttack) * delta);
            return age <= CastLimit(fighter.Action);
        }
    }

    private static int Later(int frame, long duration) => (int)Math.Min(int.MaxValue, frame + duration);
}
