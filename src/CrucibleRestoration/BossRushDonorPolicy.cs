using System;

namespace CrucibleRestoration
{
    internal readonly record struct DonorEncounterSpec(
        int Floor,
        string Label,
        long NuggetGuid,
        long StorageGuid,
        long StrategyGuid,
        int ZoneGuid,
        int PrimaryInstanceId,
        long PrimaryNpcGuid,
        long PrimaryEntityDataGuid,
        int BattleType,
        long CoordinatorGuid,
        int SecondaryInstanceId = 0,
        long SecondaryNpcGuid = 0,
        long SecondaryEntityDataGuid = 0)
    {
        internal bool HasSecondary => SecondaryInstanceId != 0;
    }

    // One publication covers the three encounters staged in a single transaction.
    internal sealed class BossRushContentState
    {
        private readonly long _owner;
        private readonly string _reason;

        private BossRushContentState(long owner, string reason) => (_owner, _reason) = (owner, reason);
        internal static BossRushContentState Blocked(string reason) => new(0, reason);

        internal static BossRushContentState Publish(long owner, bool vow, bool huntress, bool pair) =>
            BossRushDonorPolicy.AreBossRushContentAssetsReady(vow, huntress, pair)
                ? new(owner, null)
                : Blocked($"incomplete(bv={vow},a={huntress},b={pair})");

        internal string Refusal(long session) =>
            _reason ?? (session != 0 && _owner == session ? null : "session-mismatch");

        // Even a reused native pointer must revalidate the replacement assets.
        internal bool StillCurrent(BossRushContentState current) =>
            _owner != 0 && _reason == null && ReferenceEquals(this, current);
    }

    internal static class BossRushDonorPolicy
    {
        // Shared empty loot source already authored in OpenBeta QDB (careTakerBoarEmptyLootSourceData).
        // Never mutate this asset; only reference it from Boss Rush donor NpcInstanceData overrides.
        internal const long EmptyLootSourceGuid = 2042228797887191147L;

        // Floor 4: Lost Huntress (Plague Bear, Story template) on Donor A (vacated BossC bloatedWarrickBossFight).
        internal const long DonorANuggetGuid = 4168046500656966451L;
        internal const long DonorAStorageGuid = 3694620555907298265L;
        internal const long DonorAStrategyGuid = 220368044461660881L;
        internal const int DonorAZoneGuid = -1626030785;
        internal const int DonorAInstanceId = -214597907;
        internal const long LostHuntressNpcGuid = 4609827246441455822L;
        internal const long LostHuntressEntityDataGuid = 2232906608837135418L;
        internal const int LostHuntressBattleType = 60; // BossBattleType.PlaguedBear
        internal const long LostHuntressCoordinatorGuid = 1521185991065581067L;
        internal const string LostHuntressDebugName = "npcPlagueBearBoss";

        // Floor 5: Caretaker + Tusk (Story templates) on Donor B (vacated BossC darakBossFight).
        internal const long DonorBNuggetGuid = 1895530167724632230L;
        internal const long DonorBStorageGuid = 595790211067479912L;
        internal const long DonorBStrategyGuid = 584547528318145847L;
        internal const int DonorBZoneGuid = -874381071;
        internal const int CaretakerInstanceId = 92273670;
        // Deterministic, globally collision-checked PureId (0x5455534B = ASCII "TUSK") for Floor 5 Tusk.
        internal const int TuskInstanceId = 1414878027;
        internal const long CaretakerNpcGuid = 3838432668754408337L;
        internal const long CaretakerEntityDataGuid = 119919807426001402L;
        internal const long TuskNpcGuid = 862371538472989869L;
        internal const long TuskEntityDataGuid = 2469098057792173322L;
        internal const int CaretakerBattleType = 70; // BossBattleType.Caretaker
        internal const long CaretakerCoordinatorGuid = 122066081800613925L;
        internal const string CaretakerDebugName = "npcCareTakerBoss";
        internal const string TuskDebugName = "npcBoarMutatedBoss";

