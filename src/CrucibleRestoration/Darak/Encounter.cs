using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Il2Cpp;
using Il2CppMoon.Collections;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using MelonLoader;
using BossList = Il2CppSystem.Collections.Generic.List<Il2CppQuantum.EntityRef>;

namespace DarakDualBoss;

internal static unsafe partial class Encounter
{
    private static bool _installed;
    private static DiagPolicy.ThrottleGate _defeatGate;
    private static DiagPolicy.ThrottleGate _turnGate;
    private static DiagPolicy.ThrottleGate _projVelocityGate;
    private static int _projProbeLogs;

    internal static void ResetDiagnostics()
    {
        _beginSkipGate.Reset();
        HeadLanding.ResetDiagnostics();
        _defeatGate.Reset();
        _turnGate.Reset();
        _projVelocityGate.Reset();
        _projProbeLogs = 0;
        _survivorMask = -1;
    }

    internal static void ResetSession()
    {
        _scope = default;
        _propagatingParry = false;
    }

    internal static void Uninstall()
    {
        _installed = false;
        _scope = default;
        _propagatingParry = false;
    }

    internal static void Install(HarmonyLib.Harmony harmony)
    {
        var frame = typeof(Frame);
        Patch(typeof(RuntimeAssetResolutionContext), "TryFindWrapperOrLoadOp", typeof(bool),
            new[] { typeof(AssetGuid), typeof(bool), typeof(bool), typeof(AssetBase).MakeByRefType(),
                typeof(DenseStorageHandle).MakeByRefType() }, prefix: nameof(ResolvePrefab));
        Patch(typeof(InfiniteDungeonDirector), "GetAmountForEnemy", typeof(FP),
            new[] { frame, typeof(EntityRef), typeof(ViewSidePickupIntegerContentsType), typeof(InfiniteDungeonBalanceData) },
            prefix: nameof(BeforeAward));
        Patch(typeof(BossBattleDirector), "AllAssociatedEnemiesHaveDied", typeof(bool),
            new[] { frame }, postfix: nameof(CheckDefeat));
        Patch(typeof(BossBattleAPI), "GetValidBossesInZone", typeof(void),
            new[] { frame, typeof(int), typeof(BossList) }, postfix: nameof(CollectBosses));
        Patch(typeof(SpawningAPI), "SpawnMinion", typeof(EntityRef),
            new[] { frame, typeof(AssetRefNpcData), typeof(EntityRef), typeof(EntityRef), typeof(bool), typeof(PredictedSpawnId) },
            nameof(BeforeSpawn), nameof(AfterSpawn));
        Patch(typeof(AiCoordinatorSystem), "UpdateDarakMutant", typeof(void),
            new[] { frame, typeof(AiCoordinatorComponent*) }, nameof(Begin), nameof(Update), nameof(End));
        Patch(typeof(StatsComponent), "GetStat", typeof(FP),
            new[] { frame, typeof(EntityRef), typeof(StatType), typeof(StatModification) }, postfix: nameof(ScaleStat));
        Patch(typeof(FinisherPairedActionData), "CharacterAllowsFinisher", typeof(bool),
            new[] { frame, typeof(EntityRef), typeof(EntityRef) }, postfix: nameof(ProtectHead));
        // ExecuteHitReaction alone misses damage that causes no stagger.
        Patch(typeof(HitReactionResolverSystem), "Quantum_ISignalOnDamageResolved_OnDamageResolved", typeof(void),
            new[] { frame, typeof(Damage), typeof(DamageResponse) }, postfix: nameof(AfterDamage));
        Patch(typeof(HitReactionResolverSystem), "ExecuteHitReaction", typeof(void),
            new[] { frame, typeof(EntityRef), typeof(Damage), typeof(DamageResponse), typeof(HitReactionResolverSystem.HitReactionInfo) },
            postfix: nameof(AfterHitReaction));
        Patch(typeof(InitializeContentSystem), "OnInit", typeof(void), new[] { frame }, postfix: nameof(Init));
        _installed = true;
        // A missing optional probe on one peer must never remove gameplay hooks.
        if (DarakMod.Diagnostics)
        {
            try
            {
                Patch(typeof(OrbitingProjectileData), "UpdateReleasedProjectile", typeof(void),
                    new[] { frame, typeof(EntityRef), typeof(FP) }, prefix: nameof(BeforeOrbitingProjectileUpdate));
            }
            catch (Exception error) { DarakMod.Report("proj-probe-install", error); }
        }

        void Patch(Type type, string name, Type result, Type[] parameters,
            string prefix = null, string postfix = null, string finalizer = null)
        {
            var method = AccessTools.DeclaredMethod(type, name, parameters);
            if (method == null || method.ReturnType != result) throw new MissingMethodException(type.Name, name);
            harmony.Patch(method, Handler(prefix), Handler(postfix), finalizer: Handler(finalizer));
            if (HarmonyLib.Harmony.GetPatchInfo(method)?.Owners.Contains(harmony.Id) != true)
                throw new InvalidOperationException("Patch not registered for " + name);
        }
    }

