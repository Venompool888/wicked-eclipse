using Il2CppQuantum;

namespace DarakDualBoss;

internal static unsafe class Tempo
{
    private static DiagPolicy.TempoLogState _diag;
    private static DiagPolicy.StageWatch _stageWatch;
    private static DiagPolicy.IdleWatch _headIdle;

    internal static void ResetDiagnostics()
    {
        _diag.Reset();
        _stageWatch.Reset();
        _headIdle.Reset();
    }

    // Sample both actors before the blind planner can start another move.
    // All consumers below use the same decision for this simulation frame.
    internal static PairRhythmPolicy.Gates PairGates(Frame f, EntityRef body, EntityRef head)
    {
        var controller = (CharacterControllerComponent*)Components.Get<CharacterControllerComponent>(f, head);
        if (controller == null || controller->Data.Id.Value != BattleAssets.CombatController) return default;
        var a = (ActionComponent*)Components.Get<ActionComponent>(f, body);
        var b = (ActionComponent*)Components.Get<ActionComponent>(f, head);
        if (a == null || b == null) return default;
        long bodyClip = Action(a);
        long headClip = Action(b);
        int cast = UnboundCombat.Cast(b, b->ActionLayerData.Id.Value == headClip);
        var main = Components.CombatState(f, body, EcsAccess.Read);
        if (main == null || main->Partner != head.Raw || main->Enraged) return default;
        long now = f.TimeSinceStart.RawValue;
        var cue = main->Senses.Known(now);
        bool freshClue = cue == BlindPolicy.Signal.Relay && main->Senses.HasFreshClue(now);
        var state = Components.CombatState(f, head, EcsAccess.Write);
        if (state == null || state->Partner != body.Raw || state->Enraged) return default;
        bool headReacting = EncounterPolicy.IsHitReaction(headClip);
        bool bodyReacting = EncounterPolicy.IsHitReaction(bodyClip);
        bool phase2B = ((main->SynapseFlags | state->SynapseFlags) & 1) != 0;
        bool bodyHurt = (main->ExtraFlags & UnboundPolicy.ExtraBodyPainReflex) != 0;
        var prior = state->Rhythm.Stage;
        var gates = state->Rhythm.Step(f.Number, f.DeltaTime.RawValue, headClip, cast, bodyClip,
            cue != BlindPolicy.Signal.None, headReacting, bodyReacting, freshClue, phase2B,
            main->Senses.RelayEventSeq, bodyHurt);
        if (DarakMod.Diagnostics && f.IsVerified)
        {
            if (prior != state->Rhythm.Stage)
            {
                int prevFrames = _stageWatch.OnStageChange(f.Number);
                DarakMod.LogDiag($"[Darak/rhythm] frame={f.Number} {prior}->{state->Rhythm.Stage} prevDur={prevFrames / 60f:F2}s head={DiagPolicy.ActionName(headClip)} cast={cast} body={DiagPolicy.ActionName(bodyClip)} cue={cue} fresh={freshClue} hurt={bodyHurt} p2b={phase2B} holdHead={gates.HoldHead} holdBody={gates.HoldBody} blockCombo={gates.BlockCombo} bHp={Components.HealthPercent(f, body)}% hHp={Components.HealthPercent(f, head)}% poiseB={Components.SafeStaggerPercent(f, body)}% poiseH={Components.SafeStaggerPercent(f, head)}%");
            }
            else if (_stageWatch.ShouldLogFinishRelease(f.Number, state->Rhythm.Stage, gates.HoldHead))
            {
                DarakMod.LogDiag($"[Darak/rhythm] frame={f.Number} FinishHeadRelease stageDur={_stageWatch.CurrentStageFrames(f.Number) / 60f:F2}s body={DiagPolicy.ActionName(bodyClip)} head={DiagPolicy.ActionName(headClip)} bHp={Components.HealthPercent(f, body)}% hHp={Components.HealthPercent(f, head)}%");
            }
        }
        return gates;
    }

