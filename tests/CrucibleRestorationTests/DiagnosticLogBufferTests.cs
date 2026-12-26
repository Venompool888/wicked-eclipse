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
    }
}
