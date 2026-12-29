using System;
using System.Collections.Generic;

namespace DarakDualBoss;

// Remember only numerical identities. Never keep a previous Frame, storage
// wrapper, asset or callback alive in order to handle a later OnInit.
internal sealed class DarakAssetReceipt
{
    private readonly IntPtr _storage;
    private readonly List<(long Key, int Index, IntPtr Identity)> _slots = new();
    private bool _missing;

    internal DarakAssetReceipt(IntPtr storage) => _storage = storage;
    internal bool Empty => _slots.Count == 0;
    internal bool Complete => !_missing && !Empty && _storage != IntPtr.Zero;

    internal void Record(long key, int index, IntPtr identity)
    {
        if (index <= 0 || identity == IntPtr.Zero)
        {
            _missing = true;
            return;
        }
        _slots.Add((key, index, identity));
    }

    internal bool Matches(DarakAssetReceipt previous)
    {
        if (!Complete || previous == null || !previous.Complete || _storage != previous._storage ||
            _slots.Count != previous._slots.Count) return false;
        for (int i = 0; i < _slots.Count; ++i)
            if (_slots[i] != previous._slots[i]) return false;
        return true;
    }
}
