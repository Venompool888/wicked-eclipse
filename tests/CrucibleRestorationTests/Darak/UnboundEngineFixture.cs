using System;
using System.Collections.Generic;
using DarakDualBoss;
using Il2Cpp;
using Il2CppPhoton.Deterministic;

namespace Il2Cpp
{
    internal enum DamageSchool { Physical, Plague }
}

namespace Il2CppPhoton.Deterministic
{
    internal record struct FPVector3
    {
        public FP X, Y, Z;
        public FPVector3(FP x, FP y, FP z) => (X, Y, Z) = (x, y, z);
        public static implicit operator FPVector3((FP X, FP Z) pair) => new() { X = pair.X, Z = pair.Z };
    }
}

namespace Il2CppQuantum
{
    internal enum ActionLayer { Action = 1 }
    internal enum QuantumActionSectionId { RollMidSection }
    internal static unsafe class ApplyStatusOnSprintModifier
    {
        internal static bool IsSprinting(Frame f, EntityRef player) =>
            f.Actors != null && player.Raw is >= 1 and <= 3 && f.Actors[player.Raw].Sprinting;
    }
    internal enum ProjectileMode { Default, Linear }
    internal enum CascadeEvent { InstanceActivated }
    internal enum CascadeReactionType { DamageArea }
    internal enum DamageTargetGroup { None, Enemies }
    internal enum PredictedSpawnSource { Projectile, SpawnFromAction }

    internal struct ActionRuntime
    {
        public FP SpeedScalar, Time;
        public FPVector3 RootMotionScale;
        public FPVector3? TargetPosition;
        public FPVector3 Direction, InputDirection;
        public EntityRef Target, AimRef;
        public bool WasParried { get; set; }
    }

    internal struct ActionComponent
    {
        public ControllerRef BaseLayerData, ActionLayerData;
        public int CurrentExecutionRequestId, UpperRequestId;
        public ActionRuntime ActionCtx;
        public bool BlockActionExecution { get; set; }
        public int ExclusiveLayerMask { get; set; }
        public int LastAttackFrame { get; set; }
        public FP LastActionTimestamp { get; set; }
        public unsafe bool IsSectionActive(Frame f, EntityRef actor, QuantumActionSectionId section) =>
            f.Actors != null && actor.Raw is >= 1 and <= 3 && f.Actors[actor.Raw].Rolling;

        public unsafe void Execute(Frame f, ActionData data, int input, bool queued, int layer)
        {
            if (queued || layer != (int)ActionLayer.Action || BlockActionExecution ||
                (ExclusiveLayerMask & (1 << layer)) != 0)
                throw new InvalidOperationException("Unexpected action request");
            ++f.Data->Effects.Requests;
            if (data.Guid.Value is MovesPolicy.Swipe or MovesPolicy.Leap) ++f.Data->Effects.HeadRequests;
            f.Data->Effects.LastMove = data.Guid.Value;
            ActionLayerData.Id = data.Guid;
            UpperRequestId = f.Number;
            LastAttackFrame = f.Number;
            LastActionTimestamp = f.TimeSinceStart;
            ActionCtx.Time = default;
        }
    }

    internal class EntityData { internal long Id; }
    internal sealed class DamageTotemEntityData : EntityData { }
    internal sealed class Strike
    {
        public DamageSchool DamageSchool = DamageSchool.Plague;
        public FP BasePoiseOffset;
    }
    internal sealed class ProjectileData : EntityData
    {
        internal enum ExplodeOnHitFlags { None }
        public ExplodeOnHitFlags ExplodeOnHit;
        public bool ExplodeOnExpiration;
        public int OnStopInstantiation;
        public ProjectileMode Mode;
        public FP Speed, Gravity, Lifetime;
        public Strike[] StrikeDamageData = { new() };
    }
    internal sealed class TestDamage
    {
        public bool FriendlyFire { get; set; }
        public bool IgnoreSelf;
        public Strike Damage = new();
    }
    internal sealed class ShapeSettings { public FP Radius, BaseRadius; }
    internal sealed class TestArea { public ShapeSettings Shape = new(); }
    internal sealed class TestSettings
    {
        public CascadeReactionType Reaction { get; set; }
        public TestDamage Damage = new();
        public TestArea DamageArea = new();
        public FP DelayBeforeExecution, ExecutionRepeatTime;
    }
    internal sealed class TestEvent
    {
        public CascadeEvent Event { get; set; }
        public TestSettings Settings = new();
    }
    internal sealed class CascadeStaticData : EntityData
    {
        public int NumberOfInstances = 1, NumberOfBranches = 1;
        public List<TestEvent> Events = new() { new() };
        public ShapeSettings Radius = new();
        public bool EnableCulling = true;
        public FP InstanceDuration;

