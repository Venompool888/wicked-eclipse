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
        int QListItemsOffset)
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
            if (QListCountOffset < 0 || QListStrideOffset < 0 || QListItemsOffset < 0) { reason = "Negative QList offsets."; return false; }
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

        public static unsafe bool TryHeal(
            byte* heap,
            int shufflesOffset,
            in ShufflerLayoutSpec layout,
            int[] specificTypes,
            List<HealRecord> healed,
            out string error)
        {
            error = null;
            if (!layout.IsValid(out string layoutError))
            {
                error = layoutError;
                return false;
            }

            try
            {
                Heal(heap, shufflesOffset, layout, specificTypes, healed);
                return true;
            }
            catch (InvalidOperationException ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static unsafe int Heal(
            byte* heap,
            int shufflesOffset,
            in ShufflerLayoutSpec layout,
            int[] specificTypes,
            List<HealRecord> healed)
        {
            if (heap == null) throw new InvalidOperationException("Frame heap base is null.");
            if (shufflesOffset == 0) return 0;
            if (shufflesOffset < 0) throw new InvalidOperationException($"Negative shuffler list offset {shufflesOffset}.");

            byte* header = heap + shufflesOffset;
            int count = *(int*)(header + layout.QListCountOffset);
            int stride = *(int*)(header + layout.QListStrideOffset);
            int items = *(int*)(header + layout.QListItemsOffset);

            if (count < 0 || count > MaxEntries) throw new InvalidOperationException($"Shuffler entry count {count} out of range.");
            if (count == 0) return 0;
            if (stride != layout.EntrySize || items <= 0)
            {
                throw new InvalidOperationException($"Shuffler list layout stride={stride} expected={layout.EntrySize} items={items}.");
            }

            var plan = new List<HealRecord>();
            for (int i = 0; i < count; i++)
            {
                byte* entry = heap + items + (long)stride * i;
                int key = *(int*)(entry + layout.EntryKeyOffset);
                if (key == 0) continue;

                byte* listBase = entry + layout.EntryListOffset;
                int listType = *(int*)(listBase + layout.ListFloorTypeOffset);
                int readIndex = *(int*)(listBase + layout.ListReadIndexOffset);
                int floorsOffset = *(int*)(listBase + layout.ListShuffledFloorsOffset);

                int floorCount = 0;
                if (floorsOffset < 0) throw new InvalidOperationException($"Negative floor list offset for type {key}.");
                if (floorsOffset > 0)
                {
                    byte* floorHeader = heap + floorsOffset;
                    floorCount = *(int*)(floorHeader + layout.QListCountOffset);
                    int floorStride = *(int*)(floorHeader + layout.QListStrideOffset);
                    if (floorCount < 0 || floorCount > MaxFloors || (floorCount > 0 && floorStride != layout.GeneratedEntrySize))
                    {
                        throw new InvalidOperationException($"Floor list layout type={key} count={floorCount} stride={floorStride} expected={layout.GeneratedEntrySize}.");
                    }
                }

                Decision decision = Classify(key, floorCount, readIndex, Contains(specificTypes, key));
                if (decision.Action == HealAction.Keep) continue;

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
                byte* entry = heap + items + (long)stride * i;
                HealAction action = next < plan.Count && plan[next].Index == i ? plan[next++].Action : HealAction.Keep;
                if (action == HealAction.Orphan) continue;

                if (action == HealAction.ResetIndex)
                {
                    *(int*)(entry + layout.EntryListOffset + layout.ListReadIndexOffset) = 0;
                }

                if (write != i)
                {
                    byte* to = heap + items + (long)stride * write;
                    Buffer.MemoryCopy(entry, to, layout.EntrySize, layout.EntrySize);
                }

                write++;
            }

            for (int i = write; i < count; i++)
            {
                byte* vacated = heap + items + (long)stride * i;
                new Span<byte>(vacated, layout.EntrySize).Clear();
            }

            *(int*)(header + layout.QListCountOffset) = write;
            healed?.AddRange(plan);
            return plan.Count;
        }
    }
}
