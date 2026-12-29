using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppQuantum;
using Il2CppQuantum.StreamingGraph;

namespace CrucibleRestoration
{
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct StreamingPayloadValue
    {
        [FieldOffset(0)] public byte HasMask;
        [FieldOffset(8)] public ulong Mask;
        [FieldOffset(16)] public long NuggetGuid;
    }

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    internal struct StreamingPayloadArgument
    {
        [FieldOffset(0)] public byte HasValue;
        [FieldOffset(8)] public StreamingPayloadValue Value;

        internal static StreamingPayloadArgument Create(long nuggetGuid, ulong mask)
        {
            return new StreamingPayloadArgument
            {
                HasValue = 1,
                Value = new StreamingPayloadValue
                {
                    HasMask = 1,
                    Mask = mask,
                    NuggetGuid = nuggetGuid,
                },
            };
        }
    }

    internal readonly record struct StreamingNodeStateSnapshot(
        StreamingNodeStatus Status,
        StreamingTransitionStatus TransitionStatus,
        long IntegratedNuggetGuid,
        NuggetRefreshState NuggetRefreshState,
        bool PendingIntegration,
        bool PendingDeIntegration,
        bool PendingReintegration,
        bool ScheduledReintegration,
        bool HasPendingForcedReintegrationRequest)
    {
        internal bool IsActiveAndStable =>
            Status == StreamingNodeStatus.Active && TransitionStatus == StreamingTransitionStatus.Stable;

        internal bool IsBusy =>
            PendingIntegration ||
            PendingDeIntegration ||
            PendingReintegration ||
            ScheduledReintegration ||
            HasPendingForcedReintegrationRequest ||
            NuggetRefreshState == NuggetRefreshState.Forced;
    }

    /// <summary>
    /// Direct IL2CPP invocation bridge for StreamingAPI Nullable&lt;T&gt; methods.
    /// Unity IL2CPP's il2cpp_runtime_invoke boxes Nullable&lt;T&gt; as IntPtr.Zero when empty
    /// or as a boxed T when present, so reading generated Nullable&lt;T&gt;.HasValue can dereference null
    /// or invoke stripped generic accessors.
    /// </summary>
    internal static unsafe class StreamingPayloadBridge
    {
        // Publish a complete table once. No frame may see a partially validated
        // pointer or offset, even while another caller is preparing the hooks.
        private static readonly Lazy<PayloadMethods> Core = new(LoadPayloadMethods);
        private static readonly Lazy<StreamingNodeLayout> NodeLayout = new(LoadNodeLayout);
        private static readonly Lazy<EntranceBindings> Entrance = new(() => new EntranceBindings());
        private static readonly Lazy<IntPtr> SetDirector = new(() => RequireMethod(
            "NativeMethodInfoPtr_SetDesiredDirectorsState_Public_Static_Void_Frame_RuntimeStreamingNode_Nullable_1_BasePayload_0"));

        private sealed class PayloadMethods
        {
            internal readonly IntPtr GetContentMask = RequireMethod(
                "NativeMethodInfoPtr_GetContentMask_Public_Static_Nullable_1_UInt64_Frame_AssetGuid_AssetGuid_0");
            internal readonly IntPtr GetDesiredDirectorsState = RequireMethod(
                "NativeMethodInfoPtr_GetDesiredDirectorsState_Public_Static_Nullable_1_BasePayload_Frame_RuntimeStreamingNode_0");
        }

        private sealed class EntranceBindings
        {
            internal readonly IntPtr GetDesiredActivityState;
            internal readonly IntPtr SetDesiredActivityState;
            internal readonly IntPtr GetDesiredQuestState;
            internal readonly IntPtr GetDesiredAmbienceState;
            internal readonly IntPtr SetDesiredAmbienceState;

            internal EntranceBindings()
            {
                _ = Core.Value;
                _ = NodeLayout.Value;
                GetDesiredActivityState = RequireMethod(
                    "NativeMethodInfoPtr_GetDesiredActivityState_Public_Static_Nullable_1_BasePayload_Frame_RuntimeStreamingNode_0");
                SetDesiredActivityState = RequireMethod(
                    "NativeMethodInfoPtr_SetDesiredActivityState_Public_Static_Void_Frame_RuntimeStreamingNode_Nullable_1_BasePayload_0");
                GetDesiredQuestState = RequireMethod(
                    "NativeMethodInfoPtr_GetDesiredQuestState_Public_Static_Nullable_1_BasePayload_Frame_RuntimeStreamingNode_0");
                GetDesiredAmbienceState = RequireMethod(
                    "NativeMethodInfoPtr_GetDesiredAmbienceState_Public_Static_Nullable_1_BasePayload_Frame_RuntimeStreamingNode_0");
                SetDesiredAmbienceState = RequireMethod(
                    "NativeMethodInfoPtr_SetDesiredAmbienceState_Public_Static_Void_Frame_RuntimeStreamingNode_Nullable_1_BasePayload_0");
            }
        }