    internal static void Coordinate(Frame frame, EntityRef body, EntityRef head, PairRhythmPolicy.Gates rhythm)
    {
        bool paired = Components.Alive(frame, body);
        bool unbound = DarakMod.UseUnbound;
        if (!paired && !unbound) return;
        var main = Components.Ai(frame, body, EcsAccess.Read);
        var second = Components.Ai(frame, head, EcsAccess.Read);
        var a = (ActionComponent*)Components.Get<ActionComponent>(frame, body);
        var b = (ActionComponent*)Components.Get<ActionComponent>(frame, head);
        var spawn = (MinionComponent*)Components.Get<MinionComponent>(frame, head);
        if ((paired && (main == null || a == null)) || second == null || b == null || spawn == null) return;

        var bodyState = paired ? Read(frame, main, a) : default;
        var headState = Read(frame, second, b);
        TempoPolicy.Gates gates;
        if (unbound)
        {
            if (DarakMod.Balanced)
            {
                var headCombat = Components.CombatState(frame, head, EcsAccess.Write);
                if (headCombat != null)
                {
                    int breather = headCombat->Recovery.HeadBreather(frame.Number, frame.DeltaTime.RawValue,
                        headState.Action, headCombat->Enraged, DarakMod.CooldownPercent);
                    if (breather > headState.Allowed)
                    {
                        Defer(frame, head, breather);
                        headState = headState with { Allowed = breather };
                    }
                }
            }
            // Apply the native rest gate last so even the aggressive preset
            // with a zero idle cap cannot erase it in the same frame.
            gates = ReleaseIdleGates(frame, body, head, paired, bodyState, headState);
            int until = rhythm.HeadGate(frame.Number, gates.Head);
            if (until > gates.Head)
            {
                Defer(frame, head, until);
                gates = gates with { Head = until };
            }
        }
        else
        {
            gates = TempoPolicy.Decide(frame.Number, frame.TimeSinceStart.RawValue, frame.DeltaTime.RawValue,
                spawn->SpawnTimestamp.RawValue, bodyState, headState, paired);
            if (gates.Body > bodyState.Allowed) Defer(frame, body, gates.Body);
            if (gates.Head > headState.Allowed) Defer(frame, head, gates.Head);
        }
        if (DarakMod.Diagnostics && frame.IsVerified)
        {
            bool headIdle = !TempoPolicy.Attacking(headState.Action) &&
                !EncounterPolicy.IsHitReaction(headState.Action) && headState.Action != EncounterPolicy.Throw;
            int headIdleDur = _headIdle.Update(frame.Number, headIdle);
            if (headIdleDur > 0)
            {
                var headCombat = Components.CombatState(frame, head, EcsAccess.Read);
                var target = second->AttackTargetRef;
                float hDist = Components.DistanceMeters(frame, head, target);
                string stage = headCombat != null ? headCombat->Rhythm.Stage.ToString() : "none";
                byte duoPhase = headCombat != null ? headCombat->Duo.Phase : (byte)0;
                int gateRem = gates.Head - frame.Number;
                DarakMod.LogDiag($"[Darak/idle] frame={frame.Number} who=head dur={headIdleDur / 60f:F2}s paired={paired} stage={stage} holdH={rhythm.HoldHead} gateRem={gateRem}f target={headState.HasTarget} hDist={hDist:F1}m bAct={DiagPolicy.ActionName(bodyState.Action)} act={DiagPolicy.ActionName(headState.Action)} blocked={b->BlockActionExecution} excl={(b->ExclusiveLayerMask & (1 << (int)ActionLayer.Action)) != 0} duoPhase={duoPhase} hHp={Components.HealthPercent(frame, head)}%");
            }
            if (_diag.ShouldLog(frame.Number, paired, bodyState.Action, headState.Action,
                    bodyState.HasTarget, headState.HasTarget, gates.Body, gates.Head))
            {
                var target = second->AttackTargetRef;
                int bHp = paired ? Components.HealthPercent(frame, body) : 0;
                int hHp = Components.HealthPercent(frame, head);
                float bDist = paired ? Components.DistanceMeters(frame, body, target) : -1f;
                float hDist = Components.DistanceMeters(frame, head, target);
                float pairDist = paired ? Components.DistanceMeters(frame, body, head) : -1f;
                var headCombat = Components.CombatState(frame, head, EcsAccess.Read);
                string stage = headCombat != null ? headCombat->Rhythm.Stage.ToString() : "none";
                DarakMod.Record(frame.Number, frame.ActivePlayerCount, paired, bodyState, headState, gates,
                    $"bHp={bHp}% hHp={hHp}% bDist={bDist:F1}m hDist={hDist:F1}m pair={pairDist:F1}m stage={stage}");
            }
        }
    }

