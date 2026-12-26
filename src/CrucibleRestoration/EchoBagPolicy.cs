using System;
using System.Runtime.InteropServices;

namespace CrucibleRestoration
{
    internal enum EchoBagPhase : ushort { Fallen, AtCheckpoint, Returned }

    // Q24.8 is sufficient for both the view and a deterministic one-unit pickup radius.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct EchoBag
    {
        internal int Owner;
        internal ushort Floor;
        internal EchoBagPhase Phase;
        internal int Amount;
        internal int X, Y, Z;
        internal int BoonOffset;

        internal static EchoBag Drop(int owner, int floor, int balance, long x, long y, long z, int boonOffset = 0)
        {
            if (owner <= 0 || floor <= 0 || floor > ushort.MaxValue || (balance <= 0 && boonOffset == 0))
                return default;
            return new EchoBag
            {
                Owner = owner, Floor = (ushort)floor, Amount = Math.Max(0, balance), BoonOffset = boonOffset,
                X = checked((int)(x >> 8)), Y = checked((int)(y >> 8)), Z = checked((int)(z >> 8))
            };
        }

        internal void Respawn(bool cleared)
        {
            if (Phase == EchoBagPhase.Returned) return;
            if (!cleared) this = default;
            else if (Phase == EchoBagPhase.Fallen) Phase = EchoBagPhase.AtCheckpoint;
        }

        internal int Return(int floor)
        {
            if (Phase != EchoBagPhase.AtCheckpoint || floor <= 0) return 0;
            int offset = BoonOffset;
            BoonOffset = 0;
            if (floor != Floor || Amount == 0) this = default;
            else Phase = EchoBagPhase.Returned;
            return offset;
        }

        internal readonly bool TryCollect(int owner, int floor, bool ready, long x, long y, long z,
            int balance, out int updated)
        {
            updated = balance;
            if (!ready || Phase != EchoBagPhase.Returned || Owner != owner || Floor != floor ||
                Amount <= 0 || balance < 0 || balance > int.MaxValue - Amount) return false;
            long dx = (x >> 8) - X, dy = (y >> 8) - Y, dz = (z >> 8) - Z;
            if (dx is < -256 or > 256 || dz is < -256 or > 256 || dy is < -256 or > 256 ||
                dx * dx + dz * dz > 256 * 256) return false;
            updated = balance + Amount;
            return true;
        }
    }

    // Four player records fit the engine's 128-byte instance data component.
    // The tag distinguishes our records from data owned by another system.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct EchoRecoveryState
    {
        private const ulong Tag = 0x4543484F42414701;
        private ulong _tag;
        internal ulong Run;
        private EchoBag _first, _second, _third, _fourth;

        internal readonly bool Owned => _tag == Tag;
        internal static EchoRecoveryState Create(ulong run) => new() { _tag = Tag, Run = run };

        internal static Span<EchoBag> Slots(ref EchoRecoveryState state) =>
            MemoryMarshal.CreateSpan(ref state._first, 4);

        internal static int Find(Span<EchoBag> slots, int owner, bool allocate = false)
        {
            if (owner <= 0) return -1;
            int free = -1;
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i].Owner == owner) return i;
                if (allocate && slots[i].Owner == 0 && free < 0) free = i;
            }
            return free;
        }
    }
}
