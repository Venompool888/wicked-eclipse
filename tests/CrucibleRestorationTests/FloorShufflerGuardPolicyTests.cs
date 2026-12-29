using System;
using System.Collections.Generic;
using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed unsafe class FloorShufflerGuardPolicyTests
    {
        private static ShufflerLayoutSpec OpenBetaLikeLayout() => new ShufflerLayoutSpec(
            StateFloorShufflerOffset: 0x2C,
            ShufflerListPtrOffset: 0x0,
            EntrySize: 16,
            EntryKeyOffset: 12,
            EntryListOffset: 0,
            ListSize: 12,
            ListFloorTypeOffset: 0,
            ListReadIndexOffset: 4,
            ListShuffledFloorsOffset: 8,
            GeneratedEntrySize: 32,
            QListCountOffset: 0,
            QListStrideOffset: 8,
            QListItemsOffset: 12,
            QListCapacityOffset: 4);

        private static void WriteQListHeader(byte* ptr, int count, int capacity, int stride, int itemsOffset)
        {
            *(int*)(ptr + 0) = count;
            *(int*)(ptr + 4) = capacity;
            *(int*)(ptr + 8) = stride;
            *(int*)(ptr + 12) = itemsOffset;
        }

        [Fact]
        public void TryHeal_OrphansEmptyAndSpecificEntries_ResetsOutOfRange_CompactsOpenBetaUnboxedLayout()
        {
            var layout = OpenBetaLikeLayout();
            Assert.True(layout.IsValid(out _));

            byte[] heapBytes = new byte[2048];
            fixed (byte* heap = heapBytes)
            {
                const int shufflesHeaderOff = 64;
                const int entriesItemsOff = 128; // 4 entries * 16 bytes = 128..192
                WriteQListHeader(heap + shufflesHeaderOff, count: 4, capacity: 4, stride: layout.EntrySize, itemsOffset: entriesItemsOff);

                // Floor list buffers for each entry:
                // Entry 0: Arena(2), healthy count=15, readIndex=3 -> KEEP
                const int floor0Off = 320;
                WriteQListHeader(heap + floor0Off, count: 15, capacity: 15, stride: layout.GeneratedEntrySize, itemsOffset: 512);
                byte* e0 = heap + entriesItemsOff + 0 * layout.EntrySize;
                *(int*)(e0 + layout.EntryKeyOffset) = 2;
                *(int*)(e0 + layout.EntryListOffset + layout.ListFloorTypeOffset) = 2;
                *(int*)(e0 + layout.EntryListOffset + layout.ListReadIndexOffset) = 3;
                *(int*)(e0 + layout.EntryListOffset + layout.ListShuffledFloorsOffset) = floor0Off;

                // Entry 1: Reward(4), empty count=0 -> ORPHAN (Empty)
                const int floor1Off = 352;
                WriteQListHeader(heap + floor1Off, count: 0, capacity: 4, stride: layout.GeneratedEntrySize, itemsOffset: 0);
                byte* e1 = heap + entriesItemsOff + 1 * layout.EntrySize;
                *(int*)(e1 + layout.EntryKeyOffset) = 4;
                *(int*)(e1 + layout.EntryListOffset + layout.ListFloorTypeOffset) = 4;
                *(int*)(e1 + layout.EntryListOffset + layout.ListReadIndexOffset) = 0;
                *(int*)(e1 + layout.EntryListOffset + layout.ListShuffledFloorsOffset) = floor1Off;

                // Entry 2: Boss(6), count=2, specificType=true -> ORPHAN (SpecificEntry)
                const int floor2Off = 384;
                WriteQListHeader(heap + floor2Off, count: 2, capacity: 2, stride: layout.GeneratedEntrySize, itemsOffset: 1024);
                byte* e2 = heap + entriesItemsOff + 2 * layout.EntrySize;
                *(int*)(e2 + layout.EntryKeyOffset) = 6;
                *(int*)(e2 + layout.EntryListOffset + layout.ListFloorTypeOffset) = 6;
                *(int*)(e2 + layout.EntryListOffset + layout.ListReadIndexOffset) = 0;
                *(int*)(e2 + layout.EntryListOffset + layout.ListShuffledFloorsOffset) = floor2Off;

                // Entry 3: Checkpoint(5), count=3, readIndex=3 (out-of-range) -> RESET INDEX to 0
                const int floor3Off = 416;
                WriteQListHeader(heap + floor3Off, count: 3, capacity: 3, stride: layout.GeneratedEntrySize, itemsOffset: 1152);
                byte* e3 = heap + entriesItemsOff + 3 * layout.EntrySize;
                *(int*)(e3 + layout.EntryKeyOffset) = 5;
                *(int*)(e3 + layout.EntryListOffset + layout.ListFloorTypeOffset) = 5;
                *(int*)(e3 + layout.EntryListOffset + layout.ListReadIndexOffset) = 3;
                *(int*)(e3 + layout.EntryListOffset + layout.ListShuffledFloorsOffset) = floor3Off;

                var healed = new List<FloorShufflerGuardPolicy.HealRecord>();
                var released = new List<int>();
                bool ok = FloorShufflerGuardPolicy.TryHeal(heap, shufflesHeaderOff, layout, new[] { 6 }, healed, out string err, released.Add);

                Assert.True(ok, err);
                Assert.Null(err);
                Assert.Equal(3, healed.Count);
                Assert.Equal(new[] { floor1Off, floor2Off }, released);

                // Compacted count should be 2 (Entry 0 + Entry 3).
                Assert.Equal(2, *(int*)(heap + shufflesHeaderOff + layout.QListCountOffset));

                // Slot 0 remains Arena(2), readIndex=3
                byte* s0 = heap + entriesItemsOff + 0 * layout.EntrySize;
                Assert.Equal(2, *(int*)(s0 + layout.EntryKeyOffset));
                Assert.Equal(3, *(int*)(s0 + layout.EntryListOffset + layout.ListReadIndexOffset));

                // Slot 1 is compacted Checkpoint(5) with readIndex reset to 0 and floor pointer preserved
                byte* s1 = heap + entriesItemsOff + 1 * layout.EntrySize;
                Assert.Equal(5, *(int*)(s1 + layout.EntryKeyOffset));
                Assert.Equal(0, *(int*)(s1 + layout.EntryListOffset + layout.ListReadIndexOffset));
                Assert.Equal(floor3Off, *(int*)(s1 + layout.EntryListOffset + layout.ListShuffledFloorsOffset));

                // Vacated slots 2 and 3 must be zeroed
                byte* s2 = heap + entriesItemsOff + 2 * layout.EntrySize;
                Assert.Equal(0, *(int*)(s2 + layout.EntryKeyOffset));
            }
        }

        [Fact]
        public void TryHeal_ResolvesSegmentedBuffersIndependentlyWithoutFlatHeapMath()
        {
            var layout = OpenBetaLikeLayout();
            byte[] headerSeg = new byte[64];
            byte[] itemsSeg = new byte[64];
            byte[] floor0Seg = new byte[32];
            byte[] floor1Seg = new byte[32];
            const int headerHandle = 0x100004;
            const int itemsHandle = 0x200008;
            const int floor0Handle = 0x300010;
            const int floor1Handle = 0x400014;

            fixed (byte* h = headerSeg)
            fixed (byte* it = itemsSeg)
            fixed (byte* f0 = floor0Seg)
            fixed (byte* f1 = floor1Seg)
            {
                WriteQListHeader(h, count: 2, capacity: 2, stride: layout.EntrySize, itemsOffset: itemsHandle);
                WriteQListHeader(f0, count: 0, capacity: 2, stride: layout.GeneratedEntrySize, itemsOffset: 0);
                WriteQListHeader(f1, count: 4, capacity: 4, stride: layout.GeneratedEntrySize, itemsOffset: 0x500004);

                *(int*)(it + 0 + layout.EntryKeyOffset) = 4;
                *(int*)(it + 0 + layout.ListFloorTypeOffset) = 4;
                *(int*)(it + 0 + layout.ListReadIndexOffset) = 0;
                *(int*)(it + 0 + layout.ListShuffledFloorsOffset) = floor0Handle;

                *(int*)(it + layout.EntrySize + layout.EntryKeyOffset) = 5;
                *(int*)(it + layout.EntrySize + layout.ListFloorTypeOffset) = 5;
                *(int*)(it + layout.EntrySize + layout.ListReadIndexOffset) = 9;
                *(int*)(it + layout.EntrySize + layout.ListShuffledFloorsOffset) = floor1Handle;

                byte* headerPtr = h;
                byte* itemsPtr = it;
                byte* floor0Ptr = f0;
                byte* floor1Ptr = f1;

                FloorShufflerGuardPolicy.HeapPointerResolver resolveList = off => off switch
                {
                    headerHandle => headerPtr,
                    floor0Handle => floor0Ptr,
                    floor1Handle => floor1Ptr,
                    _ => null,
                };
                FloorShufflerGuardPolicy.HeapPointerResolver resolveBuffer = off => off == itemsHandle ? itemsPtr : null;

                var healed = new List<FloorShufflerGuardPolicy.HealRecord>();
                bool ok = FloorShufflerGuardPolicy.TryHeal(resolveList, resolveBuffer, headerHandle, layout, null, healed, out string err);

                Assert.True(ok, err);
                Assert.Equal(2, healed.Count);
                Assert.Equal(1, *(int*)h);
                Assert.Equal(5, *(int*)(it + layout.EntryKeyOffset));
                Assert.Equal(0, *(int*)(it + layout.ListReadIndexOffset));
                Assert.Equal(0, *(int*)(it + layout.EntrySize + layout.EntryKeyOffset));
            }
        }

        [Fact]
        public void TryHeal_RejectsCountExceedingCapacityWithoutModifyingHeap()
        {
            var layout = OpenBetaLikeLayout();
            byte[] heapBytes = new byte[512];
            fixed (byte* heap = heapBytes)
            {
                const int shufflesHeaderOff = 64;
                WriteQListHeader(heap + shufflesHeaderOff, count: 3, capacity: 2, stride: layout.EntrySize, itemsOffset: 128);
                *(int*)(heap + 128 + layout.EntryKeyOffset) = 2;

                var healed = new List<FloorShufflerGuardPolicy.HealRecord>();
                bool ok = FloorShufflerGuardPolicy.TryHeal(heap, shufflesHeaderOff, layout, null, healed, out string err);

                Assert.False(ok);
                Assert.Contains("capacity", err);
                Assert.Empty(healed);
                Assert.Equal(3, *(int*)(heap + shufflesHeaderOff));
            }
        }

        [Fact]
        public void TryHeal_RejectsCorruptStrideWithoutModifyingHeap()
        {
            var layout = OpenBetaLikeLayout();
            byte[] heapBytes = new byte[512];
            fixed (byte* heap = heapBytes)
            {
                const int shufflesHeaderOff = 64;
                WriteQListHeader(heap + shufflesHeaderOff, count: 1, capacity: 1, stride: 32 /* wrong! */, itemsOffset: 128);
                *(int*)(heap + 128 + layout.EntryKeyOffset) = 2;

                var healed = new List<FloorShufflerGuardPolicy.HealRecord>();
                bool ok = FloorShufflerGuardPolicy.TryHeal(heap, shufflesHeaderOff, layout, null, healed, out string err);

                Assert.False(ok);
                Assert.Contains("stride", err);
                Assert.Empty(healed);
                Assert.Equal(1, *(int*)(heap + shufflesHeaderOff));
                Assert.Equal(2, *(int*)(heap + 128 + layout.EntryKeyOffset));
            }
        }

        [Fact]
        public void LayoutSpec_RejectsInvalidSizesAndOffsets()
        {
            var bad = OpenBetaLikeLayout() with { ListSize = 64 };
            Assert.False(bad.IsValid(out _));
        }
    }
}
