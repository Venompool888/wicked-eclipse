using System;
using System.Collections.Generic;
using static DarakDualBoss.SessionPolicy;
using Il2Cpp;
using Il2CppQuantum;
using AssetMap = Il2CppSystem.Collections.Generic.Dictionary<Il2CppQuantum.AssetGuid, Il2CppQuantum.AssetObject>;
using MapInterface = Il2CppSystem.Collections.Generic.IDictionary<Il2CppQuantum.AssetGuid, Il2CppQuantum.AssetObject>;

namespace DarakDualBoss;

// OpenBeta resolves RuntimeGenerated assets through the resource manager.
// Only publish new keys, and compile attachments once per content storage.
// Nothing here runs in a prediction, spawn or UI callback.
internal static class BattleAssets
{
    private const long Movement = Prefix + 4;
    internal const long CombatController = 574415004369790953L;

    private static volatile InstanceDataStorageSystem _ready;
    private static RuntimeAssetResolutionContext _manager;
    private static AssetObject[] _owned = Array.Empty<AssetObject>();
    private static DarakAssetReceipt _receipt;
    internal static DarakNpcIndices Npcs { get; private set; }
    private static string _signature;

    internal static bool IsPrivateNpc(int index, out bool head) => Npcs.Identify(index, out head, out _);

    internal static bool Ready(Frame f)
    {
        var storage = _ready;
        return storage != null && f?.InstanceDataStorage?.Pointer == storage.Pointer &&
            f.Context?.ResourceManager?.Pointer == _manager?.Pointer;
    }

    internal static string CoopStatus(Frame frame)
    {
        // Optional diagnostics cannot change the trial decision on a stale view.
        try { return Ready(frame) ? _signature : "unavailable"; }
        catch { return "unavailable"; }
    }

    internal static bool OwnsAssets(Frame f)
    {
        if (!Ready(f)) return false;
        return OwnsMap(_manager.m_assetByGuid);
    }

    private static bool OwnsMap(AssetMap map)
    {
        if (_owned.Length == 0 || map == null) return false;
        foreach (var asset in _owned)
            if (!map.TryGetValue(asset.Guid, out var found) || found?.Pointer != asset.Pointer) return false;
        return true;
    }

    internal static void ResetForMenuExit()
    {
        var manager = _manager;
        var owned = _owned;
        _ready = null;
        Npcs = default;
        _manager = null;
        _owned = Array.Empty<AssetObject>();

        if (manager == null || owned == null || owned.Length == 0) return;

        try
        {
            var current = manager.m_assetByGuid;
            if (current == null) return;

            bool anyOwned = false;
            foreach (var asset in owned)
            {
                if (asset != null && current.TryGetValue(asset.Guid, out var existing) &&
                    existing?.Pointer == asset.Pointer)
                {
                    anyOwned = true;
                    break;
                }
            }
            if (!anyOwned) return;

            var copy = new AssetMap(current.Cast<MapInterface>(), current.Comparer);
            foreach (var asset in owned)
            {
                if (asset != null && copy.TryGetValue(asset.Guid, out var existing) &&
                    existing?.Pointer == asset.Pointer)
                {
                    copy.Remove(asset.Guid);
                }
            }

            if (manager.m_assetByGuid?.Pointer == current.Pointer)
            {
                manager.m_assetByGuid = copy;
            }
        }
        catch (Exception error)
        {
            DarakMod.Report("cleanup", error);
        }
    }

    internal static T Require<T>(Frame frame, long id) where T : AssetObject =>
        frame.Context.ResourceManager.GetAsset(new AssetGuid { Value = id })?.TryCast<T>()
            ?? throw new InvalidOperationException($"Missing {typeof(T).Name} {id}");

