using System;
using System.Runtime.InteropServices;
using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class EchoBagTests
    {
        private const long One = 1L << 16;
        private static EchoBag Drop(int owner = 7, int amount = 83) =>
            EchoBag.Drop(owner, 2, amount, -10 * One, 2 * One, 13 * One);

        private static bool Touch(EchoBag bag, int owner = 7, int floor = 2, bool ready = true,
            long dx = 0, long dy = 0, long dz = 0) =>
            bag.TryCollect(owner, floor, ready, -10 * One + dx, 2 * One + dy, 13 * One + dz, 0, out _);

        [Fact]
        public void BuiltInDefaultIsPreservedForAllPeersAndCanBeDisabledExplicitly()
        {
            var def = EchoTrialConfig.CreateDefault();
            Assert.True(def.DropEchoBag);
            Assert.True(def.Normalize().Cooperative.DropEchoBag);
            Assert.Contains("dropEchoBag=True", def.FormatSummary());
            Assert.True(def.AllowCoopReentry);

            var disabled = new EchoTrialConfig { DropEchoBag = false, AllowCoopReentry = false }.Normalize();
            Assert.False(disabled.DropEchoBag);
            Assert.False(disabled.Cooperative.DropEchoBag);
            Assert.Contains("dropEchoBag=False", disabled.FormatSummary());
            Assert.False(disabled.AllowCoopReentry);
        }

        [Fact]
        public void FourIndependentClaimsFitOneSerializedFrameComponent()
        {
            Assert.Equal(128, Marshal.SizeOf<EchoRecoveryState>());
            Assert.False(default(EchoRecoveryState).Owned);
            var original = EchoRecoveryState.Create(31);
            Assert.True(original.Owned);
            var slots = EchoRecoveryState.Slots(ref original);
            foreach (int owner in new[] { 17, 9, 1, 64 })
                slots[EchoRecoveryState.Find(slots, owner, true)] = Drop(owner, owner + 100);
            Assert.Equal(-1, EchoRecoveryState.Find(slots, 5, true));
            var copy = MemoryMarshal.Read<EchoRecoveryState>(MemoryMarshal.AsBytes(
                MemoryMarshal.CreateReadOnlySpan(ref original, 1)));
            Assert.Equal(31UL, copy.Run);
            var replay = EchoRecoveryState.Slots(ref copy);
            foreach (int owner in new[] { 9, 1, 64, 17 })
            {
                int index = EchoRecoveryState.Find(replay, owner);
                replay[index].Respawn(true);
                replay[index].Return(2);
                Assert.False(Touch(replay[index], owner + 1));
                Assert.True(replay[index].TryCollect(owner, 2, true, -10 * One, 2 * One, 13 * One,
                    19, out int updated));
                Assert.Equal(119 + owner, updated);
                replay[index] = default;
                Assert.Equal(-1, EchoRecoveryState.Find(replay, owner));
                Assert.False(Touch(replay[index], owner));
                Assert.Equal(EchoBagPhase.Fallen, slots[index].Phase);
            }
            var next = EchoRecoveryState.Create(32);
            Assert.Equal(-1, EchoRecoveryState.Find(EchoRecoveryState.Slots(ref next), 9));
        }

        [Fact]
        public void OnlyReturnedOwnerOnTheirDeathFloorCanClaim()
        {
            var bag = Drop();
            Assert.False(Touch(bag));
            bag.Return(2);
            Assert.False(Touch(bag));
            bag.Respawn(true);
            Assert.False(Touch(bag));
            bag.Return(2);
            Assert.False(Touch(bag, owner: 8));
            Assert.False(Touch(bag, floor: 3));
            Assert.False(Touch(bag, ready: false));
            Assert.True(Touch(bag));
            bag.Respawn(false);
            Assert.True(Touch(bag)); // Reviving in place preserves an older unclaimed bag.
            Assert.True(Touch(bag, dx: One, dy: -One));
            Assert.False(Touch(bag, dx: One, dz: One / 2));
            Assert.False(Touch(bag, dy: 2 * One));
            Assert.False(Touch(bag, dz: -2 * One));
            Assert.False(bag.TryCollect(7, 2, true, -10 * One, 2 * One, 13 * One,
                int.MaxValue - 3, out _));
        }

        [Fact]
        public void RescueAndLaterFloorDoNotRefund()
        {
            var bag = Drop();
            bag.Respawn(false);
            bag.Return(2);
            Assert.False(Touch(bag));
            Assert.Equal(0, bag.Amount);
            bag = Drop();
            bag.Respawn(true);
            bag.Return(3);
            Assert.Equal(0, bag.Amount);
        }

        [Fact]
        public void NewDeathReplacesEvenAnUnclaimedBagAndEmptyBalanceClearsIt()
        {
            var state = EchoRecoveryState.Create(1);
            var slots = EchoRecoveryState.Slots(ref state);
            slots[0] = Drop(8, 10);
            slots[1] = Drop();
            slots[1].Respawn(true);
            slots[1].Return(2);
            slots[EchoRecoveryState.Find(slots, 7, true)] = Drop(7, 4);
            Assert.Equal(4, slots[1].Amount);
            Assert.False(Touch(slots[1]));
            slots[EchoRecoveryState.Find(slots, 7, true)] = Drop(7, 0);
            Assert.Equal(-1, EchoRecoveryState.Find(slots, 7));
            Assert.Equal(10, slots[0].Amount);
        }
    }
}
