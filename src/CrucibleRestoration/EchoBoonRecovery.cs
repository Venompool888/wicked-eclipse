using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppQuantum;
using Il2CppQuantum.Collections;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static int _boonsIndex = -1;

        private static QList<BoonInstance> ActiveBoons(Frame frame, EntityRef hero, EcsAccess access, out int limit)
        {
            limit = 0;
            ulong* blocks = stackalloc ulong[8];
            int index = ResolveComponentIndex<BoonsComponent>(ref _boonsIndex);
            if (!hero.IsValid || !TryGetComponentSetBlocks(frame, hero, blocks) || !IsComponentBitSet(blocks, index) ||
                !ComponentSizeMatches(Il2CppClassPointerStore<BoonsComponent>.NativeClassPtr, 8) ||
                !ComponentSizeMatches(Il2CppClassPointerStore<BoonInstance>.NativeClassPtr, sizeof(BoonInstance)) ||
                sizeof(BoonInstance) != BoonArchive.InstanceBytes || sizeof(AssetRefBoonData) != BoonArchive.PurchaseBytes)
                return null;
            var pointer = frame.GetPointer(hero, index, access);
            if (pointer == null) return null;
            // The component is a boxed wrapper. Its list handle still points
            // into this frame, so only resolve it during this callback.
            var boxed = IL2CPP.il2cpp_value_box(Il2CppClassPointerStore<BoonsComponent>.NativeClassPtr, (IntPtr)pointer);
            if (boxed == IntPtr.Zero) return null;
            var component = new BoonsComponent(boxed);
            // GetMaxBoons maps unlimited to int.MaxValue, which would overflow
            // on the next extra boon. Restore the raw sentinel instead.
            limit = component.MaxBoons;
            var handle = component.Boons;
            return (handle?.Ptr.Offset ?? 0) == 0 ? null : frame.ResolveList(handle);
        }

        private static void CaptureBoons(Frame frame, ulong run, RuntimeCharacterReference character,
            InfiniteDungeonPerCharacterData player, int floor, int index)
        {
            var hero = RuntimeCharacterDataAPI.GetCharacterHero(frame, character);
            var active = ActiveBoons(frame, hero, EcsAccess.Read, out int limit);
            if (active == null || active.IsDefault || active._list == null || (player.PickedBoons?.Ptr.Offset ?? 0) == 0)
                return;
            var history = frame.ResolveList(player.PickedBoons);
            if (history == null || history.IsDefault || history._list == null) return;
            var header = new BoonArchive(run, character.Raw, active.Count, history.Count, limit);
            if (!header.Matches(run, character.Raw)) return;

            var handle = frame.HeapAllocateAndClear(header.Size);
            if (handle.Offset == 0) return;
            bool retained = false;
            try
            {
                var data = (BoonArchive*)frame.Heap.Void(handle);
                if (data == null) return;
                *data = header;
                var instances = MemoryMarshal.Cast<byte, BoonInstance>(BoonArchive.Instances(data));
                var purchased = MemoryMarshal.Cast<byte, AssetRefBoonData>(BoonArchive.History(data));
                for (int i = 0; i < instances.Length; i++) instances[i] = active[i];
                for (int i = 0; i < purchased.Length; i++) purchased[i] = history[i];

                var state = Recovery(frame, EcsAccess.Write);
                if (state == null || state->Run != run) return;
                ref var record = ref EchoRecoveryState.Slots(ref *state)[index];
                if (record.Owner == 0)
                    record = EchoBag.Drop(character.Raw, floor, 0, 0, 0, 0, handle.Offset);
                else if (record.Owner == character.Raw && record.BoonOffset == 0)
                    record.BoonOffset = handle.Offset;
                retained = record.BoonOffset == handle.Offset;
            }
            finally
            {
                if (!retained) frame.HeapFree(handle);
            }
        }

        private static BoonArchive* FindBoons(Frame frame, ulong run, EchoBag record)
        {
            if (record.BoonOffset == 0) return null;
            var data = (BoonArchive*)frame.Heap.Void(new Ptr(record.BoonOffset));
            return data != null && data->Matches(run, record.Owner) ? data : null;
        }

        private static void ReleaseBoons(Frame frame, ulong run, EchoBag record)
        {
            if (FindBoons(frame, run, record) != null)
                frame.HeapFree(new Ptr(record.BoonOffset));
        }

        private static void ReleaseAllBoons(Frame frame, EchoRecoveryState state)
        {
            foreach (var record in EchoRecoveryState.Slots(ref state))
                ReleaseBoons(frame, state.Run, record);
        }

        private static bool RestoreBoons(Frame frame, ulong run, RuntimeCharacterReference character, EchoBag pending)
        {
            EntityRef hero = default;
            int previousLimit = 0;
            QList<AssetRefBoonData> history = null;
            QList<BoonInstance> active = null;
            bool mutated = false;
            try
            {
                var data = FindBoons(frame, run, pending);
                if (data == null) return false;
                hero = RuntimeCharacterDataAPI.GetCharacterHero(frame, character);
                var roster = InfiniteDungeonAPI.GetPerCharacterData(frame);
                int slot = FindCharacterSlot(roster, character);
                if (slot < 0 || !roster[slot].IsInActiveRun || (roster[slot].PickedBoons?.Ptr.Offset ?? 0) == 0)
                    return false;
                history = frame.ResolveList(roster[slot].PickedBoons);
                active = ActiveBoons(frame, hero, EcsAccess.Write, out previousLimit);
                if (active == null || active.IsDefault || active._list == null || active.Count != 0 ||
                    history == null || history.IsDefault || history._list == null || history.Count != 0)
                    return false;

                var instances = MemoryMarshal.Cast<byte, BoonInstance>(BoonArchive.Instances(data));
                var purchased = MemoryMarshal.Cast<byte, AssetRefBoonData>(BoonArchive.History(data));

                // CleanBoons shrinks the cap for extra boons. Restore it exactly,
                // along with each stack count, paused flag and remaining duration.
                mutated = true;
                BoonsAPI.SetMaxBoons(frame, hero, data->Limit);
                foreach (var boon in purchased) history.Add(boon);
                foreach (var instance in instances) active.Add(instance);

                // Rebuild modifiers only. Activating purchases again would also
                // roll extra cards, replay skip-room effects and grant consumables.
                foreach (var instance in instances)
                    frame.Signals.OnInitializeBoon(hero, instance);

                _logBuffer?.EnqueueInfo($"[echo-recovery] frame={frame.Number} restored={instances.Length} picked={purchased.Length}");
                return true;
            }
            catch (Exception ex)
            {
                if (mutated)
                {
                    try
                    {
                        if (history != null && !history.IsDefault && history._list != null)
                            while (history.Count > 0) history.RemoveAt(history.Count - 1);
                        if (active != null && !active.IsDefault && active._list != null)
                            while (active.Count > 0) active.RemoveAt(active.Count - 1);
                        BoonsAPI.SetMaxBoons(frame, hero, previousLimit);
                    }
                    catch (Exception rollbackEx) { RecordHookFailure(_recoveryBreaker, rollbackEx); }
                }
                RecordHookFailure(_recoveryBreaker, ex);
                _logBuffer?.EnqueueWarning($"[echo-recovery] frame={frame.Number} boon restore failed ({ex.GetType().Name}); retaining archive");
                return false;
            }
        }
    }
}
