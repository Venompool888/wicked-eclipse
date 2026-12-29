using System;
using System.Collections.Generic;

namespace CrucibleRestoration
{
    public readonly record struct ShufflerLayoutSpec(
        int StateFloorShufflerOffset,
        int ShufflerListPtrOffset,
        int EntrySize,
        int EntryKeyOffset,
        int EntryListOffset,
        int ListSize,
        int ListFloorTypeOffset,
        int ListReadIndexOffset,
        int ListShuffledFloorsOffset,
        int GeneratedEntrySize,
        int QListCountOffset,
        int QListStrideOffset,
        int QListItemsOffset,
        int QListCapacityOffset = 4)
    {
        public bool IsValid(out string reason)
        {
            if (StateFloorShufflerOffset < 0) { reason = "Negative FloorShuffler offset."; return false; }
            if (ShufflerListPtrOffset < 0) { reason = "Negative FloorTypeShuffles offset."; return false; }
            if (EntrySize < 8 || EntrySize > 256) { reason = $"Unexpected FloorTypeShufflerEntry size {EntrySize}."; return false; }
            if (EntryKeyOffset < 0 || EntryKeyOffset + 4 > EntrySize) { reason = "Invalid EntryKeyOffset."; return false; }
            if (ListSize < 12 || ListSize > EntrySize) { reason = $"Invalid ShuffledFloorTypeList size {ListSize} vs entry {EntrySize}."; return false; }
            if (EntryListOffset < 0 || EntryListOffset + ListSize > EntrySize) { reason = "Invalid EntryListOffset."; return false; }
            if (ListFloorTypeOffset < 0 || ListFloorTypeOffset + 4 > ListSize) { reason = "Invalid ListFloorTypeOffset."; return false; }
            if (ListReadIndexOffset < 0 || ListReadIndexOffset + 4 > ListSize) { reason = "Invalid ListReadIndexOffset."; return false; }
            if (ListShuffledFloorsOffset < 0 || ListShuffledFloorsOffset + 4 > ListSize) { reason = "Invalid ListShuffledFloorsOffset."; return false; }
            if (GeneratedEntrySize < 4 || GeneratedEntrySize > 256) { reason = $"Unexpected GeneratedEntrySize {GeneratedEntrySize}."; return false; }
            if (QListCountOffset < 0 || QListCapacityOffset < 0 || QListStrideOffset < 0 || QListItemsOffset < 0)
            {
                reason = "Negative QList offsets.";
                return false;
            }
            reason = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// Pure rules and dynamically-offsetted raw-layout walker for Quantum's FloorTypeShuffler.
    /// Prevents "Impossible shuffle" crashes when switching playlists or repeating in-realm Crucible runs.
    /// </summary>
    public static class FloorShufflerGuardPolicy
    {
        public const int MaxEntries = 256;
        public const int MaxFloors = 4096;

        public enum HealAction { Keep, Orphan, ResetIndex }
        public enum HealReason { None, Empty, OutOfRange, SpecificEntry }

        public readonly record struct Decision(HealAction Action, HealReason Reason);

        public struct HealRecord
        {
            public int Index;
            public int Key;
            public int ListType;
            public int Count;
            public int ReadIndex;
            public HealAction Action;
            public HealReason Reason;
        }

        public static Decision Classify(int key, int count, int readIndex, bool specificType)
        {
            if (key == 0) return new Decision(HealAction.Keep, HealReason.None);
            if (count <= 0) return new Decision(HealAction.Orphan, HealReason.Empty);
            if (specificType) return new Decision(HealAction.Orphan, HealReason.SpecificEntry);
            if (readIndex < 0 || readIndex >= count) return new Decision(HealAction.ResetIndex, HealReason.OutOfRange);
            return new Decision(HealAction.Keep, HealReason.None);
        }

        public static int SpecificType(bool randomizedFromType, int entryFloorType, int resolvedFloorType)
        {
            if (randomizedFromType) return 0;
            return resolvedFloorType > 0 ? resolvedFloorType : entryFloorType;
        }

        public static bool Contains(int[] types, int type)
        {
            if (types == null || type == 0) return false;
            for (int i = 0; i < types.Length; i++)
            {
                if (types[i] == type) return true;
            }
            return false;
        }

        public static int MixedType(int[] randomTypes, int[] specificTypes)
        {
            if (randomTypes == null || specificTypes == null) return 0;
            foreach (int type in randomTypes)
            {
                if (type != 0 && Contains(specificTypes, type)) return type;
            }
            return 0;
        }

        public static string Format(HealRecord record)
        {
            string action = record.Action switch
            {
                HealAction.Orphan => "orphan",
                HealAction.ResetIndex => "reset-index",
                _ => "keep",
            };
            string reason = record.Reason switch
            {
                HealReason.Empty => "empty",
                HealReason.OutOfRange => "out-of-range",
                HealReason.SpecificEntry => "specific-entry",
                _ => "none",
            };
            return $"[floor-shuffler] HEALED type={record.Key} count={record.Count} readIndex={record.ReadIndex} action={action} reason={reason} entry={record.Index}";
        }

        public unsafe delegate byte* HeapPointerResolver(int ptrOffset);

        public static unsafe bool TryHeal(
            HeapPointerResolver resolveList,
            HeapPointerResolver resolveBuffer,
            int shufflesOffset,
            in ShufflerLayoutSpec layout,
            int[] specificTypes,
            List<HealRecord> healed,
            out string error,
            Action<int> releaseOrphanedFloorList = null)
        {
            error = null;
            if (!layout.IsValid(out string layoutError))
            {
                error = layoutError;
                return false;
            }

            try
            {
                Heal(resolveList, resolveBuffer, shufflesOffset, layout, specificTypes, healed, releaseOrphanedFloorList);
                return true;
            }
            catch (InvalidOperationException ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static unsafe bool TryHeal(
            byte* heap,
            int shufflesOffset,
            in ShufflerLayoutSpec layout,
            int[] specificTypes,
            List<HealRecord> healed,
            out string error,
            Action<int> releaseOrphanedFloorList = null)
        {
            if (heap == null)
            {
                error = "Frame heap base is null.";
                return false;
            }
            HeapPointerResolver flat = off => heap + off;
            return TryHeal(flat, flat, shufflesOffset, layout, specificTypes, healed, out error, releaseOrphanedFloorList);
        }

        public static unsafe int Heal(
            byte* heap,
            int shufflesOffset,
            in ShufflerLayoutSpec layout,
            int[] specificTypes,
            List<HealRecord> healed,
            Action<int> releaseOrphanedFloorList = null)
        {
            if (heap == null) throw new InvalidOperationException("Frame heap base is null.");
            HeapPointerResolver flat = off => heap + off;
            return Heal(flat, flat, shufflesOffset, layout, specificTypes, healed, releaseOrphanedFloorList);
        }

        // Resolves every QList header and backing buffer individually so Quantum's
        // segmented PageBasedHeap (multi-segment encoded Ptr values) is never indexed
        // as a single contiguous base + offset allocation.
        public static unsafe int Heal(
            HeapPointerResolver resolveList,
            HeapPointerResolver resolveBuffer,
            int shufflesOffset,
            in ShufflerLayoutSpec layout,
            int[] specificTypes,
            List<HealRecord> healed,
            Action<int> releaseOrphanedFloorList = null)
        {
            if (resolveList == null || resolveBuffer == null)
                throw new InvalidOperationException("Heap pointer resolvers must not be null.");
            if (shufflesOffset == 0) return 0;
            if (shufflesOffset < 0 || (shufflesOffset & 3) != 0)
                throw new InvalidOperationException($"Invalid shuffler list offset {shufflesOffset}.");

            byte* header = resolveList(shufflesOffset);
            if (header == null)
                throw new InvalidOperationException($"ResolveList returned null for shuffler offset {shufflesOffset}.");

            int count = *(int*)(header + layout.QListCountOffset);
            int capacity = *(int*)(header + layout.QListCapacityOffset);
            int stride = *(int*)(header + layout.QListStrideOffset);
            int items = *(int*)(header + layout.QListItemsOffset);

            if (count < 0 || count > MaxEntries)
                throw new InvalidOperationException($"Shuffler entry count {count} out of range.");
            if (capacity < 0 || count > capacity)
                throw new InvalidOperationException($"Shuffler entry count {count} exceeds capacity {capacity}.");
            if (count == 0) return 0;
            if (stride != layout.EntrySize || items <= 0 || (items & 3) != 0)
            {
                throw new InvalidOperationException($"Shuffler list layout stride={stride} expected={layout.EntrySize} items={items}.");
            }

            byte* entriesBase = resolveBuffer(items);
            if (entriesBase == null)
                throw new InvalidOperationException($"ResolveBuffer returned null for shuffler items offset {items}.");

            var plan = new List<HealRecord>();
            var orphanedFloorLists = new List<int>();
            for (int i = 0; i < count; i++)
            {
                byte* entry = entriesBase + (long)stride * i;
                int key = *(int*)(entry + layout.EntryKeyOffset);
                if (key == 0) continue;

                byte* listBase = entry + layout.EntryListOffset;
                int listType = *(int*)(listBase + layout.ListFloorTypeOffset);
                int readIndex = *(int*)(listBase + layout.ListReadIndexOffset);
                int floorsOffset = *(int*)(listBase + layout.ListShuffledFloorsOffset);

                int floorCount = 0;
                if (floorsOffset < 0 || (floorsOffset != 0 && (floorsOffset & 3) != 0))
                    throw new InvalidOperationException($"Invalid floor list offset {floorsOffset} for type {key}.");
                if (floorsOffset > 0)
                {
                    byte* floorHeader = resolveList(floorsOffset);
                    if (floorHeader == null)
                        throw new InvalidOperationException($"ResolveList returned null for floor list offset {floorsOffset} (type {key}).");
                    floorCount = *(int*)(floorHeader + layout.QListCountOffset);
                    int floorCapacity = *(int*)(floorHeader + layout.QListCapacityOffset);
                    int floorStride = *(int*)(floorHeader + layout.QListStrideOffset);
                    if (floorCount < 0 || floorCount > MaxFloors ||
                        floorCapacity < 0 || floorCount > floorCapacity ||
                        (floorCount > 0 && floorStride != layout.GeneratedEntrySize))
                    {
                        throw new InvalidOperationException($"Floor list layout type={key} count={floorCount} capacity={floorCapacity} stride={floorStride} expected={layout.GeneratedEntrySize}.");
                    }
                }

                Decision decision = Classify(key, floorCount, readIndex, Contains(specificTypes, key));
                if (decision.Action == HealAction.Keep) continue;

                if (decision.Action == HealAction.Orphan && floorsOffset > 0)
                    orphanedFloorLists.Add(floorsOffset);

                plan.Add(new HealRecord
                {
                    Index = i,
                    Key = key,
                    ListType = listType,
                    Count = floorCount,
                    ReadIndex = readIndex,
                    Action = decision.Action,
                    Reason = decision.Reason,
                });
            }

            if (plan.Count == 0) return 0;

            int write = 0;
            int next = 0;
            for (int i = 0; i < count; i++)
            {
                byte* entry = entriesBase + (long)stride * i;
                HealAction action = next < plan.Count && plan[next].Index == i ? plan[next++].Action : HealAction.Keep;
                if (action == HealAction.Orphan) continue;

                if (action == HealAction.ResetIndex)
                {
                    *(int*)(entry + layout.EntryListOffset + layout.ListReadIndexOffset) = 0;
                }

                if (write != i)
                {
                    byte* to = entriesBase + (long)stride * write;
                    Buffer.MemoryCopy(entry, to, layout.EntrySize, layout.EntrySize);
                }

                write++;
            }

            for (int i = write; i < count; i++)
            {
                byte* vacated = entriesBase + (long)stride * i;
                new Span<byte>(vacated, layout.EntrySize).Clear();
            }

            *(int*)(header + layout.QListCountOffset) = write;

            // Only invoke an explicitly verified native release helper after compaction succeeds.
            if (releaseOrphanedFloorList != null)
            {
                for (int i = 0; i < orphanedFloorLists.Count; i++)
                    releaseOrphanedFloorList(orphanedFloorLists[i]);
            }

            healed?.AddRange(plan);
            return plan.Count;
        }
    }
}
