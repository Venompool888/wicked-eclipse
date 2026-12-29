using System;
using System.Collections.Generic;
using CrucibleRestoration;
using Xunit;
using Role = CrucibleRestoration.BrokenVowPolicy.EncounterCombatantRole;
using static CrucibleRestoration.BrokenVowPolicy;

namespace CrucibleRestorationTests
{
    public sealed class BrokenVowPolicyTests
    {
        private static readonly decimal KnightScale = RoundToFp(.80m);

        [Theory]
        [InlineData(true, true, false, false, true, false, true)]
        [InlineData(true, true, false, false, false, true, true)]
        [InlineData(true, true, false, false, false, false, false)]
        [InlineData(false, true, false, false, true, true, false)]
        [InlineData(true, false, false, false, true, true, false)]
        [InlineData(true, true, true, false, true, true, false)]
        [InlineData(true, true, true, false, false, true, false)]
        [InlineData(true, true, false, true, true, true, false)]
        [InlineData(true, true, false, true, false, true, false)]
        public void ContentGateChecksRealmBeforePlayersSpawn(bool enabled, bool ready, bool instanced,
            bool matchmaking, bool offline, bool multiplayer, bool expected) =>
            Assert.Equal(expected, CanPatchContentAssets(enabled, ready, instanced, matchmaking, offline, multiplayer));

        [Fact]
        public void ExitUndoesAllBatchesOnceEvenWhenAnAssetIsGone()
        {
            var trace = new List<int>();
            var committed = new List<(Action Apply, Action Undo)>();
            var first = new List<(Action, Action)>
            {
                (() => trace.Add(1), () => trace.Add(-1)),
                (() => trace.Add(2), () => { trace.Add(-2); throw new ObjectDisposedException("asset"); })
            };
            var second = new List<(Action, Action)> { (() => trace.Add(3), () => trace.Add(-3)) };
            Commit(first);
            committed.AddRange(first);
            Commit(second);
            committed.AddRange(second);

            var errors = new List<(int Index, Type ErrorType)>();
            UndoCommitted(committed, (idx, ex) => errors.Add((idx, ex.GetType())));
            Assert.Empty(committed);
            UndoCommitted(committed, (idx, ex) => errors.Add((idx, ex.GetType())));
            Assert.Equal(new[] { 1, 2, 3, -3, -2, -1 }, trace);
            Assert.Equal(new[] { (1, typeof(ObjectDisposedException)) }, errors);
        }

        [Fact]
        public void CommitAppliesInOrderWithoutUndoing()
        {
            var trace = new List<string>();
            Commit(new List<(Action, Action)>
            {
                (() => trace.Add("first"), () => trace.Add("undo first")),
                (() => trace.Add("second"), () => trace.Add("undo second"))
            });
            Assert.Equal(new[] { "first", "second" }, trace);
        }

        [Fact]
        public void CommitRollsBackInReverseOrderIncludingAPartialWrite()
        {
            var trace = new List<int>();
            int state = 0;
            var error = new InvalidOperationException();
            var edits = new List<(Action, Action)>
            {
                (() => state = 1, () => { trace.Add(state); state = 0; }),
                (() => { state = 2; throw error; }, () => { trace.Add(state); state = 1; }),
                (() => trace.Add(-1), () => trace.Add(-2))
            };
            Assert.Same(error, Assert.Throws<InvalidOperationException>(() => Commit(edits)));
            Assert.Equal(new[] { 2, 1 }, trace);
            Assert.Equal(0, state);
        }

        [Fact]
        public void UndoFailureDoesNotPreventEarlierEditsFromBeingRestored()
        {
            bool applied = false;
            var write = new InvalidOperationException();
            var undo = new NotSupportedException();
            var edits = new List<(Action, Action)>
            {
                (() => applied = true, () => applied = false),
                (() => throw write, () => throw undo)
            };
            var failure = Assert.Throws<AggregateException>(() => Commit(edits));
            Assert.Equal(new Exception[] { write, undo }, failure.InnerExceptions);
            Assert.False(applied);
        }

