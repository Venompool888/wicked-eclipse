using System;
using System.Collections.Generic;

namespace CrucibleRestoration.Diagnostics
{
    internal readonly record struct OverflowReport(int ObservedLimit, int Repeats, bool MatchesActiveCap);

    // Bounded exponential backoff for playlist polling so transient startup or
    // transition errors never permanently disable overflow coalescing.
    internal sealed class PlaylistPollBackoff
    {
        internal const long BaseIntervalMs = 250;
        internal const int BackoffThreshold = 5;
        internal const long BackoffStartMs = 1000;
        internal const long MaxBackoffMs = 30000;

        private int _errors;
        private bool _degraded;
        private long _nextRetryAt;

        internal int Errors => _errors;
        internal bool Degraded => _degraded;

        internal void Reset()
        {
            _errors = 0;
            _degraded = false;
            _nextRetryAt = 0;
        }

        internal bool CanPoll(long now) => now >= _nextRetryAt;

        internal void RecordSuccess(long now, out int priorErrors, out bool recovered)
        {
            priorErrors = _errors;
            recovered = _degraded;
            _errors = 0;
            _degraded = false;
            _nextRetryAt = now + BaseIntervalMs;
        }

        internal void RecordFailure(long now, out int errors, out long delayMs, out bool enteredDegraded)
        {
            errors = ++_errors;
            enteredDegraded = false;
            if (_errors < BackoffThreshold)
            {
                delayMs = BaseIntervalMs;
            }
            else
            {
                if (!_degraded)
                {
                    _degraded = true;
                    enteredDegraded = true;
                }
                int shift = Math.Min(_errors - BackoffThreshold, 5);
                delayMs = Math.Min(BackoffStartMs * (1L << shift), MaxBackoffMs);
            }
            _nextRetryAt = now + delayMs;
        }
    }

    // AddModifier has already declined a new instance. Only coalesce its repeated
    // diagnostic, never change the simulation result or the game's error budget.
    internal sealed class ModifierOverflowGuard
    {
        internal const int MinPrologueLength = 15;
        private const string FullPrefix = "Tried to add more than ";
        private const string FullSuffix = " modifiers! The last modifier will be ignored!";
        private readonly object _gate = new();
        private readonly HashSet<int> _seenLimits = new();
        private readonly Dictionary<int, int> _duplicateCounts = new();
        private bool _active;
        private long _nextReport;

        // Verify .pdata reports an exact function start within GameAssembly and
        // a body large enough to cover the detour prologue without crossing into
        // the next function.
        internal static bool IsValidFunctionEntry(
            ulong fnAddr,
            ulong gaStart,
            ulong gaEnd,
            ulong imageBase,
            ulong fnStart,
            ulong fnEnd,
            out string reason)
        {
            if (fnAddr < gaStart || fnAddr >= gaEnd)
            {
                reason = "entry-range";
                return false;
            }
            if (imageBase != gaStart)
            {
                reason = "pdata-base";
                return false;
            }
            if (fnStart != fnAddr)
            {
                reason = "pdata-start";
                return false;
            }
            if (fnEnd <= fnStart || fnEnd > gaEnd)
            {
                reason = "pdata-bounds";
                return false;
            }
            if (fnEnd - fnStart < MinPrologueLength)
            {
                reason = "pdata-short";
                return false;
            }
            reason = string.Empty;
            return true;
        }

