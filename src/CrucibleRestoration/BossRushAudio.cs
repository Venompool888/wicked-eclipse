using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using MelonLoader.NativeUtils;

namespace CrucibleRestoration
{
    // Local playback protection stays independent of the simulation and its hooks.
    internal static unsafe class BossRushAudio
    {
        // All three callers pass the same five arguments and handle a non-success result
        // by resetting the sequence state. This is downstream of the Play command queue.
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int PlayNative(nint manager, uint playingId, nint sequence, nint host, nint transition);

        private static readonly BossRushAudioPolicy Policy = new();
        private static readonly BossRushAudioPolicy.HookLifecycle Hook = new();
        private static readonly PlayNative Callback = Dispatch;
        private static NativeHook<PlayNative> _hook;
        private static nint _contains;
        private static long _nextReport;
        private static long _reportedPlaylist;
        private static bool _viewFault;

        // Called once on the main thread after the audio plugin has had time to load.
        internal static void Install(DiagnosticLogBuffer log)
        {
            try
            {
                if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
                    throw new PlatformNotSupportedException();
                using var process = Process.GetCurrentProcess();
                ProcessModule game = null, sound = null;
                foreach (ProcessModule module in process.Modules)
                {
                    if (string.Equals(module.ModuleName, "GameAssembly.dll", StringComparison.OrdinalIgnoreCase))
                        game = module;
                    if (string.Equals(module.ModuleName, "AkUnitySoundEngine.dll", StringComparison.OrdinalIgnoreCase))
                        sound = module;
                }
                if (game == null || sound == null ||
                    !BossRushAudioPolicy.Compatible(Image(game), Image(sound)))
                {
                    log.EnqueueWarning("[boss-audio] disabled, missing or unsupported game/audio image");
                    return;
                }

                nint target = sound.BaseAddress + BossRushAudioPolicy.PlayRva;
                _contains = sound.BaseAddress + BossRushAudioPolicy.ContainsRva;
                var detour = Marshal.GetFunctionPointerForDelegate(Callback);
                _hook = new NativeHook<PlayNative>(target, detour);
                Hook.MarkAttachStarted();
                _hook.Attach();
                nint trampoline = _hook.TrampolineHandle;
                if (!_hook.IsHooked || !Hook.TryPublish(trampoline, target, detour))
                    throw new InvalidOperationException("Invalid playback hook trampoline.");
                log.EnqueueInfo("[boss-audio] ready build=27657695 scope=all-trials");
                BossRushAudioTrace.Install(Policy, Image(game), Image(sound), sound.BaseAddress, log);
            }
            catch (Exception ex)
            {
                RollbackInstall(log);
                log.EnqueueWarning($"[boss-audio] disabled ({ex.GetType().Name})");
            }
        }

        private static ReadOnlySpan<byte> Image(ProcessModule module) =>
            new ReadOnlySpan<byte>((void*)module.BaseAddress, module.ModuleMemorySize);

        // Observe only confirmed state, including an already running trial on late join.
        // Never dereference a missing dungeon state on the way into a realm.
        private static void Observe(Frame frame)
        {
            if (frame == null) return;
            long ownerSessionId = frame.Game != null ? frame.Game.Pointer.ToInt64() : 0;
            if (ownerSessionId == 0) return;
            long epoch = Policy.SessionEpoch;
            long frameNumber = frame.Number;
            long source = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
            var phase = source == 0 ? TrialPhase.Finished : (TrialPhase)InfiniteDungeonAPI.GetDungeonState(frame);
            Policy.Observe(epoch, frameNumber, source, phase, ownerSessionId);
        }

        // Generation and forced transfers can precede the next view update.
        internal static void OnTransition(Frame frame)
        {
            if (Hook.Original == IntPtr.Zero) return;
            try { if (frame.IsVerified) Observe(frame); }
            catch (Exception) { /* Retry from the view without affecting simulation. */ }
        }

        internal static void Update(bool inRealm, DiagnosticLogBuffer log)
        {
            if (Hook.Original == IntPtr.Zero) return;
            if (!inRealm) InvalidateSession();
            else
            {
                try
                {
                    // A transient missing view during streaming must not end protection.
                    Observe(ViewFrame.ActiveNoAssertMaybeNull?.GetQtnVerified());
                    _viewFault = false;
                }
                catch (Exception ex)
                {
                    if (!_viewFault) log.EnqueueWarning($"[boss-audio] view unavailable ({ex.GetType().Name})");
                    _viewFault = true;
                }
            }
            long playlist = Policy.Playlist;
            bool changed = _reportedPlaylist != playlist;
            if (changed)
            {
                _reportedPlaylist = playlist;
                log.EnqueueInfo($"[boss-audio] active={playlist != 0} playlist={playlist}");
            }
            Report(log, flush: changed);
        }

