using System;
using System.Collections.Generic;
using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class StreamingNodeLayoutTests
    {
        private static readonly Dictionary<string, int> Offsets = new()
        {
            ["Status"] = 0, ["TransitionStatus"] = 4, ["HasPendingForcedReintegrationRequest"] = 35,
            ["IntegratedNuggetGuid"] = 48, ["NuggetRefreshState"] = 60, ["PendingIntegration"] = 65,
            ["PendingDeIntegration"] = 66, ["PendingReintegration"] = 68, ["ScheduledReintegration"] = 69
        };

        [Fact]
        public void NativeLayoutIncludesTailPaddingAndChecksEachOffsetOnce()
        {
            var seen = new HashSet<string>();
            var layout = new StreamingNodeLayout(192, name =>
            {
                Assert.True(seen.Add(name));
                return Offsets[name];
            });
            Assert.Equal(Offsets.Count, seen.Count);
            Assert.Equal(192, layout.Stride);
            Assert.Equal(48, layout.IntegratedNuggetGuid);
            Assert.Equal(69, layout.ScheduledReintegration);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(186)]
        [InlineData(191)]
        [InlineData(193)]
        public void UnknownOrTruncatedStrideStopsBeforeReadingAnyFields(int stride)
        {
            Assert.Throws<InvalidOperationException>(() =>
                new StreamingNodeLayout(stride, _ => throw new Exception("Unexpected field access")));
        }

        [Fact]
        public void OneMovedFieldRejectsTheWholeLayoutEvenAtTheLastOffset()
        {
            foreach (string changed in Offsets.Keys)
            {
                var error = Assert.Throws<InvalidOperationException>(() =>
                    new StreamingNodeLayout(192, name => Offsets[name] + (name == changed ? 1 : 0)));
                Assert.Contains(changed, error.Message);
            }
        }
    }
}
