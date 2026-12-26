using System;
using System.Diagnostics;
using System.Reflection;

namespace CrucibleRestoration
{
    /// <summary>
    /// Thread-safe circuit breaker and rate-limited error reporter for IL2CPP/Harmony hook callbacks.
    /// Prevents repeated hook exceptions from escaping or flooding logs into the native watchdog.
    /// </summary>
    public sealed class HookCircuitBreaker
    {
        public readonly record struct FailureReport(bool ShouldLog, bool JustTripped, int ErrorCount, string Message);

        private readonly object _gate = new object();
        private readonly string _hookName;
        private readonly int _maxErrors;
        private readonly long _rateLimitTicks;
        private readonly Func<long> _timestampProvider;

        private int _errorCount;
        private bool _tripped;
        private long _lastLogTimestamp;
        private bool _hasLogged;

        public HookCircuitBreaker(
            string hookName,
            int maxErrors = EchoTrialConfig.DefaultCircuitBreakerMaxErrors,
            int rateLimitMs = EchoTrialConfig.DefaultLogRateLimitMs,
            Func<long> timestampProvider = null,
            long? ticksPerSecond = null)
        {
            _hookName = string.IsNullOrWhiteSpace(hookName) ? "UnknownHook" : hookName;
            _maxErrors = Math.Clamp(maxErrors, 1, 100);
            long frequency = ticksPerSecond ?? Stopwatch.Frequency;
            if (frequency <= 0) frequency = 10_000_000L;
            long clampedMs = Math.Clamp(rateLimitMs, 0, 60_000);
            _rateLimitTicks = (frequency * clampedMs) / 1000L;
            _timestampProvider = timestampProvider ?? Stopwatch.GetTimestamp;
        }

        public string HookName => _hookName;
        public int MaxErrors => _maxErrors;

        public bool CanExecute
        {
            get
            {
                lock (_gate)
                {
                    return !_tripped;
                }
            }
        }

        public bool IsTripped
        {
            get
            {
                lock (_gate)
                {
                    return _tripped;
                }
            }
        }

        public int ErrorCount
        {
            get
            {
                lock (_gate)
                {
                    return _errorCount;
                }
            }
        }

        public FailureReport RecordFailure(Exception exception)
        {
            return RecordFailure(FormatExceptionSummary(exception));
        }

        internal static string FormatExceptionSummary(Exception exception)
        {
            if (exception == null) return "Unknown error";

            string typeName = exception.GetType().Name;
            string message = exception.Message;
            string baseSummary = string.IsNullOrEmpty(message) ? typeName : $"{typeName}: {message}";

            string site = FormatExceptionSite(exception);
            return string.IsNullOrEmpty(site) ? baseSummary : $"{baseSummary} [at {site}]";
        }

        private static string FormatExceptionSite(Exception exception)
        {
            string targetSiteName = FormatMethodName(exception.TargetSite);
            string topFrameName = string.Empty;

            var trace = new StackTrace(exception, fNeedFileInfo: false);
            for (int i = 0; i < trace.FrameCount; i++)
            {
                StackFrame frame = trace.GetFrame(i);
                MethodBase method = frame?.GetMethod();
                string formatted = FormatMethodName(method);
                if (string.IsNullOrEmpty(formatted)) continue;

                int ilOffset = frame.GetILOffset();
                topFrameName = ilOffset >= 0 ? $"{formatted}+0x{ilOffset:X}" : formatted;
                break;
            }

            if (!string.IsNullOrEmpty(topFrameName))
            {
                if (!string.IsNullOrEmpty(targetSiteName) &&
                    !topFrameName.StartsWith(targetSiteName, StringComparison.Ordinal))
                {
                    return $"{targetSiteName} -> {topFrameName}";
                }
                return topFrameName;
            }

            return targetSiteName;
        }

        private static string FormatMethodName(MethodBase method)
        {
            if (method == null) return string.Empty;
            string declaringType = method.DeclaringType?.Name;
            return string.IsNullOrEmpty(declaringType) ? method.Name : $"{declaringType}.{method.Name}";
        }

        public FailureReport RecordFailure(string errorSummary)
        {
            long now = _timestampProvider();
            lock (_gate)
            {
                _errorCount++;
                int count = _errorCount;

                if (_tripped)
                {
                    return new FailureReport(false, false, count, string.Empty);
                }

                if (count >= _maxErrors)
                {
                    _tripped = true;
                    _hasLogged = true;
                    _lastLogTimestamp = now;
                    string msg = $"[circuit-breaker] {_hookName} TRIPPED after {count}/{_maxErrors} error(s); " +
                                 $"hook bypassed for safety. Last error: {errorSummary}";
                    return new FailureReport(true, true, count, msg);
                }

                bool windowElapsed = !_hasLogged || _rateLimitTicks <= 0 || (now - _lastLogTimestamp) >= _rateLimitTicks;
                if (windowElapsed)
                {
                    _hasLogged = true;
                    _lastLogTimestamp = now;
                    string msg = $"[circuit-breaker] {_hookName} error {count}/{_maxErrors} (passthrough): {errorSummary}";
                    return new FailureReport(true, false, count, msg);
                }

                return new FailureReport(false, false, count, string.Empty);
            }
        }

        public void Reset()
        {
            lock (_gate)
            {
                _errorCount = 0;
                _tripped = false;
                _hasLogged = false;
                _lastLogTimestamp = 0;
            }
        }
    }
}