        [Theory]
        [InlineData(ShieldStateAttached, 0)]
        [InlineData(ShieldStateDetached, 0x01000000)]
        [InlineData(ShieldStateDetachedAlive, 0x02000000)]
        [InlineData(ShieldStateDetachedDead, 0x03000000)]
        [InlineData(0x102, 0x02000000)]
        [InlineData(-1, unchecked((int)0xFF000000))]
        public void ShieldStateUsesOnlyTheHighByte(int state, int expected) => Assert.Equal(expected, PackShieldState(state));

        [Theory]
        [InlineData(999 * 65536L, 10 * 65536L, true)]
        [InlineData(1000 * 65536L, 11 * 65536L, true)]
        [InlineData(999 * 65536L - 1, 10 * 65536L, false)]
        [InlineData(999 * 65536L, 10 * 65536L - 1, false)]
        [InlineData(0L, 0L, false)]
        public void PhaseTwoTauntRequiresBothLongCooldownAndPriority(long cooldown, long weight, bool expected)
        {
            Assert.Equal(39321L, Phase2HealthThresholdRaw);
            Assert.Equal(expected, IsPhase2TauntOncePerFight(cooldown, weight));
        }

        [Theory]
        [InlineData(1, 0, 0)]
        [InlineData(2, 6554, 6554)]
        [InlineData(3, 13107, 9830)]
        [InlineData(4, 19661, 13107)]
        public void BodyMatchesEightyPercentOfDismountedKnightWithNativePartyScaling(
            int players, long damageBonus, long buildupBonus)
        {
            // Shared enemyAffixBoss plus each NPC's own additive affix, before native rounding.
            decimal health = 1100m * (1m + (players - 1) * .25m);
            decimal damage = 60m * Multiplier(damageBonus);
            decimal buildup = Multiplier(buildupBonus);
            decimal bossDamage = 26214m / 65536m;
            Assert.Equal(14m * health * KnightScale, Apply(BodyHealth, health, 3m + 3m));
            Assert.Equal((1m + bossDamage + 2m) * damage * KnightScale, Apply(BodyDamage, damage, bossDamage));
            Assert.Equal(5m * buildup * KnightScale, Apply(BodyBuildup, buildup, 2m));
        }

        [Fact]
        public void BodyMatchesMediumPoiseAttackAndScalesDefenseIncludingHardMode()
        {
            Assert.Equal(3.25m * KnightScale, Apply(BodyPoiseDamage, 2.25m));
            Assert.Equal(5m * KnightScale, Apply(BodyPoiseDefense, 4m));
            decimal hardBonus = 39322m / 65536m;
            Assert.Equal((5m + hardBonus) * KnightScale, Apply(BodyPoiseDefense, 4m + hardBonus));
            Assert.Equal(default(StatAdjustment), BodyStaggerTaken(hard: false));
            Assert.Equal(1m - RoundToFp(.24m), Apply(BodyStaggerTaken(hard: true), 1m));
        }

        [Fact]
        public void BodyScalesSharedResistancesAndCancelsOnlyTheRisenInfectionPenalty()
        {
            Assert.Equal(645m * KnightScale, Apply(BodyResistance, 645m)); // Armor at level 34
            Assert.Equal(.5m * KnightScale, Apply(BodyResistance, .5m)); // Boss kickback resistance
            Assert.Equal(.4m * KnightScale, Apply(BodyResistance, .4m)); // Block resistance
            Assert.Equal(KnightScale, Apply(BodyInfection, 1m, -.25m));
            Assert.Equal(1.1m * KnightScale, Apply(BodyInfection, 1m, .1m - .25m));
        }

        [Fact]
        public void BulwarkKeepsItsIndependentStats()
        {
            Assert.Equal(3m, 2m * Multiplier(ShieldHealthDeltaRaw));
            Assert.Equal(6554L, ShieldDamageDeltaRaw);
            Assert.Equal(1.10m, Math.Round(Multiplier(ShieldDamageDeltaRaw), 4));
            Assert.Equal(1.5m, Multiplier(ShieldBuildupDeltaRaw));
            Assert.Equal(0.5m, ShieldPoiseDefenseBonusRaw / 65536m);
            Assert.Equal(0.5m, ShieldPoiseDamageBonusRaw / 65536m);
        }

