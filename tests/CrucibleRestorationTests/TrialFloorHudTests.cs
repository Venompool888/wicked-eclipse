using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class TrialFloorHudTests
    {
        [Theory]
        [InlineData(-1, 0, 7, -2, true)]
        [InlineData(0, 0, 7, -1, true)]
        [InlineData(1, 0, 7, 0, false)]
        [InlineData(7, 0, 7, 6, false)]
        [InlineData(8, 0, 7, 7, true)]
        [InlineData(0, 1, 7, 0, false)]
        [InlineData(2, 5, 7, 6, false)]
        [InlineData(3, 5, 7, 7, true)]
        [InlineData(1, 0, 0, 0, true)]
        public void OnlyMissingLabelsBypassTheNativeLookup(
            int floor, int skipped, int count, int expectedIndex, bool missing)
        {
            var index = EchoTrialPolicy.FloorLabelIndex(floor, skipped);
            Assert.Equal(expectedIndex, index);
            Assert.Equal(missing, EchoTrialPolicy.MissingFloorLabel(index, count));
        }

        [Fact]
        public void CrossingTheEntranceNeverIndexesANegativeSlotOrCachesTheNextLabel()
        {
            var labels = new[] { "first", "second" };
            int last = int.MinValue;
            var shown = new System.Collections.Generic.List<string>();
            foreach (int floor in new[] { -1, 0, 1, 1, 0, 1, 2, 3 })
            {
                int index = EchoTrialPolicy.FloorLabelIndex(floor, 0);
                if (EchoTrialPolicy.MissingFloorLabel(index, labels.Length))
                    last = index;
                // The native label read is conditional. Floor art updates independently.
                if (last == index) continue;
                last = index;
                shown.Add(labels[index]);
            }
            Assert.Equal(new[] { "first", "first", "second" }, shown);
        }
    }
}
