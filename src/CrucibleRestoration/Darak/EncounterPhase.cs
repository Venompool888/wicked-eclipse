using System;
using Il2CppQuantum;

namespace DarakDualBoss;

internal static unsafe partial class Encounter
{
    private struct TransformScope
    {
        public IntPtr Frame;
        public EncounterPolicy.Transformation Pair;
    }

    // Only the nested SpawnMinion call can use this. No pending entities are
    // carried across frames, coordinator instances, sessions or predictions.
    [ThreadStatic] private static TransformScope _scope;
    private static DiagPolicy.ThrottleGate _beginSkipGate;
    private static int _survivorMask = -1;

    private static EntityRef* Agents(AiCoordinatorComponent* c) => (EntityRef*)&c->_Agents_;

    private static void Begin(Frame __0, AiCoordinatorComponent* __1, out TransformScope __state)
    {
        __state = _scope;
        _scope = default;
        try
        {
            if (!_installed || __1 == null || __1->Phase != 1 || !EncounterPolicy.IsDarak(__1->StaticData.Id.Value)) return;
            if (!Session.CanTransform(__0))
            {
                if (DarakMod.Diagnostics && __0.IsVerified && _beginSkipGate.ShouldLog(__0.Number, 1, 300))
                    DarakMod.LogDiag($"[Darak/phase] Phase 1 transform skipped frame={__0.Number} {Session.Describe(__0)}");
                return;
            }
            if (!BattleAssets.Ready(__0))
            {
                if (__0.IsVerified) DarakMod.TryLogMissingAssets(__0.Number, __0.Game?.IsOffline);
                return;
            }
            var agents = Agents(__1);
            if (agents[2].Raw == 0)
            {
                _scope.Frame = __0.Pointer;
                _scope.Pair.Parent = agents[0].Raw;
            }
        }
        catch (Exception error) { DarakMod.Report("begin", error); }
    }

    private static void End(TransformScope __state) => _scope = __state;

    private static void BeforeSpawn(Frame __0, ref AssetRefNpcData __1, EntityRef __2, ref bool __4)
    {
        if (_scope.Frame == IntPtr.Zero || _scope.Frame != __0.Pointer) return;
        try
        {
            long orig = __1.Id.Value;
            long selected = _scope.Pair.Select(orig, __2.Raw, __4);
            if (selected == orig) return;
            if (_scope.Pair.BodyEntity == 0 && !BattleAssets.OwnsAssets(__0))
            {
                _scope = default;
                if (__0.IsVerified) DarakMod.TryLogMissingAssets(__0.Number, __0.Game?.IsOffline);
                return;
            }
            bool origPrimary = __4;
            // Leave native spawning, orientation and predicted spawn IDs intact.
            __1.Id.Value = selected;
            __4 = true;
            if (DarakMod.Diagnostics && __0.IsVerified)
                DarakMod.LogDiag($"[Darak/phase] Spawn rewrite frame={__0.Number} orig={orig} -> sel={selected} primary={origPrimary} parent={__2.Raw} plague={_scope.Pair.Plague}");
        }
        catch (Exception error)
        {
            _scope = default;
            DarakMod.Report("spawn", error);
        }
    }

    private static void AfterSpawn(Frame __0, AssetRefNpcData __1, EntityRef __2, EntityRef __result)
    {
        if (_scope.Frame == IntPtr.Zero || _scope.Frame != __0.Pointer) return;
        ulong prevBody = _scope.Pair.BodyEntity;
        ulong prevHead = _scope.Pair.HeadEntity;
        _scope.Pair.Accept(__1.Id.Value, __2.Raw, __result.Raw);
        if (DarakMod.Diagnostics && __0.IsVerified &&
            (prevBody != _scope.Pair.BodyEntity || prevHead != _scope.Pair.HeadEntity))
            DarakMod.LogDiag($"[Darak/phase] Spawn accepted frame={__0.Number} npc={__1.Id.Value} entity={__result.Raw} body={_scope.Pair.BodyEntity} head={_scope.Pair.HeadEntity}");
    }

