using System;
using System.Runtime.InteropServices;
using DarakDualBoss;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Xunit;
using static DarakDualBoss.UnboundPolicy;

namespace Il2CppQuantum
{
    internal struct BindingPair
    {
        public State Main, Second;
        public int MainWrites, HeadWrites;
        public AiControllerComponent Ai, BodyAi;
    }

    internal unsafe partial class Frame
    {
        public BindingPair* Pair;
        public int BodyReady, HeadReady, HeadStorageReady;
        public bool Plague, Foreign;
        public bool Promoted;
        public long NativeTime = 44802 * 1092L;
        public FP TimeSinceStart => new(Number * 1092L);
    }
}

namespace DarakDualBoss
{
    internal static unsafe partial class Components
    {
        internal static bool TryReadPair(Frame f, EntityRef body, EntityRef head, out bool plague,
            out long timestamp, out bool promoted)
        {
            (plague, timestamp, promoted) = (f.Plague, f.Number < f.MinionReady ? -1 : f.NativeTime, f.Promoted);
            return f.Number >= f.NpcReady && !f.Foreign && body.Raw == 11 && head.Raw == 12;
        }

        private static State* PairState(Frame f, EntityRef e, EcsAccess access, State* initial)
        {
            if (e.Raw is not (11 or 12)) return null;
            bool body = e.Raw == 11;
            if (!body && f.Number < f.HeadStorageReady) return null;
            if (f.Number < (body ? f.BodyReady : f.HeadReady)) return null;
            State* slot = body ? &f.Pair->Main : &f.Pair->Second;
            if (initial != null && access == EcsAccess.Write && slot->Partner == 0)
            {
                if (body) ++f.Pair->MainWrites;
                else ++f.Pair->HeadWrites;
                *slot = *initial;
            }
            return slot->OwnedBy(e.Raw) ? slot : null;
        }
    }
}