        // Reject empty buffers, zero-filled pages, traps/returns (including ret imm16),
        // indirect jumps (including REX-prefixed), and short tail-jump stubs before patching.
        internal static bool IsSafePatchPrologue(ReadOnlySpan<byte> prologue)
        {
            if (prologue.Length < MinPrologueLength) return false;
            bool allZero = true;
            for (int i = 0; i < MinPrologueLength; i++)
            {
                if (prologue[i] != 0)
                {
                    allZero = false;
                    break;
                }
            }
            if (allZero) return false;

            byte b0 = prologue[0];
            byte b1 = prologue[1];
            if (b0 == 0x00 && b1 == 0x00) return false;
            if (b0 is 0xC2 or 0xC3 or 0xCA or 0xCB or 0xCC or 0xE9 or 0xEB) return false;
            // FF /4 (jmp r/m64) / FF /5 (jmp far): ModRM reg field 4 or 5.
            if (b0 == 0xFF && (b1 is 0x25 or 0xE0 || (b1 & 0x38) is 0x20 or 0x28)) return false;
            // REX-prefixed indirect jmp r/m64 (e.g. 41 FF E0, 48 FF 25, 49 FF 60 08).
            if (b0 is >= 0x40 and <= 0x4F && b1 == 0xFF && (prologue[2] & 0x38) is 0x20 or 0x28) return false;
            if (b0 == 0x45 && b1 == 0x33 && prologue[2] == 0xC9 && prologue[3] == 0xE9) return false;
            if (b0 == 0x48 && b1 == 0x8B && prologue[2] == 0xCA &&
                prologue[3] == 0x33 && prologue[4] == 0xD2 && prologue[5] == 0xE9) return false;
            return true;
        }

        // Matches both vanilla ("81") and raised cap (e.g. "4096") formatted messages
        // from ModifierSystem.AddModifier's overflow cold block and extracts the limit.
        internal static bool TryParseOverflowLimit(string message, out int limit)
        {
            limit = 0;
            if (string.IsNullOrEmpty(message)) return false;
            int minLength = FullPrefix.Length + FullSuffix.Length + 1;
            int maxLength = FullPrefix.Length + FullSuffix.Length + 4;
            if (message.Length < minLength || message.Length > maxLength) return false;
            if (!message.StartsWith(FullPrefix, StringComparison.Ordinal) ||
                !message.EndsWith(FullSuffix, StringComparison.Ordinal))
                return false;

            int end = message.Length - FullSuffix.Length;
            int digitCount = end - FullPrefix.Length;
            if (digitCount <= 0 || digitCount > 4) return false;
            if (digitCount > 1 && message[FullPrefix.Length] == '0') return false;

            int parsed = 0;
            for (int i = FullPrefix.Length; i < end; i++)
            {
                char ch = message[i];
                if (ch < '0' || ch > '9') return false;
                parsed = parsed * 10 + (ch - '0');
            }
            if (parsed <= 0) return false;
            limit = parsed;
            return true;
        }

        internal static bool IsOverflowMessage(string message) => TryParseOverflowLimit(message, out _);

        // May run on a simulation worker. Do not query a frame or call a logger here.
        internal bool Forward(string message)
        {
            if (!TryParseOverflowLimit(message, out int limit)) return true;
            lock (_gate)
            {
                if (!_active) return true;
                if (_seenLimits.Add(limit)) return true;
                _duplicateCounts[limit] = _duplicateCounts.TryGetValue(limit, out int count) ? count + 1 : 1;
                return false;
            }
        }

        // Main thread only. Report totals per observed limit, including partial windows on exit.
        internal OverflowReport[] DrainReports(long playlist, long now, int activeCap = 0)
        {
            lock (_gate)
            {
                bool active = playlist == CoopTrialPolicy.FirstPlaylist ||
                              playlist == BossRushPolicy.Playlist;
                if (_active == active && now < _nextReport) return Array.Empty<OverflowReport>();
                _active = active;
                if (!active) _seenLimits.Clear();
                _nextReport = now + 5000;
                if (_duplicateCounts.Count == 0) return Array.Empty<OverflowReport>();

                var keys = new List<int>(_duplicateCounts.Keys);
                keys.Sort();
                var reports = new OverflowReport[keys.Count];
                for (int i = 0; i < keys.Count; i++)
                {
                    int limit = keys[i];
                    reports[i] = new OverflowReport(limit, _duplicateCounts[limit], activeCap > 0 && limit == activeCap);
                }
                _duplicateCounts.Clear();
                return reports;
            }
        }

        internal int Update(long playlist, long now)
        {
            var reports = DrainReports(playlist, now);
            int total = 0;
            for (int i = 0; i < reports.Length; i++) total += reports[i].Repeats;
            return total;
        }
    }
}
