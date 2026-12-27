using System;

namespace CrucibleRestoration.Diagnostics
{
    // AddModifier has already declined a new instance. Only coalesce its repeated
    // diagnostic, never change the simulation result or the game's error budget.
    internal sealed class ModifierOverflowGuard
    {
        private const string FullPrefix = "Tried to add more than ";
        private const string FullSuffix = " modifiers! The last modifier will be ignored!";
        private readonly object _gate = new();
        private bool _active, _seen;
        private long _nextReport;
        private int _duplicates;

        // Reject empty buffers, single-byte traps/returns, and short tail-jump stubs
        // (e.g. direct `jmp` or `LogErrorStream.Log`'s 10B tail jump) before patching.
        internal static bool IsSafePatchPrologue(ReadOnlySpan<byte> prologue)
        {
            if (prologue.Length < 15) return false;
            byte b0 = prologue[0];
            if (b0 is 0xC3 or 0xCB or 0xCC or 0xE9 or 0xEB) return false;
            if (b0 == 0xFF && (prologue[1] == 0x25 || prologue[1] == 0xE0)) return false;
            if (b0 == 0x45 && prologue[1] == 0x33 && prologue[2] == 0xC9 && prologue[3] == 0xE9) return false;
            if (b0 == 0x48 && prologue[1] == 0x8B && prologue[2] == 0xCA &&
                prologue[3] == 0x33 && prologue[4] == 0xD2 && prologue[5] == 0xE9) return false;
            return true;
        }

        // Matches both vanilla ("81") and raised cap (e.g. "4096") formatted messages
        // from ModifierSystem.AddModifier's overflow cold block.
        internal static bool IsOverflowMessage(string message)
        {
            if (string.IsNullOrEmpty(message)) return false;
            int minLength = FullPrefix.Length + FullSuffix.Length + 1;
            int maxLength = FullPrefix.Length + FullSuffix.Length + 4;
            if (message.Length < minLength || message.Length > maxLength) return false;
            if (!message.StartsWith(FullPrefix, StringComparison.Ordinal) ||
                !message.EndsWith(FullSuffix, StringComparison.Ordinal))
                return false;

            int end = message.Length - FullSuffix.Length;
            for (int i = FullPrefix.Length; i < end; i++)
            {
                char ch = message[i];
                if (ch < '0' || ch > '9') return false;
            }
            return true;
        }

        // May run on a simulation worker. Do not query a frame or call a logger here.
        internal bool Forward(string message)
        {
            if (!IsOverflowMessage(message)) return true;
            lock (_gate)
            {
                if (!_active) return true;
                if (!_seen)
                {
                    _seen = true;
                    return true;
                }
                _duplicates++;
                return false;
            }
        }

        // Main thread only. Report totals locally, including a partial window on exit.
        internal int Update(long playlist, long now)
        {
            lock (_gate)
            {
                bool active = playlist == CoopTrialPolicy.FirstPlaylist ||
                              playlist == BossRushPolicy.Playlist;
                if (_active == active && now < _nextReport) return 0;
                _active = active;
                if (!active) _seen = false;
                _nextReport = now + 5000;
                int count = _duplicates;
                _duplicates = 0;
                return count;
            }
        }
    }
}
