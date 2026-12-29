using System;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using static DarakDualBoss.BlindPolicy;
using static DarakDualBoss.UnboundPolicy;

namespace DarakDualBoss;

internal static unsafe class BlindCombat
{
    private static DiagPolicy.IdleWatch _bodyIdle;

    internal static void ResetDiagnostics() => _bodyIdle.Reset();

    private static Point Snapshot(FPVector3 p) => new(p.X.RawValue, p.Y.RawValue, p.Z.RawValue);
    private static FPVector3 Vector(Point p) => new(FP.FromRaw(p.X), FP.FromRaw(p.Y), FP.FromRaw(p.Z));

    internal static void OnHit(Frame f, EntityRef body, bool fromHead, EntityRef hero, FPVector3 point)
    {
        long now = f.TimeSinceStart.RawValue;
        var state = Components.CombatState(f, body, EcsAccess.Write);
        if (state == null) return;
        if (fromHead && !state->Senses.CanSampleRelay(now))
        {
            if (DarakMod.Diagnostics && f.IsVerified && state->Senses.IsBlinded(now))
                DarakMod.LogDiag($"[Darak/senses] frame={f.Number} blinded=true blindRem={state->Senses.BlindRemaining(now) / 65536f:F2}s relay=suppressed");
            return;
        }
        bool selected = state->SenseHit(now, DarakMod.MemoryDuration,
            fromHead, hero.Raw, Snapshot(point), false, out bool relaySound);
        if (relaySound)
        {
            var head = new EntityRef { Raw = state->Partner };
            var headState = Components.CombatState(f, head, EcsAccess.Write);
            if (headState != null) unchecked { headState->RelaySeq++; }
        }
        if (selected && DarakMod.Diagnostics && f.IsVerified)
            DarakMod.LogDiag($"[Darak/senses] frame={f.Number} cue={(fromHead ? "relay" : "contact")} blinded={state->Senses.IsBlinded(now)} relaySeq={state->Senses.RelayEventSeq}");
    }

    internal static void OnDamagedByHero(Frame f, EntityRef body, EntityRef hero, FPVector3 point)
    {
        long now = f.TimeSinceStart.RawValue;
        var state = Components.CombatState(f, body, EcsAccess.Write);
        if (state == null) return;
        if (!state->SenseHit(now, DarakMod.MemoryDuration, false, hero.Raw, Snapshot(point), true, out _)) return;
        if (DarakMod.Diagnostics && f.IsVerified)
            DarakMod.LogDiag($"[Darak/senses] frame={f.Number} cue=hurt pain=true blinded={state->Senses.IsBlinded(now)} exhausted={state->Senses.IsExhausted(now)} nextIn={state->Senses.NextActionDelay(now) / 65536f:F2}s");
    }

    internal static bool SuppressVision(Frame f, EntityRef body)
    {
        var state = Components.CombatState(f, body, EcsAccess.Read);
        if (state == null || state->Partner == 0) return false;
        var ai = Components.Ai(f, body, EcsAccess.Write);
        if (ai == null) return false;
        ai->Flags |= AiFlags.DisablePerception | AiFlags.DisableController;
        if (ai->AttackTargetRef.IsValid) ai->UnsetAttackTarget(f);
        return true;
    }

    internal static void Update(Frame f, EntityRef body, bool hold = false)
    {
        try { Drive(f, body, hold); }
        catch (Exception error) { DarakMod.Report("blind-body", error); }
    }

