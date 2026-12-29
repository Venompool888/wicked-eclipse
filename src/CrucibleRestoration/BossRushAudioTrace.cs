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

        private sealed class HookEntry<T> where T : Delegate
        {
            internal readonly NativeHook<T> Hook;
            internal readonly nint Address;
            internal readonly nint Detour;
            internal readonly nint TrampolineHandle;
            internal readonly T Trampoline;

            internal HookEntry(NativeHook<T> hook, nint address, nint detour)
            {
                Hook = hook;
                Address = address;
                Detour = detour;
                TrampolineHandle = hook != null ? hook.TrampolineHandle : IntPtr.Zero;
                Trampoline = hook?.Trampoline;
            }

            internal bool HasValidTrampoline =>
                Trampoline != null &&
                BossRushAudioPolicy.IsValidTrampoline(TrampolineHandle, Address, Detour);
        }

        private static readonly ResolveNative ResolveCallback = Resolve;
        private static readonly OpenNative OpenCallback = Open;
        private static readonly EnqueueNative EnqueueCallback = Enqueue;
        private static HookEntry<ResolveNative> _resolve;
        private static HookEntry<OpenNative> _open;
        private static HookEntry<EnqueueNative> _enqueue;
        private static volatile BossRushAudioPolicy _policy;
        private static int _inFlight, _faults, _detachingFlag;
        internal static int TakeFaults() => Interlocked.Exchange(ref _faults, 0);
        [ThreadStatic] private static BossRushAudioTracePolicy.ThreadState _threadState;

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
                Attach(ref _resolve, address + BossRushAudioPolicy.ResolveRva, ResolveCallback, "resolve", log);
                Attach(ref _open, address + BossRushAudioPolicy.OpenRva, OpenCallback, "open", log);
                Attach(ref _enqueue, address + BossRushAudioPolicy.EnqueueRva, EnqueueCallback, "enqueue", log);
                _policy = policy;
                log.EnqueueInfo("[boss-audio] trace ready source=dynamic-sequence");
            }
            catch (Exception ex)
            {
                Shutdown(log);
                log.EnqueueWarning($"[boss-audio] trace unavailable ({ex.GetType().Name})");
            }
        }

        private static void Attach<T>(ref HookEntry<T> slot, nint address, T callback,
            string name, DiagnosticLogBuffer log) where T : Delegate
        {
            nint detour = Marshal.GetFunctionPointerForDelegate(callback);
            var hook = new NativeHook<T>(address, detour);
            hook.Attach();
            var attached = new HookEntry<T>(hook, address, detour);
            if (!hook.IsHooked || !attached.HasValidTrampoline)
            {
                if (hook.IsHooked)
                {
                    bool detached = false;
                    try
                    {
                        hook.Detach();
                        detached = !hook.IsHooked;
                    }
                    catch (Exception ex)
                    {
                        log?.EnqueueWarning($"[boss-audio] trace invalid-trampoline detach failed for {name} ({ex.GetType().Name})");
                    }
                    if (!detached)
                    {
                        // Retain handle in slot so Shutdown() can still manage/retry detach.
                        // TryEnter checks HasValidTrampoline and never dereferences an invalid trampoline.
                        Volatile.Write(ref slot, attached);
                        log?.EnqueueWarning($"[boss-audio] trace retaining invalid-trampoline hook handle for {name}");
                    }
                }
                throw new InvalidOperationException("Invalid trace hook trampoline.");
            }
            Volatile.Write(ref slot, attached);
        }

        private static bool TryEnter<T>(ref HookEntry<T> slot, out T original) where T : Delegate
        {
            original = null;
            if (Volatile.Read(ref _detachingFlag) != 0) return false;
            Interlocked.Increment(ref _inFlight);
            if (Volatile.Read(ref _detachingFlag) != 0)
            {
                Interlocked.Decrement(ref _inFlight);
                return false;
            }
            var entry = Volatile.Read(ref slot);
            if (entry == null || !entry.HasValidTrampoline)
            {
                Interlocked.Decrement(ref _inFlight);
                return false;
            }
            original = entry.Trampoline;
            return true;
        }

        private static uint Resolve(uint eventId, nint arguments, uint count)
        {
            if (!TryEnter(ref _resolve, out var original)) return 0;
            uint node = 0;
            bool resolveEntered = false;
            BossRushAudioTracePolicy.ThreadState.ResolveFrame frame = default;
            try
            {
                var policy = _policy;
                if (policy == null) return original(eventId, arguments, count);
                var run = policy.Current;
                frame = _threadState.EnterResolve(Environment.TickCount64);
                resolveEntered = true;
                node = original(eventId, arguments, count);
                _threadState.ExitResolve(in frame, run, eventId, node, Environment.TickCount64);
                resolveEntered = false;
            }
            catch (Exception) { Interlocked.Increment(ref _faults); }
            finally
            {
                if (resolveEntered) _threadState.AbortResolve(in frame, Environment.TickCount64);
                Interlocked.Decrement(ref _inFlight);
            }
            return node;
        }

        private static uint Open(ulong gameObject, uint flags, nint callback, nint cookie, int type)
        {
            if (!TryEnter(ref _open, out var original)) return 0;
            uint id = 0;
            bool openEntered = false;
            BossRushAudioTracePolicy.ThreadState.OpenFrame frame = default;
            try
            {
                var policy = _policy;
                if (policy == null) return original(gameObject, flags, callback, cookie, type);
                frame = _threadState.EnterOpen();
                openEntered = true;
                id = original(gameObject, flags, callback, cookie, type);
                _threadState.ExitOpen(in frame, id);
                openEntered = false;
            }
            catch (Exception) { Interlocked.Increment(ref _faults); }
            finally
            {
                if (openEntered) _threadState.AbortOpen();
                Interlocked.Decrement(ref _inFlight);
            }
            return id;
        }

        private static int Enqueue(nint playlist, uint node)
        {
            if (!TryEnter(ref _enqueue, out var original)) return BossRushAudioPolicy.Failed;
            int result = BossRushAudioPolicy.Failed;
            try
            {
                var policy = _policy;
                if (policy == null) return original(playlist, node);
                bool hasPending = _threadState.TryConsumeEnqueue(out var pending);
                result = original(playlist, node);
                if (hasPending && result == 1 && playlist != 0)
                    policy.Trace.Enqueued(ref pending, policy.Current, node, Environment.TickCount64);
            }
            catch (Exception) { Interlocked.Increment(ref _faults); }
            finally { Interlocked.Decrement(ref _inFlight); }
            return result;
        }

        internal static void Shutdown(DiagnosticLogBuffer log = null)
        {
            _policy = null;
            int detachingInt = Interlocked.Exchange(ref _detachingFlag, 1);
            if (detachingInt != 0)
            {
                log?.EnqueueWarning("[boss-audio] trace detach deferred (already detaching); pass-through retained");
                return;
            }
            try
            {
                if (Volatile.Read(ref _inFlight) != 0)
                {
                    // Leave installed detours as pass-through rather than freeing a live trampoline.
                    log?.EnqueueWarning("[boss-audio] trace detach deferred (in-flight callers); pass-through retained");
                    return;
                }
                bool ok = true;
                ok &= TryDetach(ref _enqueue, "enqueue", log);
                ok &= TryDetach(ref _open, "open", log);
                ok &= TryDetach(ref _resolve, "resolve", log);
                if (!ok)
                    log?.EnqueueWarning("[boss-audio] trace detach incomplete; valid hooks retained as pass-through");
            }
            finally
            {
                // Never strand detaching flag if Detach() throws or is deferred.
                Volatile.Write(ref _detachingFlag, 0);
            }
        }

        private static bool TryDetach<T>(ref HookEntry<T> slot, string name, DiagnosticLogBuffer log) where T : Delegate
        {
            var entry = Volatile.Read(ref slot);
            if (entry == null) return true;
            try
            {
                if (entry.Hook != null)
                {
                    entry.Hook.Detach();
                    if (entry.Hook.IsHooked)
                    {
                        log?.EnqueueWarning($"[boss-audio] trace detach unconfirmed for {name}");
                        return false;
                    }
                }
                Volatile.Write(ref slot, null);
                return true;
            }
            catch (Exception ex)
            {
                log?.EnqueueWarning($"[boss-audio] trace detach failed for {name} ({ex.GetType().Name})");
                return false;
            }
        }
    }
}
