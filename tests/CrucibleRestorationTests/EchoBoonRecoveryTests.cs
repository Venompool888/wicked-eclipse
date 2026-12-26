using System;
using System.Runtime.InteropServices;
using CrucibleRestoration;
using CrucibleRestoration.Diagnostics;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class EchoBoonRecoveryTests
    {
        [Fact]
        public void BuiltInDefaultAndExplicitOverridesKeepMoneyIndependent()
        {
            var def = EchoTrialConfig.CreateDefault();
            Assert.True(def.KeepEchoBoons);
            Assert.True(def.Cooperative.KeepEchoBoons);
            Assert.Contains("keepEchoBoons=True", def.FormatSummary());
            Assert.True(CoopTraceFormat.Valid(CoopTraceFormat.Rules(def.Cooperative)));

            var config = new EchoTrialConfig { KeepEchoBoons = true, DropEchoBag = false }.Normalize().Cooperative;
            Assert.True(config.KeepEchoBoons);
            Assert.False(config.DropEchoBag);
            Assert.Contains("keepEchoBoons=True", config.FormatSummary());
            Assert.True(CoopTraceFormat.Valid(CoopTraceFormat.Rules(config)));

            var disabled = new EchoTrialConfig { KeepEchoBoons = false }.Normalize().Cooperative;
            Assert.False(disabled.KeepEchoBoons);
            Assert.Contains("keepEchoBoons=False", disabled.FormatSummary());
            Assert.True(CoopTraceFormat.Valid(CoopTraceFormat.Rules(disabled)));
        }

        [Theory]
        [InlineData(2, 0)]
        [InlineData(2, 88)]
        [InlineData(3, 0)]
        [InlineData(3, 88)]
        public void ReturnConsumesBoonRecordOnlyOnceAndMoneyNeedsItsOriginalFloor(int destination, int amount)
        {
            var record = EchoBag.Drop(2, 2, amount, 0, 0, 0, 120);
            Assert.Equal(0, record.Return(destination));
            record.Respawn(true);
            Assert.Equal(0, record.Return(0));
            Assert.Equal(120, record.Return(destination));
            Assert.Equal(0, record.Return(destination));
            Assert.Equal(0, record.BoonOffset);
            Assert.Equal(destination == 2 && amount > 0, record.TryCollect(2, destination, true, 0, 0, 0, 0, out _));
        }

        [Fact]
        public void RescueNeverReplaysExistingModifiers()
        {
            var record = EchoBag.Drop(2, 2, 40, 0, 0, 0, 120);
            record.Respawn(false);
            Assert.Equal(0, record.Return(2));
            Assert.Equal(0, record.BoonOffset);
        }

        [Theory]
        [InlineData(0, 3)]
        [InlineData(3, 0)]
        [InlineData(5, 7)]
        [InlineData(15, 11)]
        public unsafe void FrameCopyKeepsAllStackBytesSeparateFromPurchaseHistory(int active, int purchases)
        {
            var header = new BoonArchive(31, 9, active, purchases, 21);
            Assert.Equal(32 + active * 72 + purchases * 8, header.Size);
            var buffer = new byte[header.Size];
            fixed (byte* pointer = buffer)
            {
                var data = (BoonArchive*)pointer;
                *data = header;
                var instances = BoonArchive.Instances(data);
                for (int i = 0; i < instances.Length; i++) instances[i] = (byte)(i + 1);
                var history = MemoryMarshal.Cast<byte, long>(BoonArchive.History(data));
                for (int i = 0; i < history.Length; i++) history[i] = 1000L + i;
            }
            fixed (byte* pointer = (byte[])buffer.Clone())
            {
                var data = (BoonArchive*)pointer;
                Assert.False(data->Matches(32, 9));
                Assert.False(data->Matches(31, 8));
                Assert.True(data->Matches(31, 9));
                Assert.Equal(21, data->Limit);
                var instances = BoonArchive.Instances(data);
                Assert.Equal(active * 72, instances.Length);
                for (int i = 0; i < instances.Length; i++) Assert.Equal((byte)(i + 1), instances[i]);
                var history = MemoryMarshal.Cast<byte, long>(BoonArchive.History(data));
                Assert.Equal(purchases, history.Length);
                for (int i = 0; i < history.Length; i++) Assert.Equal(1000L + i, history[i]);
            }
        }

        [Fact]
        public void SkipEmptyAndRejectOverflow()
        {
            Assert.Equal(0, new BoonArchive(31, 9, 2, 2, 0).Limit);
            Assert.Equal(-1, new BoonArchive(31, 9, 2, 2, -1).Limit);
            Assert.False(new BoonArchive(31, 9, 0, 0, 12).Matches(31, 9));
            Assert.Throws<OverflowException>(() => new BoonArchive(31, 9, int.MaxValue, 7, 12).Size);
        }
    }
}