namespace DarakDualBossTests
{
    public unsafe class CombatBindingTests
    {
        private const int Split = 44802;
        private static readonly EntityRef Body = new(11), Head = new(12);
        private static byte[] Bytes(BindingPair pair) =>
            MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref pair, 1)).ToArray();

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void ATemporarilyEmptySlotCannotHideTheOnlySurvivor(bool missingHead, bool lateController)
        {
            BindingPair pair = default;
            var f = new Frame { Pair = &pair, Number = Split + 31 };
            Assert.True(CombatBinding.Ensure(f, Body, Head, false));
            f.BodyAlive = !missingHead;
            f.HeadAlive = missingHead;
            if (lateController && missingHead) f.HeadReady = f.Number + 7;
            if (lateController && !missingHead) f.BodyReady = f.Number + 7;
            var expected = Bytes(pair);
            for (int tick = 0; tick < 10; ++tick)
            {
                EntityRef body = missingHead ? Body : default, head = missingHead ? default : Head;
                CombatBinding.ResolveMissing(f, ref body, ref head);
                Assert.False(EncounterPolicy.CanFinish(true, Components.Alive(f, body), Components.Alive(f, head)));
                Assert.Equal(Body, body);
                Assert.Equal(Head, head);
                Assert.Equal(expected, Bytes(pair));
                f.Number++;
            }
        }

        [Fact]
        public void EmptySlotsNeverResurrectDeadActorsOrFollowAnotherFightsReference()
        {
            BindingPair pair = default;
            LandingData data = default;
            var f = new Frame { Pair = &pair, Data = &data, Number = Split };
            Assert.True(CombatBinding.Ensure(f, Body, Head, false));
            for (int reason = 0; reason < 8; ++reason)
            {
                pair.Main = State.Create(11, reason == 4 ? 11UL : reason == 5 ? 0UL : 12UL);
                pair.Second = State.Create(12, reason == 3 ? 16UL : 11UL);
                f.HeadAlive = reason != 0;
                f.Foreign = reason == 1;
                f.BodyReady = reason == 2 ? int.MaxValue : 0;
                EntityRef body = reason == 6 ? default : Body;
                EntityRef head = reason == 7 ? new(15) : default;
                var original = (body, head);
                CombatBinding.ResolveMissing(f, ref body, ref head);
                Assert.Equal(original, (body, head));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void EitherControllerMayArriveAfterTheTransition(bool plague)
        {
            int[] delays = { 0, 1, 7, 31, 295, 296, 303 };
            foreach (int body in delays)
            foreach (int head in delays)
            {
                BindingPair pair = default;
                var f = new Frame { Pair = &pair, Plague = plague, Number = Split,
                    BodyReady = Split + body, HeadReady = Split + head };
                bool ready = CombatBinding.Ensure(f, Body, Head, plague);
                for (int i = 1; i <= 305; ++i)
                {
                    if (i == 17)
                    {
                        // Restore only the serialized state, including partially attached pairs.
                        var copy = Bytes(pair);
                        pair = default;
                        pair = MemoryMarshal.Read<BindingPair>(copy);
                    }
                    ++f.Number;
                    ready = CombatBinding.Ensure(f, Body, Head);
                    Assert.Equal(i >= Math.Max(body, head), ready);
                    if (i < head || i < body) continue;
                    Assert.True(pair.Second.OwnedBy(12) && pair.Main.OwnedBy(11));
                    Assert.Equal(plague, pair.Second.Plague);
                    Assert.Equal(Split * 1092L, pair.Second.FlightStart(-1));
                    Assert.Equal(i < 297, pair.Main.Senses.IsWaking(f.TimeSinceStart.RawValue));
                }
                Assert.True(ready);
                Assert.Equal(1, pair.MainWrites);
                Assert.Equal(1, pair.HeadWrites);
            }
        }

        [Fact]
        public void LateAttachmentsConvergeThroughTheLiveLandingAndReceiverCode()
        {
            byte[] expected = null;
            foreach (var body in new[] { 0, 7, 31, 295, 303 })
            foreach (var head in new[] { 0, 7, 31, 295, 303 })
            foreach (var child in new[] { 0, 296, 305 })
            {
                BindingPair pair = default;
                LandingData landing = default;
                landing.Child = new(81);
                landing.Character[25] = 1;
                var f = new Frame
                {
                    Number = Split, Pair = &pair, Data = &landing,
                    BodyReady = Split + body, HeadReady = Split + head,
                    ListReady = Split + child, ReceiverReady = Split + child, FlagsReady = Split + child
                };
                if (head == 0) pair.Ai.Flags = AiFlags.DisableController | AiFlags.DisablePerception;
                CombatBinding.Ensure(f, Body, Head, false);
                for (int i = 1; i <= 310; i++)
                {
                    f.Number++;
                    CombatBinding.Ensure(f, Body, Head);
                    f.Promoted = HeadLanding.Advance(f, Head, false, out _);
                    Assert.Equal(i >= Math.Max(head, 296), f.Promoted);
                    Assert.Equal(i >= Math.Max(child, Math.Max(head, 296)), landing.Receiver.CanBeTargetLocked);
                }
                Assert.True(landing.Flags.Enabled && landing.Controller.Enabled);
                Assert.Equal(1, landing.Flags.Changes);
                Assert.Equal(1, landing.Physics.Initializations);
                Assert.Equal(default, pair.Ai.Flags);
                Assert.False(pair.Second.Airborne || pair.Second.WakeAi || pair.Second.RestoreReceivers);
                // The waking flag is consumed by the first idle body update.
                Assert.True(pair.Main.Senses.Ready(f.TimeSinceStart.RawValue, true));
                expected ??= Bytes(pair);
                Assert.Equal(expected, Bytes(pair));
            }
        }

        [Fact]
        public void ReconnectingAfterPromotionDoesNotResetCombatOrReapplyDormancy()
        {
            BindingPair pair = default;
            var f = new Frame { Pair = &pair, Number = Split + 500, Promoted = true, Plague = true };
            Assert.True(CombatBinding.Ensure(f, Body, Head));
            Assert.True(pair.Main.Plague && pair.Second.Plague);
            Assert.False(pair.Second.Airborne || pair.Second.RestoreReceivers || pair.Second.WakeAi);
            Assert.False(pair.Main.Senses.IsWaking(f.TimeSinceStart.RawValue));
            Assert.Equal(default, pair.Ai.Flags);
            var snapshot = Bytes(pair);
            for (int i = 0; i < 2000; ++i)
            {
                f.Number++;
                Assert.True(CombatBinding.Ensure(f, Body, Head));
            }
            Assert.Equal(snapshot, Bytes(pair));
        }

        [Theory]
        [InlineData(true, -1)]
        [InlineData(false, -1)]
        [InlineData(true, 999999999)]
        [InlineData(false, 999999999)]
        public void OnePresentPartnerPreservesLaunchTimeWithoutTheNativeMinionClock(bool headLate, long native)
        {
            BindingPair pair = default;
            var f = new Frame { Pair = &pair, Number = Split, NativeTime = native,
                HeadReady = headLate ? Split + 31 : Split, BodyReady = headLate ? Split : Split + 31 };
            Assert.False(CombatBinding.Ensure(f, Body, Head, false));
            if (headLate)
                pair.Main.SenseHit(f.TimeSinceStart.RawValue, 7 * One, false, 3, new(1, 2, 3), true, out _);
            f.Number += 31;
            Assert.True(CombatBinding.Ensure(f, Body, Head));
            Assert.Equal(Split * 1092L, pair.Second.FlightStart(-1));
            Assert.Equal(Split * 1092L, pair.Main.Senses.SpawnTime);
            if (headLate)
            {
                Assert.Equal(BlindPolicy.Signal.Contact, pair.Main.Senses.Known(f.TimeSinceStart.RawValue));
                Assert.Equal(1, pair.Main.NoiseSeq);
                Assert.Equal(AiFlags.DisableController | AiFlags.DisablePerception, pair.Ai.Flags);
            }
        }

        [Fact]
        public void AnEarlierClockCanCorrectOnlyProvisionalLaunchesAndOnlyOnce()
        {
            foreach (bool firstBody in new[] { false, true })
            foreach (bool clockBeforePartner in new[] { false, true })
            {
                BindingPair pair = default;
                var f = new Frame { Pair = &pair, Number = Split + 30, NativeTime = 0,
                    BodyReady = firstBody ? Split : Split + 60, HeadReady = firstBody ? Split + 60 : Split };
                Assert.False(CombatBinding.Ensure(f, Body, Head));
                var initial = Bytes(pair);
                foreach (long wrong in new[] { -1L, 0, f.TimeSinceStart.RawValue + 1092, long.MaxValue })
                {
                    f.NativeTime = wrong;
                    Assert.False(CombatBinding.Ensure(f, Body, Head));
                    Assert.Equal(initial, Bytes(pair));
                }
                if (clockBeforePartner)
                {
                    f.Number++;
                    f.NativeTime = Split * 1092L;
                    Assert.False(CombatBinding.Ensure(f, Body, Head));
                }
                f.Number = Split + 62;
                Assert.True(CombatBinding.Ensure(f, Body, Head));
                Assert.Equal(!clockBeforePartner, pair.Main.EstimatedLaunch);
                Assert.Equal(!clockBeforePartner, pair.Second.EstimatedLaunch);
                f.NativeTime = Split * 1092L;
                Assert.True(CombatBinding.Ensure(f, Body, Head));
                Assert.Equal(f.NativeTime, pair.Main.Senses.SpawnTime);
                Assert.Equal(f.NativeTime, pair.Second.FlightStart(-1));
                Assert.False(pair.Main.EstimatedLaunch || pair.Second.EstimatedLaunch);
                var confirmed = Bytes(pair);
                f.NativeTime = 1;
                Assert.True(CombatBinding.Ensure(f, Body, Head));
                Assert.Equal(confirmed, Bytes(pair));
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ElapsedBodyDelayCoversMissingHeadClockWithOrWithoutHeadStorage(bool bindHead)
        {
            foreach (int arrival in new[] { 298, 306, 321, 605 })
            {
                BindingPair pair = default;
                LandingData data = default;
                data.Child = new(81);
                var f = new Frame { Data = &data, Pair = &pair, Number = Split, NativeTime = 0,
                    HeadReady = Split + arrival, HeadStorageReady = bindHead ? 0 : int.MaxValue };
                Assert.False(CombatBinding.Ensure(f, Body, Head, false));
                f.Number = Split + 297;
                Assert.True(pair.Main.Senses.Ready(f.TimeSinceStart.RawValue, true));
                pair.Main.Senses.Launched(f.TimeSinceStart.RawValue, true);
                var checkpoint = Bytes(pair);
                for (int replay = 0; replay < 2; ++replay)
                {
                    pair = MemoryMarshal.Read<BindingPair>(checkpoint);
                    data = default;
                    data.Child = new(81);
                    f.Number = Split + arrival;
                    Assert.Equal(bindHead, CombatBinding.Ensure(f, Body, Head));
                    data.Action.ActionLayerData.Id = new(EncounterPolicy.Throw);
                    Assert.False(HeadLanding.Advance(f, Head, false, out _, Body));
                    data.Action.ActionLayerData.Id = default;
                    ++f.Number;
                    Assert.True(HeadLanding.Advance(f, Head, false, out _, Body));
                    Assert.True(data.Flags.Enabled && data.Receiver.CanBeTargetLocked);
                    Assert.Equal(1, data.Physics.Initializations);
                    Assert.False(pair.Second.Airborne || pair.Second.EstimatedLaunch);
                }
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void MissingUntrackedClockRequiresTheOriginalPairAndEvidenceOfAnElapsedWait(int fault)
        {
            BindingPair pair = default;
            LandingData data = default;
            data.Child = new(81);
            var f = new Frame { Data = &data, Pair = &pair, Number = Split + 350, NativeTime = 0,
                HeadStorageReady = int.MaxValue, Foreign = fault == 0 };
            pair.Main = State.Create(Body.Raw, fault == 1 ? 15ul : Head.Raw);
            if (fault != 2)
            {
                pair.Main.Senses.Spawn(Split * 1092L);
                Assert.True(pair.Main.Senses.Ready(f.TimeSinceStart.RawValue, true));
                if (fault == 3) pair.Main.Senses.Spawn(f.TimeSinceStart.RawValue);
            }
            Assert.False(HeadLanding.Advance(f, Head, false, out _, Body));
            Assert.Equal(0, data.Physics.Initializations);
        }

        [Fact]
        public void MissingClockCannotRestartAnExpiredWakeOrLeakIntoPursuit()
        {
            BindingPair pair = default;
            var f = new Frame { Pair = &pair, Number = Split + 17, NativeTime = -1 };
            Assert.True(CombatBinding.Ensure(f, Body, Head));
            Assert.True(pair.Main.EstimatedLaunch && pair.Second.EstimatedLaunch);
            f.Number += 297;
            Assert.True(pair.Main.Senses.Ready(f.TimeSinceStart.RawValue, true));
            pair.Second.MarkLanded();
            Assert.True(CombatBinding.Ensure(f, Body, Head));
            Assert.False(pair.Main.EstimatedLaunch || pair.Second.EstimatedLaunch);
            Assert.Equal(-1, pair.Main.Senses.SpawnTime);
            var complete = Bytes(pair);
            f.NativeTime = Split * 1092L;
            Assert.True(CombatBinding.Ensure(f, Body, Head));
            Assert.Equal(complete, Bytes(pair));
        }

        [Fact]
        public void NoRepairWritesOnDeadActors()
        {
            BindingPair pair = default;
            var f = new Frame { Pair = &pair, Number = Split + 8, BodyAlive = false, HeadAlive = false };
            Assert.False(CombatBinding.Ensure(f, Body, Head));
            Assert.Equal(default, pair);
        }

        [Fact]
        public void RepeatedDeliveryCannotRestartLandingOrEraseTheCurrentCast()
        {
            BindingPair pair = default;
            var f = new Frame { Pair = &pair, Number = Split };
            Assert.True(CombatBinding.Ensure(f, Body, Head, false));
            pair.Second.MarkLanded();
            pair.Second.ReceiversRestored();
            pair.Second.AiWoken();
            pair.Second.Advance(MovesPolicy.Swipe, 42, SpitReleaseTime, Split + 320, 9 * One, false);
            pair.Main.Senses.Hit(f.TimeSinceStart.RawValue, 7 * One, false, 3, new(1, 2, 3));
            byte[] saved = Bytes(pair);
            f.Number += 320;
            Assert.True(CombatBinding.Ensure(f, Body, Head, false));
            Assert.Equal(saved, Bytes(pair));
        }

        [Fact]
        public void NeverAdoptAnUnrelatedOrMismatchedController()
        {
            BindingPair pair = default;
            var f = new Frame { Pair = &pair, Number = Split, Foreign = true };
            Assert.False(CombatBinding.Ensure(f, Body, Head));
            Assert.Equal(default, pair);
            f.Foreign = false;
            pair.Second = State.Create(12, 99);
            byte[] saved = Bytes(pair);
            Assert.False(CombatBinding.Ensure(f, Body, Head));
            Assert.Equal(saved, Bytes(pair));
            pair.Second = State.Create(99, 11);
            var occupied = pair.Second;
            Assert.False(CombatBinding.Ensure(f, Body, Head, true));
            Assert.Equal(occupied, pair.Second);
        }
    }
}
