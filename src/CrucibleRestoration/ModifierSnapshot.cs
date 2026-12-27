using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.Collections;

namespace CrucibleRestoration.Diagnostics
{
    internal static unsafe class ModifierSnapshot
    {
        private const int ListOffset = 4;
        private const int ProxySlots = 5;
        private static readonly Lazy<bool> Layout = new(CheckLayout);
        private static int _componentIndex = -1;

        internal static bool Supported() => Layout.Value;
        internal static void Reset() => Volatile.Write(ref _componentIndex, -1);

        private static bool CheckLayout()
        {
            try
            {
                // ModifierComponent is a generated boxed wrapper. The list handle is a
                // four-byte Quantum Ptr. All other accesses below use blittable structs.
                var component = ValueClass<ModifierComponent>(8);
                return IntPtr.Size == 8 && Offset(component, "m_modifiers") == ListOffset &&
                    Matches<Ptr>(nameof(Ptr.Offset)) &&
                    Matches<QListInternal>(nameof(QListInternal._count), nameof(QListInternal._items)) &&
                    Matches<QBuffer>(nameof(QBuffer.Length), nameof(QBuffer.Stride), nameof(QBuffer.Ptr)) &&
                    sizeof(ModifierInstance) == 208 &&
                    Matches<ModifierInstance>(nameof(ModifierInstance.proxy), nameof(ModifierInstance.Modifier),
                        nameof(ModifierInstance.TargetItemRef), nameof(ModifierInstance.Stacks),
                        nameof(ModifierInstance.Time), nameof(ModifierInstance.Duration), nameof(ModifierInstance.Flags)) &&
                    Matches<LFP>(nameof(LFP.RawValue)) &&
                    Matches<AssetRefModifierData>(nameof(AssetRefModifierData.Id)) &&
                    Matches<AssetRef>(nameof(AssetRef.Id)) && Matches<AssetGuid>(nameof(AssetGuid.Value)) &&
                    Matches<ProxyGroup>(nameof(ProxyGroup._m_proxies_), nameof(ProxyGroup.m_assetProxy),
                        nameof(ProxyGroup.m_availableProxySlotIndex), nameof(ProxyGroup.m_typeFlags),
                        nameof(ProxyGroup.m_anonymousProxies)) &&
                    sizeof(PayloadProxy) * ProxySlots == (int)Marshal.OffsetOf<ProxyGroup>(nameof(ProxyGroup.m_assetProxy)) &&
                    Matches<PayloadProxy>(nameof(PayloadProxy.Entity), nameof(PayloadProxy.ItemRef)) &&
                    Matches<EntityRef>(nameof(EntityRef.Index), nameof(EntityRef.Version), nameof(EntityRef.Raw)) &&
                    Matches<ItemRef>(nameof(ItemRef.m_handleIndex), nameof(ItemRef.m_handleVersion));
            }
            catch (Exception) { return false; }
        }

        private static IntPtr ValueClass<T>(int size)
        {
            RuntimeHelpers.RunClassConstructor(typeof(T).TypeHandle);
            var klass = Il2CppClassPointerStore<T>.NativeClassPtr;
            uint alignment = 0;
            return klass != IntPtr.Zero && IL2CPP.il2cpp_class_is_valuetype(klass) &&
                IL2CPP.il2cpp_class_value_size(klass, ref alignment) == size ? klass : IntPtr.Zero;
        }

        private static int Offset(IntPtr klass, string name)
        {
            if (klass == IntPtr.Zero) return -1;
            var field = IL2CPP.il2cpp_class_get_field_from_name(klass, name);
            // IL2CPP metadata includes the boxed object header, the frame does not.
            return field == IntPtr.Zero ? -1 : checked((int)IL2CPP.il2cpp_field_get_offset(field) - 2 * IntPtr.Size);
        }

        private static bool Matches<T>(params string[] fields) where T : struct
        {
            var klass = ValueClass<T>(Unsafe.SizeOf<T>());
            foreach (string field in fields)
                if (Offset(klass, field) != (int)Marshal.OffsetOf<T>(field)) return false;
            return true;
        }