        internal static void Clear() => Policy.Clear();

        // Advance monotonic sessionEpoch and clear scope without requiring a recognized menu scene.
        internal static void InvalidateSession(long newOwnerSessionId = 0) => Policy.InvalidateSession(newOwnerSessionId);

        private static int Dispatch(nint manager, uint playingId, nint sequence, nint host, nint transition)
        {
            if (!Hook.TryEnter(out nint original)) return BossRushAudioPolicy.Failed;
            try
            {
                return Policy.Dispatch(Environment.TickCount64, (delegate* unmanaged<nint, uint, byte>)_contains,
                    (delegate* unmanaged<nint, uint, nint, nint, nint, int>)original,
                    manager, playingId, sequence, host, transition);
            }
            finally { Hook.Exit(); }
        }

        private static void Report(DiagnosticLogBuffer log, bool flush = false)
        {
            long now = Environment.TickCount64;
            Policy.Trace.Drain(now, 64, log.EnqueueWarning);
            if (!flush && now < _nextReport) return;
            _nextReport = now + 10000;
            int forwarded = Policy.TakeForwarded();
            int skipped = Policy.TakeSkipped();
            int linked = Policy.Trace.TakeLinked();
            int dropped = Policy.Trace.TakeDropped();
            int slotDropped = Policy.Trace.TakeSlotDropped();
            int suppressed = Policy.Trace.TakeSuppressed();
            int faults = BossRushAudioTrace.TakeFaults();
            if (faults != 0) log.EnqueueWarning($"[boss-audio] trace faults={faults}");
            if (forwarded != 0 || skipped != 0 || linked != 0 || dropped != 0 || slotDropped != 0 || suppressed != 0)
                log.EnqueueInfo($"[boss-audio] checked={forwarded + skipped} skipped={skipped} linked={linked} dropped={dropped} slotDropped={slotDropped} suppressed={suppressed}");
        }

        // Mid-game installation rollback: clear policy first, keep any validated trampoline
        // passing through if detach cannot complete safely, and never swallow failed detach.
        private static void RollbackInstall(DiagnosticLogBuffer log)
        {
            InvalidateSession();
            BossRushAudioTrace.Shutdown(log);
            var result = DetachHook();
            switch (result)
            {
                case BossRushAudioPolicy.HookLifecycle.DetachResult.Detached:
                case BossRushAudioPolicy.HookLifecycle.DetachResult.NotAttached:
                    _hook = null;
                    _contains = 0;
                    break;
                case BossRushAudioPolicy.HookLifecycle.DetachResult.DeferredInFlight:
                    log?.EnqueueWarning("[boss-audio] install rollback deferred (in-flight callers); pass-through retained");
                    break;
                case BossRushAudioPolicy.HookLifecycle.DetachResult.FailedRetainedPassThrough:
                    log?.EnqueueWarning("[boss-audio] install rollback detach failed; validated pass-through retained");
                    break;
                case BossRushAudioPolicy.HookLifecycle.DetachResult.FailedInvalidTrampoline:
                    log?.EnqueueWarning("[boss-audio] install rollback detach failed with invalid trampoline");
                    break;
            }
        }

        // Process-exit shutdown: clear policy first and only clear _original after confirmed detach.
        internal static void Shutdown(DiagnosticLogBuffer log = null)
        {
            InvalidateSession();
            BossRushAudioTrace.Shutdown(log);
            if (log != null) Report(log, flush: true);
            var result = DetachHook();
            switch (result)
            {
                case BossRushAudioPolicy.HookLifecycle.DetachResult.Detached:
                case BossRushAudioPolicy.HookLifecycle.DetachResult.NotAttached:
                    _hook = null;
                    _contains = 0;
                    break;
                case BossRushAudioPolicy.HookLifecycle.DetachResult.DeferredInFlight:
                    log?.EnqueueWarning("[boss-audio] shutdown detach deferred (in-flight callers); pass-through retained");
                    break;
                case BossRushAudioPolicy.HookLifecycle.DetachResult.FailedRetainedPassThrough:
                    log?.EnqueueWarning("[boss-audio] shutdown detach failed; validated pass-through retained");
                    break;
                case BossRushAudioPolicy.HookLifecycle.DetachResult.FailedInvalidTrampoline:
                    log?.EnqueueWarning("[boss-audio] shutdown detach failed with invalid trampoline");
                    break;
            }
        }

        private static BossRushAudioPolicy.HookLifecycle.DetachResult DetachHook()
        {
            var hook = _hook;
            return Hook.TryDetach(() =>
            {
                if (hook == null) return true;
                hook.Detach();
                return !hook.IsHooked;
            });
        }
    }
}