    internal static T Clone<T>(Frame f, long sourceId, long privateId = 0, string name = null) where T : AssetObject
    {
        T source = Require<T>(f, sourceId);
        var codec = f.Context.AssetSerializer;
        var bytes = IAssetSerializerExtensions.AssetToByteArray(codec, source);
        var copies = IAssetSerializerExtensions.AssetsFromByteArray(codec, bytes);
        var copy = copies?.Length == 1 ? copies[0]?.TryCast<T>() : null;
        if (copy == null || copy.Pointer == source.Pointer)
            throw new InvalidOperationException($"Could not clone {sourceId}");
        if (privateId != 0)
        {
            var id = copy.Identifier;
            id.Guid = new AssetGuid { Value = privateId };
            id.Path = "wicked_eclipse/darak/" + name;
            copy.Identifier = id;
            if (copy.Guid.Value != privateId || copy.Guid.Type != AssetGuidType.RuntimeGenerated)
                throw new InvalidOperationException($"Could not assign private identity to {name}");
        }
        return copy;
    }

    internal static void Initialize(Frame f)
    {
        // Run once in the native content lifecycle, including 0/0 before
        // players join. Never append to this table during gameplay or replay.
        if (f == null) return;
        _ready = null;
        Npcs = default;
        if (!Session.Prepare(f)) return;
        Components.Initialize();
        var storage = f.InstanceDataStorage ?? throw new InvalidOperationException("Missing content storage.");
        var resolver = f.Context.ResourceManager.Cast<RuntimeAssetResolutionContext>();
        var original = resolver.m_assetByGuid;
        // Reconnection can replace the map while keeping the same content
        // table. Read objects only through this frame's live storage.
        var retained = new Dictionary<long, AssetObject>();
        var current = Inspect(storage, retained);
        bool resume = !current.Empty;
        if (resume && !current.Matches(_receipt))
            throw new InvalidOperationException("Darak content table has missing, moved or unowned entries.");
        if (resume && resolver.Pointer == _manager?.Pointer && OwnsMap(original))
        {
            VerifyRetained(f, storage);
            Publish(storage, resolver, _owned, current);
            return;
        }
        var npc = Clone<NpcGenericData>(f, EncounterPolicy.Head, HeadNpc, "npc");
        var entity = Clone<NpcEntityData>(f, OriginalHeadEntity, HeadEntity, "entity");
        var ai = Clone<GenericBossAiControllerData>(f, 4391375725033184349L, HeadAi, "ai");
        var movement = Clone<MovementData>(f, 2298095707427644742L, Movement, "movement");
        // HeadSetup modifies the donor's receiver, so keep it separate even
        // from the private lower-body entity used by this encounter.
        var donor = Clone<NpcEntityData>(f, OriginalNormalEntity);
        var headResolver = Clone<DamageResolverData>(f, OriginalHeadResolver, HeadResolver, "resolver");
        Require<HitReactionData>(f, EncounterPolicy.HeadStagger);
        Require<HitReactionData>(f, EncounterPolicy.BodyStagger);
        Require<CharacterControllerData>(f, CombatController);
        HeadSetup.Configure(npc, entity, donor, ai, movement, headResolver);
        // Both variants use the same configured entity, controller, tree
        // and prefab. Only the NPC attachment needs a distinct identity.
        var plagueHead = Clone<NpcGenericData>(f, EncounterPolicy.Head, PlagueHeadNpc, "plague_head");
        NpcSetupPolicy.Attach(plagueHead, entity, ai);
        var normal = Clone<NpcGenericData>(f, EncounterPolicy.Body, NormalNpc, "body");
        var plague = Clone<NpcGenericData>(f, EncounterPolicy.PlaguedBody, PlagueNpc, "plague_body");
        var normalEntity = Clone<NpcEntityData>(f, OriginalNormalEntity, NormalEntity, "body_entity");
        var plagueEntity = Clone<NpcEntityData>(f, OriginalPlagueEntity, PlagueEntity, "plague_body_entity");
        var normalAi = Clone<DarakMutantAiControllerData>(f, MovesPolicy.BodyAi, NormalAi, "body_ai");
        var plagueAi = Clone<DarakMutantAiControllerData>(f, MovesPolicy.PlaguedAi, PlagueAi, "plague_ai");
        BodyMoves.Configure(f, normalAi);
        BodyMoves.Configure(f, plagueAi);
        NpcSetupPolicy.Attach(normal, normalEntity, normalAi);
        NpcSetupPolicy.Attach(plague, plagueEntity, plagueAi);
        var orb = Clone<ProjectileData>(f, SludgeProjectile, Orb, "orb");
        var ring = Clone<CascadeStaticData>(f, TentacleCascade, Ring, "ring");
        var pool = Clone<CascadeStaticData>(f, SludgeCascade, Pool, "pool");
        UnboundCombat.Configure(orb, ring, pool);
        Require<DamageTotemEntityData>(f, TentaclePopup);
        // Every world publishes the same complete set, including after a direct realm switch.
        var assets = new AssetObject[] { movement, headResolver, entity, ai, npc,
            normalEntity, normalAi, normal, plagueEntity, plagueAi, plague, orb, ring, pool, plagueHead };
        // Movement and the damage resolver live only in the map. The other
        // assets must be the exact objects referenced by existing frame slots.
        if (resume)
            for (int i = 0; i < assets.Length; ++i)
                if (retained.TryGetValue(assets[i].Guid.Value, out var originalAsset)) assets[i] = originalAsset;
        var map = new AssetMap(original.Cast<MapInterface>(), original.Comparer);
        if (map.Count != original.Count) throw new InvalidOperationException("Incomplete asset dictionary.");
        foreach (var asset in assets)
        {
            if (map.TryGetValue(asset.Guid, out var existing) && existing?.Pointer != asset.Pointer &&
                !Array.Exists(_owned, a => a.Pointer == existing?.Pointer && a.Guid.Value == asset.Guid.Value))
                throw new InvalidOperationException($"Private GUID collision {asset.Guid.Value}");
            map[asset.Guid] = asset;
        }

        if (resolver.m_assetByGuid.Pointer != original.Pointer)
            throw new InvalidOperationException("Asset dictionary changed during initialization.");
        var changes = new Registration();
        resolver.m_assetByGuid = map;
        try
        {
            foreach (var asset in assets)
            {
                f.Context._assetObjectCache?.RemoveFromCache(asset.Guid);
                if (Require<AssetObject>(f, asset.Guid.Value).Pointer != asset.Pointer)
                    throw new InvalidOperationException("Asset lookup did not return private copy.");
            }
            if (resume)
            {
                VerifyRetained(f, storage);
                Publish(storage, resolver, assets, current);
                return;
            }
            var context = f.Cast<IAssetResolutionContext>();
            var headTree = Compile(ai, context);
            HeadSetup.TuneTree(headTree);
            var normalTree = Compile(normalAi, context);
            var plagueTree = Compile(plagueAi, context);
            changes.Register(f, storage, npc, entity, ai, headTree);
            changes.Register(f, storage, normal, normalEntity, normalAi, normalTree);
            changes.Register(f, storage, plague, plagueEntity, plagueAi, plagueTree);
            foreach (long id in new[] { Orb, Ring, Pool, TentaclePopup })
                changes.RegisterEffect(f, storage, Require<EntityData>(f, id));
            // Append after every previous registration to retain their indices.
            changes.Register(f, storage, plagueHead, entity, ai, headTree);
            Publish(storage, resolver, assets, Inspect(storage));
        }
        catch
        {
            changes.Undo();
            if (resolver.m_assetByGuid.Pointer == map.Pointer) resolver.m_assetByGuid = original;
            foreach (var asset in assets) f.Context._assetObjectCache?.RemoveFromCache(asset.Guid);
            throw;
        }
    }

