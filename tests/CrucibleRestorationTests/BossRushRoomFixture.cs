// Runtime-shaped inputs to BossRushRooms.cs. Only the frame storage, engine
// calls and hook registration boundary are substitutes. No Unity dependencies.
using System;
using System.Collections.Generic;
using CrucibleRestoration;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.StreamingGraph;
using static CrucibleRestoration.BossRushPolicy;

namespace Il2CppQuantum.StreamingGraph
{
    internal enum StreamingNodeKind { Chunk, Bucket }
    internal sealed record RuntimeStreamingNode(AssetGuid Id, StreamingNodeKind Kind, RuntimeStreamingNode Parent = null);

    internal static class StreamingAPI
    {
        public static RuntimeStreamingNode FindNodeForNugget(Frame f, RoomAsset content) => f.Rooms.Bucket;
        public static RuntimeStreamingNode FindStreamingNode(Frame f, AssetGuid id) =>
            id.Value == BossChunk ? f.Rooms.Chunk : id.Value == BossBucket ? f.Rooms.Bucket : null;
        public static bool IsIntegrated(Frame f, RuntimeStreamingNode node) => f.Rooms.Integrated;
    }
}

namespace Il2CppQuantum
{
    internal struct HealthComponent { }
    internal class InfiniteDungeonDirector { }
    internal readonly record struct RoomAsset(AssetGuid Id);
    internal sealed class RoomAssets : List<RoomAsset>
    {
        public RoomAssets Ptr => this;
        public int Offset => 1;
        public bool IsDefault => false;
    }

    internal sealed record RoomEntry(RoomAsset FloorData, RoomAsset Chunk, RoomAsset SpawnPoint, RoomAssets Nuggets);
    internal sealed class ClearBinding
    {
        public AssetGuid CurrentFloorChunkId = new(BossChunk);
        public int ChunkIntegrationId = 17;
    }

    internal sealed class RoomFrame
    {
        public RoomFrame CrucibleFloorClearDirectorState => this;
        public readonly List<AssetGuid> DirectorIds = new() { new(Rule) };
        public readonly List<ClearBinding> States = new() { new() };
        public readonly List<RoomEntry> Entries = new() { null };
        public readonly RuntimeStreamingNode Chunk = new(new(BossChunk), StreamingNodeKind.Chunk);
        public RuntimeStreamingNode Bucket;
        public long Loaded, Selected;
        public int Actual = 18, Rebinds, BoundFloor;
        public bool Stable = true, Integrated = true, Finished, Busy, MissingMask;
        public RoomFrame()
        {
            Bucket = new(new(BossBucket), StreamingNodeKind.Bucket, Chunk);
            for (int floor = 1; floor <= LastRoom; floor++)
            {
                var room = Room(floor);
                Entries.Add(new(new(new(room.Floor)), new(new(room.Chunk)), new(new(Spawn(floor))),
                    new RoomAssets { new(new(room.Nugget)) }));
            }
        }
    }

    internal partial class Frame
    {
        public RoomFrame Rooms;
        public RoomFrame m_qtnVerifiedData => Rooms;
        public RoomAssets ResolveList(RoomAssets list) => list;
    }

    internal static partial class InfiniteDungeonAPI
    {
        public static List<RoomEntry> GetRuntimePlaylist(Frame f) => f.Rooms.Entries;
        public static FP GetRunStartTime(Frame f) => new(1092);
        public static bool IsCurrentRoomFinished(Frame f) => f.Rooms.Finished;
    }

    internal static class IntegrationAPI
    {
        public static int GetIntegrationIdForNode(Frame f, RuntimeStreamingNode node) => f.Rooms.Actual;
    }

    internal sealed class InfiniteDungeonBossRushPlaylistRuleDirector
    {
        public AssetGuid Id => new(Rule);
        public bool IsDirectorActive(Frame f) => true;
    }

    internal static class InfiniteDungeonFloorEnemiesKilledClearConditionAPI
    {
        public static void SetFloor(Frame f, int floor, InfiniteDungeonBossRushPlaylistRuleDirector director)
        {
            ++f.Rooms.Rebinds;
            f.Rooms.BoundFloor = floor;
            f.Rooms.States[0].ChunkIntegrationId = -1;
        }

        public static void ResolveCurrentFloorIntegrationId(Frame f, InfiniteDungeonBossRushPlaylistRuleDirector director)
            => f.Rooms.States[0].ChunkIntegrationId = f.Rooms.Actual;
    }
}

namespace CrucibleRestoration
{
    internal static class StreamingPayloadBridge
    {
        public static void InitializeDirectors() { }
        public static bool TryGetContentMask(Frame f, AssetGuid bucket, AssetGuid selected, out ulong mask)
        {
            mask = f.Rooms.MissingMask ? 0ul : 1ul;
            return mask != 0;
        }
        public static void SelectDirectorNugget(Frame f, RuntimeStreamingNode bucket, long selected, ulong mask)
            => f.Rooms.Selected = selected;
        public static bool TryReadNodeState(Frame f, RuntimeStreamingNode node,
            out (long IntegratedNuggetGuid, bool IsActiveAndStable, bool IsBusy) snapshot)
        {
            snapshot = (f.Rooms.Loaded, f.Rooms.Stable, f.Rooms.Busy);
            return true;
        }
    }

    internal static unsafe partial class EchoTrialHooks
    {
        private static readonly bool _installed = true;
        private static readonly RoomLog _logBuffer = new();
        private sealed class RoomLog
        {
            internal RoomLog Recorder => this;
            internal void Fault(string error) => throw new InvalidOperationException(error);
            internal void EnqueueInfo(string text) { }
            internal void EnqueueWarning(string text) { }
        }
        private static void PatchRequired(HarmonyLib.Harmony harmony, Type type, string name,
            Type[] args, Type result, string prefix) => throw new NotSupportedException();
        private static bool IsBossRush(Frame frame) => frame.Rooms != null;
        internal static void SimulateTeleport(Frame f, int floor) => PrefixBossRushTeleport(f, floor);
        internal static void SimulateClearProbe(Frame f) =>
            PrefixBossRushClear(new InfiniteDungeonBossRushPlaylistRuleDirector(), f);
        internal static void SimulateRoomUpdate(Frame f)
        {
            MaintainBossRushRoom(f);
            SimulateClearProbe(f);
        }
    }
}
