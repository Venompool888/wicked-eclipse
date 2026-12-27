using System;
using System.Runtime.InteropServices;
using System.Threading;
using MelonLoader.NativeUtils;

namespace CrucibleRestoration
{
    // OpenBeta 27657695 Windows x64. Observe the SWIG exports used by the five-argument
    // SoundHandleProtected.Play. Keep the callbacks rooted for the lifetime of the hooks.
    internal static class BossRushAudioTrace
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate uint ResolveNative(uint eventId, nint arguments, uint count);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate uint OpenNative(ulong gameObject, uint flags, nint callback, nint cookie, int type);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int EnqueueNative(nint playlist, uint node);

        private static readonly ResolveNative ResolveCallback = Resolve;
        private static readonly OpenNative OpenCallback = Open;
        private static readonly EnqueueNative EnqueueCallback = Enqueue;
        private static NativeHook<ResolveNative> _resolve;
        private static NativeHook<OpenNative> _open;
        private static NativeHook<EnqueueNative> _enqueue;
        private static volatile BossRushAudioPolicy _policy;
        private static int _inFlight, _faults;
        private static volatile bool _detaching;
        internal static int TakeFaults() => Interlocked.Exchange(ref _faults, 0);
        [ThreadStatic] private static BossRushAudioTracePolicy.Pending _pending;

        // Diagnostic hooks are optional. Do not undo the playback guard if one is unavailable.
        internal static void Install(BossRushAudioPolicy policy, ReadOnlySpan<byte> game,
            ReadOnlySpan<byte> sound, nint address, DiagnosticLogBuffer log)
        {
            try
            {
                if (!BossRushAudioPolicy.TraceCompatible(game, sound))
                {
                    log.EnqueueWarning("[boss-audio] trace unavailable, unsupported event path");
                    return;
                }
                Attach(ref _resolve, address + BossRushAudioPolicy.ResolveRva, ResolveCallback);
                Attach(ref _open, address + BossRushAudioPolicy.OpenRva, OpenCallback);
                Attach(ref _enqueue, address + BossRushAudioPolicy.EnqueueRva, EnqueueCallback);
                _policy = policy;
                log.EnqueueInfo("[boss-audio] trace ready source=dynamic-sequence");
            }
            catch (Exception ex)
            {
                Shutdown();
                log.EnqueueWarning($"[boss-audio] trace unavailable ({ex.GetType().Name})");
            }
        }

        private static void Attach<T>(ref NativeHook<T> hook, nint address, T callback) where T : Delegate
        {
            nint detour = Marshal.GetFunctionPointerForDelegate(callback);
            hook = new NativeHook<T>(address, detour);
            hook.Attach();
            nint original = hook.TrampolineHandle;
            if (!hook.IsHooked || original == 0 || original == address || original == detour || hook.Trampoline == null)
                throw new InvalidOperationException();
        }

        private static uint Resolve(uint eventId, nint arguments, uint count)
        {
            Interlocked.Increment(ref _inFlight);
            uint node = 0;
            try
            {
                _pending = default;
                var run = _policy?.Current;
                var original = _detaching ? null : _resolve?.Trampoline;
                if (original == null) return 0;
                node = original(eventId, arguments, count);
                if (run != null && node != 0 && eventId != 0)
                    _pending = new BossRushAudioTracePolicy.Pending(run, eventId, node, Environment.TickCount64);
            }
            catch (Exception) { Interlocked.Increment(ref _faults); }
            finally { Interlocked.Decrement(ref _inFlight); }
            return node;
        }

        private static uint Open(ulong gameObject, uint flags, nint callback, nint cookie, int type)
        {
            Interlocked.Increment(ref _inFlight);
            uint id = 0;
            try
            {
                var pending = _pending;
                _pending = default;
                var original = _detaching ? null : _open?.Trampoline;
                if (original == null) return 0;
                id = original(gameObject, flags, callback, cookie, type);
                pending.Open(id);
                _pending = pending;
            }
            catch (Exception) { Interlocked.Increment(ref _faults); }
            finally { Interlocked.Decrement(ref _inFlight); }
            return id;
        }

        private static int Enqueue(nint playlist, uint node)
        {
            Interlocked.Increment(ref _inFlight);
            int result = BossRushAudioPolicy.Failed;
            try
            {
                var pending = _pending;
                _pending = default;
                var original = _detaching ? null : _enqueue?.Trampoline;
                if (original == null) return result;
                result = original(playlist, node);
                var policy = _policy;
                if (result == 1 && playlist != 0 && policy != null)
                    policy.Trace.Enqueued(ref pending, policy.Current, node, Environment.TickCount64);
            }
            catch (Exception) { Interlocked.Increment(ref _faults); }
            finally { Interlocked.Decrement(ref _inFlight); }
            return result;
        }

        internal static void Shutdown()
        {
            _policy = null;
            _detaching = true;
            if (Volatile.Read(ref _inFlight) != 0)
            {
                // Leave installed detours as pass-through rather than freeing a live trampoline.
                _detaching = false;
                return;
            }
            try { _enqueue?.Detach(); } catch { }
            try { _open?.Detach(); } catch { }
            try { _resolve?.Detach(); } catch { }
        }
    }
}