    private static DarakAssetReceipt Inspect(InstanceDataStorageSystem storage,
        Dictionary<long, AssetObject> retained = null)
    {
        var receipt = new DarakAssetReceipt(storage.Pointer);
        void Read<T>(InstanceDataStorageSystem.Storage<T> table, long id, bool asset = false)
            where T : Il2CppSystem.Object
        {
            if (!table.m_lookup.TryGetValue(id, out int slot))
            {
                receipt.Record(id, 0, IntPtr.Zero);
                return;
            }
            if (slot <= 0 || slot > table.m_storage.Count)
                throw new InvalidOperationException("Invalid Darak storage slot.");
            var item = table.m_storage[slot - 1];
            if (item == null || item.Pointer == IntPtr.Zero)
                throw new InvalidOperationException("Missing Darak storage entry.");
            receipt.Record(id, slot, item.Pointer);
            if (!asset || retained == null) return;
            var value = item.Cast<AssetObject>();
            if (value.Guid.Value != id) throw new InvalidOperationException("Unexpected Darak storage identity.");
            retained.Add(id, value);
        }

        foreach (long id in new[] { HeadNpc, NormalNpc, PlagueNpc, PlagueHeadNpc })
        {
            Read(storage.m_storageNpcData, id, true);
            Read(storage.m_storageRuntimeNpcAttachments, id);
        }
        foreach (long id in new[] { HeadAi, NormalAi, PlagueAi })
        {
            Read(storage.m_storageControllerData, id);
            Read(storage.m_storageEntityData, id, true);
            Read(storage.m_storageTree, id);
        }
        foreach (long id in new[] { HeadEntity, NormalEntity, PlagueEntity, Orb, Ring, Pool })
            Read(storage.m_storageEntityData, id, true);
        return receipt;
    }

