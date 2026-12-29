using System;
using Il2Cpp;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using static DarakDualBoss.SessionPolicy;
using static DarakDualBoss.UnboundPolicy;

namespace DarakDualBoss;

internal static unsafe partial class UnboundCombat
{
    private static DiagPolicy.ComboDiagWatch _comboDiag;

    internal static void ResetDiagnostics() => _comboDiag.Reset();

    internal static void Configure(ProjectileData orb, CascadeStaticData ring, CascadeStaticData pool)
    {
        // T-183's ContinuousAreaDamageData disappeared in OpenBeta. Both
        // donors now use a single DamageArea event on a native cascade.
        ConfigureArea(pool, 114688, 0, 162726, 32768);
        ConfigureArea(ring, 209715, 9830, 163840, 0);
        orb.ExplodeOnHit = ProjectileData.ExplodeOnHitFlags.None;
        orb.ExplodeOnExpiration = false;
        orb.OnStopInstantiation = default;
        orb.Mode = ProjectileMode.Linear;
        orb.Speed = FP.FromRaw(884736);
        orb.Gravity = FP.FromRaw(2 * One);
        orb.Lifetime = FP.FromRaw(170394);
        if (orb.StrikeDamageData?.Length != 1 || orb.StrikeDamageData[0].DamageSchool != DamageSchool.Plague)
            throw new InvalidOperationException("Unexpected sludge strike data.");
    }

    private static void ConfigureArea(CascadeStaticData data, long radius, long delay, long lifetime, long repeat)
    {
        if (data.Events?.Count != 1 || data.NumberOfInstances != 1 || data.NumberOfBranches != 1)
            throw new InvalidOperationException("Unexpected cascade layout.");
        var entry = data.Events[0];
        var settings = entry.Settings;
        if (entry.Event != CascadeEvent.InstanceActivated || settings.Reaction != CascadeReactionType.DamageArea ||
            settings.Damage.FriendlyFire || settings.Damage.Damage.DamageSchool != DamageSchool.Plague)
            throw new InvalidOperationException("Unexpected cascade damage.");
        data.EnableCulling = false;
        data.Radius.BaseRadius = FP.FromRaw(One);
        settings.DamageArea.Shape.Radius = FP.FromRaw(radius);
        var damage = settings.Damage;
        damage.IgnoreSelf = true;
        var strike = damage.Damage;
        strike.BasePoiseOffset = default;
        damage.Damage = strike;
        settings.Damage = damage;
        settings.DelayBeforeExecution = FP.FromRaw(delay);
        settings.ExecutionRepeatTime = FP.FromRaw(repeat);
        entry.Settings = settings;
        data.InstanceDuration = FP.FromRaw(lifetime);
    }

    internal static int Cast(ActionComponent* action, bool upper) =>
        ((int*)&action->CurrentExecutionRequestId)[upper ? 1 : 0];

    internal static void Bind(Frame f, EntityRef body, EntityRef head, bool plague)
    {
        // Both timelines use the same private NPC assets. Only logging depends
        // on verification, never an extra component write or reference count.
        if (!DarakMod.UseUnbound) return;
        bool bound = CombatBinding.Ensure(f, body, head, plague);
        if (f.IsVerified && DarakMod.Diagnostics)
            DarakMod.LogDiag($"[Darak/kit] bind frame={f.Number} body={body.Raw} head={head.Raw} plague={plague} bound={bound}");
        if (!bound && f.IsVerified)
            CombatLog.Warning("[Darak/kit] Controller storage unavailable. Will retry only missing private state.");
    }

