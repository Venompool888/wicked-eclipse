using System;
using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class HookCircuitBreakerTests
    {
        [Fact]
        public void TripsAtExactMaxErrors_AndSuppressesFurtherLogs()
        {
            long tick = 0;
            const long ticksPerSecond = 1_000_000;
            var breaker = new HookCircuitBreaker(
                "TestHook",
                maxErrors: 5,
                rateLimitMs: 2000,
                timestampProvider: () => tick,
                ticksPerSecond: ticksPerSecond);

            Assert.True(breaker.CanExecute);
            Assert.False(breaker.IsTripped);

            // Error 1 at t=0 -> logs immediately
            var r1 = breaker.RecordFailure(new InvalidOperationException("boom1"));
            Assert.True(r1.ShouldLog);
            Assert.False(r1.JustTripped);
            Assert.Equal(1, r1.ErrorCount);
            Assert.True(breaker.CanExecute);

            // Error 2 at t=500ms -> rate limited (not logged)
            tick += 500_000;
            var r2 = breaker.RecordFailure("boom2");
            Assert.False(r2.ShouldLog);
            Assert.False(r2.JustTripped);
            Assert.True(breaker.CanExecute);

            // Error 3 at t=2100ms -> rate window elapsed, logged
            tick += 1_600_000;
            var r3 = breaker.RecordFailure("boom3");
            Assert.True(r3.ShouldLog);
            Assert.False(r3.JustTripped);

            // Error 4 at t=2200ms -> rate limited
            tick += 100_000;
            var r4 = breaker.RecordFailure("boom4");
            Assert.False(r4.ShouldLog);
            Assert.False(r4.JustTripped);
            Assert.True(breaker.CanExecute);

            // Error 5 at t=2300ms -> reaches maxErrors=5 -> trips and ALWAYS logs
            tick += 100_000;
            var r5 = breaker.RecordFailure("boom5");
            Assert.True(r5.ShouldLog);
            Assert.True(r5.JustTripped);
            Assert.Equal(5, r5.ErrorCount);
            Assert.True(breaker.IsTripped);
            Assert.False(breaker.CanExecute);
            Assert.Contains("TRIPPED", r5.Message);

            // Error 6 -> remains tripped and silent
            var r6 = breaker.RecordFailure("boom6");
            Assert.False(r6.ShouldLog);
            Assert.False(r6.JustTripped);
            Assert.False(breaker.CanExecute);
        }

        [Fact]
        public void Reset_RestoresCircuitBreakerForSessionReentry()
        {
            var breaker = new HookCircuitBreaker("ReentryHook", maxErrors: 2, rateLimitMs: 0);

            breaker.RecordFailure("e1");
            var trip = breaker.RecordFailure("e2");
            Assert.True(trip.JustTripped);
            Assert.False(breaker.CanExecute);

            breaker.Reset();
            Assert.True(breaker.CanExecute);
            Assert.False(breaker.IsTripped);
            Assert.Equal(0, breaker.ErrorCount);

            var afterReset = breaker.RecordFailure("e3");
            Assert.True(afterReset.ShouldLog);
            Assert.False(afterReset.JustTripped);
            Assert.True(breaker.CanExecute);
        }

        [Fact]
        public void RecordFailure_WithThrownException_IncludesSourceMethodSite()
        {
            var breaker = new HookCircuitBreaker("DiagnosticHook", maxErrors: 5, rateLimitMs: 0);
            Exception captured;
            try
            {
                ThrowFromHelper();
                return;
            }
            catch (Exception ex)
            {
                captured = ex;
            }

            var report = breaker.RecordFailure(captured);
            Assert.True(report.ShouldLog);
            Assert.Contains("InvalidOperationException: synthetic-failure", report.Message);
            Assert.Contains("ThrowFromHelper", report.Message);
        }

        private static void ThrowFromHelper()
        {
            throw new InvalidOperationException("synthetic-failure");
        }
    }
}
