using System;
using Il2CppQuantum;

namespace Il2CppQuantum
{
    internal struct AssetRefNpcData { public AssetGuid Id; }
    internal struct AiCoordinatorComponent
    {
        public EntityRef _Agents_, Body, Head, Other;
        public ControllerRef StaticData;
        public int Phase;
    }
    internal sealed record TestGame(bool IsOffline);
    internal unsafe partial class Frame
    {
        internal AiCoordinatorComponent* Coordinator;
        internal IntPtr Pointer = new(1);
        internal TestGame Game = new(false);
        internal bool AssetsReady = true, OwnAssets = true;
        internal bool HealthLogFault;
        internal int Connected = 3;
        internal int NpcReady, MinionReady;
        internal bool HeadActive => HeadAlive && Data != null && Data->Controller.Enabled &&
            Data->Controller.Data.Id.Value == DarakDualBoss.BattleAssets.CombatController &&
            (Pair->Ai.Flags & (AiFlags.DisableController | AiFlags.DisablePerception)) == 0;
    }
}

namespace DarakDualBoss
{
    internal static class Session
    {
        internal static bool CanTransform(Frame f) =>
            SessionPolicy.CanTransform(f.Game.IsOffline, true, false, f.ActivePlayerCount, f.Connected);
        internal static string Describe(Frame f) => "test";
    }
    internal static unsafe partial class Components
    {
        internal static int HealthPercent(Frame f, EntityRef entity) => f.HealthLogFault
            ? throw new InvalidOperationException("Injected health log read failure") : Alive(f, entity) ? 100 : 0;
        internal static bool IsHalfHealthOrBelow(Frame f, EntityRef actor) =>
            Alive(f, actor) && HealthFraction(f, actor) <= 0.5f;
        internal static float DistanceMeters(Frame frame, EntityRef a, EntityRef b) => 0;
        internal static int SafeStaggerPercent(Frame frame, EntityRef actor) => 0;
    }

    internal static unsafe partial class Encounter
    {
        private static bool _installed = true;
        private static DiagPolicy.ThrottleGate _defeatGate;
        private static void TurnDuringWindup(Frame f, EntityRef head, EntityRef target) { }

        // The third trial fight uses the Crucible coordinator despite the
        // "plaguedDarakBossFight" room name. Its native body is the normal one.
        internal const long TrialCoordinator = 1792616620072187003L;
        internal const long PlagueCoordinator = 2477050474038556132L;
        internal static AiCoordinatorComponent NewDarak(long id = 4509566759746115499L) => new()
        {
            Phase = 1, StaticData = new() { Id = new(id) }, _Agents_ = new(17)
        };

        internal static long Spawn(Frame f, long npc, EntityRef parent, bool primary, EntityRef result)
        {
            var data = new AssetRefNpcData { Id = new(npc) };
            BeforeSpawn(f, ref data, parent, ref primary);
            bool head = data.Id.Value is SessionPolicy.HeadNpc or SessionPolicy.PlagueHeadNpc;
            if ((head || data.Id.Value == SessionPolicy.NormalNpc ||
                data.Id.Value == SessionPolicy.PlagueNpc) && !primary)
                throw new InvalidOperationException("Non-primary private spawn");
            if (head && result.IsValid)
            {
                f.Data->Minion.Parent = parent;
                f.Data->SpawnedHeadIndex = data.Id.Value == SessionPolicy.PlagueHeadNpc
                    ? BattleAssets.PlagueHeadIndex : BattleAssets.HeadIndex;
            }
            if (result.IsValid && data.Id.Value is SessionPolicy.NormalNpc or SessionPolicy.PlagueNpc)
                f.Data->BodyNpc.NpcData.m_index = data.Id.Value == SessionPolicy.PlagueNpc
                    ? BattleAssets.PlagueIndex : BattleAssets.BodyIndex;
            AfterSpawn(f, data, parent, result);
            return data.Id.Value;
        }

        internal static void Phase(Frame f, Action<Frame> native = null)
        {
            bool original = DarakMod.BlindBody;
            bool enrage = DarakMod.SurvivorEnrage;
            DarakMod.SurvivorEnrage = BattlePolicy.BuiltIn.SurvivorEnrage;
            DarakMod.BlindBody = BattlePolicy.BuiltIn.BlindBody;
            Begin(f, f.Coordinator, out var previous);
            try
            {
                native?.Invoke(f);
                Update(f, f.Coordinator);
            }
            finally
            {
                End(previous);
                DarakMod.BlindBody = original;
                DarakMod.SurvivorEnrage = enrage;
            }
        }

        internal static bool CanDefeat(Frame f, bool native)
        {
            CheckDefeat(new BossBattleDirector(1), f, ref native);
            return native;
        }
    }
}
