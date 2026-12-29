using System;
using DarakDualBoss;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Xunit;

namespace CrucibleRestorationTests.Darak
{
    public unsafe sealed class CombatTargetTests
    {
        private const long M = 65536;
        private static Frame NewFrame(CombatActor* actors)
        {
            new Span<CombatActor>(actors, 16).Clear();
            for (int i = 1; i <= 3; i++)
            {
                actors[i].Alive = true;
                actors[i].Battle = 1;
                actors[i].Hero.CharacterReference = new(i);
                actors[i].Transform.RawPosition = (new FP((i == 1 ? 4 : i == 2 ? 8 : -8) * M), default);
            }
            actors[11].Alive = actors[12].Alive = true;
            actors[12].Ai.AttackTargetRef = new(1);
            return new Frame { Actors = actors };
        }

        private static ulong Recover(Frame f, ulong fighter = 12)
        {
            Encounter.RecoverTarget(f, new(fighter), new(11), new(12));
            return f.Actors[fighter].Ai.AttackTargetRef.Raw;
        }

        public enum Loss { Death, Disconnect, Respawn, Revive, Teleport, Lobby, ForeignFight,
            InactiveFight, Removed, NoPosition, WrongCharacter, WrappedSquare }

        [Theory]
        [InlineData(Loss.Death)]
        [InlineData(Loss.Disconnect)]
        [InlineData(Loss.Respawn)]
        [InlineData(Loss.Revive)]
        [InlineData(Loss.Teleport)]
        [InlineData(Loss.Lobby)]
        [InlineData(Loss.ForeignFight)]
        [InlineData(Loss.InactiveFight)]
        [InlineData(Loss.Removed)]
        [InlineData(Loss.NoPosition)]
        [InlineData(Loss.WrongCharacter)]
        [InlineData(Loss.WrappedSquare)]
        public void EitherFighterDropsTheOldHeroEvenWhenPartnerStillPointsAtThem(Loss loss)
        {
            var actors = stackalloc CombatActor[16];
            foreach (ulong fighter in new[] { 11ul, 12ul })
            foreach (bool reversed in new[] { false, true })
            {
                var frame = NewFrame(actors);
                if (reversed) frame.Order = new[] { 3, 2, 1 };
                actors[11].Ai.AttackTargetRef = new(1);
                Assert.Equal(1ul, Recover(frame, fighter));
                switch (loss)
                {
                    case Loss.Death: actors[1].Alive = false; break;
                    case Loss.Disconnect: frame.Order = new[] { 3, 2 }; break;
                    case Loss.Respawn: actors[1].Hero.IsRespawning = true; break;
                    case Loss.Revive: actors[1].Hero.IsBeingResurrected = true; break;
                    case Loss.Teleport: actors[1].Teleporting = true; break;
                    case Loss.Lobby: actors[1].Battle = 0; actors[1].Transform.RawPosition = (new(61 * M), default); break;
                    case Loss.ForeignFight: actors[1].Battle = 2; break;
                    case Loss.InactiveFight: actors[1].Battle = -1; break;
                    case Loss.Removed: frame.Engaged = new[] { 2, 3 }; break;
                    case Loss.NoPosition: actors[1].NoTransform = true; break;
                    case Loss.WrongCharacter: actors[1].Hero.CharacterReference = new(2); break;
                    case Loss.WrappedSquare: actors[1].Transform.RawPosition = (new(1L << 32), default); break;
                }
                Assert.Equal(2ul, Recover(frame, fighter));
                Assert.Equal(1, actors[fighter].Ai.Writes);
                Assert.Equal(2ul, Recover(frame, fighter));
                Assert.Equal(1, actors[fighter].Ai.Writes);
                actors[2].Alive = actors[3].Alive = false;
                Assert.Equal(0ul, Recover(frame, fighter));
                Assert.Equal(2, actors[fighter].Ai.Writes);
            }
        }

        [Fact]
        public void APlayerLeavingOnReleaseCannotBeHitBetweenSearchTicks()
        {
            var actors = stackalloc CombatActor[16];
            var f = NewFrame(actors);
            f.Number = 45137;
            var body = new EntityRef(11);
            var head = new EntityRef(12);
            var saved = actors[12].Ai;
            for (int pass = 0; pass < 3; pass++)
            {
                actors[12].Ai = saved;
                actors[1].Teleporting = pass != 1;
                actors[2].Alive = actors[3].Alive = false;
                var valid = Encounter.RecoverTarget(f, head, body, head, search: false);
                Assert.Equal(pass == 1 ? 1ul : 0ul, valid.Raw);
                var aim = Encounter.AimTarget(f, valid, actors[12].Ai.AttackTargetRef);
                long distance = aim == null ? -1 : aim->RawPosition.X.RawValue;
                var state = new UnboundPolicy.State();
                var spit = state.Advance(MovesPolicy.Swipe, 51, UnboundPolicy.SpitReleaseTime,
                    f.Number, distance, true, forcedRanged: true);
                var leap = state.Advance(MovesPolicy.Leap, 52, UnboundPolicy.LeapPoolTime,
                    f.Number, distance, true);
                Assert.Equal(pass == 1 ? UnboundPolicy.Effect.Spit : UnboundPolicy.Effect.None, spit);
                var local = UnboundPolicy.Effect.Ring | UnboundPolicy.Effect.Pool;
                Assert.Equal(pass == 1 ? local | UnboundPolicy.Effect.Spike : local, leap);
                Assert.True(Encounter.AimTarget(f, valid, new(2)) == null);
            }
            actors[2].Alive = true;
            Assert.False(Encounter.RecoverTarget(f, head, body, head, search: false).IsValid);
            Assert.Equal(2ul, Encounter.RecoverTarget(f, head, body, head).Raw);
        }