    private static HarmonyMethod Handler(string name)
    {
        if (name == null) return null;
        var method = typeof(Encounter).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
        RuntimeHelpers.PrepareMethod(method.MethodHandle);
        return new HarmonyMethod(method);
    }

    private static void ResolvePrefab(ref AssetGuid __0)
    {
        if (_installed) __0.Value = SessionPolicy.Prefab(__0.Value);
    }

    private static bool BeforeAward(Frame __0, EntityRef __1, ref FP __result)
    {
        try
        {
            // The native body owns all trial drops. Do not draw a second
            // currency roll (or advance its RNG stream) for the extra enemy.
            if (!IsHead(__0, __1)) return true;
            __result = default;
            return false;
        }
        catch (Exception error) { DarakMod.Report("reward", error); return true; }
    }

    // OpenBeta added the attacker before the target in CharacterAllowsFinisher.
    private static void ProtectHead(Frame __0, EntityRef __2, ref bool __result)
    {
        try { if (_installed && DarakMod.UseUnbound && __result && IsHead(__0, __2)) __result = false; }
        catch (Exception error) { DarakMod.Report("finisher", error); }
    }

    private static void AfterDamage(Frame __0, Damage __1, DamageResponse __2)
    {
        if (!_installed || !DarakMod.BlindBody || __2.HealthLost.RawValue <= 0) return;
        try
        {
            if (BattleAssets.Ready(__0)) BlindDamage.Resolved(__0, __1, __2);
        }
        catch (Exception error) { DarakMod.Report("sense-hit", error); }
    }

    private static void Init(Frame __0)
    {
        if (!_installed) return;
        try
        {
            BattleAssets.Initialize(__0);
            bool ready = BattleAssets.Ready(__0);
            if (ready)
            {
                MelonLogger.Msg($"[Darak] Registered 19+{BattlePolicy.BuiltIn.HeadActions} actions. offline={__0.Game?.IsOffline} frame={__0.Number}.");
                DarakMod.LogRules();
            }
            else MelonLogger.Msg("[Darak] Content initialization skipped by session settings.");
            if (DarakMod.Diagnostics)
                DarakMod.LogDiag($"[Darak/init] ready={ready} useUnbound={DarakMod.UseUnbound} balanced={DarakMod.Balanced} {Session.Describe(__0)} frame={__0.Number}");
        }
        catch (Exception error) { DarakMod.Report("init", error); }
    }

    internal static bool IsHead(Frame frame, EntityRef entity)
    {
        if (entity.Raw == 0 || !BattleAssets.Ready(frame)) return false;
        var attachment = (NpcAttachmentComponent*)Components.Get<NpcAttachmentComponent>(frame, entity);
        return attachment != null && attachment->NpcData.m_index > 0 &&
            attachment->NpcData.Get(frame)?.Guid.Value is SessionPolicy.HeadNpc or SessionPolicy.PlagueHeadNpc;
    }

    private static void BeforeOrbitingProjectileUpdate(Frame __0, EntityRef __1, FP __2)
    {
        if (!_installed || !DarakMod.Diagnostics || !Components.ProbeReady || __0 == null || !__1.IsValid) return;
        try
        {
            var proj = (ProjectileComponent*)Components.Get<ProjectileComponent>(__0, __1, EcsAccess.Read);
            if (proj == null) return;
            long vx = proj->Velocity.X.RawValue;
            long vy = proj->Velocity.Y.RawValue;
            long vz = proj->Velocity.Z.RawValue;
            if (!DiagPolicy.IsAbnormalProjectileVelocity(vx, vy, vz)) return;
            if (_projProbeLogs >= 64 || !_projVelocityGate.ShouldLog(__0.Number, unchecked((long)__1.Raw), 10)) return;
            _projProbeLogs++;
            var tr = (TransformComponent*)Components.Get<TransformComponent>(__0, __1, EcsAccess.Read);
            var orb = (OrbitingProjectileComponent*)Components.Get<OrbitingProjectileComponent>(__0, __1, EcsAccess.Read);
            bool overflow = DiagPolicy.WillSqrMagnitudeOverflow(vx, vy, vz);
            string pos = tr == null
                ? "none"
                : $"{tr->RawPosition.X.AsFloat:F2},{tr->RawPosition.Y.AsFloat:F2},{tr->RawPosition.Z.AsFloat:F2}";
            string prev = $"{proj->PreviousPosition.X.AsFloat:F2},{proj->PreviousPosition.Y.AsFloat:F2},{proj->PreviousPosition.Z.AsFloat:F2}";
            string vel = $"{vx / 65536f:F1},{vy / 65536f:F1},{vz / 65536f:F1}";
            string orbInfo = orb == null
                ? "orb=none"
                : $"launched={(bool)orb->Launched} aim=(pending={(bool)orb->Aim.LaunchPending},tgt={orb->Aim.LaunchTarget.Raw},has={(bool)orb->Aim.HasAimPoint},pt={orb->Aim.AimPoint.X.AsFloat:F2},{orb->Aim.AimPoint.Y.AsFloat:F2},{orb->Aim.AimPoint.Z.AsFloat:F2})";
            string speedMult = proj->SpeedMultiplier.HasValue ? $"{proj->SpeedMultiplier.Value.AsFloat:F2}" : "none";
            DarakMod.LogDiag(
                $"[Darak/proj] f={__0.Number} v={__0.IsVerified} ent={__1.Raw} data={proj->Data.Id.Value} " +
                $"state={proj->State} st={proj->StateTime.AsFloat:F3} speedMult={speedMult} " +
                $"tgt={proj->Target.Raw} ovf={overflow} vel=({vel}) pos=({pos}) prev=({prev}) {orbInfo}");
        }
        catch (Exception error) { DarakMod.Report("proj-probe", error); }
    }

