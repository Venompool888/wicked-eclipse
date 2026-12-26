using System;
using System.Runtime.InteropServices;

namespace CrucibleRestoration
{
    // Header followed by the active instances and then the independent purchase
    // history. Both arrays contain value types only. No native addresses survive a frame.
    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct BoonArchive
    {
        private const ulong Tag = 0x4543484F42554601;
        private readonly ulong _tag, _run;
        private readonly int _owner;
        internal readonly int Active, Purchases, Limit;

        internal BoonArchive(ulong run, int owner, int active, int purchases, int limit)
        {
            _tag = Tag;
            _run = run;
            _owner = owner;
            Active = active;
            Purchases = purchases;
            Limit = limit;
        }

        internal bool Matches(ulong run, int owner) =>
            _tag == Tag && _run == run && run != 0 && _owner == owner && owner > 0 &&
            Active >= 0 && Purchases >= 0 && (Active > 0 || Purchases > 0);

        internal const int InstanceBytes = 72, PurchaseBytes = 8;

        internal unsafe int Size => checked(sizeof(BoonArchive) + Active * InstanceBytes + Purchases * PurchaseBytes);

        internal static unsafe Span<byte> Instances(BoonArchive* data) =>
            new Span<byte>(data + 1, checked(data->Active * InstanceBytes));

        internal static unsafe Span<byte> History(BoonArchive* data) =>
            new Span<byte>((byte*)(data + 1) + checked(data->Active * InstanceBytes), checked(data->Purchases * PurchaseBytes));
    }
}