    internal static void SurvivingBody(Frame f, EntityRef body)
    {
        if (!DarakMod.SurvivorEnrage || !Components.Alive(f, body)) return;
        var state = Components.CombatState(f, body, EcsAccess.Write);
        if (state == null || state->Partner == 0) return;
        bool alive = Components.Alive(f, new EntityRef { Raw = state->Partner });
        if (state->StartEnrage(true, true, alive))
        {
            if (DarakMod.BlindBody) state->Senses.LoseHead(f.Number);
            if (f.IsVerified) CombatLog.Enraged(f, body, false);
        }
        if (!state->Enraged || DarakMod.BlindBody) return;
        var action = (ActionComponent*)Components.Get<ActionComponent>(f, body);
        if (action == null || !TempoPolicy.Attacking(action->ActionLayerData.Id.Value)) return;
        Boost(f, body, SurvivorPolicy.FrenziedSpeed(false, true, false, DarakMod.Balanced));
    }

    internal static void Boost(Frame f, EntityRef entity, long speed)
    {
        if (speed <= One) return;
        var action = (ActionComponent*)Components.Get<ActionComponent>(f, entity, EcsAccess.Write);
        if (action != null && action->ActionCtx.SpeedScalar.RawValue > 0 &&
            action->ActionCtx.SpeedScalar.RawValue < speed) action->ActionCtx.SpeedScalar = FP.FromRaw(speed);
    }

    private static bool ActionLocked(ActionComponent* action) =>
        action->BlockActionExecution || (action->ExclusiveLayerMask & (1 << (int)ActionLayer.Action)) != 0;

