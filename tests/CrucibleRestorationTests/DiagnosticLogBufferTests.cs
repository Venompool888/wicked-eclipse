using System.Collections.Generic;
using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class DiagnosticLogBufferTests
    {
        [Fact]
        public void Flush_RoutesSeveritiesAndCapsQueueSafely()
        {
            var buffer = new DiagnosticLogBuffer(capacity: 16);
            for (int i = 0; i < 20; i++)
            {
                buffer.EnqueueInfo($"msg-{i}");
            }

            Assert.Equal(16, buffer.PendingCount);
            Assert.Equal(4, buffer.DroppedCount);

            var infos = new List<string>();
            var warns = new List<string>();
            var errors = new List<string>();

            int flushed = buffer.Flush(infos.Add, warns.Add, errors.Add, maxItems: 64);
            Assert.Equal(16, flushed);
            Assert.Equal(16, infos.Count);
            Assert.Single(warns);
            Assert.Contains("dropped 4", warns[0]);
            Assert.Empty(errors);
            Assert.Equal(0, buffer.PendingCount);
            Assert.Equal(0, buffer.DroppedCount);
        }

        [Fact]
        public void TryEnqueue_ReturnsFalseWhenSaturatedSoParityLatchCanRetry()
        {
            var buffer = new DiagnosticLogBuffer(capacity: 16);
            var tracker = new SessionLifecycleTracker();
            tracker.EnterRealm();

            for (int i = 0; i < 16; i++)
                Assert.True(buffer.TryEnqueueInfo($"fill-{i}"));

            Assert.False(buffer.TryEnqueueInfo("parity-line"));
            Assert.False(tracker.IsCoopParityLogged("hash-saturated"));

            var sink = new List<string>();
            buffer.Flush(sink.Add, sink.Add, sink.Add, maxItems: 64);
            Assert.True(buffer.TryEnqueueInfo("parity-line"));
            Assert.True(tracker.TryMarkCoopParityLogged("hash-saturated"));
            Assert.True(tracker.IsCoopParityLogged("hash-saturated"));
        }
    }
}
