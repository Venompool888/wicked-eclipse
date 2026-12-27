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
        private static readonly PlayNative Callback = Dispatch;
        private static NativeHook<PlayNative> _hook;
        private static nint _original, _contains;
        private static int _inFlight;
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
                _hook.Attach();
                nint trampoline = _hook.TrampolineHandle;
                if (!_hook.IsHooked || trampoline == 0 || trampoline == target || trampoline == detour)
                    throw new InvalidOperationException();
                Volatile.Write(ref _original, trampoline);
                log.EnqueueInfo("[boss-audio] ready build=27657695 scope=all-trials");
                BossRushAudioTrace.Install(Policy, Image(game), Image(sound), sound.BaseAddress, log);
            }
            catch (Exception ex)
            {
                Shutdown();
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
            long source = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
            if (source == 0) Policy.Clear();
            else Policy.Observe(source, (TrialPhase)InfiniteDungeonAPI.GetDungeonState(frame));
        }

        // Generation and forced transfers can precede the next view update.
        internal static void OnTransition(Frame frame)
        {
            if (Volatile.Read(ref _original) == IntPtr.Zero) return;
            try { if (frame.IsVerified) Observe(frame); }
            catch (Exception) { /* Retry from the view without affecting simulation. */ }
        }

        internal static void Update(bool inRealm, DiagnosticLogBuffer log)
        {
            if (Volatile.Read(ref _original) == IntPtr.Zero) return;
            if (!inRealm) Clear();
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

        private static int Dispatch(nint manager, uint playingId, nint sequence, nint host, nint transition)
        {
            Interlocked.Increment(ref _inFlight);
            try
            {
                nint original = Volatile.Read(ref _original);
                if (original == 0) return BossRushAudioPolicy.Failed;
                return Policy.Dispatch(Environment.TickCount64, (delegate* unmanaged<nint, uint, byte>)_contains,
                    (delegate* unmanaged<nint, uint, nint, nint, nint, int>)original,
                    manager, playingId, sequence, host, transition);
            }
            finally { Interlocked.Decrement(ref _inFlight); }
        }

        private static void Report(DiagnosticLogBuffer log, bool flush = false)
        {
            int limit = flush ? 64 : 16;
            for (int i = 0; i < limit && Policy.Trace.TryRead(out string message); i++)
                log.EnqueueWarning(message);
            long now = Environment.TickCount64;
            if (!flush && now < _nextReport) return;
            _nextReport = now + 10000;
            int forwarded = Policy.TakeForwarded();
            int skipped = Policy.TakeSkipped();
            int linked = Policy.Trace.TakeLinked();
            int dropped = Policy.Trace.TakeDropped();
            int faults = BossRushAudioTrace.TakeFaults();
            if (faults != 0) log.EnqueueWarning($"[boss-audio] trace faults={faults}");
            if (forwarded != 0 || skipped != 0 || linked != 0 || dropped != 0)
                log.EnqueueInfo($"[boss-audio] checked={forwarded + skipped} skipped={skipped} linked={linked} dropped={dropped}");
        }

        internal static void Shutdown(DiagnosticLogBuffer log = null)
        {
            Clear();
            BossRushAudioTrace.Shutdown();
            Interlocked.Exchange(ref _original, IntPtr.Zero);
            if (log != null) Report(log, flush: true);
            // At process exit never release a trampoline still in use by the sound thread.
            if (Volatile.Read(ref _inFlight) != 0) return;
            try { _hook?.Detach(); } catch { }
        }
    }
}