    private static void UpdateDuoCombo(Frame f, EntityRef body, EntityRef head, bool blockCombo, bool phase2B,
        EntityRef target)
    {
        var bodyActionComp = (ActionComponent*)Components.Get<ActionComponent>(f, body);
        var headActionComp = (ActionComponent*)Components.Get<ActionComponent>(f, head);
        var headAi = Components.Ai(f, head, EcsAccess.Read);
        var headState = Components.CombatState(f, head, EcsAccess.Write);
        if (bodyActionComp == null || headActionComp == null || headAi == null || headState == null) return;

        long bodyAction = bodyActionComp->ActionLayerData.Id.Value;
        bool bodyUpper = bodyAction != 0;
        if (!bodyUpper) bodyAction = bodyActionComp->BaseLayerData.Id.Value;
        int bodyCast = Cast(bodyActionComp, bodyUpper);

        long headClip = headActionComp->ActionLayerData.Id.Value;
        if (headClip == 0) headClip = headActionComp->BaseLayerData.Id.Value;
        bool headBusy = TempoPolicy.Attacking(headClip) || headClip == EncounterPolicy.Throw;
        bool headHitReacting = EncounterPolicy.IsHitReaction(headClip);
        if (blockCombo)
        {
            var blockedKind = ComboPolicy.ClassifyBodyMove(bodyAction);
            headState->Duo.Rest(bodyAction, bodyCast, headBusy);
            if (DarakMod.Diagnostics && f.IsVerified && blockedKind != ComboPolicy.Kind.None && _comboDiag.ShouldLogBlocked(bodyCast))
                DarakMod.LogDiag($"[Darak/combo] frame={f.Number} blocked kind={blockedKind} body={DiagPolicy.ActionName(bodyAction)} cast={bodyCast} headBusy={headBusy} duoPhase={headState->Duo.Phase}");
            return;
        }

        var dest = Encounter.AimTarget(f, target, headAi->AttackTargetRef);
        if (dest == null)
        {
            headState->Duo.Rest(bodyAction, bodyCast, headBusy);
            return;
        }
        var source = (TransformComponent*)Components.Get<TransformComponent>(f, head);
        if (source == null) return;

        var origin = source->RawPosition;
        var point = dest->RawPosition;
        var aim = new Plane(point.X.RawValue - origin.X.RawValue, point.Z.RawValue - origin.Z.RawValue);
        long distance = aim.Length;

        byte prevPhase = headState->Duo.Phase;
        var prevKind = headState->Duo.ActiveKind;
        // A pending combo can wait inside its normal launch window. Do not
        // commit a cooldown, spike or attack while the native layer is locked.
        bool waiting = prevPhase == 1 && ActionLocked(headActionComp);
        var launch = headState->Duo.Step(f.Number, bodyAction, bodyCast, headBusy || waiting, headHitReacting,
            distance, DarakMod.Balanced, DarakMod.CooldownPercent, phase2B);
        if (DarakMod.Diagnostics && f.IsVerified)
        {
            if (prevPhase == 0 && headState->Duo.Phase == 1)
                DarakMod.LogDiag($"[Darak/combo] frame={f.Number} armed kind={headState->Duo.ActiveKind} body={DiagPolicy.ActionName(bodyAction)} cast={bodyCast} delay={ComboPolicy.DelayFrames(headState->Duo.ActiveKind)}f dist={distance / 65536f:F1}m p2b={phase2B}");
            else if (prevPhase == 1 && headState->Duo.Phase == 0 && launch.Response == ComboPolicy.HeadResponse.None)
                DarakMod.LogDiag($"[Darak/combo] frame={f.Number} expired kind={prevKind} headBusy={headBusy} headReact={headHitReacting} cancelledUntil={headState->Duo.CancelledUntil} dist={distance / 65536f:F1}m");
        }
        if (launch.Response == ComboPolicy.HeadResponse.None) return;

        if (launch.BonusSpike)
        {
            var cc = (CharacterControllerComponent*)Components.Get<CharacterControllerComponent>(f, target);
            var delta = cc == null ? default : cc->PositionDeltaBetweenFrames;
            var lead = new Plane(delta.X.RawValue, delta.Z.RawValue).Lead(distance, f.DeltaTime.RawValue,
                true, DarakMod.Balanced);
            var spikeAt = point;
            spikeAt.X.RawValue += lead.X;
            spikeAt.Z.RawValue += lead.Z;
            if (phase2B && launch.Kind is ComboPolicy.Kind.BurrowPinch or ComboPolicy.Kind.CrossLeap)
            {
                var fwd = new Plane(source->Forward.X.RawValue, source->Forward.Z.RawValue);
                var pincer = ComboPolicy.LateralSpikeOffset(aim, fwd, (bodyCast & 1) == 0 ? 1 : -1);
                spikeAt.X.RawValue += pincer.X;
                spikeAt.Z.RawValue += pincer.Z;
            }
            Place(f, head, spikeAt, BattleAssets.Require<DamageTotemEntityData>(f, TentaclePopup));
        }

        if (launch.Response is ComboPolicy.HeadResponse.Leap or ComboPolicy.HeadResponse.RangedSwipe)
        {
            long moveId = launch.Response == ComboPolicy.HeadResponse.Leap ? MovesPolicy.Leap : MovesPolicy.Swipe;
            var actionData = BattleAssets.Require<ActionData>(f, moveId);
            var aiWrite = Components.Ai(f, head, EcsAccess.Write);
            if (aiWrite != null && aiWrite->CombatActionAllowedFrame > f.Number)
                aiWrite->CombatActionAllowedFrame = f.Number;
            var actionWrite = (ActionComponent*)Components.Get<ActionComponent>(f, head, EcsAccess.Write);
            if (actionWrite != null)
                actionWrite->Execute(f, actionData, default, false, (int)ActionLayer.Action);
        }

        if (DarakMod.Diagnostics && f.IsVerified)
            DarakMod.LogDiag($"[Darak/combo] frame={f.Number} launch={launch.Kind} resp={launch.Response} dist={distance / 65536f:F1}m bonusRing={launch.BonusRing} bonusSpike={launch.BonusSpike} phase2B={phase2B} bHp={Components.HealthPercent(f, body)}% hHp={Components.HealthPercent(f, head)}%");
    }