    private static void TurnDuringWindup(Frame f, EntityRef head, EntityRef approved)
    {
        var action = (ActionComponent*)Components.Get<ActionComponent>(f, head);
        if (action == null) return;
        long clip = action->ActionLayerData.Id.Value != 0
            ? action->ActionLayerData.Id.Value
            : action->BaseLayerData.Id.Value;
        long elapsed = action->ActionCtx.Time.RawValue;
        int degPerSec = EncounterPolicy.WindupTurnSpeedDeg(clip, elapsed);
        if (degPerSec <= 0) return;
        // Preserve the same turning arc in a shorter attack windup.
        if (DarakMod.BlindBody && action->ActionCtx.SpeedScalar.RawValue > UnboundPolicy.One)
            degPerSec = (int)(degPerSec * Math.Min(action->ActionCtx.SpeedScalar.RawValue,
                13 * UnboundPolicy.One / 10) / UnboundPolicy.One);

        var ai = Components.Ai(f, head, EcsAccess.Read);
        if (ai == null) return;
        var target = AimTarget(f, approved, ai->AttackTargetRef);
        var source = (TransformComponent*)Components.Get<TransformComponent>(f, head);
        if (target == null || source == null) return;
        var offset = target->Position2D - source->Position2D;
        if (offset.X.RawValue == 0 && offset.Y.RawValue == 0) return;
        var forward = source->GetForward2D();
        var aim = offset.Normalized;
        long dot = FPVector2.Dot(forward, aim).RawValue;
        if (dot >= 65500) return;
        if (dot <= -65500) aim = new FPVector2(-forward.Y, forward.X);

        // Steer only inside attack windup animations so the idle pose never spins in place.
        var next = FPVector2Extensions.RotateTowardsDirection(forward, aim, FP.FromRaw(degPerSec * f.DeltaTime.RawValue));
        source = (TransformComponent*)Components.Get<TransformComponent>(f, head, EcsAccess.Write);
        if (source != null)
        {
            source->Forward = new FPVector3(next.X, default, next.Y);
            if (DarakMod.Diagnostics && f.IsVerified && _turnGate.ShouldLog(f.Number, unchecked((long)head.Raw), 20))
                DarakMod.LogDiag($"[Darak/turn] frame={f.Number} clip={DiagPolicy.ActionName(clip)} t={elapsed / 65536f:F2}s dot={dot / 65536f:F2}");
        }
    }

    internal static bool TryPair(Frame f, BossBattleDirector battle, out EntityRef body, out EntityRef head)
    {
        body = head = default;
        if (battle == null || !BattleAssets.Ready(f)) return false;
        return TryPair(f, battle.GetAiCoordinator(f), out body, out head);
    }

    private static void CollectBosses(Frame __0, int __1, BossList __2)
    {
        try
        {
            if (__1 == 0 || __2 == null || !BattleAssets.Ready(__0) ||
                !BossBattleAPI.TryGetBossBattle(__0, __1, out var battle) || battle == null) return;
            CollectFromCoordinator(__0, battle.GetAiCoordinator(__0), __2);
        }
        catch (Exception error) { DarakMod.Report("list", error); }
    }

    internal static void CollectFromCoordinator(Frame frame, EntityRef coordinator, BossList output)
    {
        if (!TryPair(frame, coordinator, out var body, out var head)) return;
        bool bodyAlive = Components.Alive(frame, body);
        bool headAlive = Components.Alive(frame, head);
        output.Clear();
        if (bodyAlive) output.Add(body);
        if (headAlive) output.Add(head);
    }
}
