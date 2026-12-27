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

            UndoCommitted(committed);
            Assert.Empty(committed);
            UndoCommitted(committed);
            Assert.Equal(new[] { 1, 2, 3, -3, -2, -1 }, trace);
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
        public void BodyMatchesDismountedKnightPlusOneQuarterWithNativePartyScaling(
            int players, long damageBonus, long buildupBonus)
        {
            // Shared enemyAffixBoss plus each NPC's own additive affix, before native rounding.
            decimal health = 1100m * (1m + (players - 1) * .25m);
            decimal damage = 60m * Multiplier(damageBonus);
            decimal buildup = Multiplier(buildupBonus);
            decimal bossDamage = 26214m / 65536m;
            Assert.Equal(14m * health * 1.25m, Apply(BodyHealth, health, 3m + 3m));
            Assert.Equal((1m + bossDamage + 2m) * damage * 1.25m, Apply(BodyDamage, damage, bossDamage));
            Assert.Equal(5m * buildup * 1.25m, Apply(BodyBuildup, buildup, 2m));
        }

        [Fact]
        public void BodyMatchesMediumPoiseAttackAndScalesDefenseIncludingHardMode()
        {
            Assert.Equal(3.25m * 1.25m, Apply(BodyPoiseDamage, 2.25m));
            Assert.Equal(5m * 1.25m, Apply(BodyPoiseDefense, 4m));
            decimal hardBonus = 39322m / 65536m;
            Assert.Equal((5m + hardBonus) * 1.25m, Apply(BodyPoiseDefense, 4m + hardBonus));
            Assert.Equal(default(StatAdjustment), BodyStaggerTaken(hard: false));
            Assert.Equal(1m - .30m * 1.25m, Apply(BodyStaggerTaken(hard: true), 1m));
        }

        [Fact]
        public void BodyScalesSharedResistancesAndCancelsOnlyTheRisenInfectionPenalty()
        {
            Assert.Equal(645m * 1.25m, Apply(BodyResistance, 645m)); // Armor at level 34
            Assert.Equal(.5m * 1.25m, Apply(BodyResistance, .5m)); // Boss kickback resistance
            Assert.Equal(.4m * 1.25m, Apply(BodyResistance, .4m)); // Block resistance
            Assert.Equal(1.25m, Apply(BodyInfection, 1m, -.25m));
            Assert.Equal(1.1m * 1.25m, Apply(BodyInfection, 1m, .1m - .25m));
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
        [InlineData(true, 1937790481213108903L, -214597907, true)]
        [InlineData(false, 1937790481213108903L, -214597907, false)]
        [InlineData(true, 1937790481213108903L, 1880105297, false)] // Horde shares the NPC.
        [InlineData(true, 1937790481213108903L, 0, false)]
        [InlineData(true, 895887519152665893L, -195804871, false)] // Original Warrick.
        [InlineData(true, 895887519152665893L, -214597907, false)]
        public void OnlyTheRushHuskGetsBossIdentityAndLosesTheOverheadBar(bool rush, long entity, int instance,
            bool expected)
        {
            var role = ResolveCombatantRole(rush, entity, 0, instance);
            Assert.Equal(expected ? Role.WallowingHusk : Role.None, role);
            Assert.Equal(role, ResolveCombatantRole(rush, entity, 3633585013080655457L, instance));
            Assert.Equal(expected, ShouldTreatAsBoss(rush, role));
            Assert.Equal(expected, ShouldSuppressOverheadHealthBar(rush, role, replacementBarShown: false));
            Assert.Equal(expected, ShouldSuppressOverheadHealthBar(rush, role, replacementBarShown: true));
            Assert.False(IsBrokenVowCombatant(role));
            Assert.False(ShouldPromoteMinionAsBossProxy(rush, role));
            Assert.False(ShouldSuppressExecutionerDeathKill(rush, role));
        }

        [Theory]
        [InlineData(true, (int)Role.Executioner, true, false, true)]
        [InlineData(true, (int)Role.BulwarkShield, false, true, true)]
        [InlineData(true, (int)Role.None, false, false, false)]
        [InlineData(false, (int)Role.Executioner, false, false, false)]
        [InlineData(false, (int)Role.BulwarkShield, false, false, false)]
        public void DeathSuppressionAndMinionProxyAreScopedToDifferentRoles(bool rush, int role, bool suppressKill, bool promote, bool boss)
        {
            Assert.Equal(suppressKill, ShouldSuppressExecutionerDeathKill(rush, (Role)role));
            Assert.Equal(promote, ShouldPromoteMinionAsBossProxy(rush, (Role)role));
            Assert.Equal(boss, ShouldTreatAsBoss(rush, (Role)role));
            Assert.Equal(boss, rush && IsBrokenVowCombatant((Role)role));
            Assert.Equal(boss, ShouldSuppressOverheadHealthBar(rush, (Role)role, replacementBarShown: true));
            Assert.False(ShouldSuppressOverheadHealthBar(rush, (Role)role, replacementBarShown: false));
        }

        [Theory]
        [InlineData(true, 7, BossRushPolicy.BossChunk, true, true)]
        [InlineData(true, 7, BossRushPolicy.BossChunk, false, false)]
        [InlineData(true, 6, BossRushPolicy.BossChunk, true, false)]
        [InlineData(true, 8, BossRushPolicy.BossChunk, true, false)]
        [InlineData(true, -1, BossRushPolicy.BossChunk, true, false)]
        [InlineData(true, 7, 0L, true, false)]
        [InlineData(false, 7, BossRushPolicy.BossChunk, true, false)]
        public void OnlyAnAliveRoomSevenShieldHoldsBossRushClear(bool rush, int room, long chunk, bool alive, bool hold) =>
            Assert.Equal(hold, ShouldHoldRoomClearForShield(rush, room, chunk, alive));

        private static decimal Apply(StatAdjustment change, decimal value, decimal percentage = 0m) =>
            (value + change.BaseRaw / 65536m) * (Multiplier(change.PercentageRaw) + percentage) *
            Multiplier(change.CompoundRaw);

        private static decimal Multiplier(long delta) => 1m + delta / 65536m;
    }
}
