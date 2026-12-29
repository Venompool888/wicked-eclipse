using System;
using System.Runtime.CompilerServices;
using Il2CppMoon.Forsaken;
using PatchOwner = HarmonyLib.Harmony;
using RoomList = Il2CppMoon.Collections.BlockList<string>;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static HookCircuitBreaker _roomTelemetryBreaker;
        private static bool _reportedMissingRoomBuffers;

        private static void InstallRoomTelemetryGuard(PatchOwner harmony)
        {
            try
            {
                // The two instance methods are unique in OpenBeta 37081. Never patch
                // the shared BlockList implementation or the transport.
                RuntimeHelpers.RunClassConstructor(typeof(CoreTelemetry).TypeHandle);
                RuntimeHelpers.RunClassConstructor(typeof(RoomList).TypeHandle);
                PatchRequired(harmony, typeof(CoreTelemetry), nameof(CoreTelemetry.RecordCrucibleRoomStart),
                    Type.EmptyTypes, typeof(void), prefix: nameof(PrefixRecordRoom));
                PatchRequired(harmony, typeof(CoreTelemetry), nameof(CoreTelemetry.RecordCrucibleRoomCompletion),
                    Type.EmptyTypes, typeof(void), prefix: nameof(PrefixRecordRoom));
            }
            catch (Exception ex)
            {
                _logBuffer?.EnqueueWarning($"[room-stats] Guard installation incomplete ({ex.GetType().Name}).");
            }
        }

        private static RoomBufferState ReadRoomBuffer(RoomList list) =>
            new(list.m_pool != null, list.m_blocks != null, list.m_blockCount, list.m_count);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixRecordRoom(CoreTelemetry __instance)
        {
            if (!_installed || __instance == null || !_roomTelemetryBreaker.CanExecute) return true;
            try
            {
                if (Il2Cpp.CoreTelemetriaUtils.Disabled) return true;
                var run = __instance.m_currentInfiniteDungeonRunData;
                if (run == null || SessionSafetyGate.ResolveView(_config) == null) return true;
                var entered = ReadRoomBuffer(run.RoomsEntered);
                var completed = ReadRoomBuffer(run.RoomsCompleted);
                if (__instance.m_currentInfiniteDungeonRunData?.Pointer != run.Pointer) return true;

                switch (RoomBufferState.Decide(run.RunIsActive, entered, completed))
                {
                    case RoomRecordAction.Reacquire:
                        // Finish/end-session can leave a reference after the list buffers
                        // were returned. The original method rents and initializes a run
                        // only for a null cache. Do not release or mutate the pooled object.
                        __instance.m_currentInfiniteDungeonRunData = null;
                        _logBuffer?.EnqueueInfo("[room-stats] Cleared returned run reference before native acquisition.");
                        return true;
                    case RoomRecordAction.SkipUnavailable:
                        // Replacing an active run would lose its other counters. Retry
                        // on the next event with a fresh snapshot of both lists.
                        if (!_reportedMissingRoomBuffers)
                        {
                            _reportedMissingRoomBuffers = true;
                            _logBuffer?.EnqueueWarning("[room-stats] Both active room buffers are unavailable. Skipped room record.");
                        }
                        return false;
                    default:
                        return true;
                }
            }
            catch (Exception ex)
            {
                RecordHookFailure(_roomTelemetryBreaker, ex);
                return true;
            }
        }
    }
}
