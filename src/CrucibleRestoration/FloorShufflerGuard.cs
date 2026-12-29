using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Il2CppQuantum;
using Il2CppQuantum.Collections;

namespace CrucibleRestoration
{
    /// <summary>
    /// Runtime IL2CPP layout verification and execution bridge for FloorShufflerGuardPolicy.
    /// Dynamically queries field offsets and value sizes from OpenBeta IL2CPP metadata before touching frame heap memory.
    /// </summary>
    internal static class FloorShufflerGuard
    {
        private const int MaxPlaylistEntries = 64;
        private static bool _layoutInitialized;
        private static bool _layoutVerified;
        private static ShufflerLayoutSpec _layout;
        private static string _layoutFailureReason = "Not initialized.";

        internal static bool VerifyLayout(out string summary)
        {
            if (_layoutInitialized)
            {
                summary = _layoutVerified ? FormatLayout(_layout) : _layoutFailureReason;
                return _layoutVerified;
            }

            _layoutInitialized = true;
            try
            {
                int stateShufflerOffset = RequireFieldOffset<InfiniteDungeonStateComponent>("FloorShuffler");
                int shufflerPtrOffset = RequireFieldOffset<FloorTypeShuffler>("FloorTypeShuffles");
                int entrySize = RequireValueSize<FloorTypeShufflerEntry>();
                int entryKeyOffset = RequireFieldOffset<FloorTypeShufflerEntry>("FloorType");
                int entryListOffset = RequireFieldOffset<FloorTypeShufflerEntry>("ShuffledList");
                int listSize = RequireValueSize<ShuffledFloorTypeList>();
                int listFloorTypeOffset = RequireFieldOffset<ShuffledFloorTypeList>("FloorType");
                int listReadIndexOffset = RequireFieldOffset<ShuffledFloorTypeList>("ReadIndex");
                int listShuffledFloorsOffset = RequireFieldOffset<ShuffledFloorTypeList>("ShuffledFloors");
                int genEntrySize = RequireValueSize<InfiniteDungeonGeneratedPlaylistEntry>();
                int qlistCountOffset = RequireFieldOffset<QListInternal>("_count");
                int qlistItemsOffset = RequireFieldOffset<QListInternal>("_items");
                int qbufLengthOffset = RequireFieldOffset<QBuffer>("Length");
                int qbufStrideOffset = RequireFieldOffset<QBuffer>("Stride");
                int qbufPtrOffset = RequireFieldOffset<QBuffer>("Ptr");

                var spec = new ShufflerLayoutSpec(
                    StateFloorShufflerOffset: stateShufflerOffset,
                    ShufflerListPtrOffset: shufflerPtrOffset,
                    EntrySize: entrySize,
                    EntryKeyOffset: entryKeyOffset,
                    EntryListOffset: entryListOffset,
                    ListSize: listSize,
                    ListFloorTypeOffset: listFloorTypeOffset,
                    ListReadIndexOffset: listReadIndexOffset,
                    ListShuffledFloorsOffset: listShuffledFloorsOffset,
                    GeneratedEntrySize: genEntrySize,
                    QListCountOffset: qlistCountOffset,
                    QListStrideOffset: qlistItemsOffset + qbufStrideOffset,
                    QListItemsOffset: qlistItemsOffset + qbufPtrOffset,
                    QListCapacityOffset: qlistItemsOffset + qbufLengthOffset);

                if (!spec.IsValid(out string reason))
                {
                    _layoutVerified = false;
                    _layoutFailureReason = "Invalid shuffler layout spec: " + reason;
                    summary = _layoutFailureReason;
                    return false;
                }

                _layout = spec;
                _layoutVerified = true;
                summary = FormatLayout(spec);
                return true;
            }
            catch (Exception ex)
            {
                _layoutVerified = false;
                _layoutFailureReason = $"Failed to verify OpenBeta FloorShuffler layout: {ex.GetType().Name}: {ex.Message}";
                summary = _layoutFailureReason;
                return false;
            }
        }