        [Theory]
        [InlineData(true, EntityDataGuid, 0L, 0L, (int)Role.Executioner)]
        [InlineData(true, 0L, NpcGuid, 0L, (int)Role.Executioner)]
        [InlineData(true, 0L, 0L, InstanceGuid, (int)Role.Executioner)]
        [InlineData(true, ShieldEntityDataGuid, 0L, 0L, (int)Role.BulwarkShield)]
        [InlineData(true, 0L, ShieldNpcGuid, 0L, (int)Role.BulwarkShield)]
        [InlineData(true, ShieldEntityDataGuid, ShieldNpcGuid, InstanceGuid, (int)Role.Executioner)]
        [InlineData(true, 216208388804362193L, 1477811819341278935L, 1078548516L, (int)Role.None)] // Mounted
        [InlineData(true, 3093615235963338623L, 790324362694538264L, 0L, (int)Role.None)] // Dismounted
        [InlineData(true, 991L, 992L, 993L, (int)Role.None)]
        [InlineData(false, EntityDataGuid, NpcGuid, InstanceGuid, (int)Role.None)]
        [InlineData(false, ShieldEntityDataGuid, ShieldNpcGuid, 0L, (int)Role.None)]
        public void ResolveRoleRequiresBossRushAndACombatantIdentifier(bool rush, long entity, long npc, long instance, int role)
        {
            Assert.Equal(InstanceGuid, BossRushPolicy.BossInstance(BossRushHudPolicy.Room));
            Assert.Equal(BossRushHudPolicy.Zone, DirectorZoneGuid);
            Assert.Equal((Role)role, ResolveCombatantRole(rush, entity, npc, instance));
        }

        [Theory]
        [InlineData(true, BossRushDonorPolicy.CaretakerEntityDataGuid, BossRushDonorPolicy.CaretakerInstanceId, (int)Role.Caretaker)]
        [InlineData(true, BossRushDonorPolicy.TuskEntityDataGuid, BossRushDonorPolicy.TuskInstanceId, (int)Role.Tusk)]
        [InlineData(false, BossRushDonorPolicy.CaretakerEntityDataGuid, BossRushDonorPolicy.CaretakerInstanceId, (int)Role.None)]
        [InlineData(false, BossRushDonorPolicy.TuskEntityDataGuid, BossRushDonorPolicy.TuskInstanceId, (int)Role.None)]
        [InlineData(true, BossRushDonorPolicy.CaretakerEntityDataGuid, -896656524, (int)Role.None)] // Overworld Caretaker
        [InlineData(true, BossRushDonorPolicy.TuskEntityDataGuid, -1391898240, (int)Role.None)] // Overworld Tusk
        [InlineData(true, BossRushDonorPolicy.CaretakerEntityDataGuid, 0, (int)Role.None)]
        [InlineData(true, BossRushDonorPolicy.TuskEntityDataGuid, 0, (int)Role.None)]
        [InlineData(true, 1937790481213108903L, -214597907, (int)Role.None)] // Retired Wallowing Husk
        public void FloorFiveDonorCombatantsRequireBothBossRushAndDonorInstanceId(bool rush, long entity, int instance,
            int expectedRole)
        {
            var role = ResolveCombatantRole(rush, entity, 0, instance);
            Assert.Equal((Role)expectedRole, role);
            Assert.False(IsBrokenVowCombatant(role));
            Assert.False(ShouldTreatAsBoss(rush, role));
            Assert.False(ShouldSuppressOverheadHealthBar(rush, role, replacementBarShown: false));
            Assert.False(ShouldSuppressOverheadHealthBar(rush, role, replacementBarShown: true));
        }