        public unsafe void OnPlace(Frame f, EntityRef spawned, EntityRef owner, int input)
        {
            ref var trace = ref f.Data->Effects;
            if (owner.Raw != 12 || spawned.Raw != (ulong)trace.Ids || Id != trace.LastAsset)
                throw new InvalidOperationException("Stale cascade");
            if (Id == SessionPolicy.Pool) { ++trace.Pools; trace.PoolFrame = f.Number; }
            else if (Id == SessionPolicy.Ring) { ++trace.Rings; trace.RingFrame = f.Number; }
            else throw new InvalidOperationException("Unexpected cascade");
        }
    }

    // Each simulated frame carries spawn counts, frame numbers, target,
    // the most recent placement and the last volley directions.
    internal struct EffectTrace
    {
        public int Ids, Requests, HeadRequests, Spawns, Released, Rings, Pools, Spikes;
        public int PoolFrame, RingFrame, ShotFrame, SpikeFrame;
        public long LastAsset, LastMove;
        public ulong LastTarget;
        public FPVector3 LastPoint, LastDirection, SpikePoint;
        public FPVector3 D0, D1, D2, D3, D4;
    }

    internal readonly record struct PredictedSpawnId(int Id, PredictedSpawnSource Source)
    {
        internal static unsafe PredictedSpawnId New(Frame f, PredictedSpawnSource source) =>
            new(++f.Data->Effects.Ids, source);
    }
    internal struct EntityInstantiationParams { internal EntityData Data; internal FPVector3 Position; }

    internal static unsafe class InstantiationAPI
    {
        internal static EntityRef CreateDynamicEntity(Frame f, EntityRef owner, PredictedSpawnId id,
            EntityInstantiationParams args)
        {
            ref var trace = ref f.Data->Effects;
            if (owner.Raw is not (11 or 12) || id.Id != trace.Ids || id.Source != PredictedSpawnSource.SpawnFromAction)
                throw new InvalidOperationException("Invalid spawn");
            trace.LastPoint = args.Position;
            trace.LastAsset = args.Data.Id;
            if (args.Data is DamageTotemEntityData && args.Data.Id == SessionPolicy.TentaclePopup)
            {
                ++trace.Spikes;
                trace.SpikeFrame = f.Number;
                trace.SpikePoint = args.Position;
            }
            return new((ulong)id.Id);
        }
    }

    internal struct RuntimeDamageBalanceData { public FP KickbackModifier; }
    internal struct SpawnProjectileParameters
    {
        public EntityRef Owner, TargetRef;
        public ProjectileData ProjectileData;
        public FPVector3 WorldPosition, Direction;
        public FP MultiDamageProxyScaler;
        public RuntimeDamageBalanceData BalanceData;
    }
    internal struct ReleaseProjectileParameters
    {
        public EntityRef Projectile, InstigatorRef, TargetRef;
        public FPVector3 WorldStartPosition, Direction;
        public DamageTargetGroup TargetGroup;
        public bool ForceLinearMode, DisableHoming;
    }

    internal static unsafe class ProjectileUtils
    {
        internal static EntityRef Spawn(Frame f, SpawnProjectileParameters args, PredictedSpawnId id)
        {
            ref var trace = ref f.Data->Effects;
            if (args.Owner.Raw != 12 || args.ProjectileData.Id != SessionPolicy.Orb || !args.TargetRef.IsValid ||
                id.Id != trace.Ids || id.Source != PredictedSpawnSource.Projectile || trace.Spawns != trace.Released)
                throw new InvalidOperationException("Invalid projectile spawn");
            ++trace.Spawns;
            trace.ShotFrame = f.Number;
            trace.LastTarget = args.TargetRef.Raw;
            trace.LastPoint = args.WorldPosition;
            trace.LastDirection = args.Direction;
            return new((ulong)id.Id);
        }

        internal static void Release(Frame f, ReleaseProjectileParameters args)
        {
            ref var trace = ref f.Data->Effects;
            if (args.Projectile.Raw != (ulong)trace.Ids || args.InstigatorRef.Raw != 12 ||
                args.TargetGroup != DamageTargetGroup.Enemies || !args.ForceLinearMode || !args.DisableHoming ||
                args.TargetRef.Raw != trace.LastTarget || args.Direction != trace.LastDirection ||
                args.WorldStartPosition != trace.LastPoint || trace.Released + 1 != trace.Spawns)
                throw new InvalidOperationException("Stale projectile release");
            switch (trace.Released++ % 5)
            {
                case 0: trace.D0 = args.Direction; break;
                case 1: trace.D1 = args.Direction; break;
                case 2: trace.D2 = args.Direction; break;
                case 3: trace.D3 = args.Direction; break;
                case 4: trace.D4 = args.Direction; break;
            }
        }
    }
}