        internal static unsafe void HealBeforeGenerate(Frame frame, DiagnosticLogBuffer logBuffer, bool diagnosticLogging)
        {
            if (frame == null) return;
            if (!VerifyLayout(out string layoutError))
            {
                throw new InvalidOperationException(layoutError);
            }

            int[] specific = Array.Empty<int>();
            int[] random = Array.Empty<int>();
            long playlistGuid = 0;
            try
            {
                AssetRefGameQuestStepData selectedKey = InfiniteDungeonAPI.GetSelectedPlaylistKey(frame);
                if (selectedKey.Id.Value != 0 && InfiniteDungeonAPI.TryGetPlaylistForKey(frame, selectedKey, out AssetRefInfiniteDungeonPlaylist playlistRef))
                {
                    playlistGuid = playlistRef.Id.Value;
                    if (playlistGuid != 0)
                    {
                        InfiniteDungeonPlaylist playlist = frame.Context?.ResourceManager?
                            .GetAsset(playlistRef.Id)?
                            .TryCast<InfiniteDungeonPlaylist>();
                        if (playlist != null)
                        {
                            ReadPlaylist(frame, playlist, out specific, out random);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                specific = Array.Empty<int>();
                random = Array.Empty<int>();
                if (frame.IsVerified)
                {
                    logBuffer?.EnqueueWarning($"[floor-shuffler] Playlist read failed ({ex.GetType().Name}: {ex.Message}); running empty/out-of-range heal only.");
                }
            }

            byte* state = (byte*)(IntPtr)InfiniteDungeonAPI.GetRuntimeState(frame);
            byte* shuffler = (byte*)(IntPtr)InfiniteDungeonAPI.GetFloorShuffler(frame);
            if (state == null || shuffler == null)
            {
                return;
            }

            long shufflerDelta = shuffler - state;
            if (shufflerDelta != _layout.StateFloorShufflerOffset)
            {
                throw new InvalidOperationException($"FloorShuffler pointer delta {shufflerDelta} != expected {_layout.StateFloorShufflerOffset}.");
            }

            int shufflesOffset = *(int*)(shuffler + _layout.ShufflerListPtrOffset);
            if (shufflesOffset == 0) return;
            var frameHeap = frame.Heap;
            if (frameHeap == null)
            {
                throw new InvalidOperationException("Frame.Heap is unavailable.");
            }

            // Quantum uses a segmented PageBasedHeap: resolve each QList header via
            // ResolveList and each backing buffer via Heap.Void independently.
            // Orphaned nested ShuffledFloors allocations are intentionally left intact
            // rather than partially freed without a verified native QList release helper
            // (bounded to rare offline playlist-switch heals).
            var healed = new List<FloorShufflerGuardPolicy.HealRecord>();
            if (!FloorShufflerGuardPolicy.TryHeal(
                    off => (byte*)(IntPtr)frame.ResolveList(new Ptr(off)),
                    off => (byte*)frameHeap.Void(new Ptr(off)),
                    shufflesOffset,
                    _layout,
                    specific,
                    healed,
                    out string healError,
                    releaseOrphanedFloorList: null))
            {
                throw new InvalidOperationException(healError ?? "Unknown heal failure.");
            }

            if (!frame.IsVerified) return;

            int mixed = FloorShufflerGuardPolicy.MixedType(random, specific);
            if (mixed != 0 && diagnosticLogging)
            {
                logBuffer?.EnqueueWarning($"[floor-shuffler] playlist={playlistGuid} uses floor type={mixed} in both random and specific entries.");
            }

            foreach (var record in healed)
            {
                logBuffer?.EnqueueInfo($"{FloorShufflerGuardPolicy.Format(record)} frame={frame.Number} playlist={playlistGuid}");
            }
        }

        private static void ReadPlaylist(Frame frame, InfiniteDungeonPlaylist playlist, out int[] specific, out int[] random)
        {
            var specificTypes = new List<int>();
            var randomTypes = new List<int>();
            var entries = playlist.Entries;
            int count = entries == null ? 0 : entries.Count;
            if (count > MaxPlaylistEntries)
            {
                throw new InvalidOperationException($"Playlist has {count} entries (> {MaxPlaylistEntries}).");
            }

            for (int i = 0; i < count; i++)
            {
                InfiniteDungeonPlaylistEntry entry = entries[i];
                if (entry == null) continue;
                if (entry.RandomizedFromType)
                {
                    randomTypes.Add((int)entry.FloorType);
                    continue;
                }

                int resolved = 0;
                long floorGuid = entry.SpecificFloor.Id.Value;
                if (floorGuid != 0)
                {
                    InfiniteDungeonFloorData floorData = frame.Context?.ResourceManager?
                        .GetAsset(entry.SpecificFloor.Id)?
                        .TryCast<InfiniteDungeonFloorData>();
                    if (floorData != null)
                    {
                        resolved = (int)floorData.FloorType;
                    }
                }

                int specificType = FloorShufflerGuardPolicy.SpecificType(false, (int)entry.FloorType, resolved);
                if (specificType != 0 && !specificTypes.Contains(specificType))
                {
                    specificTypes.Add(specificType);
                }
            }

            specific = specificTypes.ToArray();
            random = randomTypes.ToArray();
        }

        private static IntPtr NativeValueClass<T>()
        {
            RuntimeHelpers.RunClassConstructor(typeof(T).TypeHandle);
            IntPtr klass = Il2CppClassPointerStore<T>.NativeClassPtr;
            if (klass == IntPtr.Zero || !IL2CPP.il2cpp_class_is_valuetype(klass))
            {
                throw new InvalidOperationException($"IL2CPP value type unavailable: {typeof(T).FullName}");
            }
            return klass;
        }

        private static int RequireValueSize<T>()
        {
            uint alignment = 0;
            int size = IL2CPP.il2cpp_class_value_size(NativeValueClass<T>(), ref alignment);
            if (size <= 0)
            {
                throw new InvalidOperationException($"Invalid native size {size} for {typeof(T).FullName}");
            }
            return size;
        }

        private static int RequireFieldOffset<T>(string fieldName)
        {
            IntPtr field = IL2CPP.il2cpp_class_get_field_from_name(NativeValueClass<T>(), fieldName);
            if (field == IntPtr.Zero)
            {
                throw new MissingFieldException(typeof(T).FullName, fieldName);
            }
            // IL2CPP reports value-type field offsets relative to a boxed object header (+16 bytes on x64).
            int offset = checked((int)IL2CPP.il2cpp_field_get_offset(field) - 16);
            if (offset < 0)
            {
                throw new InvalidOperationException($"Negative unboxed field offset {offset} for {typeof(T).FullName}.{fieldName}");
            }
            return offset;
        }

        private static string FormatLayout(in ShufflerLayoutSpec s) =>
            $"stateOff=0x{s.StateFloorShufflerOffset:X}, entrySize={s.EntrySize}(key=0x{s.EntryKeyOffset:X},list=0x{s.EntryListOffset:X}), " +
            $"listSize={s.ListSize}(type=0x{s.ListFloorTypeOffset:X},idx=0x{s.ListReadIndexOffset:X},floors=0x{s.ListShuffledFloorsOffset:X}), " +
            $"genEntrySize={s.GeneratedEntrySize}";
    }
}
