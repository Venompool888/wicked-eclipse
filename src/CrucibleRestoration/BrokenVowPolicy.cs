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
        internal const int BodyPercentOfKnight = 80;
        // Round once to nearest Q16.16. CompoundingPercentage takes the delta from 1.
        private const long BodyCompoundRaw = (OneRaw * BodyPercentOfKnight + 50) / 100 - OneRaw;
        // enemyAffixEchoKnight vs enemyAffixExecutioner: health +1000% vs +300%,
        // damage and buildup threshold +200% vs 0%, poise defense +1 vs 0.
        internal static readonly StatAdjustment BodyHealth = new(PercentageRaw: 7 * OneRaw, CompoundRaw: BodyCompoundRaw);
        internal static readonly StatAdjustment BodyDamage = new(PercentageRaw: 2 * OneRaw, CompoundRaw: BodyCompoundRaw);
        internal static readonly StatAdjustment BodyBuildup = new(PercentageRaw: 2 * OneRaw, CompoundRaw: BodyCompoundRaw);
        internal static readonly StatAdjustment BodyPoiseDefense = new(BaseRaw: OneRaw, CompoundRaw: BodyCompoundRaw);
        // enemyAffixPoiseDamage3Medium (3.25) vs enemyAffixPoiseDamage2Light (2.25).
        internal static readonly StatAdjustment BodyPoiseDamage = new(BaseRaw: OneRaw, CompoundRaw: BodyCompoundRaw);
        internal static readonly StatAdjustment BodyResistance = new(CompoundRaw: BodyCompoundRaw);
        // Only the Executioner carries enemyAffixFactionRisen (-25% infection resistance).
        internal static readonly StatAdjustment BodyInfection = new(PercentageRaw: OneRaw / 4, CompoundRaw: BodyCompoundRaw);
        // Scale the knight's 30% hard-mode reduction, leaving 76% stagger taken.
        private const long HardStaggerReductionRaw = (OneRaw * 30 * BodyPercentOfKnight + 5_000) / 10_000;
        internal static StatAdjustment BodyStaggerTaken(bool hard) =>
            hard ? new(PercentageRaw: -HardStaggerReductionRaw) : default;

        // The detached Bulwark retains its independent tuning (2x native health -> 3x).
        internal const long ShieldHealthDeltaRaw = 32768L;
        internal const long ShieldDamageDeltaRaw = 6554L;
        internal const long ShieldBuildupDeltaRaw = 32768L;
        internal const long ShieldPoiseDefenseBonusRaw = 32768L;
        internal const long ShieldPoiseDamageBonusRaw = 32768L;

        internal enum EncounterCombatantRole { None = 0, Executioner = 1, BulwarkShield = 2, Caretaker = 3, Tusk = 4 }

        internal static bool CanPatchContentAssets(bool bossRushEnabled, bool hasUserAndGame, bool isInstancedRealm,
            bool isMatchmaking, bool isOffline, bool allowMultiplayer) =>
            bossRushEnabled && hasUserAndGame && !isInstancedRealm && !isMatchmaking && (isOffline || allowMultiplayer);

        internal static bool ShouldUndoOnSessionReplacement(long ownerGameId, long activeGameId) =>
            ownerGameId != 0 && activeGameId != 0 && ownerGameId != activeGameId;

        internal static bool DefaultIsAssetGone(Exception error) => error is ObjectDisposedException;

        internal static void Commit(
            List<(Action Apply, Action Undo)> edits,
            List<(Action Apply, Action Undo)> failedRollbackEdits = null,
            Func<Exception, bool> isAssetGone = null)
        {
            isAssetGone ??= DefaultIsAssetGone;
            int i = 0;
            try
            {
                for (; i < edits.Count; i++) edits[i].Apply();
            }
            catch (Exception applyError)
            {
                List<Exception> errors = null;
                int startCount = failedRollbackEdits?.Count ?? 0;
                // Undo the failing edit as well: a setter can throw after writing.
                // Retain any failed undo on a still-live object so teardown can retry.
                for (; i >= 0; i--)
                {
                    try { edits[i].Undo(); }
                    catch (Exception undoError)
                    {
                        (errors ??= new List<Exception> { applyError }).Add(undoError);
                        if (failedRollbackEdits != null && !isAssetGone(undoError))
                            failedRollbackEdits.Add(edits[i]);
                    }
                }
                if (failedRollbackEdits != null && failedRollbackEdits.Count - startCount > 1)
                    failedRollbackEdits.Reverse(startCount, failedRollbackEdits.Count - startCount);
                if (errors != null) throw new AggregateException(errors);
                throw;
            }
        }

        internal static int UndoCommitted(
            List<(Action Apply, Action Undo)> edits,
            Action<int, Exception> onError = null,
            Func<Exception, bool> isAssetGone = null)
        {
            isAssetGone ??= DefaultIsAssetGone;
            // A native object may already be gone at teardown. Still restore every surviving asset,
            // and retain failed undos on still-live objects in apply order for retry.
            List<(Action Apply, Action Undo)> remaining = null;
            for (int i = edits.Count - 1; i >= 0; i--)
            {
                try { edits[i].Undo(); }
                catch (Exception ex)
                {
                    onError?.Invoke(i, ex);
                    if (!isAssetGone(ex))
                        (remaining ??= new List<(Action Apply, Action Undo)>()).Add(edits[i]);
                }
            }
            edits.Clear();
            if (remaining != null)
            {
                remaining.Reverse();
                edits.AddRange(remaining);
                return edits.Count;
            }
            return 0;
        }

        // Session-owned reversible edit ledger shared by Broken Vow and Boss Rush donors.
        // Refuses new commits while unresolved live mutations remain from a failed undo/rollback.
        internal sealed class ContentLedger
        {
            private readonly HashSet<IntPtr> _applied = new();
            private readonly List<(Action Apply, Action Undo)> _edits = new();
            private long _ownerSessionId;
            private bool _dirty;

            internal long OwnerSessionId => _ownerSessionId;
            internal bool IsDirty => _dirty;
            internal int PendingUndoCount => _edits.Count;

            internal bool HasApplied(IntPtr pointer) => _applied.Contains(pointer);

            internal bool UndoAll(
                Action<int, Exception> onError = null,
                Func<Exception, bool> isAssetGone = null)
            {
                int remaining = UndoCommitted(_edits, onError, isAssetGone);
                if (remaining > 0)
                {
                    _dirty = true;
                    return false;
                }
                _applied.Clear();
                _ownerSessionId = 0;
                _dirty = false;
                return true;
            }

            internal bool UndoIfNotOwnedBy(
                long activeGameId,
                Action<int, Exception> onError = null,
                Func<Exception, bool> isAssetGone = null)
            {
                if (!_dirty && !ShouldUndoOnSessionReplacement(_ownerSessionId, activeGameId))
                    return true;
                return UndoAll(onError, isAssetGone);
            }

            internal bool PrepareForSession(
                long activeGameId,
                Action<int, Exception> onError = null,
                Func<Exception, bool> isAssetGone = null)
            {
                if (_dirty || ShouldUndoOnSessionReplacement(_ownerSessionId, activeGameId))
                    return UndoAll(onError, isAssetGone);
                return true;
            }

            internal void CommitBatch(
                List<(Action Apply, Action Undo)> edits,
                List<IntPtr> staged,
                long ownerSessionId,
                Func<Exception, bool> isAssetGone = null)
            {
                if (_dirty)
                    throw new InvalidOperationException("Unresolved live content mutations remain from a failed rollback.");
                var failedRollback = new List<(Action Apply, Action Undo)>();
                try
                {
                    Commit(edits, failedRollback, isAssetGone);
                }
                catch
                {
                    if (failedRollback.Count > 0)
                    {
                        _edits.AddRange(failedRollback);
                        _dirty = true;
                    }
                    throw;
                }
                _edits.AddRange(edits);
                for (int i = 0; i < staged.Count; i++) _applied.Add(staged[i]);
                _ownerSessionId = ownerSessionId;
            }

            internal void ConfirmOwnerSession(long ownerSessionId)
            {
                if (_dirty)
                    throw new InvalidOperationException("Cannot confirm session ownership while live mutations remain dirty.");
                _ownerSessionId = ownerSessionId;
            }
        }

        internal static int PackShieldState(int state) => (state & 0xFF) << 24;

        internal static bool IsPhase2TauntOncePerFight(long cooldownRaw, long weightRaw) =>
            cooldownRaw >= Phase2TauntCooldownRaw && weightRaw >= Phase2TauntWeightRaw;

        internal static EncounterCombatantRole ResolveCombatantRole(bool isBossRush, long entityDataGuid, long npcDataGuid, long instanceGuid)
        {
            if (!isBossRush) return EncounterCombatantRole.None;
            if (entityDataGuid == EntityDataGuid || instanceGuid == InstanceGuid || npcDataGuid == NpcGuid)
                return EncounterCombatantRole.Executioner;
            if (entityDataGuid == ShieldEntityDataGuid || npcDataGuid == ShieldNpcGuid)
                return EncounterCombatantRole.BulwarkShield;
            // Scope Floor 5 Caretaker & Tusk strictly by both EntityData and Donor B instance ID
            // so overworld Marin Woods Caretaker/Tusk are never matched.
            if (entityDataGuid == BossRushDonorPolicy.CaretakerEntityDataGuid &&
                instanceGuid == BossRushDonorPolicy.CaretakerInstanceId)
                return EncounterCombatantRole.Caretaker;
            if (entityDataGuid == BossRushDonorPolicy.TuskEntityDataGuid &&
                instanceGuid == BossRushDonorPolicy.TuskInstanceId)
                return EncounterCombatantRole.Tusk;
            return EncounterCombatantRole.None;
        }

        internal static bool IsBrokenVowCombatant(EncounterCombatantRole role) =>
            role is EncounterCombatantRole.Executioner or EncounterCombatantRole.BulwarkShield;

        internal static bool ShouldTreatAsBoss(bool isBossRush, EncounterCombatantRole role) =>
            isBossRush && IsBrokenVowCombatant(role);

        internal static bool ShouldSuppressOverheadHealthBar(bool isBossRush, EncounterCombatantRole role, bool replacementBarShown) =>
            ShouldTreatAsBoss(isBossRush, role) && replacementBarShown;

        // ExecutionerData has IsBoss = true, so native NpcEntityData.ShouldShowHealthBar returns false.
        // Restore the overhead bar strictly for a live Executioner when no replacement HUD bar is shown.
        internal static bool ResolveOverheadHealthBar(bool isBossRush, EncounterCombatantRole role,
            bool nativeResult, bool replacementBarShown, bool watchingCinematic, bool entityAlive)
        {
            if (!isBossRush || !ShouldTreatAsBoss(true, role)) return nativeResult;
            if (ShouldSuppressOverheadHealthBar(true, role, replacementBarShown)) return false;
            if (role == EncounterCombatantRole.Executioner)
                return !watchingCinematic && entityAlive;
            return nativeResult;
        }
    }
}
