using System;

namespace DarakDualBoss;

// Unbound T-183 scaling. Only the startup preference conversion uses floats.
// All peers perform the same rounded integer arithmetic for Quantum stats.
internal static class SurvivorPolicy
{
    internal enum Stat { Health, Damage, PoiseDamage, PoiseDefense, Buildup }

    internal static int Percent(float multiplier, int maximum) =>
        float.IsFinite(multiplier) ? (int)Math.Round(100 * Math.Clamp(multiplier, .25f, maximum)) : 100;

    internal static long Scale(Stat stat, long raw, bool head, bool plague, bool enraged,
        int healthPercent = 100, int damagePercent = 100, bool blindBody = false)
    {
        if (stat == Stat.Health && blindBody)
        {
            if (!head) return Multiply(raw, 115, 100);
            // Preserve native variant/party scaling and the player's HP setting.
            return Multiply(raw, (plague ? 5 * 95 : 4 * 85) * healthPercent, 10000);
        }
        if (!head) return enraged && stat == Stat.Damage ? Multiply(raw, 115, 100) : raw;
        return stat switch
        {
            Stat.Health => Multiply(raw, (plague ? 5 : 4) * healthPercent, 100),
            Stat.Damage => Multiply(raw, (plague ? 18 : 16) * damagePercent * (enraged ? 115 : 100), 100000),
            Stat.Buildup => Multiply(raw, 175, 100),
            Stat.PoiseDefense => Add(raw, 65536),
            Stat.PoiseDamage => Add(raw, 22938),
            _ => raw
        };
    }

    private static long Add(long value, long bonus) => Math.Min(long.MaxValue - bonus, value) + bonus;

    private static long Multiply(long raw, int numerator, int denominator)
    {
        if (raw <= 0) return raw;
        long whole = Math.DivRem(raw, denominator, out long remainder);
        if (whole > long.MaxValue / numerator) return long.MaxValue;
        long fraction = Math.DivRem(remainder * numerator, denominator, out long tail);
        long total = Add(whole * numerator, fraction);
        if (tail * 2 > denominator || (tail * 2 == denominator && (total & 1) != 0))
            total = Add(total, 1);
        return Math.Max(total, 1);
    }

    internal static bool Enrage(bool enabled, bool alive, bool partnerAlive) =>
        enabled && alive && !partnerAlive;

    // aim points from the head to its target. An angle over 75 degrees
    // between the target's facing and the reverse vector opens a flank.
    internal static bool Flank(UnboundPolicy.Plane aim, long distance, long x, long z)
    {
        if (distance < 3 * UnboundPolicy.One / 2) return false;
        var length = new UnboundPolicy.Plane(x, z).Length;
        return length >= UnboundPolicy.One / 20 && -(x * aim.X + z * aim.Z) < distance * length * 2588 / 10000;
    }

    internal static long Speed(bool head, bool enraged, bool flank, bool balanced = false) =>
        balanced ? (enraged ? (head ? 74711 : 69468) : UnboundPolicy.One) :
        enraged ? (head ? 83886 : 72090) : head && flank ? 73400 : UnboundPolicy.One;

    internal static long FrenziedSpeed(bool head, bool enraged, bool flank, bool balanced) =>
        balanced
            ? (head ? (enraged ? 77332 : flank ? 70779 : UnboundPolicy.One) : (enraged ? 73400 : UnboundPolicy.One))
            : (head ? (enraged ? 85197 : flank ? 78643 : 74711) : (enraged ? 79954 : 74711));
}