    private static void Drive(Frame f, EntityRef body, bool hold)
    {
        var state = Components.CombatState(f, body, EcsAccess.Write);
        var action = (ActionComponent*)Components.Get<ActionComponent>(f, body);
        if (state == null || action == null) return;
        long now = f.TimeSinceStart.RawValue;
        // Some native actions initialize their scalar after Execute. Keep the
        // rate chosen at launch even if another hit arrives during the swing.
        long clip = action->ActionLayerData.Id.Value;
        if (clip != MovesPolicy.TransformAttack && TempoPolicy.Attacking(clip))
            UnboundCombat.Boost(f, body, Speed(state->Senses.Frenzy, state->BodyCue));
        if (state->Senses.Frenzy)
        {
            if (f.Number % 4 == 0 && state->Senses.Listening(now))
            {
                try { Listen(f, body, now); }
                catch (Exception error) { DarakMod.Report("listen", error); }
            }
            int spike = state->Senses.Spike(action->ActionLayerData.Id.Value, UnboundCombat.Cast(action, true),
                action->ActionCtx.Time.RawValue, action->ActionCtx.WasParried);
            if (spike != 0)
            {
                // Lock the wave before the first telegraph. A later hit can
                // inform the next rush but cannot move this wave.
                if (!action->ActionCtx.TargetPosition.HasValue)
                {
                    if (DarakMod.Diagnostics && f.IsVerified)
                        DarakMod.LogDiag($"[Darak/senses] frame={f.Number} spike={spike} skipped: no cast point");
                    return;
                }
                var dir = action->ActionCtx.Direction;
                var castPoint = Snapshot(action->ActionCtx.TargetPosition.Value);
                var center = state->Senses.WaveOrigin(now, castPoint);
                if (center != castPoint)
                {
                    var write = (ActionComponent*)Components.Get<ActionComponent>(f, body, EcsAccess.Write);
                    if (write == null) return;
                    write->ActionCtx.TargetPosition = Vector(center);
                }
                var at = SpikePoint(center, new Plane(dir.X.RawValue, dir.Z.RawValue), spike);
                var popup = BattleAssets.Require<DamageTotemEntityData>(f, SessionPolicy.TentaclePopup);
                var spawned = UnboundCombat.Place(f, body, Vector(at), popup);
                if (DarakMod.Diagnostics && f.IsVerified)
                    DarakMod.LogDiag($"[Darak/senses] frame={f.Number} spike={spike} spawned={spawned.IsValid} redirected={center != castPoint}");
                return;
            }
        }
        bool idle = Idle(action->BaseLayerData.Id.Value, action->ActionLayerData.Id.Value,
            action->BlockActionExecution, (action->ExclusiveLayerMask & (1 << (int)ActionLayer.Action)) != 0);
        bool wasExhausted = DarakMod.Diagnostics && f.IsVerified && state->Senses.IsExhausted(now);
        bool ready = state->Senses.Ready(now, idle);
        if (DarakMod.Diagnostics && f.IsVerified && !wasExhausted && state->Senses.IsExhausted(now))
            DarakMod.LogDiag($"[Darak/senses] frame={f.Number} whiffExhaustion=true nextIn={state->Senses.NextActionDelay(now) / 65536f:F2}s cue={state->Senses.Known(now)}");
        if (!ready || hold)
        {
            if (DarakMod.Diagnostics && f.IsVerified)
            {
                int idleDur = _bodyIdle.Update(f.Number, idle);
                if (idleDur > 0)
                    DarakMod.LogDiag($"[Darak/idle] frame={f.Number} who=body dur={idleDur / 60f:F2}s hold={hold} ready={ready} waking={state->Senses.IsWaking(now)} exhausted={state->Senses.IsExhausted(now)} nextIn={state->Senses.NextActionDelay(now) / 65536f:F2}s cue={state->Senses.Known(now)} pain={(state->ExtraFlags & UnboundPolicy.ExtraBodyPainReflex) != 0} blinded={state->Senses.IsBlinded(now)} blocked={action->BlockActionExecution} excl={(action->ExclusiveLayerMask & (1 << (int)ActionLayer.Action)) != 0} act={DiagPolicy.ActionName(clip)} base={DiagPolicy.ActionName(action->BaseLayerData.Id.Value)} bHp={Components.HealthPercent(f, body)}%");
            }
            return;
        }

        var source = (TransformComponent*)Components.Get<TransformComponent>(f, body);
        if (source == null) return;
        Point origin = Snapshot(source->RawPosition);
        Point? partner = null;
        if (state->Senses.Known(now) == Signal.None)
        {
            var head = new EntityRef { Raw = state->Partner };
            if (Components.Alive(f, head))
            {
                var other = (TransformComponent*)Components.Get<TransformComponent>(f, head);
                if (other != null) partner = Snapshot(other->RawPosition);
            }
        }
        var plan = state->Senses.Plan(now, body.Raw, origin, partner);
        var offset = new Plane(plan.At.X - origin.X, plan.At.Z - origin.Z);
        long distance = offset.Length;
        var facing = source->Forward;
        // Turn clips supply their own yaw. A zero-distance hit keeps the
        // original facing instead of normalizing a zero vector.
        if (distance > One / 10 && !IsTurn(plan.Clip))
            facing = new FPVector3(FP.FromRaw(offset.X * One / distance), default, FP.FromRaw(offset.Z * One / distance));

        var data = BattleAssets.Require<ActionData>(f, plan.Clip);
        var writable = (ActionComponent*)Components.Get<ActionComponent>(f, body, EcsAccess.Write);
        if (writable == null) return;
        writable->Execute(f, data, default, false, (int)ActionLayer.Action);
        // Execute can move frame storage or reject a request. Never write
        // into the active hit reaction or a replacement action.
        writable = (ActionComponent*)Components.Get<ActionComponent>(f, body, EcsAccess.Write);
        bool started = writable != null && writable->ActionLayerData.Id.Value == plan.Clip;
        state = Components.CombatState(f, body, EcsAccess.Write);
        if (state == null) return;
        state->Senses.Launched(now, started, plan.Clip, started ? UnboundCombat.Cast(writable, true) : 0);
        bool hadPain = (state->ExtraFlags & UnboundPolicy.ExtraBodyPainReflex) != 0;
        if (started)
        {
            state->ExtraFlags &= unchecked((byte)~UnboundPolicy.ExtraBodyPainReflex);
            state->BodyCue = plan.Cue;
            writable->ActionCtx.Target = default;
            writable->ActionCtx.AimRef = default;
            writable->ActionCtx.TargetPosition = Vector(plan.At);
            writable->ActionCtx.Direction = writable->ActionCtx.InputDirection = facing;
            if (plan.Clip is ComboPolicy.BodyLeap or ComboPolicy.MultiSlam)
                writable->ActionCtx.RootMotionScale.Z = FP.FromRaw(Stride(plan.Clip, distance));
            long speed = Speed(state->Senses.Frenzy, plan.Cue);
            if (speed > One && writable->ActionCtx.SpeedScalar.RawValue > 0)
                writable->ActionCtx.SpeedScalar.RawValue = Math.Max(writable->ActionCtx.SpeedScalar.RawValue, speed);
            var transform = (TransformComponent*)Components.Get<TransformComponent>(f, body, EcsAccess.Write);
            if (transform != null && !IsTurn(plan.Clip)) transform->Forward = facing;
        }
        if (DarakMod.Diagnostics && f.IsVerified)
        {
            if (started) _bodyIdle.Update(f.Number, false);
            DarakMod.LogDiag($"[Darak/senses] frame={f.Number} cue={plan.Cue} move={DiagPolicy.ActionName(plan.Clip)} started={started} pain={hadPain} blinded={state->Senses.IsBlinded(now)} frenzy={state->Senses.Frenzy} bHp={Components.HealthPercent(f, body)}% range={distance / 65536f:F1}m stride={Stride(plan.Clip, distance) / 65536f:F2} speed={Speed(state->Senses.Frenzy, plan.Cue) / 65536f:F2} regroup={partner.HasValue}");
        }
    }

