using System;
using System.Collections.Concurrent;
using System.Threading;

namespace CrucibleRestoration
{
    public enum LogSeverity
    {
        Info = 0,
        Warning = 1,
        Error = 2,
    }

    /// <summary>
    /// Lock-free bounded diagnostic message queue.
    /// Simulation / native hook callbacks enqueue here and OnUpdate drains safely on the loader thread.
    /// </summary>
    public sealed class DiagnosticLogBuffer
    {
        public readonly record struct Entry(LogSeverity Severity, string Message);

        private readonly int _capacity;
        private readonly ConcurrentQueue<Entry> _queue = new ConcurrentQueue<Entry>();
        private int _count;
        private int _dropped;
        internal volatile Diagnostics.CoopRecorder Recorder;

        public DiagnosticLogBuffer(int capacity = 256)
        {
            _capacity = Math.Clamp(capacity, 16, 4096);
        }

        public int PendingCount => Math.Max(0, Volatile.Read(ref _count));
        public int DroppedCount => Volatile.Read(ref _dropped);

        public void EnqueueInfo(string message) => TryEnqueueInfo(message);
        public void EnqueueWarning(string message) => TryEnqueueWarning(message);
        public void EnqueueError(string message) => TryEnqueueError(message);
        public void Enqueue(LogSeverity severity, string message) => TryEnqueue(severity, message);

        public bool TryEnqueueInfo(string message) => TryEnqueue(LogSeverity.Info, message);
        public bool TryEnqueueWarning(string message) => TryEnqueue(LogSeverity.Warning, message);
        public bool TryEnqueueError(string message) => TryEnqueue(LogSeverity.Error, message);

        public bool TryEnqueue(LogSeverity severity, string message)
        {
            if (string.IsNullOrEmpty(message)) return false;
            Recorder?.Observe(message);
            if (Interlocked.Increment(ref _count) > _capacity)
            {
                Interlocked.Decrement(ref _count);
                Interlocked.Increment(ref _dropped);
                return false;
            }

            _queue.Enqueue(new Entry(severity, message));
            return true;
        }

        public int Flush(Action<string> info, Action<string> warning, Action<string> error, int maxItems = 64)
        {
            int limit = Math.Max(1, maxItems);
            int flushed = 0;

            while (flushed < limit && _queue.TryDequeue(out Entry entry))
            {
                Interlocked.Decrement(ref _count);
                flushed++;

                try
                {
                    switch (entry.Severity)
                    {
                        case LogSeverity.Warning:
                            (warning ?? info)?.Invoke(entry.Message);
                            break;
                        case LogSeverity.Error:
                            (error ?? warning ?? info)?.Invoke(entry.Message);
                            break;
                        default:
                            info?.Invoke(entry.Message);
                            break;
                    }
                }
                catch
                {
                    // Logging sink failures must never propagate into the update loop.
                }
            }

            int dropped = Interlocked.Exchange(ref _dropped, 0);
            if (dropped > 0)
            {
                try
                {
                    (warning ?? info)?.Invoke($"[diag-buffer] dropped {dropped} log message(s) due to queue saturation.");
                }
                catch
                {
                }
            }

            return flushed;
        }

        public void Clear()
        {
            while (_queue.TryDequeue(out _))
            {
                Interlocked.Decrement(ref _count);
            }
            Interlocked.Exchange(ref _count, 0);
            Interlocked.Exchange(ref _dropped, 0);
        }
    }
}