    private static void Pursue(Frame f, EntityRef head, State* state, ActionComponent* action,
        AiControllerComponent* ai, bool paired, PairRhythmPolicy.Gates rhythm, EntityRef target)
    {
        bool reserved = rhythm.HoldHead || ActionLocked(action) ||
            (paired && (state->Duo.IsArmedOrActive || f.Number < state->Duo.CancelledUntil));
        long distance = -1;
        if (!reserved)
        {
            var from = (TransformComponent*)Components.Get<TransformComponent>(f, head);
            var to = Encounter.AimTarget(f, target, ai->AttackTargetRef);
            if (from != null && to != null)
                distance = new Plane(to->RawPosition.X.RawValue - from->RawPosition.X.RawValue,
                    to->RawPosition.Z.RawValue - from->RawPosition.Z.RawValue).Length;
        }
        long move = state->Chase.Step(f.TimeSinceStart.RawValue, action->BaseLayerData.Id.Value,
            action->ActionLayerData.Id.Value, reserved, ai->CombatActionAllowedFrame <= f.Number, distance,
            paired && DarakMod.PairRhythm, state->Enraged);
        move = rhythm.FollowUp(move, distance);
        if (move == 0) return;
        var data = BattleAssets.Require<ActionData>(f, move);
        var write = (ActionComponent*)Components.Get<ActionComponent>(f, head, EcsAccess.Write);
        if (write == null) return;
        write->Execute(f, data, default, false, (int)ActionLayer.Action);
        if (DarakMod.Diagnostics && f.IsVerified)
        {
            var check = (ActionComponent*)Components.Get<ActionComponent>(f, head);
            bool started = check != null && check->ActionLayerData.Id.Value == move;
            DarakMod.LogDiag($"[Darak/chase] frame={f.Number} request={DiagPolicy.ActionName(move)} started={started} range={distance / 65536f:F1}m afterLeap={rhythm.AfterLeap}");
        }
    }

