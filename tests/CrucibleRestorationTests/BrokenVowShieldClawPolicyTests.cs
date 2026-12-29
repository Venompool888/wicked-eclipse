using System;
using Xunit;
using Role = CrucibleRestoration.BrokenVowPolicy.EncounterCombatantRole;
using static CrucibleRestoration.BrokenVowShieldClawPolicy;

namespace CrucibleRestoration.Tests
{
    public sealed class BrokenVowShieldClawPolicyTests
    {
        private const long Deploy = 456445854451197738L;
        private const long Wake = 4241003375543575259L;
        private const long Recall = 1414437477950141257L;
        private const long Thrown = 845794587819195911L;

        [Fact]
        public void NativeIdleStillNeedsTheSocketPoseAfterTheOneShotSeed()
        {
            var held = Body();
            Assert.Equal(IdleRepair.None, Repair(held, false, 1, true, false, 0));
            Assert.True(AnchorToSocket(held, 1, true, false));
            Assert.False(AnchorToSocket(held, 0, false, false));
            Assert.False(AnchorToSocket(held, 1, false, false));
            Assert.False(AnchorToSocket(held, 1, true, true));
            Assert.False(AnchorToSocket(held, 2, true, false));
            Assert.False(AnchorToSocket(Body(frameAction: Deploy), 1, true, false));
            Assert.False(AnchorToSocket(Body(viewAction: Recall), 1, true, false));
            Assert.False(AnchorToSocket(Body(detached: true), 1, true, false));
            Assert.False(AnchorToSocket(Shield(Wake, 0, 0, 0), 1, true, false));
        }

        [Theory]
        [InlineData(true, 1036483250223418352L, true, true)]
        [InlineData(true, 4019970076171318397L, false, true)]
        [InlineData(true, 1036483250223418352L, false, false)]
        [InlineData(true, 4019970076171318397L, true, false)]
        [InlineData(false, 1036483250223418352L, true, false)]
        [InlineData(false, 4019970076171318397L, false, false)]
        [InlineData(true, 0L, true, false)]
        public void OnlyMatchingBossRushEntitiesOwnTheirView(bool rush, long data, bool body, bool expected)
        {
            var resolved = BrokenVowPolicy.ResolveCombatantRole(rush, data, 0, 0);
            Assert.Equal(expected, TracksView(resolved, body ? Role.Executioner : Role.BulwarkShield));
            Assert.False(TracksView(resolved, Role.None));
            Assert.False(TracksView((Role)99, (Role)99));
        }

        [Theory]
        [InlineData(Deploy)]
        [InlineData(Wake)]
        [InlineData(Recall)]
        public void EitherLayerInEitherClockProtectsTheHandoff(long id)
        {
            Assert.Equal(RigMode.Timeline, Body(frameBase: id));
            Assert.Equal(RigMode.Timeline, Body(frameAction: id));
            Assert.Equal(RigMode.Timeline, Body(viewBase: id));
            Assert.Equal(RigMode.Timeline, Body(viewAction: id));
            Assert.Equal(RigMode.Inactive, Body(detached: true, frameAction: id));
        }

        [Fact]
        public void SpawnOnlyUsesTheIndependentShieldsWakeTimeline()
        {
            Assert.Equal(RigMode.Timeline, Shield(Wake, 0, 0, 0));
            Assert.Equal(RigMode.Timeline, Shield(0, Wake, 0, 0));
            Assert.Equal(RigMode.Timeline, Shield(0, 0, Wake, 0));
            Assert.Equal(RigMode.Timeline, Shield(0, 0, 0, Wake));
            foreach (long id in new[] { 0L, Deploy, Thrown, Recall, BrokenVowPolicy.ShieldLeftAttackGuid, BrokenVowPolicy.ShieldRightAttackGuid })
                Assert.Equal(RigMode.Inactive, Shield(id, id, id, id));
            Assert.Equal(RigMode.Inactive, Mode(Role.None, false, true, false, Wake, 0, 0, 0));
        }