    private static void VerifyRetained(Frame f, InstanceDataStorageSystem storage)
    {
        foreach (long key in new[] { HeadNpc, NormalNpc, PlagueNpc, PlagueHeadNpc })
        {
            var npc = Require<NpcGenericData>(f, key);
            var entity = Require<NpcEntityData>(f, npc.EntityData.Id.Value);
            var ai = Require<AiControllerData>(f, npc.ControllerData.Id.Value);
            Registration.VerifyNpc(f, storage, npc, entity, ai);
        }
        foreach (long key in new[] { Orb, Ring, Pool, TentaclePopup })
            Registration.VerifyEffect(f, storage, Require<EntityData>(f, key));
    }

    private static void Publish(InstanceDataStorageSystem storage, RuntimeAssetResolutionContext resolver,
        AssetObject[] assets, DarakAssetReceipt receipt)
    {
        var table = storage.m_storageNpcData.m_lookup;
        var indices = new DarakNpcIndices(table[NormalNpc], table[HeadNpc], table[PlagueNpc], table[PlagueHeadNpc]);
        if (!indices.Valid || !receipt.Complete) throw new InvalidOperationException("Incomplete Darak content table.");
        _signature = indices.Signature;
        Npcs = indices;
        _receipt = receipt;
        _owned = assets;
        _manager = resolver;
        _ready = storage;
    }

    private static Tree Compile(AiControllerData ai, IAssetResolutionContext context)
    {
        var tree = ai.CreateBehaviorTree(context);
        if (tree?.RootNode == null || tree.InstanceMemorySize <= 0)
            throw new InvalidOperationException("Empty Darak behavior tree.");
        tree.OwnerGuid = ai.Guid;
        return tree;
    }

    // Roll back only our own tail appends if registration fails. Never remove
    // a native entry, a previous world's data or another plugin's replacement.
    private sealed class Registration
    {
        private readonly Stack<Action> _undo = new();

        internal void Undo()
        {
            while (_undo.TryPop(out var undo))
            {
                try { undo(); }
                catch (Exception error) { DarakMod.Report("rollback", error); }
            }
        }