        // Donor B authored Caretaker spawn in BossC (Q16.16): (-3617.03m, 55.33m, -1520.07m), yaw ~165 deg.
        internal const long CaretakerSpawnXRaw = -237045392L;
        internal const long CaretakerSpawnYRaw = 3626107L;
        internal const long CaretakerSpawnZRaw = -99619320L;
        internal const long CaretakerSpawnRotationRaw = 188730L;

        // Lateral 4.00m offset perpendicular to Donor B's boss-to-gate facing (yaw ~165 deg):
        // (+3.864m, 0, +1.036m) in Q16.16 -> 4.000m separation, >20m inside BossC EmbeddedShape and Arena.
        internal const long TuskLateralOffsetXRaw = 253231L;
        internal const long TuskLateralOffsetYRaw = 0L;
        internal const long TuskLateralOffsetZRaw = 67895L;

        // Floor 5 HP-only scaling (CompoundingPercentage on MaxHealth; Damage 1.00x, Poise unchanged):
        // Caretaker 2.75x (+1.75 in Q16.16 = 114688), Tusk 2.25x (+1.25 in Q16.16 = 81920).
        internal const long CaretakerMaxHealthCompoundRaw = 114688L;
        internal const long TuskMaxHealthCompoundRaw = 81920L;

        internal static readonly DonorEncounterSpec DonorA = new(
            Floor: 4,
            Label: "LostHuntress",
            NuggetGuid: DonorANuggetGuid,
            StorageGuid: DonorAStorageGuid,
            StrategyGuid: DonorAStrategyGuid,
            ZoneGuid: DonorAZoneGuid,
            PrimaryInstanceId: DonorAInstanceId,
            PrimaryNpcGuid: LostHuntressNpcGuid,
            PrimaryEntityDataGuid: LostHuntressEntityDataGuid,
            BattleType: LostHuntressBattleType,
            CoordinatorGuid: LostHuntressCoordinatorGuid);

        internal static readonly DonorEncounterSpec DonorB = new(
            Floor: 5,
            Label: "CaretakerAndTusk",
            NuggetGuid: DonorBNuggetGuid,
            StorageGuid: DonorBStorageGuid,
            StrategyGuid: DonorBStrategyGuid,
            ZoneGuid: DonorBZoneGuid,
            PrimaryInstanceId: CaretakerInstanceId,
            PrimaryNpcGuid: CaretakerNpcGuid,
            PrimaryEntityDataGuid: CaretakerEntityDataGuid,
            BattleType: CaretakerBattleType,
            CoordinatorGuid: CaretakerCoordinatorGuid,
            SecondaryInstanceId: TuskInstanceId,
            SecondaryNpcGuid: TuskNpcGuid,
            SecondaryEntityDataGuid: TuskEntityDataGuid);

        internal static (long X, long Y, long Z) ComputeTuskSpawnPosition(long baseXRaw, long baseYRaw, long baseZRaw) =>
            (checked(baseXRaw + TuskLateralOffsetXRaw),
             checked(baseYRaw + TuskLateralOffsetYRaw),
             checked(baseZRaw + TuskLateralOffsetZRaw));

        internal static bool IsValidArenaSpawn(long xRaw, long yRaw, long zRaw) =>
            BossRushFallPolicy.InArena(xRaw, yRaw, zRaw);

        internal static bool AreBossRushContentAssetsReady(bool brokenVowReady, bool donorAReady, bool donorBReady) =>
            brokenVowReady && donorAReady && donorBReady;

        internal static bool TryGetFloor5HealthCompoundRaw(
            bool isBossRush,
            BrokenVowPolicy.EncounterCombatantRole role,
            out long compoundRaw)
        {
            if (isBossRush)
            {
                if (role == BrokenVowPolicy.EncounterCombatantRole.Caretaker)
                {
                    compoundRaw = CaretakerMaxHealthCompoundRaw;
                    return true;
                }
                if (role == BrokenVowPolicy.EncounterCombatantRole.Tusk)
                {
                    compoundRaw = TuskMaxHealthCompoundRaw;
                    return true;
                }
            }
            compoundRaw = 0L;
            return false;
        }
    }
}
