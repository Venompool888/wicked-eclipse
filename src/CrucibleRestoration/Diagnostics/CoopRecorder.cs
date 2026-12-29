using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace CrucibleRestoration.Diagnostics
{
    internal enum RecorderState { Starting, Recording, Finished, Limited, Failed }

    // The simulation only offers a few already-formatted strings to a bounded queue.
    // All validation, file IO and engine log processing happen on one background thread.
    internal sealed class CoopRecorder : IDisposable
    {
        private readonly BlockingCollection<(int Ms, string Value)> _queue;
        private readonly Thread _worker;
        private readonly string _folder, _enginePath, _build, _rules;
        private readonly DateTime _boot, _capture;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly int _startMs, _maxRows;
        private volatile RecorderState _state;
        private volatile string _name;
        private int _stopping, _dropped, _written;
        private int _skippedStreaming;
        private long _lastPulse = -1;
        private long _nextPulse;
        private int Now => (int)Math.Min(CoopTraceFormat.MaxMs, _startMs + _clock.ElapsedMilliseconds);

        internal string FileName => _name;
        internal RecorderState State => _state;
        internal bool PulseDue => _state == RecorderState.Recording && _clock.ElapsedMilliseconds >= _nextPulse;

        internal static CoopRecorder Start(EchoTrialConfig cfg, string stamp, string folder, string enginePath,
            DateTime boot, DateTime capture, int maxRows = CoopTraceFormat.MaxRows, int capacity = 512)
        {
            if (cfg?.CoopDiagnostics != true) return null;
            return new CoopRecorder(cfg, stamp, folder, enginePath, boot, capture, maxRows, capacity);
        }

        private CoopRecorder(EchoTrialConfig cfg, string stamp, string folder, string enginePath, DateTime boot,
            DateTime capture, int maxRows, int capacity)
        {
            _boot = boot;
            _capture = capture;
            _startMs = (int)Math.Clamp((capture - boot).TotalMilliseconds, 0, CoopTraceFormat.MaxMs);
            _build = CoopTraceFormat.Build(stamp);
            _rules = CoopTraceFormat.Rules(cfg);
            _enginePath = enginePath;
            _folder = folder;
            _queue = new BlockingCollection<(int, string)>(capacity);
            _maxRows = Math.Clamp(maxRows, 8, CoopTraceFormat.MaxRows);
            _worker = new Thread(WriteLoop) { IsBackground = true, Name = "EchoTrial local diagnostics" };
            _worker.Start();
        }

        internal void Observe(string text)
        {
            if (CoopTraceFormat.IsObservedEvent(text)) Record(text);
        }

        internal void Record(string value)
        {
            if (Volatile.Read(ref _stopping) != 0 || string.IsNullOrEmpty(value) || value.Length > CoopTraceFormat.MaxLine) return;
            try
            {
                if (!_queue.TryAdd((Now, value))) Interlocked.Increment(ref _dropped);
            }
            catch (InvalidOperationException) { } // shutdown raced a producer
        }

        internal void Pulse(int frame, int active, int connected)
        {
            long now = _clock.ElapsedMilliseconds;
            Interlocked.Exchange(ref _lastPulse, now);
            _nextPulse = now + 5000;
            Record($"[pulse] frame={frame} active={active} connected={connected}");
        }

        internal void Menu()
        {
            Interlocked.Exchange(ref _lastPulse, -1);
            _nextPulse = 0;
            Record("[menu]");
        }

        internal void Fault(string site) => Record("[fault] site=" + site);

        // Replayed prediction calls are local and can be numerous. Do not log each one.
        internal void CountSkippedStreaming() => Interlocked.Increment(ref _skippedStreaming);

        private void WriteLoop()
        {
            try
            {
                Directory.CreateDirectory(_folder);
                string stamp = _capture.ToString(CoopTraceFormat.DatePattern, CultureInfo.InvariantCulture);
                string name = Path.Combine(_folder, $"Echo-{stamp}-{Guid.NewGuid():N}.log");
                using var file = new FileStream(name, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                using var writer = new StreamWriter(file, new UTF8Encoding(false)) { AutoFlush = true };
                writer.WriteLine(CoopTraceFormat.LocalMagic + " " +
                    _boot.ToString(CoopTraceFormat.DatePattern, CultureInfo.InvariantCulture) + " " + stamp);
                Write(writer, _startMs, _build);
                Write(writer, _startMs, _rules);
                _name = name;
                _state = RecorderState.Recording;
                Drain(writer);
                if (_state == RecorderState.Recording) _state = RecorderState.Finished;
            }
            catch (Exception)
            {
                // Keep all failures local. In particular never forward a filename or exception message.
                _state = RecorderState.Failed;
            }
            finally
            {
                Interlocked.Exchange(ref _stopping, 1);
                _queue.CompleteAdding();
            }
        }

        private void Drain(StreamWriter writer)
        {
            var engine = new EngineSignals(_boot, _capture);
            FileStream source = null;
            if (_enginePath != null)
            {
                try { source = EngineSignals.Open(_enginePath); }
                catch (Exception) { }
            }
            using (source)
            {
                long pollAt = 0, lastGapAt = -1;
                int reportedOversized = 0;
                bool observed = false, readFailed = source == null, truncationReported = false;
                Action<int, string> output = (at, msg) => Write(writer, at, msg);
                while (_state == RecorderState.Recording)
                {
                    if (_queue.TryTake(out var row, 200))
                        Write(writer, row.Ms, row.Value);
                    bool done = _queue.IsCompleted;
                    long now = _clock.ElapsedMilliseconds;
                    if (now < pollAt && !done) continue;
                    pollAt = now + 750;
                    int lost = Interlocked.Exchange(ref _dropped, 0);
                    if (lost > 0) Write(writer, Now, $"[lost] count={lost} source=queue");
                    int skipped = Interlocked.Exchange(ref _skippedStreaming, 0);
                    if (skipped > 0) Write(writer, Now, $"[stream-skip] count={skipped}");
                    if (!readFailed && !engine.Stopped)
                    {
                        try { engine.Poll(source, output); }
                        catch (IOException) { readFailed = true; }
                        catch (UnauthorizedAccessException) { readFailed = true; }
                    }
                    if (!observed && (engine.Verified || engine.Stopped || done || readFailed))
                    {
                        Write(writer, Now, engine.Verified ? "[engine] status=verified" : "[engine] status=unavailable");
                        observed = true;
                    }
                    int oversizedDelta = engine.DroppedLines - reportedOversized;
                    if (oversizedDelta > 0)
                    {
                        reportedOversized = engine.DroppedLines;
                        Write(writer, Now, $"[lost] count={oversizedDelta} source=engine");
                    }
                    if (!truncationReported && (engine.Truncated || (readFailed && engine.Verified)))
                    {
                        Write(writer, Now, "[engine] status=truncated");
                        readFailed = true;
                        truncationReported = true;
                    }

                    // A stalled update loop can be a normal load. Report only elapsed time.
                    long pulse = Interlocked.Read(ref _lastPulse);
                    if (pulse >= 0 && now - pulse >= 12000 && (lastGapAt < pulse || now - lastGapAt >= 30000))
                    {
                        Write(writer, Now, $"[gap] ms={now - pulse}");
                        lastGapAt = now;
                    }
                    if (!done) continue;
                    Write(writer, Now, "[exit]");
                    return;
                }
            }
        }

        private void Write(StreamWriter writer, int ms, string value)
        {
            if (_state == RecorderState.Limited) return;
            if (++_written >= _maxRows || ms >= CoopTraceFormat.MaxMs)
            {
                value = "[limit]";
                _state = RecorderState.Limited;
            }
            else if (!CoopTraceFormat.Valid(value))
            {
                if (value.StartsWith("[coop-offer] ", StringComparison.Ordinal)) value = "[fault] site=offer";
                else if (value.StartsWith("[coop-generated] ", StringComparison.Ordinal)) value = "[fault] site=generated";
                else if (value.StartsWith("[coop-trigger] ", StringComparison.Ordinal)) value = "[fault] site=trigger";
                else value = "[unparsed]";
            }
            writer.WriteLine(ms.ToString(CultureInfo.InvariantCulture) + " " + value);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _stopping, 1) != 0) return;
            _queue.CompleteAdding();
            _worker.Join(500);
        }
    }
}