    private static TempoPolicy.Gates ReleaseIdleGates(Frame frame, EntityRef body, EntityRef head,
        bool paired, TempoPolicy.Fighter bodyState, TempoPolicy.Fighter headState)
    {
        int bodyAllowed = bodyState.Allowed;
        int headAllowed = headState.Allowed;
        if (paired && bodyState.HasTarget && !TempoPolicy.Attacking(bodyState.Action) &&
            !EncounterPolicy.IsHitReaction(bodyState.Action))
        {
            var state = Components.CombatState(frame, body, EcsAccess.Read);
            bool enraged = state != null && state->Enraged;
            int wait = UnboundPolicy.MaxIdleWaitFrames(false, DarakMod.Balanced, enraged);
            if (DarakMod.Balanced) wait = UnboundPolicy.Scale(wait, DarakMod.CooldownPercent);
            int cap = (int)System.Math.Min(int.MaxValue, frame.Number + (long)wait);
            if (bodyAllowed > cap)
            {
                ClampAllowed(frame, body, cap);
                bodyAllowed = cap;
            }
        }
        if (headState.HasTarget && !TempoPolicy.Attacking(headState.Action) &&
            !EncounterPolicy.IsHitReaction(headState.Action))
        {
            var state = Components.CombatState(frame, head, EcsAccess.Read);
            bool enraged = state != null && state->Enraged;
            int wait = UnboundPolicy.MaxIdleWaitFrames(true, DarakMod.Balanced, enraged);
            if (DarakMod.Balanced) wait = UnboundPolicy.Scale(wait, DarakMod.CooldownPercent);
            if (DarakMod.BlindBody) wait = BlindPolicy.PursuitWait(wait, frame.DeltaTime.RawValue);
            int cap = (int)System.Math.Min(int.MaxValue, frame.Number + (long)wait);
            if (headAllowed > cap)
            {
                ClampAllowed(frame, head, cap);
                headAllowed = cap;
            }
        }
        return new TempoPolicy.Gates(bodyAllowed, headAllowed);
    }

    private static void ClampAllowed(Frame f, EntityRef entity, int cap)
    {
        var ai = Components.Ai(f, entity, EcsAccess.Write);
        if (ai != null && ai->CombatActionAllowedFrame > cap) ai->CombatActionAllowedFrame = cap;
    }

    private static long Action(ActionComponent* actions)
    {
        long action = actions->ActionLayerData.Id.Value;
        if (!TempoPolicy.Attacking(action) && !EncounterPolicy.IsHitReaction(action))
            action = actions->BaseLayerData.Id.Value;
        return action;
    }

    private static TempoPolicy.Fighter Read(Frame f, AiControllerComponent* ai, ActionComponent* actions)
    {
        return new TempoPolicy.Fighter(Action(actions), actions->LastAttackFrame, actions->LastActionTimestamp.RawValue,
            ai->CombatActionAllowedFrame, Components.Alive(f, ai->AttackTargetRef));
    }

    private static void Defer(Frame f, EntityRef entity, int until)
    {
        // Acquire write access so FastCopy includes this change on rollback.
        var ai = Components.Ai(f, entity, EcsAccess.Write);
        if (ai != null && ai->CombatActionAllowedFrame < until) ai->CombatActionAllowedFrame = until;
    }
}
