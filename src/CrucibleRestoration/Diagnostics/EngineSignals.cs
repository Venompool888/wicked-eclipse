using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CrucibleRestoration.Diagnostics
{
    // Read only this launch of OpenBeta. The two public builds can share LocalLow.
    // This reader is also used by the offline tool to recover the final lines after a crash.
    internal sealed class EngineSignals
    {
        private const int Slice = 256 * 1024;
        private const string DateFormat = "yyyy-MM-ddTHH:mm:ss.fff";
        private static readonly Regex Build = new Regex(@"\A\s*>\s*Build Id:\s*(?:36880|37072|37081)\s*\z");
        private static readonly Regex Enqueue = new Regex(@"\A\[SaveDataHandler\] Enqueued save cycle ([0-9]{1,10}), isDesignatedProvider=(True|False), chunks=([0-9]{1,10})\b");
        private static readonly Regex Saved = new Regex(@"\A\[SaveCycle\] Cycle ([0-9]{1,10}) completed successfully\b");
        private static readonly Regex Backend = new Regex(@"\A\[SaveCycle\] BackendSaveResult: cycle=([0-9]{1,10}), success=(True|False)\b");
        private static readonly Regex Cause = new Regex(@"\ADisconnected: \[(Desync|InvalidSaveData|SaveCycleTimeout|ChecksumTimeout|DuplicateClientId|ConnectionTimeout)\]");
        private readonly DateTime _boot, _capture;
        private readonly byte[] _chunk = new byte[8192];
        private readonly byte[] _line = new byte[2048];
        private int _length, _number, _elapsed, _stackLeft;
        private bool _initialized, _lineOverflow;
        private bool _unverifiedWrite, _inDungeonStreaming;
        private readonly Dictionary<string, int> _recentErrors = new Dictionary<string, int>();
        internal bool Verified { get; private set; }
        internal bool Stopped { get; private set; }
        internal bool Truncated { get; private set; }
        internal bool SawOversizedLine { get; private set; }
        internal int DroppedLines { get; private set; }

        internal EngineSignals(DateTime boot, DateTime capture)
        {
            // Both the Unity timestamp and the sidecar header have millisecond precision.
            _boot = boot.AddTicks(-(boot.Ticks % TimeSpan.TicksPerMillisecond));
            _capture = capture;
        }

        internal static string LogPath(bool previous)
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (String.IsNullOrEmpty(home)) throw new IOException("Profile unavailable");
            return Path.Combine(home, "AppData", "LocalLow", "Moon Studios", "NoRestForTheWicked",
                previous ? "Player-prev.log" : "Player.log");
        }

        internal static FileStream Open(string path)
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }

        // Explicit, single-file import for older installations without a sidecar.
        // Poll still checks the build and rejects a second engine initialization.
        internal static DateTime ReadBoot(Stream source)
        {
            var buffer = new byte[32768];
            int n = source.Read(buffer, 0, buffer.Length);
            source.Position = 0;
            foreach (var line in Encoding.UTF8.GetString(buffer, 0, n).Split('\n'))
            {
                if (!line.Contains("||Initialize engine version: 6000.3.")) continue;
                DateTime boot;
                if (DateTime.TryParseExact(line.Substring(0, 23), DateFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out boot))
                    return boot;
            }
            throw new InvalidDataException("Missing OpenBeta engine initialization");
        }

        // Keep incomplete lines between polls. Reject overlong input without allocating it.
        internal void Poll(Stream source, Action<int, string> emit)
        {
            int budget = Slice;
            if (source.Position > source.Length) Stopped = true;
            while (!Stopped && budget > 0)
            {
                if (source.Position >= 64L * 1024 * 1024)
                {
                    Truncated = Stopped = true;
                    return;
                }
                int n = source.Read(_chunk, 0, Math.Min(_chunk.Length, budget));
                if (n == 0) return;
                budget -= n;
                for (int i = 0; i < n; i++)
                {
                    byte b = _chunk[i];
                    if (b != 10)
                    {
                        if (_length < _line.Length) _line[_length++] = b;
                        else _lineOverflow = true;
                        continue;
                    }
                    if (_lineOverflow || _length >= _line.Length)
                    {
                        SawOversizedLine = true;
                        DroppedLines++;
                    }
                    else if (_length != 0)
                        Consume(Encoding.UTF8.GetString(_line, 0, _length).TrimEnd('\r'), emit);
                    _length = 0;
                    _lineOverflow = false;
                    if (Stopped) return;
                }
            }
        }

        // Flush a trailing unterminated line at EOF during offline crash recovery.
        // Live tailing keeps calling Poll without calling Flush.
        internal void Flush(Action<int, string> emit)
        {
            if (Stopped) return;
            if (_lineOverflow || _length >= _line.Length)
            {
                SawOversizedLine = true;
                DroppedLines++;
            }
            else if (_length != 0)
                Consume(Encoding.UTF8.GetString(_line, 0, _length).TrimEnd('\r'), emit);
            _length = 0;
            _lineOverflow = false;
        }

        private void Consume(string text, Action<int, string> emit)
        {
            if (!Verified && ++_number > 512) { Stopped = true; return; }
            if (!Verified && Build.IsMatch(text))
            {
                Verified = _initialized;
                if (!Verified) Stopped = true;
                return;
            }

            DateTime utc;
            int separator = text.IndexOf("||", StringComparison.Ordinal);
            if (separator < 23 || !DateTime.TryParseExact(text.Substring(0, 23), DateFormat,
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out utc))
            {
                if (Verified && _stackLeft > 0)
                {
                    _stackLeft--;
                    string frame = text.TrimStart();
                    if (_unverifiedWrite && frame.StartsWith("at Quantum.InfiniteDungeonDirector.", StringComparison.Ordinal))
                    {
                        if (frame.Contains(".UpdateStreaming ")) _inDungeonStreaming = true;
                        else if (_inDungeonStreaming && (frame.Contains(".StartRunForCharacter ") || frame.Contains(".TeleportToNextSpawnPoint ")))
                        {
                            emit(_elapsed, frame.Contains(".StartRunForCharacter ") ?
                                "[stream-write] stage=Entry" : "[stream-write] stage=NextFloor");
                            _unverifiedWrite = false;
                        }
                    }
                    string site = StackSite(frame);
                    if (site != null) ErrorOnce("[stack] site=" + site, emit);
                }
                return;
            }

            string message = text.Substring(separator + 2);
            if (message.StartsWith("Initialize engine version:", StringComparison.Ordinal))
            {
                if (_initialized || !message.StartsWith("Initialize engine version: 6000.3.", StringComparison.Ordinal)
                    || utc < _boot.AddSeconds(-2) || utc > _capture.AddSeconds(2)
                    || _capture < _boot || _capture - _boot > TimeSpan.FromMinutes(10))
                {
                    Stopped = true;
                    return;
                }
                _initialized = true;
                return;
            }
            if (!Verified) return;
            double ms = (utc - _boot).TotalMilliseconds;
            if (ms < 0 || ms > CoopTraceFormat.MaxMs) return;
            _elapsed = (int)ms;
            _stackLeft = 0;
            _unverifiedWrite = _inDungeonStreaming = false;

            Match m;
            if ((m = Enqueue.Match(message)).Success)
                emit(_elapsed, "[save-start] cycle=" + m.Groups[1].Value + " provider=" + m.Groups[2].Value + " chunks=" + m.Groups[3].Value);
            else if ((m = Saved.Match(message)).Success)
                emit(_elapsed, "[save-ok] cycle=" + m.Groups[1].Value);
            else if ((m = Backend.Match(message)).Success)
                emit(_elapsed, "[save-result] cycle=" + m.Groups[1].Value + " success=" + m.Groups[2].Value);
            else if (message.StartsWith("Disconnected: [", StringComparison.Ordinal))
                emit(_elapsed, "[disconnect] reason=" + ((m = Cause.Match(message)).Success ? m.Groups[1].Value : "Other"));
            else if (message.StartsWith("[Session] Reconnecting due to ", StringComparison.Ordinal))
                emit(_elapsed, "[reconnect]");
            else
            {
                string type = ErrorType(message);
                if (type == null) return;
                _stackLeft = 24;
                // Replayed frames can fail dozens of times in a single second. Keep
                // their real counts separate from throttled generic exceptions.
                if (type == "UnverifiedWrite")
                {
                    _unverifiedWrite = true;
                    emit(_elapsed, "[error] type=UnverifiedWrite");
                }
                else ErrorOnce("[error] type=" + type, emit);
            }
        }

        private void ErrorOnce(string value, Action<int, string> emit)
        {
            int last;
            if (_recentErrors.TryGetValue(value, out last) && _elapsed - last < 2000) return;
            _recentErrors[value] = _elapsed;
            emit(_elapsed, value);
        }

        private static string ErrorType(string text)
        {
            if (text.StartsWith("Missing loading screen background for entrance", StringComparison.Ordinal)) return "LoadBackground";
            if (text.StartsWith("Crash!!!", StringComparison.Ordinal) || text.StartsWith("Fatal error", StringComparison.Ordinal)) return "Crash";
            if (text.Contains("AccessViolationException") || text.Contains("EXCEPTION_ACCESS_VIOLATION")) return "AccessViolation";
            if (text.Contains("OutOfMemoryException") || text.Contains("Could not allocate memory")) return "Memory";
            if (text.Contains("NullReferenceException")) return "NullReference";
            if (text.Contains("MissingReferenceException")) return "MissingReference";
            if (text.Contains("InvalidOperationException: Cannot write to SharedVerifiedData on a non-verified Frame.")) return "UnverifiedWrite";
            if (text.Contains("InvalidOperationException")) return "InvalidOperation";
            if (text.Contains("OutOfRangeException")) return "OutOfRange";
            return text.Contains("Exception:") ? "Exception" : null;
        }

        private static string StackSite(string text)
        {
            if (!text.StartsWith("at ", StringComparison.Ordinal)) return null;
            if (text.Contains("RogueliteCrucibleHUD.UpdateCurrentRogueliteFloorUI")) return "FloorUI";
            if (text.Contains("CoreTelemetry.RecordCrucibleRoomStart")) return "RoomStart";
            if (text.Contains("CoreTelemetry.RecordCrucibleRoomCompletion")) return "RoomEnd";
            if (text.Contains("InfiniteDungeon")) return "Dungeon";
            if (text.Contains("CrucibleRestoration") || text.Contains("EchoTrialRestoration")) return "TrialMod";
            if (text.Contains("Crucible")) return "Crucible";
            if (text.Contains("ReturnSpell")) return "ReturnSpell";
            if (text.Contains("CerimWhisper")) return "Whisper";
            if (text.Contains("Teleport")) return "Teleport";
            return text.Contains("Streaming") ? "Streaming" : null;
        }
    }
}
