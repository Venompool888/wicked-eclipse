using System;
using System.Collections.Generic;

namespace CrucibleRestoration.Diagnostics
{
    internal readonly record struct ModifierView(int Floor, bool Alive, bool InRun, int Count);
    internal readonly record struct TraceDecision(bool Log, bool Dump, int Suppressed = 0);

    // Simulation can replay the same frame. Bound by wall clock, never by predicted frame number.
    // Instance lifetime is one trial. No frame, wrapper or native pointer may be retained here.
    internal sealed class ModifierTracePolicy
    {
        internal const int DefaultCapacity = ModifierCapPolicy.VanillaCap;
        internal const int NearMargin = 9;

        internal int Capacity { get; }
        internal int Near { get; }

        internal ModifierTracePolicy(int capacity = DefaultCapacity)
        {
            Capacity = Math.Clamp(capacity, ModifierCapPolicy.VanillaCap, ModifierCapPolicy.MaxSafeCap);
            Near = Capacity - NearMargin;
        }

        private readonly object _gate = new();
        private readonly Dictionary<long, ModifierView> _views = new();
        private readonly Dictionary<(long, bool, int), long> _dumps = new();
        private readonly Dictionary<(long, bool, long, long, long), (long Time, int Skipped)> _rejects = new();
        private int _verified, _predicted;
        private long _lastReport;

        internal (int Verified, int Predicted) DrainCounts(long now, bool force = false)
        {
            lock (_gate)
            {
                if (!force && now - _lastReport < 1000) return default;
                var result = (_verified, _predicted);
                _verified = _predicted = 0;
                _lastReport = now;
                return result;
            }
        }
        private long _window;
        private int _lines, _lost;

        internal static bool IsRejected(int count, bool failed, int capacity = DefaultCapacity) =>
            failed && count == capacity;

        internal TraceDecision View(long target, ModifierView state)
        {
            lock (_gate)
            {
                bool seen = _views.TryGetValue(target, out var old);
                if (seen && old == state) return default;
                if (_views.Count >= 64 && !seen) _views.Clear();
                _views[target] = state;
                bool transition = !seen || old.Floor != state.Floor || old.InRun != state.InRun ||
                    old.Alive != state.Alive || (old.Count < Near && state.Count >= Near) ||
                    (old.Count < Capacity && state.Count == Capacity);
                return new TraceDecision(true, transition);
            }
        }

        internal TraceDecision Add(long now, long target, int count, bool failed, long data, bool verified,
            long item = 0, long source = 0)
        {
            bool reject = IsRejected(count, failed, Capacity);
            if (count < Near || count > Capacity || (failed && !reject)) return default;
            lock (_gate)
            {
                if (reject)
                {
                    if (verified) _verified++;
                    else _predicted++;
                }
                var key = (target, verified, data, item, source);
                int skipped = 0;
                if (reject && _rejects.TryGetValue(key, out var prev))
                {
                    if (now - prev.Time < 2000)
                    {
                        _rejects[key] = (prev.Time, prev.Skipped + 1);
                        return default;
                    }
                    skipped = prev.Skipped;
                }
                if (now - _window >= 1000) { _window = now; _lines = 0; }
                // Reserve the last 16 events each second for actual refusals.
                if (_lines >= (reject ? 24 : 8)) { ++_lost; return default; }
                var bucket = (target, verified, reject ? 2 : count == Capacity ? 1 : 0);
                bool dump = !_dumps.TryGetValue(bucket, out var time) || now - time >= 2000;
                if (!dump && !reject) return default;
                if (dump)
                {
                    if (_dumps.Count >= 256) _dumps.Clear();
                    _dumps[bucket] = now;
                }
                if (reject)
                {
                    if (_rejects.Count >= 256) _rejects.Clear();
                    _rejects[key] = (now, 0);
                }
                ++_lines;
                int dropped = _lost;
                _lost = 0;
                return new TraceDecision(true, dump, skipped + dropped);
            }
        }
    }
}