        [Fact]
        public void AVolleyThatLostItsTargetAtReleaseCannotFireOnARejoiningPlayer()
        {
            var actors = stackalloc CombatActor[16];
            var f = NewFrame(actors);
            var head = new EntityRef(12);
            var body = new EntityRef(11);
            for (int delay = 1; delay <= 24; ++delay)
            {
                var s = UnboundPolicy.State.Create(12, 11);
                s.Advance(MovesPolicy.Swipe, 22, 0, 45099, 8 * M, false);
                actors[12].Ai.AttackTargetRef = new(1);
                actors[1].Teleporting = true;
                actors[2].Alive = actors[3].Alive = false;
                Assert.False(Encounter.RecoverTarget(f, head, body, head).IsValid);
                var before = s;
                Assert.Equal(UnboundPolicy.Effect.None, s.Advance(MovesPolicy.Swipe, 22,
                    UnboundPolicy.SpitReleaseTime, 45147, -1, false));
                actors[2].Alive = true;
                Assert.Equal(2ul, Recover(f));
                Assert.Equal(UnboundPolicy.Effect.None, s.Advance(MovesPolicy.Swipe, 22,
                    UnboundPolicy.SpitReleaseTime + delay * 1092, 45147 + delay, 8 * M, false));
                Assert.Equal(UnboundPolicy.Effect.Spit, s.Advance(MovesPolicy.Swipe, 23,
                    UnboundPolicy.SpitReleaseTime, 45247, 8 * M, false));
                // Rewind to a timeline where the replacement was already
                // available on the original release tick.
                Assert.Equal(UnboundPolicy.Effect.Spit, before.Advance(MovesPolicy.Swipe, 22,
                    UnboundPolicy.SpitReleaseTime, 45147, 8 * M, false));
            }
        }

        [Fact]
        public void GuardBeforeSquaringAlsoCoversTheSignedCoordinateBoundary()
        {
            Assert.Equal(-1, EncounterPolicy.TargetDistanceSquared(long.MinValue, 0, long.MaxValue, 0));
            Assert.Equal(-1, EncounterPolicy.TargetDistanceSquared(0, long.MaxValue, 0, long.MinValue));
            Assert.Equal(4, EncounterPolicy.TargetDistanceSquared(-1, 0, 1, 0));
            Assert.Equal(3600 * M * M, EncounterPolicy.TargetDistanceSquared(-36 * M, 0, 0, 48 * M));
            Assert.Equal(-1, EncounterPolicy.TargetDistanceSquared(-36 * M, 0, 0, 48 * M + 1));
        }

        [Fact]
        public void OnlyALivingPartnerCanLendAnUnpublishedTarget()
        {
            var actors = stackalloc CombatActor[16];
            var f = NewFrame(actors);
            actors[12].Ai.AttackTargetRef = default;
            actors[11].Ai.AttackTargetRef = new(1);
            actors[11].Alive = false;
            actors[1].Battle = 0;
            Assert.Equal(2ul, Recover(f));
            actors[1].Battle = 1;
            Assert.Equal(2ul, Recover(f)); // keep the valid target even if a closer one returns
            actors[2].Alive = false;
            Assert.Equal(1ul, Recover(f));
        }

        [Fact]
        public void NativeAggroAndUnpublishedClosePartnerTargetsSurviveTheHandoff()
        {
            var actors = stackalloc CombatActor[16];
            var f = NewFrame(actors);
            actors[9].Alive = true;
            actors[12].Ai.AttackTargetRef = new(9);
            Assert.Equal(9ul, Recover(f));
            Assert.Equal(0, actors[12].Ai.Writes);
            actors[9].Alive = false;
            actors[1].Battle = actors[2].Battle = actors[3].Battle = 0;
            actors[11].Ai.AttackTargetRef = new(2);
            Assert.Equal(2ul, Recover(f));
            Assert.Equal(2ul, Recover(f));
            actors[2].Transform.RawPosition = (new(60 * M), default);
            Assert.Equal(2ul, Recover(f));
            actors[2].Transform.RawPosition = (new(60 * M), new(1));
            Assert.Equal(0ul, Recover(f));
        }
    }
}
