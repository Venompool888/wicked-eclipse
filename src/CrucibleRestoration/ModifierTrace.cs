using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using CrucibleRestoration.Diagnostics;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using MelonLoader.NativeUtils;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        // Build 27653031, Windows x64. ProxyGroup is a by-value aggregate passed
        // indirectly. Keep all scalar structs as their exact 64-bit words.
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr AddModifierNative(IntPtr frame, long entity, long item, long data,
            IntPtr proxy, long scaling, byte* added, long stacks, byte bypass, IntPtr method);

        private const string AddModifierField =
            "NativeMethodInfoPtr_AddModifier_Internal_Static_ptr_ModifierInstance_Frame_EntityRef_ItemRef_AssetRefModifierData_ProxyGroup_ScalingMeta_byref_Boolean_FP_Boolean_0";
        private static readonly AddModifierNative ModifierDetour = ObserveAddModifier;
        private static NativeHook<AddModifierNative> _modifierHook;
        private static readonly object ModifierAttachGate = new();
        private static volatile AddModifierNative _addOriginal;
        private static volatile ModifierTracePolicy _trace;
        private static bool _modifierViewReady;
        private static long _nextModifierView;
        private static int _traceErrors, _snapshotNumber;
        private static volatile ModifierOverflowGuard _overflowGuard;
        private static int _playlistErrors;

        private static void InstallModifierOverflowGuard(HarmonyLib.Harmony harmony)
        {
            try
            {
                // 27653031: the full-list branch formats its message after the
                // re-add check. Quantum's LogErrorStream.Log(string) is a short
                // tail jump to this unique static method. Leave AddModifier alone.
                if (!TryGetGameAssemblyRange(out ulong start, out ulong end))
                    throw new InvalidOperationException("assembly");
                var owner = typeof(Il2CppMoon.LogCommon);
                var address = ResolveNativeMethodPointer(owner,
                    "NativeMethodInfoPtr_Error_Public_Static_Void_String_0", start, end);
                if ((ulong)address.ToInt64() - start != 0x17D822C)
                    throw new InvalidOperationException("entry");
                PatchRequired(harmony, owner, "Error", new[] { typeof(string) }, typeof(void),
                    prefix: nameof(PrefixModifierOverflowError));
                _overflowGuard = new ModifierOverflowGuard();
                _logBuffer.EnqueueInfo("[mod81] overflow guard ready trial=1 limit=81");
            }
            catch (Exception ex)
            {
                _overflowGuard = null;
                _logBuffer.EnqueueWarning($"[mod81] overflow guard unavailable ({ex.GetType().Name}), errors pass through");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PrefixModifierOverflowError(string __0)
        {
            try { return !_installed || (_overflowGuard?.Forward(__0) ?? true); }
            catch { return true; } // Never report errors recursively from a log callback.
        }

        private static void UpdateOverflowGuard(long source, long now)
        {
            int repeats = _overflowGuard?.Update(source, now) ?? 0;
            if (repeats > 0)
                _logBuffer.EnqueueWarning($"[mod81] overflow repeats={repeats} limit=81 new modifiers ignored");
        }

        private static void InstallModifierTrace()
        {
            try
            {
                if (!ModifierSnapshot.Supported()) throw new InvalidOperationException("layout");
                // The native detour forwards every modifier addition, including
                // those outside the trial. Disabling just its logger is too late.
                if (!_config.HookModifierAdds)
                {
                    _modifierViewReady = true;
                    _logBuffer.EnqueueInfo("[mod81] ready mode=view-only near=72 limit=81 local=true");
                    return;
                }
                if (!TryGetGameAssemblyRange(out ulong start, out ulong end))
                    throw new InvalidOperationException("assembly");
                IntPtr address = ResolveNativeMethodPointer(typeof(ModifierSystem), AddModifierField, start, end);
                // The KB's previous build has a different entry. Never patch by raw RVA.
                if ((ulong)address.ToInt64() - start != 0xB4F26C)
                    throw new InvalidOperationException("entry");
                _modifierHook = new NativeHook<AddModifierNative>(address, Marshal.GetFunctionPointerForDelegate(ModifierDetour));
                lock (ModifierAttachGate)
                {
                    _modifierHook.Attach();
                    var handle = _modifierHook.TrampolineHandle;
                    if (!_modifierHook.IsHooked || handle == IntPtr.Zero || handle == address || handle == _modifierHook.Detour)
                        throw new InvalidOperationException("attach");
                    _addOriginal = _modifierHook.Trampoline ?? throw new InvalidOperationException("trampoline");
                }
                _modifierViewReady = true;
                _logBuffer.EnqueueInfo("[mod81] ready build=27653031 near=72 limit=81 local=true");
            }
            catch (Exception ex)
            {
                DetachModifierTrace();
                _logBuffer.EnqueueWarning($"[mod81] disabled: incompatible native method or layout ({ex.GetType().Name})");
            }
        }

        private static void ResetModifierTrace()
        {
            UpdateOverflowGuard(0, Environment.TickCount64);
            _playlistErrors = 0;
            _trace = null;
            _nextModifierView = 0;
            Volatile.Write(ref _traceErrors, 0);
            ModifierSnapshot.Reset();
        }

        private static void DetachModifierTrace()
        {
            UpdateOverflowGuard(0, Environment.TickCount64);
            _overflowGuard = null;
            _modifierViewReady = false;
            _trace = null;
            try { _modifierHook?.Detach(); } catch { }
            _modifierHook = null;
        }

        private static void TraceFault(string site, Exception ex)
        {
            int errors = Interlocked.Increment(ref _traceErrors);
            if (errors >= 5) _trace = null;
            if (errors == 1 || errors == 5)
                _logBuffer?.EnqueueWarning($"[mod81] fault={site} type={ex.GetType().Name} disabled={errors >= 5}");
        }

        // A verified view supplies a baseline for each player even if nothing is added
        // at a floor change. Never let this view decide any simulation behavior.
        internal static void PollModifierView()
        {
            long now = Environment.TickCount64;
            bool trace = _modifierViewReady && Volatile.Read(ref _traceErrors) < 5;
            if ((!trace && _overflowGuard == null) || now < _nextModifierView || _playlistErrors >= 5) return;
            _nextModifierView = now + 250;
            Frame frame;
            long source;
            try
            {
                frame = ViewFrame.ActiveNoAssertMaybeNull?.GetQtnVerified();
                source = frame == null ? 0 : InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
                _playlistErrors = 0;
            }
            catch (Exception ex)
            {
                UpdateOverflowGuard(0, now);
                if (++_playlistErrors == 5)
                {
                    _trace = null;
                    _logBuffer.EnqueueWarning($"[mod81] playlist unavailable ({ex.GetType().Name}), passing errors through until menu");
                }
                return;
            }
            UpdateOverflowGuard(source, now);
            if (!trace || frame == null) return;
            LogRejectionCounts(now);
            try
            {
                if (source != CoopTrialPolicy.FirstPlaylist)
                {
                    LogRejectionCounts(now, true);
                    _trace = null;
                    return;
                }
                if (_trace == null)
                {
                    _trace = new ModifierTracePolicy();
                    _logBuffer.EnqueueInfo($"[mod81] trial frame={frame.Number}");
                }
                var policy = _trace;
                if (policy == null) return;
                var active = RuntimeCharacterDataAPI.FindAllActiveCharacters(frame);
                int n = active.Count();
                for (int i = 0; i < n && i < 4; i++)
                {
                    var character = active.GetCharacterRef(i);
                    if (!character.IsValid) continue;
                    var hero = RuntimeCharacterDataAPI.GetCharacterHero(frame, character);
                    if (!TryReadHero(frame, hero, character, out var state)) continue;
                    bool inRun = InfiniteDungeonAPI.IsPlayerInActiveRun(frame, character);
                    int floor = inRun ? InfiniteDungeonAPI.GetFloorIndexForPosition(frame, character, state.Position, out _) : -1;
                    if (!ModifierSnapshot.TryList(frame, hero, out var first, out int count)) continue;
                    var decision = policy.View(unchecked((long)hero.Raw), new ModifierView(floor, state.Alive, inRun, count));
                    if (decision.Log)
                        ReportModifiers(decision, first, count, $"view frame={frame.Number} hero={hero.Index} version={hero.Version} floor={floor} alive={state.Alive} inRun={inRun}");
                }
            }
            catch (Exception ex) { TraceFault("view", ex); }
        }

        private static void LogRejectionCounts(long now, bool force = false)
        {
            var policy = _trace;
            if (policy == null) return;
            var counts = policy.DrainCounts(now, force);
            if (counts.Verified != 0 || counts.Predicted != 0)
                _logBuffer.EnqueueInfo($"[mod81] refusals verified={counts.Verified} predicted={counts.Predicted}");
        }

        private static IntPtr ObserveAddModifier(IntPtr f, long entity, long item, long data, IntPtr proxy,
            long scaling, byte* added, long stacks, byte bypass, IntPtr method)
        {
            // Forward once, including hidden MethodInfo and out flag. The original
            // may resize the list, so no borrowed pointers are taken before it runs.
            var original = _addOriginal;
            if (original == null)
            {
                // Attach publishes the detour just before MelonLoader supplies its trampoline.
                lock (ModifierAttachGate) original = _addOriginal;
            }
            IntPtr result = original(f, entity, item, data, proxy, scaling, added, stacks, bypass, method);
            var policy = _trace;
            if (policy == null || !_installed || f == IntPtr.Zero || (result != IntPtr.Zero && added != null && *added == 0))
                return result;
            try
            {
                var frame = Il2CppInterop.Runtime.Runtime.Il2CppObjectPool.Get<Frame>(f);
                var target = new EntityRef { Raw = unchecked((ulong)entity) };
                if (!target.IsValid || !ModifierSnapshot.TryList(frame, target, out var first, out int count) ||
                    count < ModifierTracePolicy.Near) return result;
                bool failed = result == IntPtr.Zero;
                bool verified = frame.IsVerified;
                var origin = (ProxyGroup*)proxy;
                long sourceId = origin == null ? 0 : origin->m_assetProxy.Id.Value;
                var decision = policy.Add(Environment.TickCount64, entity, count, failed, data, verified, item, sourceId);
                if (decision.Log)
                {
                    ulong* bits = stackalloc ulong[8];
                    int heroIndex = ResolveComponentIndex<HeroComponent>(ref _heroComponentIndex);
                    string kind = heroIndex < 0 || !TryGetComponentSetBlocks(frame, target, bits)
                        ? "entity" : IsComponentBitSet(bits, heroIndex) ? "hero" : "npc";
                    string source = proxy == IntPtr.Zero ? "none" : ModifierSnapshot.DescribeProxy((ProxyGroup*)proxy);
                    string status = failed ? "rejected" : "added";
                    ReportModifiers(decision, first, count, $"{status} frame={frame.Number} verified={verified} {kind}={target.Index} version={target.Version} " +
                        $"id={data:X16} from={source} itemIndex={(int)item} stackRaw={stacks} suppressed={decision.Suppressed}");
                }
            }
            catch (Exception ex) { TraceFault("add", ex); }
            return result;
        }

        private static void ReportModifiers(TraceDecision decision, ModifierInstance* first, int count, string header)
        {
            int seq = Interlocked.Increment(ref _snapshotNumber);
            _logBuffer.EnqueueInfo($"[mod81] seq={seq} {header} count={count} dump={decision.Dump}");
            if (!decision.Dump || count == 0) return;
            var entries = ModifierSnapshot.Describe(first, count).Split('|');
            const int chunk = 10;
            for (int i = 0; i < entries.Length; i += chunk)
                _logBuffer.EnqueueInfo($"[mod81] seq={seq} offset={i} " +
                    string.Join("|", entries, i, Math.Min(chunk, entries.Length - i)));
        }
    }
}