        private static StreamingNodeLayout LoadNodeLayout()
        {
            RuntimeHelpers.RunClassConstructor(typeof(StreamingNodeState).TypeHandle);
            IntPtr klass = Il2CppClassPointerStore<StreamingNodeState>.NativeClassPtr;
            return new StreamingNodeLayout(klass == IntPtr.Zero ? -1 : ValueSize(klass),
                field => ReadUnboxedFieldOffset(klass, field));
        }

        private static PayloadMethods LoadPayloadMethods()
        {
            if (sizeof(AssetGuid) != 8 ||
                sizeof(StreamingPayloadValue) != 24 ||
                sizeof(StreamingPayloadArgument) != 32)
            {
                throw new InvalidOperationException("Streaming payload managed ABI size mismatch.");
            }

            RuntimeHelpers.RunClassConstructor(typeof(BasePayload).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(Il2CppSystem.Nullable<BasePayload>).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(Il2CppSystem.Nullable<ulong>).TypeHandle);
            RuntimeHelpers.RunClassConstructor(typeof(StreamingAPI).TypeHandle);

            IntPtr basePayloadClass = Il2CppClassPointerStore<BasePayload>.NativeClassPtr;
            if (basePayloadClass == IntPtr.Zero ||
                ValueSize(basePayloadClass) != 24 ||
                !HasBoxedFieldOffset(basePayloadClass, "ContentMask", 16) ||
                !HasBoxedFieldOffset(basePayloadClass, "AssetGuid", 32))
            {
                throw new InvalidOperationException("Native BasePayload layout mismatch on OpenBeta.");
            }

            IntPtr nullablePayloadClass = Il2CppClassPointerStore<Il2CppSystem.Nullable<BasePayload>>.NativeClassPtr;
            if (nullablePayloadClass == IntPtr.Zero ||
                ValueSize(nullablePayloadClass) != 32 ||
                !HasBoxedFieldOffset(nullablePayloadClass, "hasValue", 16) ||
                !HasBoxedFieldOffset(nullablePayloadClass, "value", 24))
            {
                throw new InvalidOperationException("Native Nullable<BasePayload> layout mismatch on OpenBeta.");
            }
            return new PayloadMethods();
        }

        internal static void InitializeDirectors()
        {
            _ = Core.Value;
            _ = SetDirector.Value;
            _ = NodeLayout.Value;
        }

        internal static void InitializeEntrance() => _ = Entrance.Value;

        internal static bool TryGetDesiredActivityState(Frame frame, RuntimeStreamingNode node, out StreamingPayloadValue value) =>
            TryReadPayload(Entrance.Value.GetDesiredActivityState, frame, node, out value);

        // The generated QuestPayloadRequestBuffer lacks its inline array size.
        // Ask the native accessors instead of indexing it with a managed stride.
        internal static bool HasOtherEntranceRequest(Frame frame, RuntimeStreamingNode node)
        {
            var entrance = Entrance.Value;
            return TryReadPayload(Core.Value.GetDesiredDirectorsState, frame, node, out _) ||
                   TryReadPayload(entrance.GetDesiredQuestState, frame, node, out _);
        }

        internal static bool HasOtherAmbienceOverride(Frame frame, RuntimeStreamingNode node) =>
            HasOtherEntranceRequest(frame, node) ||
            TryReadPayload(Entrance.Value.GetDesiredActivityState, frame, node, out _);

        internal static bool TryGetDesiredAmbienceState(Frame frame, RuntimeStreamingNode node, out StreamingPayloadValue value) =>
            TryReadPayload(Entrance.Value.GetDesiredAmbienceState, frame, node, out value);

        internal static void SetDesiredAmbienceState(Frame frame, RuntimeStreamingNode node, long nuggetGuid, ulong mask) =>
            WritePayload(Entrance.Value.SetDesiredAmbienceState, frame, node, StreamingPayloadArgument.Create(nuggetGuid, mask));