        [Theory]
        [InlineData(true, (int)Role.Executioner, true)]
        [InlineData(true, (int)Role.BulwarkShield, true)]
        [InlineData(true, (int)Role.None, false)]
        [InlineData(false, (int)Role.Executioner, false)]
        [InlineData(false, (int)Role.BulwarkShield, false)]
        public void BrokenVowBossIdentityAndOverheadBarSuppressionAreScopedToBossRush(bool rush, int role, bool boss)
        {
            Assert.Equal(boss, ShouldTreatAsBoss(rush, (Role)role));
            Assert.Equal(boss, rush && IsBrokenVowCombatant((Role)role));
            Assert.Equal(boss, ShouldSuppressOverheadHealthBar(rush, (Role)role, replacementBarShown: true));
            Assert.False(ShouldSuppressOverheadHealthBar(rush, (Role)role, replacementBarShown: false));
        }

        [Theory]
        [InlineData(true, (int)Role.Executioner, false, false, false, true, true)]
        [InlineData(true, (int)Role.Executioner, false, true, false, true, false)]
        [InlineData(true, (int)Role.Executioner, false, false, true, true, false)]
        [InlineData(true, (int)Role.Executioner, false, false, false, false, false)]
        [InlineData(true, (int)Role.Executioner, true, true, false, true, false)]
        [InlineData(true, (int)Role.BulwarkShield, true, false, false, true, true)]
        [InlineData(true, (int)Role.BulwarkShield, true, true, false, true, false)]
        [InlineData(true, (int)Role.Caretaker, true, false, false, true, true)]
        [InlineData(true, (int)Role.Caretaker, false, false, false, true, false)]
        [InlineData(true, (int)Role.Tusk, true, false, false, true, true)]
        [InlineData(true, (int)Role.Tusk, false, false, false, true, false)]
        [InlineData(false, (int)Role.Executioner, false, false, false, true, false)]
        [InlineData(true, (int)Role.None, false, false, false, true, false)]
        [InlineData(true, (int)Role.None, true, false, false, true, true)]
        public void OverheadBarFallbackRestoresLiveExecutionerOnlyWithoutReplacementOrCinematic(
            bool rush, int role, bool nativeResult, bool replacementShown, bool cinematic, bool alive, bool expected) =>
            Assert.Equal(expected, ResolveOverheadHealthBar(rush, (Role)role, nativeResult, replacementShown, cinematic, alive));

        [Theory]
        [InlineData(100L, 100L, false)] // Same game instance (Session B already applied) -> keep assets.
        [InlineData(100L, 0L, false)]   // Transient missing view game during replacement -> keep assets.
        [InlineData(0L, 200L, false)]   // Unowned -> nothing to undo.
        [InlineData(100L, 200L, true)]  // Owned by departing game A while view is on game B -> undo.
        public void SessionReplacementOnlyUndoesAssetsOwnedByDepartingGame(long ownerGameId, long activeGameId, bool expectedUndo) =>
            Assert.Equal(expectedUndo, ShouldUndoOnSessionReplacement(ownerGameId, activeGameId));

        [Fact]
        public void SessionReplacementInOnInitUndoesSessionABeforeSessionBAndSurvivesLateViewCallback()
        {
            var ledger = new ContentLedger();
            var assetA = new IntPtr(0x1001);
            var assetB = new IntPtr(0x1001); // Reused asset pointer across realms
            int value = 0;
            int undoCallsA = 0;
            int undoCallsB = 0;

            // Session A commits
            Assert.True(ledger.PrepareForSession(100L));
            ledger.CommitBatch(
                new List<(Action, Action)> { (() => value = 1, () => { undoCallsA++; value = 0; }) },
                new List<IntPtr> { assetA },
                ownerSessionId: 100L);
            Assert.Equal(1, value);
            Assert.Equal(100L, ledger.OwnerSessionId);
            Assert.True(ledger.HasApplied(assetA));

            // Session B starts OnInit BEFORE the main-thread view callback fires:
            // PrepareForSession must undo Session A first so Session B stages & commits cleanly.
            Assert.True(ledger.PrepareForSession(200L));
            Assert.Equal(0, value);
            Assert.Equal(1, undoCallsA);
            Assert.False(ledger.HasApplied(assetB));

            ledger.CommitBatch(
                new List<(Action, Action)> { (() => value = 2, () => { undoCallsB++; value = 0; }) },
                new List<IntPtr> { assetB },
                ownerSessionId: 200L);
            Assert.Equal(2, value);
            Assert.Equal(200L, ledger.OwnerSessionId);

            // Late main-thread replacement callback arrives observing ptrA -> ptrB:
            // Must NOT undo Session B's already-applied edits.
            Assert.True(ledger.UndoIfNotOwnedBy(200L));
            Assert.Equal(2, value);
            Assert.Equal(0, undoCallsB);
            Assert.Equal(200L, ledger.OwnerSessionId);

            // Menu exit (UndoAll) cleanly reverts Session B.
            Assert.True(ledger.UndoAll());
            Assert.Equal(0, value);
            Assert.Equal(1, undoCallsB);
            Assert.Equal(0L, ledger.OwnerSessionId);
        }