        internal void Register(Frame f, InstanceDataStorageSystem storage, NpcGenericData npc,
            NpcEntityData entity, AiControllerData ai, Tree tree)
        {
            var raw = new SerializedNpcAttachments();
            npc.ExportNpcBlock(f, raw);
            raw.Id = npc.Guid.Value;
            raw.NpcData = new AssetRefNpcData { Id = npc.Guid };
            if (raw.Controller.Id.Value != ai.Guid.Value || raw.EntityData.Id.Value != entity.Guid.Value)
                throw new InvalidOperationException("Unexpected Darak attachment export.");
            Ensure(storage.m_storageEntityData, entity.Guid.Value, () => entity, item => storage.Add(item));
            Ensure(storage.m_storageControllerData, ai.Guid.Value, () => ai, item => storage.Add(item));
            Ensure(storage.m_storageEntityData, ai.Guid.Value, () => ai, item => storage.Add(item));
            Ensure(storage.m_storageNpcData, npc.Guid.Value, () => npc, item => storage.Add(item));
            Ensure(storage.m_storageTeamData, raw.TeamData.Id.Value,
                () => Require<TeamData>(f, raw.TeamData.Id.Value), item => storage.Add(item));
            Ensure(storage.m_storageInteractionControllerData, raw.InteractionController.Id.Value,
                () => Require<InteractionControllerData>(f, raw.InteractionController.Id.Value), item => storage.Add(item));
            Ensure(storage.m_storageNpcSpawnerData, raw.Spawner.Id.Value,
                () => Require<NpcSpawnerData>(f, raw.Spawner.Id.Value), item => storage.Add(item));
            Ensure(storage.m_storageTree, ai.Guid.Value, () => tree, item => storage.Add(item));
            Ensure(storage.m_storageRuntimeNpcAttachments, raw.Id, () =>
                RuntimeNpcAttachments.FromSerializedNpcBlock(f, raw)
                    ?? throw new InvalidOperationException("Missing Darak attachment block."), item => storage.Add(item));
            VerifyNpc(f, storage, npc, entity, ai);
        }

        internal static void VerifyNpc(Frame f, InstanceDataStorageSystem storage, NpcGenericData npc,
            NpcEntityData entity, AiControllerData ai)
        {
            var blockRef = storage.LookupRuntimeNpcAttachmentsRef(new AssetRefNpcData { Id = npc.Guid });
            if (blockRef.m_index <= 0) throw new InvalidOperationException("Darak attachment lookup failed.");
            var block = blockRef.Get(f);
            if (block == null || block.Controller.m_index <= 0 || block.EntityData.m_index <= 0 ||
                block.NpcData.m_index <= 0 || block.Controller.Get(f)?.Pointer != ai.Pointer ||
                block.EntityData.Get(f)?.Pointer != entity.Pointer || block.NpcData.Get(f)?.Pointer != npc.Pointer)
                throw new InvalidOperationException("Darak attachment indices failed round-trip.");
        }

        internal void RegisterEffect(Frame f, InstanceDataStorageSystem storage, EntityData data)
        {
            long id = data.Guid.Value;
            Ensure(storage.m_storageEntityData, id, () => data, item => storage.Add(item));
            VerifyEffect(f, storage, data);
        }

        internal static void VerifyEffect(Frame f, InstanceDataStorageSystem storage, EntityData data)
        {
            long id = data.Guid.Value;
            if (storage.Resolve(new EntityDataId { InternalId = id }).Get(f)?.Pointer != data.Pointer)
                throw new InvalidOperationException($"Darak effect lookup failed for {id}.");
        }

        private void Ensure<T>(InstanceDataStorageSystem.Storage<T> store, long key, Func<T> create, Action<T> add)
            where T : Il2CppSystem.Object
        {
            if (key == 0) return;
            if (!store.m_lookup.ContainsKey(key))
            {
                var entry = create();
                int count = store.m_storage.Count;
                // A native Add may signal an error after publishing its slot.
                // Arm cleanup first, then require our exact object and tail.
                _undo.Push(() =>
                {
                    if (store.m_storage.Count == count + 1 && store.m_lookup.TryGetValue(key, out int inserted) &&
                        inserted == count + 1 && store.m_storage[count]?.Pointer == entry.Pointer)
                    {
                        store.m_lookup.Remove(key);
                        store.m_storage.RemoveAt(count);
                    }
                });
                add(entry);
            }
            if (!store.m_lookup.TryGetValue(key, out int index) || index <= 0 || index > store.m_storage.Count)
                throw new InvalidOperationException($"Registration failed for {typeof(T).Name} {key}");
        }
    }
}
