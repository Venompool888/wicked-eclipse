using System;
using System.Runtime.InteropServices;

namespace CrucibleRestoration
{
    internal static class BossRushFallPolicy
    {
        // OpenBeta BossC. All seven directors share the same world-space
        // EmbeddedShape and BufferZones[0] (e.g. strategy 1379353382702939381).
        // The gate itself overlaps the arena. Floor and chunk alone include spawn.
        private static readonly (int X, int Z)[] Arena =
        {
            (-239370240, -99463992), (-238400304, -97792824), (-236997840, -97589656),
            (-235562608, -98349880), (-234704080, -99706472), (-235012096, -100571544),
            (-235660912, -100892672), (-236270384, -101004088), (-237024048, -101279336),
            (-237279648, -101482496), (-238164384, -101475944), (-238983584, -100990976)
        };
        private static readonly (int X, int Z)[] Gate =
        {
            (-237034208, -101052296), (-236964800, -101437120),
            (-236459936, -101335352), (-236561648, -100942072)
        };

        private static bool OnSegment((int X, int Z) a, (int X, int Z) b, long x, long z)
        {
            if (x < Math.Min(a.X, b.X) || x > Math.Max(a.X, b.X) ||
                z < Math.Min(a.Z, b.Z) || z > Math.Max(a.Z, b.Z))
                return false;
            long dx = (long)b.X - a.X;
            long dz = (long)b.Z - a.Z;
            long px = x - a.X;
            long pz = z - a.Z;
            return dx * pz == dz * px;
        }

        private static bool OnBoundary((int X, int Z)[] polygon, long x, long z)
        {
            var a = polygon[^1];
            foreach (var b in polygon)
            {
                if (OnSegment(a, b, x, z)) return true;
                a = b;
            }
            return false;
        }

        private static bool Contains((int X, int Z)[] polygon, long x, long z)
        {
            // Half-open ray crossings without floating point or division.
            bool inside = false;
            var a = polygon[^1];
            foreach (var b in polygon)
            {
                if ((a.Z > z) != (b.Z > z))
                {
                    long cross = ((long)b.X - a.X) * (z - a.Z) - ((long)b.Z - a.Z) * (x - a.X);
                    if ((cross > 0) == (b.Z > a.Z)) inside = !inside;
                }
                a = b;
            }
            return inside;
        }

        internal static bool InArena(long x, long y, long z) =>
            y >= 3198156 && y < 3198156 + 1310720 &&
            x is >= int.MinValue and <= int.MaxValue && z is >= int.MinValue and <= int.MaxValue &&
            Contains(Arena, x, z) && !OnBoundary(Gate, x, z) && !Contains(Gate, x, z);

        internal static bool IsLedge(long deathX, long deathY, long deathZ, long x, long y, long z, bool recorded)
        {
            if (!InArena(x, y, z)) return false;
            if (TrialFallPolicy.IsLedge(deathY, x, y, z)) return true;

            // A fall may have already returned the body to the approach from
            // BossC spawn to the gate. Only the current fight's record can
            // override the height check, never the native cross-room history.
            return recorded && deathY >= 3198156 && deathY < 3198156 + 1310720 &&
                deathX is >= -237034208 and <= -236270384 && deathZ is >= -101679544 and <= -100942072 &&
                !InArena(deathX, deathY, deathZ);
        }
    }

    internal enum FallDeathKind { None, RelocatedFall, FailedFall }

    // Nested-safe thread-local fall classification passed between OnCharacterDied
    // and ShouldForceRespawn so a failed ledge lookup preserves native respawn.
    internal readonly record struct FallDeathScope(IntPtr FramePointer, ulong HeroRaw, FallDeathKind Kind)
    {
        internal static FallDeathScope Suspend(ref FallDeathScope current)
        {
            var previous = current;
            current = default;
            return previous;
        }

        internal static FallDeathScope Enter(IntPtr framePointer, ulong heroRaw, FallDeathKind kind) =>
            framePointer != IntPtr.Zero && heroRaw != 0 && kind != FallDeathKind.None
                ? new(framePointer, heroRaw, kind)
                : default;

        internal bool IsFailedFall(IntPtr framePointer, ulong heroRaw) =>
            Kind == FallDeathKind.FailedFall && FramePointer == framePointer && HeroRaw == heroRaw;

        internal bool IsRelocatedFall(IntPtr framePointer, ulong heroRaw) =>
            Kind == FallDeathKind.RelocatedFall && FramePointer == framePointer && HeroRaw == heroRaw;
    }

    // One record per participant. Preserve all Q16.16 bits, including the
    // entity version so a replacement hero never inherits an old fall.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct RushGround
    {
        private int _owner;
        private ulong _hero;
        private int _floor;
        internal int X, Y, Z;

        internal readonly int Owner => _owner;

        internal readonly bool Matches(int owner, ulong hero, int floor) =>
            _owner != 0 && _owner == owner && _hero == hero && _floor == floor;

        internal void Observe(int owner, ulong hero, int floor, long x, long y, long z, bool standing)
        {
            if (!Matches(owner, hero, floor)) this = default;
            if (owner == 0 || hero == 0 || BossRushPolicy.BossNugget(floor) == 0 ||
                !standing || !BossRushFallPolicy.InArena(x, y, z)) return;
            _owner = owner;
            _hero = hero;
            _floor = floor;
            X = (int)x;
            Y = (int)y;
            Z = (int)z;
        }
    }

    // Keep the history in the verified Quantum snapshot, never a local dictionary.
    // The first trial uses this same instance slot with a different ownership tag.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct RushGroundState
    {
        private const ulong Tag = 0x525553484C454401;
        private ulong _tag, _run;
        private RushGround _first, _second, _third, _fourth;

        internal readonly bool Owned => _tag == Tag;
        internal readonly bool HasPoints => _first.Owner != 0;
        internal static RushGroundState Create(ulong run) => new() { _tag = Tag, _run = run };
        internal static Span<RushGround> Slots(ref RushGroundState state) =>
            MemoryMarshal.CreateSpan(ref state._first, 4);

        // The complete 128 bytes travel with the frame. Fill in character order,
        // including on a fresh peer whose active-character traversal differs.
        internal void Record(RushGround point)
        {
            if (point.Owner == 0) return;
            var slots = Slots(ref this);
            for (int i = 0; i < slots.Length; ++i)
            {
                if (slots[i].Owner == 0 || slots[i].Owner == point.Owner)
                {
                    slots[i] = point;
                    return;
                }
                if (slots[i].Owner > point.Owner)
                    (slots[i], point) = (point, slots[i]);
            }
        }

        internal static bool TryRefreshSlot(ref RushGroundState previous, ulong run, int owner, ulong hero, int floor,
            bool alive, bool teleporting, long x, long y, long z, bool standing, out RushGround next)
        {
            previous.TryGet(run, owner, hero, floor, out next);
            if (alive && !teleporting)
                next.Observe(owner, hero, floor, x, y, z, standing);
            return next.Matches(owner, hero, floor);
        }

        internal bool TryGet(ulong run, int owner, ulong hero, int floor, out RushGround result)
        {
            result = default;
            if (!Owned || run == 0 || run != _run) return false;
            foreach (var point in Slots(ref this))
            {
                if (!point.Matches(owner, hero, floor)) continue;
                result = point;
                return true;
            }
            return false;
        }
    }
}