    private static void Listen(Frame f, EntityRef body, long now)
    {
        var source = (TransformComponent*)Components.Get<TransformComponent>(f, body);
        if (source == null) return;
        var origin = Snapshot(source->RawPosition);
        var roster = RuntimeCharacterDataAPI.FindAllActiveCharacters(f);
        long nearest = 0;
        ulong heard = 0;
        Point point = default;
        int count = roster.Count();
        for (int i = 0; i < count; i++)
        {
            var character = roster.GetCharacterRef(i);
            if (!character.IsValid) continue;
            var hero = RuntimeCharacterDataAPI.GetCharacterHero(f, character);
            if (!Encounter.CanFight(f, hero, character)) continue;
            bool sprint = ApplyStatusOnSprintModifier.IsSprinting(f, hero);
            var action = (ActionComponent*)Components.Get<ActionComponent>(f, hero);
            bool roll = !sprint && action != null &&
                action->IsSectionActive(f, hero, QuantumActionSectionId.RollMidSection);
            if (!sprint && !roll) continue;
            if (!BossBattleAPI.IsHeroInBossBattle(f, hero, out var battle) || battle == null ||
                !BossBattleDirector.IsActiveState(battle.GetBattleState(f)) ||
                !battle.GetEngagedCharacters(f).Has(character) ||
                !Encounter.TryPair(f, battle, out var main, out _) || main != body) continue;
            var actor = (TransformComponent*)Components.Get<TransformComponent>(f, hero);
            if (actor == null) continue;
            Point candidate = Snapshot(actor->RawPosition);
            long square = EncounterPolicy.TargetDistanceSquared(origin.X, origin.Z, candidate.X, candidate.Z);
            if (square < 0 || !Audible(sprint, roll, square) ||
                !EncounterPolicy.PreferTarget(hero.Raw, square, heard, nearest)) continue;
            (heard, point, nearest) = (hero.Raw, candidate, square);
        }
        if (heard == 0) return;
        var state = Components.CombatState(f, body, EcsAccess.Write);
        if (state == null || !state->Senses.Hear(now, heard, point)) return;
        unchecked { state->NoiseSeq++; }
        if (DarakMod.Diagnostics && f.IsVerified)
            DarakMod.LogDiag($"[Darak/senses] frame={f.Number} cue=noise");
    }

    private static bool IsTurn(long clip)
    {
        foreach (var turn in MovesPolicy.Turns)
            if (clip == turn.Id) return true;
        return false;
    }
}
