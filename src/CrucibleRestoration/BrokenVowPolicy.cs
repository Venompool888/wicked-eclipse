using System;
using System.Collections.Generic;

namespace CrucibleRestoration
{
    internal static class BrokenVowPolicy
    {
        internal const long NpcGuid = 1859337488004007071L;
        internal const long EntityDataGuid = 1036483250223418352L;
        internal const long ControllerGuid = 663199988055217072L;
        internal const long ShieldNpcGuid = 4466022260611706444L;
        internal const long ShieldEntityDataGuid = 4019970076171318397L;
        internal const long ShieldControllerGuid = 2951324610637866988L;
        internal const long InstanceGuid = -1736484318L;
        internal const long DirectorStrategyGuid = 3763531183571783452L;
        internal const long WarrickDirectorStrategyGuid = 1379353382702939381L;
        internal const long BossRushExecutionerDirectorStrategyGuid = 3131818742681019273L;
        internal const int DirectorZoneGuid = 1129824205;

        internal const long LongRunAttackGuid = 4563117661485742593L;
        internal const long DelayedAttackGuid = 2294345007310591006L;
        internal const long DelayedAttackFollowUpGuid = 2666073185661359839L;
        internal const long SpinAttackForwardGuid = 2702866998025171281L;
        internal const long Phase2TauntGuid = 4087200344671401577L;
        internal const long TeleportCloseGuid = 4597338954147180425L;
        internal const long ShieldAttachGuid = 1414437477950141257L;
        internal const long RetimedShieldAttackGuid = 3829517081734753781L;
        internal const long RetimedShieldAttackBFastGuid = 2859738156547399843L;
        internal const long RetimedSwordComboAttackGuid = 1458274227079559522L;
        internal const long TwoHandSwordComboGuid = 1851217976357050247L;
        internal const long SpinAttackNoTpGuid = 809219689607498770L;
        internal const long ShieldLeftAttackGuid = 615924519758048874L;
        internal const long ShieldRightAttackGuid = 4178070837463008124L;

        internal const int CondAngle = 100;
        internal const int CondDistance = 200;
        internal const int CondHealthFrac = 400;
        internal const int CondTargetPlayerIsHealing = 710;
        internal const int CondExecutionerShieldState = 920;
        internal const int ShieldStateAttached = 0;
        internal const int ShieldStateDetached = 1;
        internal const int ShieldStateDetachedAlive = 2;
        internal const int ShieldStateDetachedDead = 3;

        internal const long Phase2HealthThresholdRaw = 39321L;
        internal const long HealingPunishWeightRaw = 262144L;
        internal const long Phase2TauntCooldownRaw = 65470464L;
        internal const long Phase2TauntWeightRaw = 655360L;
        internal const int RangedRetaliationMinHits = 5;
        internal const long RangedRetaliationMaxDistRaw = 983040L;
        internal const int CooldownFlagRangedRetaliation = 4;

        // QDB: EchoKnightBossAiCoordinatorData.KnightNpcData -> npcEchoKnightBoss (on foot).
        // Both get enemyAffixBoss. Match only the differences in the native base/percentage
        // layers, then compound once. No previous-room state is needed on re-entry or rollback.
        internal readonly record struct StatAdjustment(long BaseRaw = 0, long PercentageRaw = 0, long CompoundRaw = 0);

        private const long OneRaw = 1L << 16;
        private const long QuarterRaw = OneRaw / 4;
        // enemyAffixEchoKnight vs enemyAffixExecutioner: health +1000% vs +300%,
        // damage and buildup threshold +200% vs 0%, poise defense +1 vs 0.
        internal static readonly StatAdjustment BodyHealth = new(PercentageRaw: 7 * OneRaw, CompoundRaw: QuarterRaw);
        internal static readonly StatAdjustment BodyDamage = new(PercentageRaw: 2 * OneRaw, CompoundRaw: QuarterRaw);
        internal static readonly StatAdjustment BodyBuildup = new(PercentageRaw: 2 * OneRaw, CompoundRaw: QuarterRaw);
        internal static readonly StatAdjustment BodyPoiseDefense = new(BaseRaw: OneRaw, CompoundRaw: QuarterRaw);
        // enemyAffixPoiseDamage3Medium (3.25) vs enemyAffixPoiseDamage2Light (2.25).
        internal static readonly StatAdjustment BodyPoiseDamage = new(BaseRaw: OneRaw, CompoundRaw: QuarterRaw);
        internal static readonly StatAdjustment BodyResistance = new(CompoundRaw: QuarterRaw);
        // Only the Executioner carries enemyAffixFactionRisen (-25% infection resistance).
        internal static readonly StatAdjustment BodyInfection = new(PercentageRaw: QuarterRaw, CompoundRaw: QuarterRaw);
        // enemyAffixEchoKnightHardMode reduces incoming stagger by 30%. Scale the reduction.
        internal static StatAdjustment BodyStaggerTaken(bool hard) =>
            hard ? new(PercentageRaw: -3 * OneRaw / 8) : default;

