using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
using MelonLoader.NativeUtils;

namespace CrucibleRestoration
{
    internal static unsafe partial class EchoTrialHooks
    {
        // 27653031: AssetRefInfiniteDungeonPlaylist.Get(ctx), unique 0x17D9E88.
        // Value-type this. Selection, GetCurrentMode and IsDirectorActive all
        // resolve the same reference again. Replacing only SelectNextPlaylist
        // leaves the Horde rule in charge after the first teleport.
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr ResolvePlaylistNative(AssetRefInfiniteDungeonPlaylist* self, IntPtr context, IntPtr method);
        private static readonly ResolvePlaylistNative PlaylistDetour = ResolvePlaylist;
        private static NativeHook<ResolvePlaylistNative> _playlistHook;
        private static ResolvePlaylistNative _playlistOriginal;
        private static int _playlistDetaching;
        private static int _playlistInFlight;
        private static readonly object PlaylistLock = new();
        private static InfiniteDungeonPlaylist _template, _rush;

        private static void InstallPlaylistHook(ulong start, ulong end)
        {
            if (sizeof(AssetRefInfiniteDungeonPlaylist) != 8)
                throw new InvalidOperationException("Unexpected playlist reference layout.");
            var address = ResolveNativeMethodPointer(typeof(AssetRefInfiniteDungeonPlaylist),
                "NativeMethodInfoPtr_Get_Public_InfiniteDungeonPlaylist_IAssetResolutionContext_0", start, end);
            _playlistHook = new NativeHook<ResolvePlaylistNative>(address, Marshal.GetFunctionPointerForDelegate(PlaylistDetour));
            _playlistHook.Attach();
            _playlistOriginal = _playlistHook.Trampoline ?? throw new InvalidOperationException("Missing playlist trampoline.");
        }

        private static void ForgetPlaylist()
        {
            lock (PlaylistLock) { _template = null; _rush = null; }
        }

        private static IntPtr ResolvePlaylist(AssetRefInfiniteDungeonPlaylist* self, IntPtr context, IntPtr method)
        {
            if (!TryEnterNativeHook(ref _playlistDetaching, ref _playlistInFlight))
                return IntPtr.Zero;
            try
            {
                var original = System.Threading.Volatile.Read(ref _playlistOriginal);
                if (original == null) return IntPtr.Zero;
                IntPtr result = original(self, context, method);
                if (!_installed || self == null || self->Id.Value != BossRushPolicy.Playlist ||
                    context == IntPtr.Zero || result == IntPtr.Zero) return result;
                try
                {
                var frame = new Il2CppSystem.Object(context).TryCast<Frame>();
                if (frame == null || !BossRushPolicy.Enabled(SessionSafetyGate.ResolveFrame(frame, _config).Config))
                    return result;

                // Cache only immutable IL2CPP objects. Never keep a Frame, an entry
                // from the generated list or a decision from a previous simulation.
                lock (PlaylistLock)
                {
                    if (_template?.Pointer != result || _rush == null)
                    {
                        var template = new InfiniteDungeonPlaylist(result);
                        var rush = BuildPlaylist(template);
                        _template = template;
                        _rush = rush;
                    }
                    return _rush.Pointer;
                }
            }
                catch (Exception ex)
                {
                    LogDiagnosticRateLimited(_config, $"[boss-rush] Playlist unavailable: {ex.GetType().Name}");
                    return result;
                }
            }
            finally
            {
                System.Threading.Interlocked.Decrement(ref _playlistInFlight);
            }
        }

        private static InfiniteDungeonPlaylist BuildPlaylist(InfiniteDungeonPlaylist template)
        {
            if (template.Guid.Value != BossRushPolicy.Playlist ||
                template.PlaylistType != InfiniteDungeonPlaylistType.Horde ||
                template.Entries?.Count != 2 || template.Entries[0].FloorType != InfiniteDungeonFloorType.HordeArena ||
                template.Entries[1].SpecificFloor.Id.Value != BossRushPolicy.Room(BossRushPolicy.LastRoom).Floor)
                throw new InvalidOperationException("Unexpected second statue template.");

            var entries = new Il2CppSystem.Collections.Generic.List<InfiniteDungeonPlaylistEntry>();
            for (int i = 1; i <= BossRushPolicy.LastRoom; i++)
            {
                RushRoom room = BossRushPolicy.Room(i);
                var nuggets = new Il2CppStructArray<AssetRefNuggetData>(1);
                nuggets[0] = new AssetRefNuggetData { Id = (AssetGuid)room.Nugget };
                entries.Add(new InfiniteDungeonPlaylistEntry
                {
                    RandomizedFromType = false, FloorType = (InfiniteDungeonFloorType)room.Type,
                    SpecificFloor = new AssetRefInfiniteDungeonFloorData { Id = (AssetGuid)room.Floor },
                    Nuggets = nuggets
                });
            }

            // Keep the native offering mapping and loot settings. Neither of
            // the hidden Horde start boons belongs to the BossRush rule.
            return new InfiniteDungeonPlaylist
            {
                Identifier = template.Identifier,
                PlaylistType = InfiniteDungeonPlaylistType.BossRush,
                Entries = entries,
                SpawnPoint = new AssetRefWorldSpawnPointData { Id = (AssetGuid)BossRushPolicy.ReturnPoint },
                LoadoutOverride = template.LoadoutOverride,
                InitializePlayersWithBoons = new Il2CppStructArray<AssetRefBoonData>(0),
                SupportedUpgradeMaterials = template.SupportedUpgradeMaterials,
                DisableLootDrops = template.DisableLootDrops,
                LootDropModifier = template.LootDropModifier,
                DisableHealingItemsUsage = template.DisableHealingItemsUsage,
                DisableExperienceGain = template.DisableExperienceGain
            };
        }

