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
        private static bool _initialized;
        private static bool _verified;
        private static string _failureReason = "Not initialized.";
        private static IntPtr _getContentMaskMethod;
        private static IntPtr _getDesiredActivityStateMethod;
        private static IntPtr _setDesiredActivityStateMethod;
        private static IntPtr _getDesiredDirectorsStateMethod;
        private static IntPtr _getDesiredQuestStateMethod;
        private static IntPtr _setDesiredDirectorsStateMethod;
        private static IntPtr _getDesiredAmbienceStateMethod;
        private static IntPtr _setDesiredAmbienceStateMethod;

        private const int NativeStreamingNodeStateStride = 192;
        private static bool _nodeStateInitialized;
        private static bool _nodeStateVerified;
        private static string _nodeStateFailureReason = "Not initialized.";
        private static int _nodeStateStride;
        private static int _offStatus;
        private static int _offTransitionStatus;
        private static int _offHasPendingForcedReintegration;
        private static int _offIntegratedNuggetGuid;
        private static int _offNuggetRefreshState;
        private static int _offPendingIntegration;
        private static int _offPendingDeIntegration;
        private static int _offPendingReintegration;
        private static int _offScheduledReintegration;

        internal static bool EnsureInitialized(out string error)
        {
            if (_initialized)
            {
                error = _verified ? string.Empty : _failureReason;
                return _verified;
            }

            _initialized = true;
            try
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

                _getContentMaskMethod = RequireMethod(
                    "NativeMethodInfoPtr_GetContentMask_Public_Static_Nullable_1_UInt64_Frame_AssetGuid_AssetGuid_0");
                _getDesiredActivityStateMethod = RequireMethod(
                    "NativeMethodInfoPtr_GetDesiredActivityState_Public_Static_Nullable_1_BasePayload_Frame_RuntimeStreamingNode_0");
                _setDesiredActivityStateMethod = RequireMethod(
                    "NativeMethodInfoPtr_SetDesiredActivityState_Public_Static_Void_Frame_RuntimeStreamingNode_Nullable_1_BasePayload_0");

                _verified = true;
                error = string.Empty;
                return true;
            }
            catch (Exception ex)
            {
                _verified = false;
                _failureReason = $"{ex.GetType().Name}: {ex.Message}";
                error = _failureReason;
                return false;
            }
        }

        // Only Boss Rush writes the director channel.
        internal static void InitializeDirectors()
        {
            if (!EnsureInitialized(out string error)) throw new InvalidOperationException(error);
            _getDesiredDirectorsStateMethod = RequireMethod(
                "NativeMethodInfoPtr_GetDesiredDirectorsState_Public_Static_Nullable_1_BasePayload_Frame_RuntimeStreamingNode_0");
            _setDesiredDirectorsStateMethod = RequireMethod(
                "NativeMethodInfoPtr_SetDesiredDirectorsState_Public_Static_Void_Frame_RuntimeStreamingNode_Nullable_1_BasePayload_0");
        }

        internal static bool TryGetDesiredActivityState(Frame frame, RuntimeStreamingNode node, out StreamingPayloadValue value)
        {
            if (!EnsureInitialized(out string error))
            {
                throw new InvalidOperationException(error);
            }
            return TryReadPayload(_getDesiredActivityStateMethod, frame, node, out value);
        }

        // The generated QuestPayloadRequestBuffer is missing its inline array
        // size. Do not index the request array with that managed stride.
        internal static bool HasOtherEntranceRequest(Frame frame, RuntimeStreamingNode node)
        {
            if (!EnsureInitialized(out string error))
                throw new InvalidOperationException(error);
            if (_getDesiredDirectorsStateMethod == IntPtr.Zero)
                _getDesiredDirectorsStateMethod = RequireMethod(
                    "NativeMethodInfoPtr_GetDesiredDirectorsState_Public_Static_Nullable_1_BasePayload_Frame_RuntimeStreamingNode_0");
            if (_getDesiredQuestStateMethod == IntPtr.Zero)
                _getDesiredQuestStateMethod = RequireMethod(
                    "NativeMethodInfoPtr_GetDesiredQuestState_Public_Static_Nullable_1_BasePayload_Frame_RuntimeStreamingNode_0");
            return TryReadPayload(_getDesiredDirectorsStateMethod, frame, node, out _) ||
                   TryReadPayload(_getDesiredQuestStateMethod, frame, node, out _);
        }

        internal static bool HasOtherAmbienceOverride(Frame frame, RuntimeStreamingNode node)
        {
            if (!EnsureInitialized(out string error))
                throw new InvalidOperationException(error);
            return HasOtherEntranceRequest(frame, node) ||
                   TryReadPayload(_getDesiredActivityStateMethod, frame, node, out _);
        }

        private static void EnsureAmbienceMethods()
        {
            if (!EnsureInitialized(out string error))
                throw new InvalidOperationException(error);
            if (_getDesiredAmbienceStateMethod == IntPtr.Zero)
                _getDesiredAmbienceStateMethod = RequireMethod(
                    "NativeMethodInfoPtr_GetDesiredAmbienceState_Public_Static_Nullable_1_BasePayload_Frame_RuntimeStreamingNode_0");
            if (_setDesiredAmbienceStateMethod == IntPtr.Zero)
                _setDesiredAmbienceStateMethod = RequireMethod(
                    "NativeMethodInfoPtr_SetDesiredAmbienceState_Public_Static_Void_Frame_RuntimeStreamingNode_Nullable_1_BasePayload_0");
        }

        internal static bool TryGetDesiredAmbienceState(Frame frame, RuntimeStreamingNode node, out StreamingPayloadValue value)
        {
            EnsureAmbienceMethods();
            return TryReadPayload(_getDesiredAmbienceStateMethod, frame, node, out value);
        }

        internal static void SetDesiredAmbienceState(Frame frame, RuntimeStreamingNode node, long nuggetGuid, ulong mask)
        {
            EnsureAmbienceMethods();
            WritePayload(_setDesiredAmbienceStateMethod, frame, node, StreamingPayloadArgument.Create(nuggetGuid, mask));
        }

        // Il2CppInterop emits Quantum.StreamingNodeState without Size=192 (managed sizeof is 186,
        // missing 6 bytes of tail padding). Never index m_values[i] via Il2CppStructArray<T>;
        // stride directly by the native IL2CPP value size (192) and copy verified fields.
        internal static bool TryReadNodeState(Frame frame, RuntimeStreamingNode node, out StreamingNodeStateSnapshot snapshot)
        {
            snapshot = default;
            if (frame == null || node == null) return false;
            EnsureNodeStateLayout();

            int index = StreamingNodeStateAPI.IndexOf(node.StorageRef);
            var states = frame.m_sharedVerifiedData?.StreamingNodes?.m_values;
            if (states == null || (uint)index >= (uint)states.Length) return false;

            IntPtr arrayPtr = IL2CPP.Il2CppObjectBaseToPtrNotNull(states);
            if (*(uint*)((byte*)arrayPtr + 0x18) != (uint)states.Length)
                throw new InvalidOperationException("StreamingNodes native array length mismatch.");

            byte* elem = (byte*)arrayPtr + 0x20 + (nuint)index * (nuint)_nodeStateStride;
            snapshot = new StreamingNodeStateSnapshot(
                Status: (StreamingNodeStatus)(*(int*)(elem + _offStatus)),
                TransitionStatus: (StreamingTransitionStatus)(*(int*)(elem + _offTransitionStatus)),
                IntegratedNuggetGuid: *(long*)(elem + _offIntegratedNuggetGuid),
                NuggetRefreshState: (NuggetRefreshState)(*(int*)(elem + _offNuggetRefreshState)),
                PendingIntegration: *(elem + _offPendingIntegration) != 0,
                PendingDeIntegration: *(elem + _offPendingDeIntegration) != 0,
                PendingReintegration: *(elem + _offPendingReintegration) != 0,
                ScheduledReintegration: *(elem + _offScheduledReintegration) != 0,
                HasPendingForcedReintegrationRequest: *(elem + _offHasPendingForcedReintegration) != 0);
            GC.KeepAlive(states);
            return true;
        }

        private static void EnsureNodeStateLayout()
        {
            if (_nodeStateInitialized)
            {
                if (!_nodeStateVerified)
                    throw new InvalidOperationException(_nodeStateFailureReason);
                return;
            }

            _nodeStateInitialized = true;
            try
            {
                RuntimeHelpers.RunClassConstructor(typeof(StreamingNodeState).TypeHandle);
                IntPtr klass = Il2CppClassPointerStore<StreamingNodeState>.NativeClassPtr;
                int stride = klass == IntPtr.Zero ? -1 : ValueSize(klass);
                if (stride != NativeStreamingNodeStateStride)
                    throw new InvalidOperationException($"Unexpected native StreamingNodeState stride: {stride}.");

                _offStatus = RequireUnboxedFieldOffset(klass, "Status", 0);
                _offTransitionStatus = RequireUnboxedFieldOffset(klass, "TransitionStatus", 4);
                _offHasPendingForcedReintegration = RequireUnboxedFieldOffset(klass, "HasPendingForcedReintegrationRequest", 35);
                _offIntegratedNuggetGuid = RequireUnboxedFieldOffset(klass, "IntegratedNuggetGuid", 48);
                _offNuggetRefreshState = RequireUnboxedFieldOffset(klass, "NuggetRefreshState", 60);
                _offPendingIntegration = RequireUnboxedFieldOffset(klass, "PendingIntegration", 65);
                _offPendingDeIntegration = RequireUnboxedFieldOffset(klass, "PendingDeIntegration", 66);
                _offPendingReintegration = RequireUnboxedFieldOffset(klass, "PendingReintegration", 68);
                _offScheduledReintegration = RequireUnboxedFieldOffset(klass, "ScheduledReintegration", 69);

                _nodeStateStride = stride;
                _nodeStateVerified = true;
            }
            catch (Exception ex)
            {
                _nodeStateVerified = false;
                _nodeStateFailureReason = $"{ex.GetType().Name}: {ex.Message}";
                throw;
            }
        }

        private static int RequireUnboxedFieldOffset(IntPtr klass, string fieldName, int expectedUnboxedOffset)
        {
            IntPtr field = IL2CPP.il2cpp_class_get_field_from_name(klass, fieldName);
            if (field == IntPtr.Zero)
                throw new MissingFieldException(typeof(StreamingNodeState).FullName, fieldName);
            int unboxed = checked((int)IL2CPP.il2cpp_field_get_offset(field) - 16);
            if (unboxed != expectedUnboxedOffset)
                throw new InvalidOperationException(
                    $"Unexpected StreamingNodeState.{fieldName} unboxed offset: {unboxed} (expected {expectedUnboxedOffset}).");
            return unboxed;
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
            if (!EnsureInitialized(out string error))
            {
                throw new InvalidOperationException(error);
            }

            void** args = stackalloc void*[3];
            args[0] = (void*)IL2CPP.Il2CppObjectBaseToPtrNotNull(frame);
            args[1] = &streamingNodeId;
            args[2] = &contentSetId;

            IntPtr result = InvokeStatic(_getContentMaskMethod, args);
            if (result == IntPtr.Zero) return false;

            var root = new Il2CppSystem.Object(result);
            IntPtr unboxed = UnboxChecked(result, "System", "UInt64", 8);
            mask = *(ulong*)unboxed;
            GC.KeepAlive(root);
            return true;
        }

        internal static void SetDesiredActivityState(Frame frame, RuntimeStreamingNode node, long nuggetGuid, ulong mask)
        {
            if (!EnsureInitialized(out string error))
            {
                throw new InvalidOperationException(error);
            }

            WritePayload(_setDesiredActivityStateMethod, frame, node, StreamingPayloadArgument.Create(nuggetGuid, mask));
        }

        internal static void SelectDirectorNugget(Frame frame, RuntimeStreamingNode bucket, long nuggetGuid, ulong mask)
        {
            if (!frame.IsVerified || nuggetGuid == 0 || mask == 0 ||
                _getDesiredDirectorsStateMethod == IntPtr.Zero || _setDesiredDirectorsStateMethod == IntPtr.Zero)
                throw new InvalidOperationException("Invalid director payload request.");

            bool Matches(StreamingPayloadValue value) =>
                value.HasMask == 1 && value.Mask == mask && value.NuggetGuid == nuggetGuid;

            bool present = TryReadPayload(_getDesiredDirectorsStateMethod, frame, bucket, out var prior);
            if (present && Matches(prior)) return;
            try
            {
                WritePayload(_setDesiredDirectorsStateMethod, frame, bucket, StreamingPayloadArgument.Create(nuggetGuid, mask));
                if (!TryReadPayload(_getDesiredDirectorsStateMethod, frame, bucket, out var actual) || !Matches(actual))
                    throw new InvalidOperationException("Boss Rush director payload readback failed.");
            }
            catch
            {
                // A native callback may fail after accepting the request. Preserve
                // the prior optional mask, including a completely absent request.
                WritePayload(_setDesiredDirectorsStateMethod, frame, bucket,
                    present ? new StreamingPayloadArgument { HasValue = 1, Value = prior } : default);
                throw;
            }
        }

        private static void WritePayload(IntPtr method, Frame frame, RuntimeStreamingNode node, StreamingPayloadArgument payload)
        {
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
