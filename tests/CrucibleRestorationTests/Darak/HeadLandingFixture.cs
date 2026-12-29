// Substitute only the engine calls made by the production HeadLanding methods.
// Stack storage belongs to the current test case, with no process-wide frame.
using System;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace Il2CppPhoton.Deterministic
{
    internal record struct FP(long RawValue)
    {
        public static FP FromRaw(long value) => new(value);
    }
}

namespace Il2CppQuantum
{
    internal enum EcsAccess { Read, Write }
    internal enum PhysicsColliderType { None, Cylinder }
    [Flags] internal enum AiFlags { DisableController = 1, DisablePerception = 2, Other = 4 }
    internal struct PhysicsShapeConfig
    {
        public PhysicsColliderType ColliderType;
        public bool PlaceBottomOnGround;
        public FP Radius, CylinderHeight;
    }

    internal struct PhysicsComponent
    {
        public PhysicsColliderType ColliderType;
        public int Initializations;

        public void Init(Frame f, ref PhysicsShapeConfig shape, int layer, FP scale, bool a, bool b)
        {
            ColliderType = shape.ColliderType;
            Initializations++;
        }

        public FP GetBroadRadius2D(Frame f) => FP.FromRaw(49152);
    }

    internal struct PhysicsFlagsComponent
    {
        public bool Enabled;
        public int Changes;
        public void Enable(Frame f)
        {
            if (Enabled) throw new InvalidOperationException("Duplicate activation");
            Enabled = true;
            Changes++;
        }
        public void Disable(Frame f)
        {
            if (!Enabled) throw new InvalidOperationException("Duplicate deactivation");
            Enabled = false;
            Changes++;
        }
    }

    internal struct DamageReceiverComponent { public bool CanBeTargetLocked; }
    internal struct ControllerRef { public AssetGuid Id; }
    internal struct MinionComponent
    {
        public EntityRef Parent;
        public FP SpawnTimestamp;
        public bool IsMainBossProxy, DisableAutoDespawn;
    }
    internal struct NpcRef { public int m_index; }
    internal struct NpcAttachmentComponent { public bool PreventLoot, PreventExperience; public NpcRef NpcData; }
    internal class CharacterControllerData { public AssetGuid Guid => new(DarakDualBoss.BattleAssets.CombatController); }
    internal struct CharacterControllerComponent
    {
        public ControllerRef Data;
        public FP Radius;
        public FPVector3 PositionDeltaBetweenFrames { get; set; }
        public bool Enabled;
        public bool Interrupt;

        public void InitCachedValues(CharacterControllerData data)
        {
            if (Data.Id != data.Guid) throw new InvalidOperationException("Wrong controller");
            if (!Interrupt) return;
            Interrupt = false;
            throw new OperationCanceledException("Injected initialization failure");
        }
    }

    internal static class EntityHelper
    {
        public static FP GetEntityScale(EntityRef entity, Frame f) => default;
    }

    internal unsafe struct LandingData
    {
        public fixed byte Character[32];
        public EntityRef Child;
        public PhysicsComponent Physics;
        public CharacterControllerComponent Controller;
        public ActionComponent Action, BodyAction;
        public EffectTrace Effects;
        public MinionComponent Minion;
        public NpcAttachmentComponent Npc, BodyNpc;
        public int SpawnedHeadIndex;
        public PhysicsFlagsComponent Flags;
        public DamageReceiverComponent Receiver;
        public AiControllerComponent AI;
        public DarakDualBoss.UnboundPolicy.State State;
    }

    internal unsafe partial class Frame
    {
        public LandingData* Data;
        public int AiReady, ListReady, CharacterReady, FlagsReady, ReceiverReady, PhysicsReady;
        public int ActionReady, ControllerReady, BlockReady;
        public FP DeltaTime => new(1092);
        public bool? Verified;
        public bool IsVerified => Verified ?? Number % 2 == 0;
    }
}

