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
            EntrySize: 32,
            EntryKeyOffset: 0x0,
            EntryListOffset: 0x4,
            ListSize: 28,
            ListFloorTypeOffset: 0x0,
            ListReadIndexOffset: 0x4,
            ListShuffledFloorsOffset: 0x8,
            GeneratedEntrySize: 32,
            QListCountOffset: 0,
            QListStrideOffset: 8,
            QListItemsOffset: 12);

        private static void WriteQListHeader(byte* ptr, int count, int capacity, int stride, int itemsOffset)
        {
            *(int*)(ptr + 0) = count;
            *(int*)(ptr + 4) = capacity;
            *(int*)(ptr + 8) = stride;
            *(int*)(ptr + 12) = itemsOffset;
        }

        [Fact]
        public void TryHeal_OrphansEmptyAndSpecificEntries_ResetsOutOfRange_CompactsOpenBetaLayout()
        {
            var layout = OpenBetaLikeLayout();
            Assert.True(layout.IsValid(out _));

            byte[] heapBytes = new byte[2048];
            fixed (byte* heap = heapBytes)
            {
                const int shufflesHeaderOff = 64;
                const int entriesItemsOff = 128; // 4 entries * 32 bytes = 128..256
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
                // Sentinel in tail bytes of OpenBeta 28-byte ShuffledFloorTypeList to verify full 32B copy on compaction.
                *(int*)(e3 + 28) = 0x12345678;

                var healed = new List<FloorShufflerGuardPolicy.HealRecord>();
                bool ok = FloorShufflerGuardPolicy.TryHeal(heap, shufflesHeaderOff, layout, new[] { 6 }, healed, out string err);

                Assert.True(ok, err);
                Assert.Null(err);
                Assert.Equal(3, healed.Count);

                // Compacted count should be 2 (Entry 0 + Entry 3).
                Assert.Equal(2, *(int*)(heap + shufflesHeaderOff + layout.QListCountOffset));

                // Slot 0 remains Arena(2), readIndex=3
                byte* s0 = heap + entriesItemsOff + 0 * layout.EntrySize;
                Assert.Equal(2, *(int*)(s0 + layout.EntryKeyOffset));
                Assert.Equal(3, *(int*)(s0 + layout.EntryListOffset + layout.ListReadIndexOffset));

                // Slot 1 is compacted Checkpoint(5) with readIndex reset to 0 and tail sentinel preserved
                byte* s1 = heap + entriesItemsOff + 1 * layout.EntrySize;
                Assert.Equal(5, *(int*)(s1 + layout.EntryKeyOffset));
                Assert.Equal(0, *(int*)(s1 + layout.EntryListOffset + layout.ListReadIndexOffset));
                Assert.Equal(0x12345678, *(int*)(s1 + 28));

                // Vacated slots 2 and 3 must be zeroed
                byte* s2 = heap + entriesItemsOff + 2 * layout.EntrySize;
                Assert.Equal(0, *(int*)(s2 + layout.EntryKeyOffset));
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
                WriteQListHeader(heap + shufflesHeaderOff, count: 1, capacity: 1, stride: 16 /* wrong! */, itemsOffset: 128);
                *(int*)(heap + 128) = 2;

                var healed = new List<FloorShufflerGuardPolicy.HealRecord>();
                bool ok = FloorShufflerGuardPolicy.TryHeal(heap, shufflesHeaderOff, layout, null, healed, out string err);

                Assert.False(ok);
                Assert.Contains("stride", err);
                Assert.Empty(healed);
                Assert.Equal(1, *(int*)(heap + shufflesHeaderOff));
                Assert.Equal(2, *(int*)(heap + 128));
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