    internal static void Update(Frame f, EntityRef body, EntityRef head, PairRhythmPolicy.Gates rhythm, EntityRef target)
    {
        bool bodyAlive = Components.Alive(f, body);
        if (bodyAlive)
        {
            var bodyAction = (ActionComponent*)Components.Get<ActionComponent>(f, body);
            if (bodyAction != null && TempoPolicy.Attacking(bodyAction->ActionLayerData.Id.Value))
                Boost(f, body, SurvivorPolicy.FrenziedSpeed(false, false, false, DarakMod.Balanced));
        }
        var state = Components.CombatState(f, head, EcsAccess.Write);
        if (state == null || (state->Partner != body.Raw && body.Raw != 0)) return;
        if (!bodyAlive)
        {
            // Solo Head Finale: drop any PairRhythm holds so aggressive solo pursuit takes over.
            rhythm = default;
            state->SoloHead();
        }
        if (state->StartEnrage(DarakMod.SurvivorEnrage, true, Components.Alive(f, new EntityRef { Raw = state->Partner })))
        {
            var at = (TransformComponent*)Components.Get<TransformComponent>(f, head);
            if (at != null) Area(f, head, at->RawPosition, Ring);
            if (f.IsVerified) CombatLog.Enraged(f, head, true);
            state = Components.CombatState(f, head, EcsAccess.Write);
            if (state == null) return;
        }
        if (DarakMod.SynapseEscalation && bodyAlive && !state->Enraged &&
            (state->SynapseFlags & SynapsePhase2B) == 0 &&
            (Components.IsHalfHealthOrBelow(f, body) || Components.IsHalfHealthOrBelow(f, head)))
        {
            state->SynapseFlags |= SynapsePhase2B;
            if (f.IsVerified) CombatLog.Escalated(f, body, head);
        }
        bool phase2B = (state->SynapseFlags & SynapsePhase2B) != 0;
        if (phase2B && bodyAlive)
        {
            // Keep body mirror synced even if its CombatState attached after head triggered.
            var bodyRead = Components.CombatState(f, body, EcsAccess.Read);
            if (bodyRead != null && (bodyRead->SynapseFlags & SynapsePhase2B) == 0)
            {
                var bodyState = Components.CombatState(f, body, EcsAccess.Write);
                if (bodyState != null) bodyState->SynapseFlags |= SynapsePhase2B;
                state = Components.CombatState(f, head, EcsAccess.Write);
                if (state == null) return;
            }
        }
        if (DarakMod.DuoCombos && bodyAlive)
        {
            UpdateDuoCombo(f, body, head, rhythm.BlockCombo, phase2B, target);
            state = Components.CombatState(f, head, EcsAccess.Write);
            if (state == null) return;
        }
        bool enraged = state->Enraged;
        var action = (ActionComponent*)Components.Get<ActionComponent>(f, head);
        var ai = Components.Ai(f, head, EcsAccess.Read);
        if (action == null || ai == null) return;
        long clip = action->ActionLayerData.Id.Value;
        bool upper = clip != 0;
        if (!upper) clip = action->BaseLayerData.Id.Value;
        if (clip is not (MovesPolicy.Swipe or MovesPolicy.Leap))
        {
            if (DarakMod.BlindBody) Pursue(f, head, state, action, ai, bodyAlive, rhythm, target);
            return;
        }
        if (DarakMod.BlindBody) state->Chase = default;
        var source = (TransformComponent*)Components.Get<TransformComponent>(f, head);
        if (source == null) return;
        var origin = source->RawPosition;
        var dest = Encounter.AimTarget(f, target, ai->AttackTargetRef);
        var point = dest == null ? default : dest->RawPosition;
        var aim = new Plane(point.X.RawValue - origin.X.RawValue, point.Z.RawValue - origin.Z.RawValue);
        long distance = dest == null ? -1 : aim.Length;
        int cast = Cast(action, upper);
        bool sameCast = state->Clip == clip && state->Cast == cast;
        state->Duo.ObserveHead(clip, sameCast);
        if (DarakMod.BlindBody && clip == MovesPolicy.Leap && distance > 0 &&
            !sameCast && action->ActionCtx.Time.RawValue < One / 5)
        {
            // Sample once at launch. Do not stretch the leap as the hero dodges.
            var write = (ActionComponent*)Components.Get<ActionComponent>(f, head, EcsAccess.Write);
            if (write != null) write->ActionCtx.RootMotionScale.Z = FP.FromRaw(BlindPolicy.Stride(clip, distance));
        }
        bool flank = !enraged && clip == MovesPolicy.Leap && !sameCast &&
            dest != null && SurvivorPolicy.Flank(aim, distance, dest->Forward.X.RawValue, dest->Forward.Z.RawValue);
        var due = state->Advance(clip, cast, action->ActionCtx.Time.RawValue, f.Number, distance, enraged,
            DarakMod.Balanced, state->Duo.ForcedRanged, state->Duo.BonusRing);
        if (!DarakMod.PoisonPool) due &= ~Effect.Pool;
        long speed = SurvivorPolicy.FrenziedSpeed(true, enraged, flank, DarakMod.Balanced);
        if (DarakMod.BlindBody)
            speed = Math.Max(speed, BlindPolicy.HeadSpeed(clip, action->ActionCtx.Time.RawValue, enraged));
        Boost(f, head, speed);
        if (due == Effect.None) return;

        // Snapshot all frame inputs before spawning anything. Creating entities
        // can invalidate pointers to components in the current storage block.
        var forward = source->Forward;
        if ((due & (Effect.Spit | Effect.Spike)) != 0)
        {
            var cc = (CharacterControllerComponent*)Components.Get<CharacterControllerComponent>(f, target);
            var delta = cc == null ? default : cc->PositionDeltaBetweenFrames;
            var lead = new Plane(delta.X.RawValue, delta.Z.RawValue).Lead(distance, f.DeltaTime.RawValue,
                (due & Effect.Spike) != 0, DarakMod.Balanced);
            point.X.RawValue += lead.X;
            point.Z.RawValue += lead.Z;
        }
        if ((due & Effect.Spit) != 0) Volley(f, head, target, origin, point, forward, enraged);
        if ((due & Effect.Ring) != 0) Area(f, head, origin, Ring);
        if ((due & Effect.Spike) != 0)
        {
            // OpenBeta DamageTotemEntityData initializes itself on creation.
            Place(f, head, point, BattleAssets.Require<DamageTotemEntityData>(f, TentaclePopup));
        }
        if ((due & Effect.Pool) != 0)
        {
            origin.X.RawValue += forward.X.RawValue * 3 / 5;
            origin.Z.RawValue += forward.Z.RawValue * 3 / 5;
            Area(f, head, origin, Pool);
        }
        if (DarakMod.Diagnostics && f.IsVerified)
            DarakMod.LogDiag($"[Darak/kit] frame={f.Number} clip={DiagPolicy.ActionName(clip)} cast={cast} dist={distance / 65536f:F1}m t={action->ActionCtx.Time.RawValue / 65536f:F2}s effects={due} enraged={enraged} flank={flank}");
    }