        // The detached Bulwark retains its independent tuning (2x native health -> 3x).
        internal const long ShieldHealthDeltaRaw = 32768L;
        internal const long ShieldDamageDeltaRaw = 6554L;
        internal const long ShieldBuildupDeltaRaw = 32768L;
        internal const long ShieldPoiseDefenseBonusRaw = 32768L;
        internal const long ShieldPoiseDamageBonusRaw = 32768L;

        internal enum EncounterCombatantRole { None = 0, Executioner = 1, BulwarkShield = 2, WallowingHusk = 3 }

        internal static bool CanPatchContentAssets(bool bossRushEnabled, bool hasUserAndGame, bool isInstancedRealm,
            bool isMatchmaking, bool isOffline, bool allowMultiplayer) =>
            bossRushEnabled && hasUserAndGame && !isInstancedRealm && !isMatchmaking && (isOffline || allowMultiplayer);

        internal static void Commit(List<(Action Apply, Action Undo)> edits)
        {
            int i = 0;
            try
            {
                for (; i < edits.Count; i++) edits[i].Apply();
            }
            catch (Exception applyError)
            {
                List<Exception> errors = null;
                // Undo the failing edit as well: a setter can throw after writing.
                for (; i >= 0; i--)
                {
                    try { edits[i].Undo(); }
                    catch (Exception undoError)
                    {
                        (errors ??= new List<Exception> { applyError }).Add(undoError);
                    }
                }
                if (errors != null) throw new AggregateException(errors);
                throw;
            }
        }

        internal static void UndoCommitted(List<(Action Apply, Action Undo)> edits)
        {
            // A native object may already be gone at teardown. Still restore every surviving asset.
            for (int i = edits.Count - 1; i >= 0; i--)
            {
                try { edits[i].Undo(); }
                catch { }
            }
            edits.Clear();
        }

        internal static int PackShieldState(int state) => (state & 0xFF) << 24;

        internal static bool IsPhase2TauntOncePerFight(long cooldownRaw, long weightRaw) =>
            cooldownRaw >= Phase2TauntCooldownRaw && weightRaw >= Phase2TauntWeightRaw;

        internal static EncounterCombatantRole ResolveCombatantRole(bool isBossRush, long entityDataGuid, long npcDataGuid, long instanceGuid)
        {
            if (!isBossRush) return EncounterCombatantRole.None;
            // The same mutant soldier is used outside this fight, including in Horde.
            if (entityDataGuid == BossRushPolicy.HuskEntityDataGuid)
                return instanceGuid == BossRushPolicy.BossInstance(BossRushHudPolicy.HuskRoom)
                    ? EncounterCombatantRole.WallowingHusk : EncounterCombatantRole.None;
            if (entityDataGuid == EntityDataGuid || instanceGuid == InstanceGuid || npcDataGuid == NpcGuid)
                return EncounterCombatantRole.Executioner;
            if (entityDataGuid == ShieldEntityDataGuid || npcDataGuid == ShieldNpcGuid)
                return EncounterCombatantRole.BulwarkShield;
            return EncounterCombatantRole.None;
        }

        internal static bool ShouldSuppressExecutionerDeathKill(bool isBossRush, EncounterCombatantRole role) =>
            isBossRush && role == EncounterCombatantRole.Executioner;

        internal static bool ShouldPromoteMinionAsBossProxy(bool isBossRush, EncounterCombatantRole role) =>
            isBossRush && role == EncounterCombatantRole.BulwarkShield;

        internal static bool ShouldHoldRoomClearForShield(bool isBossRush, int room, long chunkGuid, bool shieldAlive) =>
            isBossRush && room == BossRushHudPolicy.Room && chunkGuid == BossRushPolicy.BossChunk && shieldAlive;

        internal static bool IsBrokenVowCombatant(EncounterCombatantRole role) =>
            role is EncounterCombatantRole.Executioner or EncounterCombatantRole.BulwarkShield;

        internal static bool ShouldTreatAsBoss(bool isBossRush, EncounterCombatantRole role) =>
            isBossRush && (role == EncounterCombatantRole.WallowingHusk || IsBrokenVowCombatant(role));

        internal static bool ShouldSuppressOverheadHealthBar(bool isBossRush, EncounterCombatantRole role, bool replacementBarShown) =>
            ShouldTreatAsBoss(isBossRush, role) && (role == EncounterCombatantRole.WallowingHusk || replacementBarShown);
    }
}