        private static bool IsBossRush(Frame frame)
        {
            if (!_installed || frame == null || !BossRushPolicy.Enabled(_config)) return false;
            long source = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
            return source == BossRushPolicy.Playlist &&
                BossRushPolicy.Active(SessionSafetyGate.ResolveFrame(frame, _config).Config,
                    (TrialPhase)InfiniteDungeonAPI.GetDungeonState(frame),
                    InfiniteDungeonAPI.GetSelectedPlaylistKey(frame).Id.Value, source);
        }

        // Probe the actual lookup used by native generation before allowing payment.
        // In particular, never fall back to the stripped Horde arena.
        private static bool RushReady(Frame frame, AssetRefInfiniteDungeonPlaylist reference)
        {
            bool Reject(string reason, int index = 0)
            {
                if (frame.IsVerified)
                    _logBuffer?.EnqueueWarning($"[boss-rush] Refused before payment: {reason} index={index}");
                return false;
            }
            var context = frame.TryCast<IAssetResolutionContext>();
            if (context == null || reference.Id.Value != BossRushPolicy.Playlist) return Reject("context");
            var content = _rushContent;
            var reason = content.Refusal(frame.Game?.Pointer.ToInt64() ?? 0);
            if (reason != null) return Reject($"boss-rush-content:{reason}");
            var list = reference.Get(context);
            if (list == null || list.Guid.Value != BossRushPolicy.Playlist ||
                list.PlaylistType != InfiniteDungeonPlaylistType.BossRush ||
                list.InitializePlayersWithBoons?.Length != 0 || list.LoadoutOverride.Id.Value != 0 ||
                list.SpawnPoint.Id.Value != BossRushPolicy.ReturnPoint ||
                list.Entries?.Count != BossRushPolicy.LastRoom ||
                list.SupportedUpgradeMaterials?.Length != EchoTrialPolicy.AllOfferings.Count) return Reject("playlist");
            for (int i = 0; i < EchoTrialPolicy.AllOfferings.Count; i++)
                if (list.SupportedUpgradeMaterials[i].Id.Value != EchoTrialPolicy.AllOfferings[i].Guid) return Reject("offering", i);

            var manager = frame.Context.ResourceManager;
            if (manager?.GetAsset(list.SpawnPoint.Id)?.TryCast<WorldSpawnPointData>() == null ||
                manager.GetAsset((AssetGuid)BossRushPolicy.Rule)?.TryCast<InfiniteDungeonBossRushPlaylistRuleDirectorStrategyData>() == null)
                return Reject("rule-or-return");
            for (int i = 1; i <= BossRushPolicy.LastRoom; ++i)
            {
                var spec = BossRushPolicy.Room(i);
                var entry = list.Entries[i - 1];
                if (manager.GetAsset((AssetGuid)BossRushPolicy.Spawn(i))?.TryCast<WorldSpawnPointData>() == null)
                    return Reject("spawn", i);
                if (entry == null || entry.RandomizedFromType || entry.SpecificFloor.Id.Value != spec.Floor ||
                    (int)entry.FloorType != spec.Type || entry.Nuggets?.Length != 1 || entry.Nuggets[0].Id.Value != spec.Nugget ||
                    manager.GetAsset(entry.SpecificFloor.Id)?.TryCast<InfiniteDungeonFloorData>()?.FloorType != entry.FloorType ||
                    manager.GetAsset(entry.Nuggets[0].Id)?.TryCast<NuggetData>() == null) return Reject("room", i);
                var bucket = StreamingAPI.FindNodeForNugget(frame, entry.Nuggets[0]);
                if (bucket == null || bucket.Kind != StreamingNodeKind.Bucket || bucket.Id.Value != spec.Bucket ||
                    bucket.Parent?.Id.Value != spec.Chunk ||
                    !StreamingPayloadBridge.TryGetContentMask(frame, bucket.Id, entry.Nuggets[0].Id, out ulong mask) ||
                    mask == 0) return Reject("bucket-or-mask", i);
            }
            return content.StillCurrent(_rushContent) || Reject("boss-rush-content-changed");
        }

        private static bool RushGenerated(Frame frame)
        {
            var generated = InfiniteDungeonAPI.GetRuntimePlaylist(frame);
            if (generated == null || generated.Count != BossRushPolicy.LastRoom + 1 ||
                generated[0] == null || !BossRushPolicy.ValidPoolProbe(0, generated[0].FloorData.Id.Value,
                    generated[0].Chunk.Id.Value, generated[0].SpawnPoint.Id.Value) ||
                InfiniteDungeonAPI.GetCurrentMode(frame) != InfiniteDungeonPlaylistType.BossRush) return false;
            for (int i = 1; i <= BossRushPolicy.LastRoom; i++)
            {
                var entry = generated[i];
                if (entry == null || !BossRushPolicy.ValidDestination(i, entry.FloorData.Id.Value,
                    entry.Chunk.Id.Value, entry.SpawnPoint.Id.Value) || entry.Nuggets is null || entry.Nuggets.Ptr.Offset == 0)
                    return false;
                var nuggets = frame.ResolveList(entry.Nuggets);
                if (nuggets == null || nuggets.IsDefault) return false;
                int count = nuggets.Count;
                if (!BossRushPolicy.ValidGeneratedContent(i, count, count == 1 ? nuggets[0].Id.Value : 0)) return false;
            }
            return true;
        }
    }
}