    internal static void Area(Frame f, EntityRef head, FPVector3 origin, long id)
    {
        var data = BattleAssets.Require<CascadeStaticData>(f, id);
        var spawned = Place(f, head, origin, data);
        if (spawned.Raw != 0) data.OnPlace(f, spawned, head, default);
    }

    // The OpenBeta dynamic path publishes OnEntityCreated and assigns an
    // action spawn ID to the view on both predicted and confirmed frames.
    internal static EntityRef Place(Frame f, EntityRef owner, FPVector3 at, EntityData data) =>
        InstantiationAPI.CreateDynamicEntity(f, owner, PredictedSpawnId.New(f, PredictedSpawnSource.SpawnFromAction),
            new EntityInstantiationParams { Data = data, Position = at });

    private static void Volley(Frame f, EntityRef head, EntityRef target, FPVector3 origin, FPVector3 point,
        FPVector3 forward, bool enraged)
    {
        var data = BattleAssets.Require<ProjectileData>(f, Orb);
        var aim = new Plane(point.X.RawValue - origin.X.RawValue, point.Z.RawValue - origin.Z.RawValue);
        long length = aim.Length;
        if (length < One / 20)
        {
            aim = new Plane(forward.X.RawValue, forward.Z.RawValue);
            length = aim.Length;
            if (length == 0) return;
        }
        long pitch = Math.Clamp((point.Y.RawValue - origin.Y.RawValue) * One / length + 2621, -One / 4, One / 4);
        long norm = new Plane(One, pitch).Length;
        foreach (var angle in Fan(enraged, DarakMod.Balanced))
        {
            long x = (aim.X * angle.Z + aim.Z * angle.X) / length;
            long z = (aim.Z * angle.Z - aim.X * angle.X) / length;
            var dir = new FPVector3
            {
                X = FP.FromRaw(x * One / norm), Y = FP.FromRaw(pitch * One / norm), Z = FP.FromRaw(z * One / norm)
            };
            var at = origin;
            at.X.RawValue += dir.X.RawValue * 7 / 10;
            at.Y.RawValue += 58982;
            at.Z.RawValue += dir.Z.RawValue * 7 / 10;
            var projectile = ProjectileUtils.Spawn(f, new SpawnProjectileParameters
            {
                Owner = head, ProjectileData = data, WorldPosition = at, Direction = dir,
                TargetRef = target, MultiDamageProxyScaler = FP.FromRaw(One),
                BalanceData = new RuntimeDamageBalanceData { KickbackModifier = FP.FromRaw(One) }
            }, PredictedSpawnId.New(f, PredictedSpawnSource.Projectile));
            if (projectile.Raw == 0) continue;
            ProjectileUtils.Release(f, new ReleaseProjectileParameters
            {
                Projectile = projectile, WorldStartPosition = at, InstigatorRef = head,
                TargetGroup = DamageTargetGroup.Enemies, Direction = dir, TargetRef = target,
                ForceLinearMode = true, DisableHoming = true
            });
        }
    }
}