        [Fact]
        public void FailedLiveUndoRetainsEditBlocksNewTransactionsAndRecoversOnRetry()
        {
            var ledger = new ContentLedger();
            var asset = new IntPtr(0x2001);
            bool failUndo = true;
            int fieldA = 0, fieldB = 0;
            var errors = new List<Type>();

            ledger.CommitBatch(
                new List<(Action, Action)>
                {
                    (() => fieldA = 10, () => fieldA = 0),
                    (() => fieldB = 20, () =>
                    {
                        if (failUndo) throw new InvalidOperationException("transient live undo failure");
                        fieldB = 0;
                    })
                },
                new List<IntPtr> { asset },
                ownerSessionId: 100L);

            // First teardown fails on fieldB (live error, not disposed) but still restores fieldA.
            Assert.False(ledger.UndoAll((_, ex) => errors.Add(ex.GetType())));
            Assert.Equal(0, fieldA);
            Assert.Equal(20, fieldB);
            Assert.True(ledger.IsDirty);
            Assert.Equal(1, ledger.PendingUndoCount);
            Assert.Single(errors, typeof(InvalidOperationException));

            // Starting a new session while dirty retries undo; still failing blocks commit.
            Assert.False(ledger.PrepareForSession(200L));
            Assert.Throws<InvalidOperationException>(() =>
                ledger.CommitBatch(new List<(Action, Action)>(), new List<IntPtr>(), 200L));

            // Once the transient condition clears, PrepareForSession completes the retained undo cleanly.
            failUndo = false;
            Assert.True(ledger.PrepareForSession(200L));
            Assert.Equal(0, fieldB);
            Assert.False(ledger.IsDirty);
            Assert.Equal(0, ledger.PendingUndoCount);
            Assert.False(ledger.HasApplied(asset));
        }

        [Fact]
        public void FailedPartialCommitRollbackRetainsLiveUndoEntriesAndBlocksSubsequentCommit()
        {
            var ledger = new ContentLedger();
            bool failRollback = true;
            int state = 0;

            var edits = new List<(Action, Action)>
            {
                (() => state = 1, () =>
                {
                    if (failRollback) throw new InvalidOperationException("rollback failed");
                    state = 0;
                }),
                (() => throw new InvalidOperationException("apply failed"), () => { })
            };

            Assert.Throws<AggregateException>(() =>
                ledger.CommitBatch(edits, new List<IntPtr> { new IntPtr(0x3001) }, ownerSessionId: 300L));
            Assert.Equal(1, state);
            Assert.True(ledger.IsDirty);
            Assert.Equal(1, ledger.PendingUndoCount);
            Assert.Throws<InvalidOperationException>(() =>
                ledger.CommitBatch(new List<(Action, Action)>(), new List<IntPtr>(), 300L));

            failRollback = false;
            Assert.True(ledger.UndoAll());
            Assert.Equal(0, state);
            Assert.False(ledger.IsDirty);
            Assert.Equal(0, ledger.PendingUndoCount);
        }

        private static decimal Apply(StatAdjustment change, decimal value, decimal percentage = 0m) =>
            (value + change.BaseRaw / 65536m) * (Multiplier(change.PercentageRaw) + percentage) *
            Multiplier(change.CompoundRaw);

        private static decimal RoundToFp(decimal value) => Math.Round(value * 65536m) / 65536m;

        private static decimal Multiplier(long delta) => 1m + delta / 65536m;
    }
}