    private static void Update(Frame __0, AiCoordinatorComponent* __1)
    {
        try
        {
            if (!_installed || __1 == null || __1->Phase != 2 ||
                !EncounterPolicy.IsDarak(__1->StaticData.Id.Value)) return;
            if (!BattleAssets.Ready(__0))
            {
                if (__0.IsVerified && Session.CanTransform(__0))
                    DarakMod.TryLogMissingAssets(__0.Number, __0.Game?.IsOffline);
                return;
            }
            var agents = Agents(__1);
            EntityRef parent = agents[0], body = agents[1], head = agents[2];
            bool justSpawned = _scope.Frame == __0.Pointer && _scope.Pair.BodyEntity == body.Raw &&
                EncounterPolicy.CanBind(__1->Phase, body.Raw, _scope.Pair.HeadEntity, head.Raw);
            if (justSpawned)
            {
                head.Raw = _scope.Pair.HeadEntity;
                // The native system has already written agent 1 in the same component.
                agents[2] = head;
                // Do not let the cloned combat tree pre-empt the native throw.
                // Physics and the action system still run while AI is dormant.
                HeadLanding.ProtectFlight(__0, head);
                UnboundCombat.Bind(__0, body, head, _scope.Pair.Plague);
                CombatBinding.AttachHead(__0, head);
                if (__0.IsVerified) CombatLog.Bound(__0, body, head, _scope.Pair.Plague);
            }
            else CombatBinding.ResolveMissing(__0, ref body, ref head);
            bool bodyAlive = Components.Alive(__0, body);
            bool headValid = IsHead(__0, head);
            bool headAlive = headValid && Components.Alive(__0, head);
            bool pending = !headValid && CombatBinding.AwaitingHead(__0, body, head, parent);
            if (!justSpawned && DarakMod.UseUnbound && headValid && (headAlive || bodyAlive))
            {
                try { CombatBinding.Ensure(__0, body, head); }
                catch (Exception error) { DarakMod.Report("repair-bind", error); }
            }
            if (!justSpawned && (headAlive || pending)) CombatBinding.AttachHead(__0, head);
            if (DarakMod.Diagnostics && __0.IsVerified)
            {
                int mask = (bodyAlive ? 1 : 0) | (headAlive ? 2 : 0);
                if (mask != _survivorMask)
                {
                    _survivorMask = mask;
                    DarakMod.LogDiag($"[Darak/phase] Alive state frame={__0.Number} body={body.Raw}({bodyAlive}) head={head.Raw}({headAlive}) bHp={Components.HealthPercent(__0, body)}% hHp={Components.HealthPercent(__0, head)}%");
                }
            }
            // Suppress acquisition even during the original throw, but never
            // replace the native spawn attack. Only drive an owned controller.
            bool blind = bodyAlive && DarakMod.BlindBody && BlindCombat.SuppressVision(__0, body);
            if (pending)
            {
                // Do not enrage the body or release the throw on an incomplete NPC.
                var state = Components.CombatState(__0, head, EcsAccess.Read);
                var cc = (CharacterControllerComponent*)Components.Get<CharacterControllerComponent>(__0, head);
                if (state != null ? state->Airborne : cc == null || cc->Data.Id.Value != BattleAssets.CombatController)
                    HeadLanding.ProtectFlight(__0, head);
                if (blind && !justSpawned) BlindCombat.Update(__0, body);
                return;
            }
            // Once bound, membership changes must not turn the pair off.
            // Recover both agents from the current rollback frame only.
            if (!headAlive)
            {
                if (!Components.IsDarakCombatant(__0, body)) return;
                if (DarakMod.UseUnbound) UnboundCombat.SurvivingBody(__0, body);
                if (blind) BlindCombat.Update(__0, body);
                else if (__0.Number % 12 == 0 && bodyAlive)
                    TryRecoverTarget(__0, body, body, head);
                return;
            }
            // The lower body owns its spawn delay. A missing head controller
            // or delayed physics must not leave both fighters dormant.
            var rhythm = blind && !justSpawned && DarakMod.PairRhythm
                ? Tempo.PairGates(__0, body, head) : default;
            if (blind && !justSpawned) BlindCombat.Update(__0, body, rhythm.HoldBody);
            if (!HeadLanding.Advance(__0, head, justSpawned, out bool promoted, body)) return;
            // Validate the current target on the release frame too. Only the
            // search for an absent target needs the slower scan cadence.
            bool search = !promoted || __0.Number % (DarakMod.BlindBody ? 6 : 12) == 0;
            var target = TryRecoverTarget(__0, head, body, head, search);
            if (!blind && bodyAlive) TryRecoverTarget(__0, body, body, head, search);
            try { if (target.IsValid) TurnDuringWindup(__0, head, target); }
            catch (Exception error) { DarakMod.Report("turn", error); }
            Tempo.Coordinate(__0, body, head, rhythm);
            if (DarakMod.UseUnbound) UnboundCombat.Update(__0, body, head, rhythm, target);
        }
        catch (Exception error) { DarakMod.Report("phase", error); }
    }

    private static bool TryPair(Frame f, EntityRef coordinator, out EntityRef body, out EntityRef head)
    {
        body = head = default;
        if (!BattleAssets.Ready(f)) return false;
        var c = (AiCoordinatorComponent*)Components.Get<AiCoordinatorComponent>(f, coordinator);
        if (c == null || c->Phase != 2 || !EncounterPolicy.IsDarak(c->StaticData.Id.Value)) return false;
        var agents = Agents(c);
        var parent = agents[0];
        body = agents[1];
        head = agents[2];
        CombatBinding.ResolveMissing(f, ref body, ref head);
        if (IsHead(f, head) || CombatBinding.AwaitingHead(f, body, head, parent)) return true;
        // Native cleanup may remove the dead head before the surviving body.
        // A slot occupied by a different entity must never reappear as a bar.
        head = default;
        return Components.IsDarakCombatant(f, body);
    }

    private static void CheckDefeat(BossBattleDirector __instance, Frame __0, ref bool __result)
    {
        try
        {
            if (__result && TryPair(__0, __instance, out var body, out var head))
            {
                bool bodyAlive = Components.Alive(__0, body);
                bool headAlive = Components.Alive(__0, head);
                __result = EncounterPolicy.CanFinish(__result, bodyAlive, headAlive);
                if (DarakMod.Diagnostics && __0.IsVerified)
                {
                    long key = (bodyAlive ? 1L : 0L) | (headAlive ? 2L : 0L) | (__result ? 4L : 0L);
                    if (_defeatGate.ShouldLog(__0.Number, key, 60))
                        DarakMod.LogDiag($"[Darak/defeat] frame={__0.Number} native=True final={__result} bodyAlive={bodyAlive} headAlive={headAlive}");
                }
            }
        }
        catch (Exception error) { DarakMod.Report("defeat", error); }
    }
}