        [Fact]
        public void FirstPoseDoesNotDuplicateNativeIdleAndLossOfTheQueueCanRecover()
        {
            Assert.Equal(IdleRepair.Seed, Repair(Body(), true, 1, true, false, 0));
            Assert.Equal(IdleRepair.None, Repair(Body(), false, 1, true, false, 0));
            Assert.Equal(IdleRepair.StartAndSeed, Repair(Body(), false, 0, false, false, 0));
            Assert.Equal(IdleRepair.None, Repair(Body(), false, 1, true, false, 0));
        }

        [Fact]
        public void NoIdleOverQueuedPlaybackOrAnUnfinishedTransition()
        {
            var held = Body(frameAction: BrokenVowPolicy.RetimedShieldAttackGuid);
            Assert.Equal(RigMode.Held, held);
            Assert.Equal(IdleRepair.None, Repair(held, true, 1, false, false, 0)); // queued before current changes
            Assert.Equal(IdleRepair.None, Repair(held, true, 2, true, false, 0)); // priority deploy over idle
            Assert.Equal(IdleRepair.None, Repair(held, true, 1, true, true, 0)); // fading out of deploy
            Assert.Equal(IdleRepair.None, Repair(held, true, 0, false, true, 0));
        }

        [Fact]
        public void OpenDropWakeAndRecallYieldUntilBothClocksReturnToHeld()
        {
            Assert.Equal(IdleRepair.StartAndSeed, Empty(Body()));
            Assert.Equal(IdleRepair.None, Empty(Body(frameAction: Deploy)));
            Assert.Equal(IdleRepair.None, Empty(Body(detached: true)));
            Assert.Equal(IdleRepair.None, Empty(Shield(0, Wake, 0, 0)));
            Assert.Equal(IdleRepair.None, Empty(Body(detached: true, frameAction: Recall)));
            Assert.Equal(IdleRepair.None, Empty(Body(viewAction: Recall)));
            Assert.Equal(IdleRepair.Seed, Repair(Body(), true, 1, true, false, 0));
        }

        [Fact]
        public void IndependentBindingsCanResumeAfterInterruptedDeployOrPoolReuse()
        {
            Assert.Equal(IdleRepair.None, Empty(Body(viewAction: Deploy)));
            Assert.Equal(IdleRepair.StartAndSeed, Empty(Body()));
            Assert.Equal(IdleRepair.None, Empty(RigMode.Inactive));
            Assert.Equal(IdleRepair.None, Repair(RigMode.Inactive, true, 1, true, false, 0));
            Assert.Equal(IdleRepair.None, Repair(RigMode.Timeline, true, 1, true, false, 0));
            Assert.Equal(IdleRepair.StartAndSeed, Empty(Body()));
        }

