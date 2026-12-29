using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using static CrucibleRestoration.BossRushDonorPolicy;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        private static void StageDonorEncounters(
            List<(Action Apply, Action Undo)> edits,
            Func<AssetObject, bool> stage,
            IResourceManager resources,
            IAssetSerializer serializer,
            out GenericStorageData donorAStorage,
            out BossBattleDirectorStrategyData donorAStrategy,
            out GenericStorageData donorBStorage,
            out BossBattleDirectorStrategyData donorBStrategy)
        {
            T Asset<T>(long guid, string label) where T : AssetObject =>
                resources.GetAsset(new AssetGuid { Value = guid })?.TryCast<T>()
                ?? throw new InvalidOperationException($"Missing Boss Rush donor asset {label} ({guid}).");

            // Read-only existence verification for immutable Story / Loot assets. Never mutate these.
            Asset<NpcData>(LostHuntressNpcGuid, "LostHuntressNpc");
            Asset<AiCoordinatorData>(LostHuntressCoordinatorGuid, "LostHuntressCoordinator");
            Asset<NpcData>(CaretakerNpcGuid, "CaretakerNpc");
            Asset<NpcData>(TuskNpcGuid, "TuskNpc");
            Asset<AiCoordinatorData>(CaretakerCoordinatorGuid, "CaretakerCoordinator");
            Asset<LootSourceData>(EmptyLootSourceGuid, "EmptyLootSource");

            donorAStorage = Asset<GenericStorageData>(DonorAStorageGuid, "DonorAStorage");
            donorAStrategy = Asset<BossBattleDirectorStrategyData>(DonorAStrategyGuid, "DonorAStrategy");
            donorBStorage = Asset<GenericStorageData>(DonorBStorageGuid, "DonorBStorage");
            donorBStrategy = Asset<BossBattleDirectorStrategyData>(DonorBStrategyGuid, "DonorBStrategy");

            if (stage(donorAStorage))
                StageDonorAStorage(edits, donorAStorage);
            if (stage(donorAStrategy))
                StageDonorStrategy(edits, donorAStrategy, DonorA);
            if (stage(donorBStorage))
                StageDonorBStorage(edits, donorBStorage, serializer);
            if (stage(donorBStrategy))
                StageDonorStrategy(edits, donorBStrategy, DonorB);
        }

        private static void StageDonorAStorage(List<(Action Apply, Action Undo)> edits, GenericStorageData storage)
        {
            var items = storage.Items ?? throw new InvalidOperationException("Missing Donor A storage items.");
            var key = new PureId(DonorAInstanceId);
            if (!items.TryGetValue(key, out var raw) || raw == null)
                throw new InvalidOperationException($"Missing Donor A NPC instance {DonorAInstanceId}.");
            var npc = raw.TryCast<NpcInstanceData>()
                ?? throw new InvalidOperationException($"Donor A item {DonorAInstanceId} is not NpcInstanceData.");
            if (npc.Guid != DonorAInstanceId)
                throw new InvalidOperationException($"Unexpected Donor A NPC Guid {npc.Guid}.");

            StageNpcInstanceSwap(edits, npc, LostHuntressNpcGuid, LostHuntressDebugName);
        }

        private static void StageDonorBStorage(
            List<(Action Apply, Action Undo)> edits,
            GenericStorageData storage,
            IAssetSerializer serializer)
        {
            var items = storage.Items ?? throw new InvalidOperationException("Missing Donor B storage items.");
            var primaryKey = new PureId(CaretakerInstanceId);
            if (!items.TryGetValue(primaryKey, out var raw) || raw == null)
                throw new InvalidOperationException($"Missing Donor B NPC instance {CaretakerInstanceId}.");
            var caretaker = raw.TryCast<NpcInstanceData>()
                ?? throw new InvalidOperationException($"Donor B item {CaretakerInstanceId} is not NpcInstanceData.");
            if (caretaker.Guid != CaretakerInstanceId)
                throw new InvalidOperationException($"Unexpected Donor B NPC Guid {caretaker.Guid}.");

            var tuskKey = new PureId(TuskInstanceId);
            if (items.ContainsKey(tuskKey))
                throw new InvalidOperationException($"Donor B storage already contains Tusk PureId {TuskInstanceId}.");

            var tuskPos = ComputeTuskSpawnPosition(
                caretaker.Position.X.RawValue,
                caretaker.Position.Y.RawValue,
                caretaker.Position.Z.RawValue);
            if (!IsValidArenaSpawn(tuskPos.X, tuskPos.Y, tuskPos.Z))
                throw new InvalidOperationException("Computed Tusk spawn position lies outside BossC arena.");

            var tusk = CloneDonorNpcInstance(serializer, storage, CaretakerInstanceId, caretaker);
            tusk.Guid = TuskInstanceId;
            tusk.SetPureIdInternal(tuskKey);
            if (tusk.Guid != TuskInstanceId || tusk.Id.Value != TuskInstanceId)
                throw new InvalidOperationException($"Failed to assign deterministic Tusk PureId {TuskInstanceId}.");
            tusk.DebugName = TuskDebugName;
            tusk.NpcData = new AssetRefNpcData { Id = new AssetGuid { Value = TuskNpcGuid } };
            tusk.Position = new FPVector3(FP.FromRaw(tuskPos.X), FP.FromRaw(tuskPos.Y), FP.FromRaw(tuskPos.Z));
            tusk.Rotation = caretaker.Rotation;
            tusk.LootSourceOverride = CreateEmptyLootSource();

            StageNpcInstanceSwap(edits, caretaker, CaretakerNpcGuid, CaretakerDebugName);
            edits.Add((
                () => items.Add(tuskKey, tusk),
                () =>
                {
                    if (items.TryGetValue(tuskKey, out var current) &&
                        current is { WasCollected: false } &&
                        current.Pointer == tusk.Pointer)
                    {
                        items.Remove(tuskKey);
                    }
                }));
        }

        private static void StageNpcInstanceSwap(
            List<(Action Apply, Action Undo)> edits,
            NpcInstanceData npc,
            long targetNpcGuid,
            string targetDebugName)
        {
            var originalNpc = npc.NpcData;
            var replacementNpc = new AssetRefNpcData { Id = new AssetGuid { Value = targetNpcGuid } };
            var originalDebugName = npc.DebugName;
            var originalLoot = npc.LootSourceOverride;
            var replacementLoot = CreateEmptyLootSource();

            edits.Add((() => npc.NpcData = replacementNpc, () => npc.NpcData = originalNpc));
            edits.Add((() => npc.DebugName = targetDebugName, () => npc.DebugName = originalDebugName));
            edits.Add((() => npc.LootSourceOverride = replacementLoot, () => npc.LootSourceOverride = originalLoot));
        }

        private static void StageDonorStrategy(
            List<(Action Apply, Action Undo)> edits,
            BossBattleDirectorStrategyData strategy,
            DonorEncounterSpec spec)
        {
            if (strategy.ZoneGuid != spec.ZoneGuid)
                throw new InvalidOperationException($"Unexpected {spec.Label} donor zone {strategy.ZoneGuid}.");

            var originalType = strategy.BossBattleType;
            var replacementType = (BossBattleType)spec.BattleType;
            bool originalCreate = strategy.CreateAiCoordinator;
            var originalCoordinator = strategy.AiCoordinatorData;
            var replacementCoordinator = new AssetRefAiCoordinatorData { Id = new AssetGuid { Value = spec.CoordinatorGuid } };

            edits.Add((() => strategy.BossBattleType = replacementType, () => strategy.BossBattleType = originalType));
            edits.Add((() => strategy.CreateAiCoordinator = true, () => strategy.CreateAiCoordinator = originalCreate));
            edits.Add((() => strategy.AiCoordinatorData = replacementCoordinator, () => strategy.AiCoordinatorData = originalCoordinator));
        }

        private static LootSource CreateEmptyLootSource()
        {
            var sources = new Il2CppStructArray<AssetRefLootSourceData>(1);
            sources[0] = new AssetRefLootSourceData { Id = new AssetGuid { Value = EmptyLootSourceGuid } };
            // Interop emits two indistinguishable zero-argument constructors for boxed value types.
            RuntimeHelpers.RunClassConstructor(typeof(LootSource).TypeHandle);
            IntPtr box = IL2CPP.il2cpp_object_new(Il2CppClassPointerStore<LootSource>.NativeClassPtr);
            if (box == IntPtr.Zero) throw new InvalidOperationException("Failed to allocate LootSource box.");
            return new LootSource(box) { Sources = sources };
        }

        private static NpcInstanceData CloneDonorNpcInstance(
            IAssetSerializer serializer,
            GenericStorageData storage,
            int sourceInstanceId,
            NpcInstanceData original)
        {
            var clones = serializer.AssetsFromByteArray(serializer.AssetToByteArray(storage));
            var storageClone = clones?.Length == 1 ? clones[0]?.TryCast<GenericStorageData>() : null;
            if (storageClone == null || storageClone.Pointer == storage.Pointer)
                throw new InvalidOperationException("Donor GenericStorageData scratch clone failed.");
            var items = storageClone.Items;
            if (items == null || !items.TryGetValue(new PureId(sourceInstanceId), out var raw) || raw == null)
                throw new InvalidOperationException($"Cloned donor storage missing NPC instance {sourceInstanceId}.");
            var clone = raw.TryCast<NpcInstanceData>();
            if (clone == null || clone.Pointer == original.Pointer)
                throw new InvalidOperationException("Donor NpcInstanceData scratch clone failed.");
            return clone;
        }
    }
}