        // Il2CppInterop emits Quantum.StreamingNodeState without Size=192 (managed sizeof is 186,
        // missing 6 bytes of tail padding). Never index m_values[i] via Il2CppStructArray<T>;
        // stride directly by the native IL2CPP value size (192) and copy verified fields.
        internal static bool TryReadNodeState(Frame frame, RuntimeStreamingNode node, out StreamingNodeStateSnapshot snapshot)
        {
            snapshot = default;
            if (frame == null || node == null) return false;
            var layout = NodeLayout.Value;

            int index = StreamingNodeStateAPI.IndexOf(node.StorageRef);
            var states = frame.m_sharedVerifiedData?.StreamingNodes?.m_values;
            if (states == null || (uint)index >= (uint)states.Length) return false;

            IntPtr arrayPtr = IL2CPP.Il2CppObjectBaseToPtrNotNull(states);
            if (*(uint*)((byte*)arrayPtr + 0x18) != (uint)states.Length)
                throw new InvalidOperationException("StreamingNodes native array length mismatch.");

            byte* elem = (byte*)arrayPtr + 0x20 + (nuint)index * (nuint)layout.Stride;
            snapshot = new StreamingNodeStateSnapshot(
                Status: (StreamingNodeStatus)(*(int*)(elem + layout.Status)),
                TransitionStatus: (StreamingTransitionStatus)(*(int*)(elem + layout.TransitionStatus)),
                IntegratedNuggetGuid: *(long*)(elem + layout.IntegratedNuggetGuid),
                NuggetRefreshState: (NuggetRefreshState)(*(int*)(elem + layout.NuggetRefreshState)),
                PendingIntegration: *(elem + layout.PendingIntegration) != 0,
                PendingDeIntegration: *(elem + layout.PendingDeIntegration) != 0,
                PendingReintegration: *(elem + layout.PendingReintegration) != 0,
                ScheduledReintegration: *(elem + layout.ScheduledReintegration) != 0,
                HasPendingForcedReintegrationRequest: *(elem + layout.HasPendingForcedReintegrationRequest) != 0);
            GC.KeepAlive(states);
            return true;
        }

        private static int ReadUnboxedFieldOffset(IntPtr klass, string fieldName)
        {
            IntPtr field = IL2CPP.il2cpp_class_get_field_from_name(klass, fieldName);
            if (field == IntPtr.Zero)
                throw new MissingFieldException(typeof(StreamingNodeState).FullName, fieldName);
            return checked((int)IL2CPP.il2cpp_field_get_offset(field) - 16);
        }

        private static bool TryReadPayload(IntPtr method, Frame frame, RuntimeStreamingNode node, out StreamingPayloadValue value)
        {
            value = default;
            void** args = stackalloc void*[2];
            args[0] = (void*)IL2CPP.Il2CppObjectBaseToPtrNotNull(frame);
            args[1] = (void*)IL2CPP.Il2CppObjectBaseToPtrNotNull(node);

            IntPtr result = InvokeStatic(method, args);
            if (result == IntPtr.Zero) return false;

            var root = new Il2CppSystem.Object(result);
            IntPtr unboxed = UnboxChecked(result, "Quantum", "BasePayload", 24);
            value = *(StreamingPayloadValue*)unboxed;
            GC.KeepAlive(root);

            if (value.HasMask > 1)
            {
                throw new InvalidOperationException($"Invalid native BasePayload.ContentMask presence flag: {value.HasMask}");
            }

            return true;
        }

        internal static bool TryGetContentMask(Frame frame, AssetGuid streamingNodeId, AssetGuid contentSetId, out ulong mask)
        {
            mask = 0;
            void** args = stackalloc void*[3];
            args[0] = (void*)IL2CPP.Il2CppObjectBaseToPtrNotNull(frame);
            args[1] = &streamingNodeId;
            args[2] = &contentSetId;

            IntPtr result = InvokeStatic(Core.Value.GetContentMask, args);
            if (result == IntPtr.Zero) return false;

            var root = new Il2CppSystem.Object(result);
            IntPtr unboxed = UnboxChecked(result, "System", "UInt64", 8);
            mask = *(ulong*)unboxed;
            GC.KeepAlive(root);
            return true;
        }

        internal static void SetDesiredActivityState(Frame frame, RuntimeStreamingNode node, long nuggetGuid, ulong mask)
        {
            WritePayload(Entrance.Value.SetDesiredActivityState, frame, node, StreamingPayloadArgument.Create(nuggetGuid, mask));
        }

        private static int _rollbackFailures;
        internal static int RollbackFailures => System.Threading.Volatile.Read(ref _rollbackFailures);
        internal static Action<Exception, Exception> RollbackFailureHandler { get; set; }

