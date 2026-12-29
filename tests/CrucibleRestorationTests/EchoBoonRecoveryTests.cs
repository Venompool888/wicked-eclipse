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

        [Theory]
        [InlineData(2, 0)]
        [InlineData(2, 88)]
        [InlineData(3, 0)]
        [InlineData(3, 88)]
        public void UncommittedBoonRestorePreservesOffsetAndCheckpointPhase(int destination, int amount)
        {
            var record = EchoBag.Drop(2, 2, amount, 0, 0, 0, 120);
            Assert.False(record.CanReturn(destination));
            record.Respawn(true);
            Assert.False(record.CanReturn(0));
            Assert.True(record.CanReturn(destination));

            // Failed/early-return restore must not clear BoonOffset or wipe the bag.
            Assert.Equal(0, record.CompleteReturn(destination, boonsCommitted: false));
            Assert.Equal(120, record.BoonOffset);
            Assert.Equal(EchoBagPhase.AtCheckpoint, record.Phase);
            Assert.Equal(amount, record.Amount);

            // Confirmed commit consumes the archive handle exactly once.
            Assert.Equal(120, record.CompleteReturn(destination, boonsCommitted: true));
            Assert.Equal(0, record.BoonOffset);
            Assert.Equal(0, record.CompleteReturn(destination, boonsCommitted: true));
            Assert.Equal(destination == 2 && amount > 0, record.TryCollect(2, destination, true, 0, 0, 0, 0, out _));
        }

        [Fact]
        public void PendingBoonsPhaseSurvivesFailedRestoreAndUnlocksBagOnceCommitted()
        {
            var record = EchoBag.Drop(2, 2, 75, 0, 0, 0, 120);
            Assert.False(record.MarkPendingBoons(2)); // Still Fallen, not AtCheckpoint.
            record.Respawn(true);
            Assert.True(record.MarkPendingBoons(2));
            Assert.Equal(EchoBagPhase.PendingBoons, record.Phase);
            Assert.Equal(120, record.BoonOffset);
            Assert.Equal(75, record.Amount);

            // PendingBoons must not be wiped by a non-cleared respawn signal or collected early.
            record.Respawn(false);
            Assert.Equal(EchoBagPhase.PendingBoons, record.Phase);
            Assert.False(record.TryCollect(2, 2, true, 0, 0, 0, 0, out _));
            Assert.Equal(0, record.CompletePendingBoons(2, boonsCommitted: false));
            Assert.Equal(120, record.BoonOffset);

            // Once boons succeed (or missing archive resolves), offset clears and bag becomes Returned.
            Assert.Equal(120, record.CompletePendingBoons(2, boonsCommitted: true));
            Assert.Equal(0, record.BoonOffset);
            Assert.Equal(EchoBagPhase.Returned, record.Phase);
            Assert.True(record.TryCollect(2, 2, true, 0, 0, 0, 10, out int updated));
            Assert.Equal(85, updated);
        }

        [Fact]
        public void NonClearedRespawnPreservesPendingBoonsOwnershipAndNeverFreesArchive()
        {
            Assert.Equal(128, Marshal.SizeOf<EchoRecoveryState>());
            var pending = EchoBag.Drop(2, 2, 75, 0, 0, 0, 120);
            pending.Respawn(true);
            Assert.True(pending.MarkPendingBoons(2));

            // Non-cleared respawn on PendingBoons keeps offset and must NOT release archive.
            var before = pending;
            pending.Respawn(false);
            Assert.Equal(120, pending.BoonOffset);
            Assert.Equal(EchoBagPhase.PendingBoons, pending.Phase);
            Assert.False(EchoBag.ShouldReleaseBoonsAfterRespawn(before, pending));

            // Cleared respawn on PendingBoons or Returned must NOT zero Amount or release archive.
            Assert.False(EchoBag.CanClearAmountOnRespawn(cleared: true, xp: 50, EchoBagPhase.PendingBoons));
            Assert.False(EchoBag.CanClearAmountOnRespawn(cleared: true, xp: 50, EchoBagPhase.Returned));
            Assert.True(EchoBag.CanClearAmountOnRespawn(cleared: true, xp: 50, EchoBagPhase.Fallen));
            Assert.True(EchoBag.CanClearAmountOnRespawn(cleared: true, xp: 50, EchoBagPhase.AtCheckpoint));

            // Non-cleared respawn on Fallen clears slot and MUST release archive.
            var fallen = EchoBag.Drop(2, 2, 75, 0, 0, 0, 240);
            var fallenBefore = fallen;
            fallen.Respawn(false);
            Assert.Equal(0, fallen.BoonOffset);
            Assert.True(EchoBag.ShouldReleaseBoonsAfterRespawn(fallenBefore, fallen));
        }

        [Fact]
        public void PendingBoonsExhaustsDeterministicallyAndUnlocksCurrencyBag()
        {
            var record = EchoBag.Drop(2, 2, 90, 0, 0, 0, 320);
            record.Respawn(true);
            Assert.True(record.MarkPendingBoons(2));

            for (int i = 1; i < EchoBag.MaxPendingBoonAttempts; i++)
            {
                Assert.Equal(0, record.RecordPendingBoonFailure(2, out bool exhausted));
                Assert.False(exhausted);
                Assert.Equal(i, record.PendingBoonAttempts);
                Assert.Equal(EchoBagPhase.PendingBoons, record.Phase);
                Assert.Equal(320, record.BoonOffset);
            }

            // Final failure releases archive handle and unlocks currency bag as Returned.
            int freed = record.RecordPendingBoonFailure(2, out bool finalExhausted);
            Assert.True(finalExhausted);
            Assert.Equal(320, freed);
            Assert.Equal(0, record.BoonOffset);
            Assert.Equal(0, record.PendingBoonAttempts);
            Assert.Equal(EchoBagPhase.Returned, record.Phase);
            Assert.True(record.TryCollect(2, 2, true, 0, 0, 0, 10, out int updated));
            Assert.Equal(100, updated);
        }
    }
}