        // Borrowed only until the next simulation mutation. Format before leaving
        // the callback. Neither the frame nor the returned pointer is retained.
        internal static bool TryList(
            Frame frame,
            EntityRef target,
            out ModifierInstance* first,
            out int count,
            int maxCapacity = ModifierCapPolicy.MaxSafeCap)
        {
            first = null;
            count = 0;
            if (frame == null || !target.IsValid || !Supported()) return false;
            int cap = Math.Clamp(maxCapacity, ModifierCapPolicy.VanillaCap, ModifierCapPolicy.MaxSafeCap);
            int index = EchoTrialHooks.ResolveComponentIndex<ModifierComponent>(ref _componentIndex);
            ulong* blocks = stackalloc ulong[8];
            if (index < 0 || !EchoTrialHooks.TryGetComponentSetBlocks(frame, target, blocks) ||
                !EchoTrialHooks.IsComponentBitSet(blocks, index)) return false;
            var component = (byte*)frame.GetPointer(target, index, EcsAccess.Read);
            if (component == null) return false;
            var handle = *(Ptr*)(component + ListOffset);
            if (handle.Offset == 0) return true;
            if (handle.Offset < 0 || (handle.Offset & 3) != 0) return false;

            // Page/block heaps encode segment and byte offset in the same Ptr.
            // Let the native non-generic APIs resolve the two handles separately.
            var list = frame.ResolveList(handle);
            if (list == null) return false;
            int used = list->_count;
            if (used == 0) return true;
            var buffer = list->_items;
            if ((uint)used > (uint)cap || used > buffer.Length ||
                buffer.Stride != sizeof(ModifierInstance) ||
                buffer.Ptr.Offset <= 0 || (buffer.Ptr.Offset & 3) != 0) return false;
            var heap = frame.Heap;
            if (heap == null) return false;
            first = (ModifierInstance*)heap.Void(buffer.Ptr);
            if (first == null) return false;
            count = used;
            return true;
        }

        internal static string Describe(
            ModifierInstance* first,
            int count,
            int maxCapacity = ModifierCapPolicy.MaxSafeCap)
        {
            int cap = Math.Clamp(maxCapacity, ModifierCapPolicy.VanillaCap, ModifierCapPolicy.MaxSafeCap);
            if (first == null || count <= 0 || count > cap) return string.Empty;
            var frequency = new Dictionary<long, int>(count);
            for (int i = 0; i < count; i++)
            {
                long id = first[i].Modifier.Id.Value;
                frequency[id] = frequency.GetValueOrDefault(id) + 1;
            }

            var output = new StringBuilder(count * 72);
            for (int i = 0; i < count; i++)
            {
                if (i != 0) output.Append('|');
                var entry = first + i;
                long id = entry->Modifier.Id.Value;
                output.Append(id.ToString("X16"));
                if (frequency[id] > 1) output.Append('*').Append(frequency[id]);
                AppendProxy(output.Append('@'), &entry->proxy);
                AppendItem(output, entry->TargetItemRef, ">i");
                output.Append(",s").Append(Units(entry->Stacks.RawValue));
                int duration = entry->Duration.RawValue;
                // ModifierDefaultTimeDuration increments Time. A nonpositive Duration
                // has no countdown, and a linked status may still end independently.
                output.Append(",t").Append(duration > 0
                    ? Units(Math.Max(0L, (long)duration - entry->Time.RawValue)) : "-");
                output.Append(",f").Append(((uint)entry->Flags).ToString("X"));
            }
            return output.ToString();
        }

        private static string Units(long raw) => (raw / 65536m).ToString("0.#####", CultureInfo.InvariantCulture);

        internal static string DescribeProxy(ProxyGroup* proxy)
        {
            var output = new StringBuilder(48);
            AppendProxy(output, proxy);
            return output.ToString();
        }

        private static void AppendProxy(StringBuilder output, ProxyGroup* proxy)
        {
            if (proxy == null) { output.Append('-'); return; }
            output.Append(proxy->m_anonymousProxies.ToString().Replace(", ", "+")).Append('/')
                .Append(proxy->m_typeFlags.ToString().Replace(", ", "+"));
            long source = proxy->m_assetProxy.Id.Value;
            if (source != 0) output.Append(':').Append(source.ToString("X16"));
            int slots = proxy->m_availableProxySlotIndex;
            if ((uint)slots > ProxySlots) { output.Append("+?"); return; }
            var payload = (PayloadProxy*)&proxy->_m_proxies_;
            for (int i = 0; i < slots; i++)
            {
                var entity = payload[i].Entity;
                if (entity.Raw != 0)
                    output.Append("+e").Append(entity.Index).Append('.').Append(entity.Version);
                AppendItem(output, payload[i].ItemRef, "+i");
            }
        }

        // Session-local item handles distinguish identical affixes on different
        // equipment. Do not resolve an owner, inventory, profile or character name.
        private static void AppendItem(StringBuilder output, ItemRef item, string prefix)
        {
            if (item.m_handleVersion > 0)
                output.Append(prefix).Append(item.m_handleIndex).Append('.').Append(item.m_handleVersion);
        }
    }
}