        internal static void SelectDirectorNugget(Frame frame, RuntimeStreamingNode bucket, long nuggetGuid, ulong mask)
        {
            if (!frame.IsVerified || nuggetGuid == 0 || mask == 0)
                throw new InvalidOperationException("Invalid director payload request.");

            bool Matches(StreamingPayloadValue value) =>
                value.HasMask == 1 && value.Mask == mask && value.NuggetGuid == nuggetGuid;

            bool present = TryReadPayload(Core.Value.GetDesiredDirectorsState, frame, bucket, out var prior);
            if (present && Matches(prior)) return;
            try
            {
                WritePayload(SetDirector.Value, frame, bucket, StreamingPayloadArgument.Create(nuggetGuid, mask));
                if (!TryReadPayload(Core.Value.GetDesiredDirectorsState, frame, bucket, out var actual) || !Matches(actual))
                    throw new InvalidOperationException("Boss Rush director payload readback failed.");
            }
            catch (Exception primary)
            {
                // A native callback may fail after accepting the request. Preserve
                // the prior optional mask without letting a rollback failure mask primary.
                try
                {
                    WritePayload(SetDirector.Value, frame, bucket,
                        present ? new StreamingPayloadArgument { HasValue = 1, Value = prior } : default);
                }
                catch (Exception rollbackEx)
                {
                    System.Threading.Interlocked.Increment(ref _rollbackFailures);
                    try { primary.Data["DirectorPayloadRollbackError"] = rollbackEx.GetType().Name; } catch { }
                    try { RollbackFailureHandler?.Invoke(primary, rollbackEx); } catch { }
                }
                throw;
            }
        }

        private static void WritePayload(IntPtr method, Frame frame, RuntimeStreamingNode node, StreamingPayloadArgument payload)
        {
            if (frame == null || !frame.IsVerified)
                throw new InvalidOperationException("Streaming payload writes require a verified frame.");
            void** args = stackalloc void*[3];
            args[0] = (void*)IL2CPP.Il2CppObjectBaseToPtrNotNull(frame);
            args[1] = (void*)IL2CPP.Il2CppObjectBaseToPtrNotNull(node);
            args[2] = &payload;

            InvokeStatic(method, args);
        }

        private static IntPtr InvokeStatic(IntPtr method, void** args)
        {
            IntPtr exception = IntPtr.Zero;
            IntPtr result = IL2CPP.il2cpp_runtime_invoke(method, IntPtr.Zero, args, ref exception);
            Il2CppException.RaiseExceptionIfNecessary(exception);
            return result;
        }

        private static IntPtr RequireMethod(string fieldName)
        {
            FieldInfo field = typeof(StreamingAPI).GetField(fieldName, BindingFlags.Static | BindingFlags.NonPublic);
            if (field == null || field.GetValue(null) is not IntPtr ptr || ptr == IntPtr.Zero)
            {
                throw new MissingFieldException(typeof(StreamingAPI).FullName, fieldName);
            }
            return ptr;
        }

        private static bool HasBoxedFieldOffset(IntPtr klass, string fieldName, uint expectedBoxedOffset)
        {
            IntPtr field = IL2CPP.il2cpp_class_get_field_from_name(klass, fieldName);
            return field != IntPtr.Zero && IL2CPP.il2cpp_field_get_offset(field) == expectedBoxedOffset;
        }

        private static int ValueSize(IntPtr klass)
        {
            uint alignment = 0;
            return IL2CPP.il2cpp_class_value_size(klass, ref alignment);
        }

        private static IntPtr UnboxChecked(IntPtr boxedObj, string expectedNamespace, string expectedName, int expectedSize)
        {
            IntPtr klass = IL2CPP.il2cpp_object_get_class(boxedObj);
            if (klass == IntPtr.Zero ||
                !IL2CPP.il2cpp_class_is_valuetype(klass) ||
                Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_namespace(klass)) != expectedNamespace ||
                Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_name(klass)) != expectedName ||
                ValueSize(klass) != expectedSize)
            {
                throw new InvalidOperationException($"Unexpected boxed IL2CPP type returned for {expectedNamespace}.{expectedName}.");
            }

            IntPtr unboxed = IL2CPP.il2cpp_object_unbox(boxedObj);
            if (unboxed == IntPtr.Zero)
            {
                throw new InvalidOperationException($"il2cpp_object_unbox returned null for {expectedNamespace}.{expectedName}.");
            }
            return unboxed;
        }
    }
}