        [Theory]
        [InlineData(false, false)] // failed lookup, default out value
        [InlineData(false, true)]
        [InlineData(true, true)] // detached before spawn or after the minion ref clears
        public void LaggingViewCannotSeedWithoutConfirmedAttachment(bool known, bool detached)
        {
            foreach (var action in new[] { 0L, Deploy, Recall, Wake })
            {
                var mode = Mode(Role.Executioner, false, known, detached, action, 0, 0, 0);
                Assert.Equal(RigMode.Inactive, mode);
                Assert.Equal(IdleRepair.None, Empty(mode));
                Assert.Equal(IdleRepair.None, Repair(mode, true, 1, true, false, 0));
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void FailedSamplesStopSeedingButStillAllowEmptyQueueIdleRestart(bool timeline)
        {
            var seed = new SeedState();
            Assert.Equal(3, MaxSeedAttempts);
            for (int i = 0; i < MaxSeedAttempts; i++)
            {
                seed.Enter(RigMode.Held);
                Assert.True(seed.NeedsSeed);
                Assert.Equal(i, seed.Attempts);
                Assert.Equal(i == 0 ? IdleRepair.StartAndSeed : IdleRepair.Seed,
                    Repair(Body(), seed.NeedsSeed, i == 0 ? 0 : 1, i != 0, false, seed.Attempts));
                seed.BeginAttempt(); // Sample throws: no success acknowledgement.
            }
            seed.Enter(RigMode.Held);
            Assert.Equal(IdleRepair.None, Repair(Body(), seed.NeedsSeed, 1, true, false, seed.Attempts));
            Assert.Equal(IdleRepair.StartOnly, Repair(Body(), seed.NeedsSeed, 0, false, false, seed.Attempts));
            seed.Enter(timeline ? RigMode.Timeline : RigMode.Inactive);
            seed.Enter(RigMode.Held);
            Assert.Equal(0, seed.Attempts);
            Assert.Equal(IdleRepair.Seed, Repair(Body(), seed.NeedsSeed, 1, true, false, seed.Attempts));
        }

        [Fact]
        public void SuccessfulRetryDisarmsUntilTheQueueIsLostOrTheShieldReturns()
        {
            var seed = new SeedState();
            seed.Enter(RigMode.Held);
            seed.BeginAttempt();
            seed.Succeeded();
            seed.Enter(RigMode.Held);
            Assert.False(seed.NeedsSeed);
            Assert.Equal(IdleRepair.StartAndSeed, Repair(Body(), seed.NeedsSeed, 0, false, false, seed.Attempts));
            seed.BeginAttempt();
            Assert.Equal(IdleRepair.Seed, Repair(Body(), seed.NeedsSeed, 1, true, false, seed.Attempts));
            seed.BeginAttempt();
            seed.Succeeded();
            Assert.Equal(0, seed.Attempts);
            Assert.False(seed.NeedsSeed);
            seed.Enter(RigMode.Timeline);
            seed.Enter(RigMode.Held);
            Assert.True(seed.NeedsSeed);
        }

        [Fact]
        public void MissingFrameOrEntityIsNotEvidenceOfDeathOrReplacement()
        {
            Assert.Equal(UpdateDecision.Skip, CheckView(true, false, false, false));
            Assert.Equal(UpdateDecision.Update, CheckView(true, true, true, false));
            Assert.Equal(UpdateDecision.Release, CheckView(true, true, false, false));
            Assert.Equal(UpdateDecision.Release, CheckView(true, true, true, true));
            Assert.Equal(UpdateDecision.Release, CheckView(true, false, false, true));
        }

        [Fact]
        public void NullFrameStillReleasesDeadOrReplacedViews()
        {
            Assert.Equal(UpdateDecision.Release, CheckView(false, true, false, false));
            Assert.Equal(UpdateDecision.Release, CheckView(false, true, true, true));
            Assert.Equal(UpdateDecision.Release, CheckView(false, false, false, true));
            Assert.Equal(UpdateDecision.Skip, CheckView(false, true, true, false));
            Assert.Equal(UpdateDecision.Skip, CheckView(false, false, false, false));
        }

        [Fact]
        public void MissRestoresImmediatelyButOnlySustainedExitReleases()
        {
            var state = new UpdateState();
            Assert.True(ExitMissLimit > 1);
            for (int i = 1; i < ExitMissLimit; i++) Assert.Equal(UpdateDecision.Restore, state.ObserveSession(false));
            Assert.Equal(UpdateDecision.Update, state.ObserveSession(true));
            for (int i = 1; i < ExitMissLimit; i++) Assert.Equal(UpdateDecision.Restore, state.ObserveSession(false));
            Assert.Equal(UpdateDecision.Release, state.ObserveSession(false));
        }

        [Fact]
        public void OnlySuccessfulUpdatesClearConsecutiveBossRushFaults()
        {
            var state = new UpdateState();
            Assert.True(UpdateFaultLimit > ExitMissLimit);
            for (int i = 1; i < UpdateFaultLimit; i++) Assert.Equal(UpdateDecision.Restore, state.Faulted());
            state.Succeeded();
            for (int i = 1; i < UpdateFaultLimit; i++)
            {
                Assert.Equal(UpdateDecision.Update, state.ObserveSession(true));
                Assert.Equal(UpdateDecision.Restore, state.Faulted());
            }
            Assert.Equal(UpdateDecision.Release, state.Faulted());
        }

        [Fact]
        public void MixedFaultsAndSessionMissesDoNotCountAsASustainedExit()
        {
            var state = new UpdateState();
            for (int i = 0; i < UpdateFaultLimit; i++)
            {
                Assert.Equal(UpdateDecision.Restore, state.ObserveSession(false));
                Assert.Equal(UpdateDecision.Restore, state.Faulted());
            }
        }

        [Fact]
        public void CullingDriftIsReassertedWithoutReplacingTheOriginalMode()
        {
            var target = new FakeCulling();
            target.Apply("always");
            target.Apply("always");
            Assert.Equal(1, target.Writes);
            target.Mode = "drift";
            target.Apply("always");
            Assert.True(target.Active);
            Assert.Equal("always", target.Mode);
            Assert.Equal(2, target.Writes);
            target.Restore();
            Assert.Equal("original", target.Mode);
            Assert.False(target.Active);
            Assert.Null(target.OriginalMode);
        }

        [Fact]
        public void FailedRestoreStopsVisibilityAndRetainsBaselineUntilRetry()
        {
            var target = new FakeCulling();
            target.Apply("always");
            target.FailWrites = true;
            Assert.Throws<InvalidOperationException>(target.Restore);
            Assert.False(target.Active);
            Assert.Equal("original", target.OriginalMode);
            target.FailWrites = false;
            target.Restore();
            Assert.Equal("original", target.Mode);
            Assert.Null(target.OriginalMode);
        }

        [Fact]
        public void CollectionAfterFailedRestoreClearsBaselineWithoutAnotherModeAccess()
        {
            var target = new FakeCulling();
            target.Apply("always");
            target.FailWrites = true;
            Assert.Throws<InvalidOperationException>(target.Restore);
            Assert.Equal("original", target.OriginalMode);
            Assert.Equal(2, target.WriteAttempts);

            target.Gone = true;
            target.WriteAttempts = 0;
            target.Restore();
            Assert.False(target.Active);
            Assert.Null(target.OriginalMode);
            Assert.Equal(0, target.WriteAttempts);
        }

        [Fact]
        public void FailedActivationStillRestoresIfNativeSetterChangedTheModeBeforeThrowing()
        {
            var target = new FakeCulling { FailWrites = true };
            Assert.Throws<InvalidOperationException>(() => target.Apply("always"));
            Assert.False(target.Active);
            Assert.Equal("original", target.OriginalMode);
            target.Mode = "always";
            target.FailWrites = false;
            target.Restore();
            Assert.Equal("original", target.Mode);
            Assert.Null(target.OriginalMode);
        }

        [Fact]
        public void OriginallyAlwaysAnimateIsPreservedAcrossDriftAndRelease()
        {
            var target = new FakeCulling { Mode = "always" };
            target.Apply("always");
            Assert.Equal(0, target.Writes);
            target.Mode = "drift";
            target.Apply("always");
            target.Restore();
            Assert.Equal("always", target.Mode);
            Assert.Equal(1, target.Writes);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void DestroyedOrAlreadyRestoredTargetNeedsNoWrite(bool destroyed)
        {
            var target = new FakeCulling();
            target.Apply("always");
            target.Gone = destroyed;
            if (!destroyed) target.Mode = "original";
            target.FailWrites = true;
            target.Restore();
            Assert.False(target.Active);
            Assert.Null(target.OriginalMode);
            Assert.Equal(1, target.Writes);
        }

        private sealed class FakeCulling : CullingOverride
        {
            internal bool Gone, FailWrites;
            internal int Writes, WriteAttempts;
            internal object Mode = "original";
            protected override bool Destroyed => Gone;
            protected override object CurrentMode
            {
                get => Gone ? throw new InvalidOperationException() : Mode;
                set
                {
                    WriteAttempts++;
                    if (FailWrites) throw new InvalidOperationException();
                    Mode = value;
                    Writes++;
                }
            }
        }

        private static IdleRepair Empty(RigMode mode) => Repair(mode, true, 0, false, false, 0);

        private static RigMode Shield(long frameBase, long frameAction, long viewBase, long viewAction) =>
            Mode(Role.BulwarkShield, false, false, false, frameBase, frameAction, viewBase, viewAction);

        private static RigMode Body(bool detached = false, long frameBase = 0, long frameAction = 0,
            long viewBase = 0, long viewAction = 0) =>
            Mode(Role.Executioner, detached, true, false, frameBase, frameAction, viewBase, viewAction);
    }
}
