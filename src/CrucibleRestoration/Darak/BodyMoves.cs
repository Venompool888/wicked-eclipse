using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.AiControl;

namespace DarakDualBoss;

internal static class BodyMoves
{
    // Work only on deserialized copies. The test group repeats Tentacles,
    // while the plague variant omits the whole barrel group.
    internal static void Configure(Frame frame, DarakMutantAiControllerData ai)
    {
        var barrelSource = BattleAssets.Clone<DarakMutantAiControllerData>(frame, MovesPolicy.BodyAi);
        var barrels = barrelSource.ActionList.ActionGroups[3];
        CheckBarrels(frame, barrels);
        if (barrels.DebugParams != null) barrels.DebugParams.Mute = false;

        var original = ai.ActionList.ActionGroups;
        var main = original[1];
        var expanded = new Il2CppReferenceArray<ActionSelection>(main.Actions.Length + MovesPolicy.Turns.Length);
        var slots = expanded.Cast<Il2CppSystem.Array>();
        for (int i = 0; i < main.Actions.Length; i++) slots.SetValue(main.Actions[i], i);
        for (int i = 0; i < MovesPolicy.Turns.Length; i++)
            slots.SetValue(MakeTurn(frame, MovesPolicy.Turns[i]), main.Actions.Length + i);
        main.Actions = expanded;

        var groups = new Il2CppReferenceArray<ActionSelectionGroup>(4);
        var target = groups.Cast<Il2CppSystem.Array>();
        target.SetValue(original[0], 0);
        target.SetValue(main, 1);
        target.SetValue(original[2], 2);
        target.SetValue(barrels, 3);
        var ids = new List<long>();
        for (int i = 0; i < groups.Length; i++)
        {
            var group = groups[i];
            if (group.DebugParams?.Mute == true || group.DebugParams?.Solo == true)
                throw new InvalidOperationException("Unexpected Darak group flags.");
            foreach (var action in group.Actions)
                if (action.DebugParams?.Mute != true && action.DebugParams?.Solo != true) ids.Add(action.Data.Id.Value);
        }
        if (!MovesPolicy.Complete(ids)) throw new InvalidOperationException("Unexpected Darak move list.");
        ai.ActionList.ActionGroups = groups;

        if (DarakMod.UseUnbound)
        {
            if (ai.CombatConfig != null) ai.CombatConfig.FirstCombatActionDelay = default;
            for (int g = 0; g < groups.Length; g++)
            {
                var actions = groups[g].Actions;
                for (int a = 0; a < actions.Length; a++)
                {
                    var cd = actions[a].SelectionParams.Cooldown;
                    var baseCd = cd.BaseCooldown;
                    long scaled = UnboundPolicy.ScaleBodyCooldown(baseCd.BaseValue.RawValue,
                        DarakMod.Balanced, DarakMod.CooldownPercent);
                    if (scaled != baseCd.BaseValue.RawValue)
                    {
                        baseCd.BaseValue = FP.FromRaw(scaled);
                        cd.BaseCooldown = baseCd;
                    }
                }
            }
        }
    }

    private static void CheckBarrels(Frame f, ActionSelectionGroup group)
    {
        // Preserve the native search, angular checks, target distance, shared
        // cooldown events and baked projectile. No fabricated barrel or target.
        var gates = group.Conditions;
        if (group.Actions.Length != 4 || gates.Length != 3 ||
            gates[0].Parameter != ConditionType.DarakMutantBarrelDir ||
            gates[1].Parameter != ConditionType.Angle || gates[1].Fp0.RawValue != 120L << 16 ||
            gates[2].Parameter != ConditionType.Distance || gates[2].Fp0.RawValue != 7L << 16 ||
            gates[2].Fp1.RawValue != 18L << 16)
            throw new InvalidOperationException("Unexpected barrel requirements.");
        foreach (var move in group.Actions)
        {
            var selection = move.SelectionParams;
            var cd = selection.Cooldown;
            if (selection.Conditions.Length != 1 || selection.Conditions[0].Parameter != ConditionType.DarakMutantBarrelDir ||
                !MovesPolicy.ValidBarrel(move.Data.Id.Value, selection.Conditions[0].PackedBits,
                    cd.BaseCooldown.BaseValue.RawValue, (int)cd.ReceiveChannels) || cd.CooldownEvents.Length == 0)
                throw new InvalidOperationException("Unexpected throw direction or cooldown.");
            BattleAssets.Require<GrabAndThrowBarrelData>(f, move.Data.Id.Value);
        }
    }

    private static ActionSelection MakeTurn(Frame f, MovesPolicy.Turn spec)
    {
        BattleAssets.Require<MeleeAttackData>(f, spec.Id);
        // A fresh donor per direction keeps the three cooldowns, conditions
        // and combo containers independent of the original right-hand turn.
        var copy = BattleAssets.Clone<DarakMutantAiControllerData>(f, MovesPolicy.BodyAi);
        var turn = copy.ActionList.ActionGroups[1].Actions[0];
        if (turn.Data.Id.Value != MovesPolicy.BackAttack)
            throw new InvalidOperationException("Missing native rear attack template.");
        turn.Data = new AssetRefCommonActionData { Id = new AssetGuid { Value = spec.Id } };
        if (turn.DebugParams != null) turn.DebugParams.Name = spec.Name;
        turn.ComboParams = new Il2CppReferenceArray<ComboParams>(0);
        var selection = turn.SelectionParams;
        selection.BaseWeight = FP.FromRaw(3L << 16);
        selection.Cooldown.BaseCooldown = new VariableCooldown { BaseValue = FP.FromRaw(6L << 16) };
        selection.Conditions = new Il2CppStructArray<ConditionData>(2)
        {
            [0] = new ConditionData
            {
                Parameter = ConditionType.Angle, PackedBits = 2,
                Fp0 = FP.FromRaw((long)spec.Width << 16), Fp1 = FP.FromRaw((long)spec.Offset << 16)
            },
            [1] = new ConditionData { Parameter = ConditionType.Distance, PackedBits = 2, Fp1 = FP.FromRaw(4L << 16) }
        };
        return turn;
    }
}