namespace DarakDualBoss
{
    internal static partial class BattleAssets
    {
        internal static bool Ready(Frame f) => f.AssetsReady;
        internal static bool OwnsAssets(Frame f) => f.OwnAssets;
        internal const long CombatController = 43;
        internal static T Require<T>(Frame f, long value) where T : new()
        {
            T asset = new();
            if (asset is ActionData action) action.Guid = new(value);
            if (asset is EntityData entity) entity.Id = value;
            return asset;
        }
    }

    internal static unsafe partial class Components
    {
        internal static void* Get<T>(Frame f, EntityRef e, EcsAccess access = EcsAccess.Read)
        {
            if (f.DamageSources != null && TryDevice<T>(f, e, out var device)) return device;
            if (typeof(T) == typeof(AiCoordinatorComponent)) return e.Raw == 77 ? f.Coordinator : null;
            if (f.Actors != null && (f.Data == null || typeof(T) == typeof(TransformComponent) ||
                typeof(T) == typeof(HeroComponent))) return GetActorComponent<T>(f, e);
            if (typeof(T) == typeof(TransformComponent)) return null;
            if (f.Actors != null && e.Raw is >= 1 and <= 3)
            {
                if (typeof(T) == typeof(ActionComponent)) return &f.Actors[e.Raw].Action;
                if (typeof(T) == typeof(CharacterControllerComponent)) return &f.Actors[e.Raw].Controller;
            }
            if (typeof(T) == typeof(NpcAttachmentComponent))
            {
                if (f.Data == null) return null;
                if (e.Raw == 11)
                {
                    if (f.Data->BodyNpc.NpcData.m_index <= 0) return null;
                    return &f.Data->BodyNpc;
                }
                if (f.Number < f.NpcReady) return null;
                f.Data->Npc.NpcData.m_index = BattleAssets.HeadAttachment(f);
                return &f.Data->Npc;
            }
            if (typeof(T) == typeof(CharacterControllerComponent))
                return f.Number >= f.ControllerReady ? &f.Data->Controller : null;
            if (typeof(T) == typeof(ActionComponent))
                return f.Number < f.ActionReady ? null : e.Raw == 11 ? &f.Data->BodyAction : &f.Data->Action;
            if (typeof(T) == typeof(MinionComponent))
            {
                if (f.Number < f.MinionReady) return null;
                f.Data->Minion.SpawnTimestamp = new(f.NativeTime);
                return &f.Data->Minion;
            }
            if (typeof(T) == typeof(PhysicsComponent))
                return f.Number >= f.PhysicsReady ? &f.Data->Physics : null;
            if (typeof(T) == typeof(DamageReceiverComponent))
                return f.Number >= f.ReceiverReady ? &f.Data->Receiver : null;
            if (typeof(T) == typeof(PhysicsFlagsComponent))
                return f.Number >= f.FlagsReady ? &f.Data->Flags : null;
            throw new InvalidOperationException(typeof(T).Name);
        }

        internal static byte* Character(Frame f, EntityRef e, EcsAccess access) =>
            f.Number >= f.CharacterReady ? f.Data->Character : null;
        internal static AiControllerComponent* Ai(Frame f, EntityRef e, EcsAccess access) =>
            f.Pair != null ? e.Raw == 11 ? f.Number >= f.BodyReady ? &f.Pair->BodyAi : null :
                f.Number >= f.HeadReady ? &f.Pair->Ai : null :
            f.Actors != null ? ActorAi(f, e) : f.Number >= f.AiReady ? &f.Data->AI : null;
        internal static UnboundPolicy.State* CombatState(Frame f, EntityRef e, EcsAccess access,
            UnboundPolicy.State* initial = null) =>
            f.Number < f.BlockReady ? null :
            f.Pair != null ? PairState(f, e, access, initial) : f.Number >= f.AiReady ? &f.Data->State : null;

        internal static bool TryReadDamageReceiverList(Frame f, byte* character, out EntityRef* items, out int count)
        {
            count = f.Number >= f.ListReady ? 1 : 0;
            items = count == 1 ? &f.Data->Child : null;
            return count > 0;
        }
    }
}
