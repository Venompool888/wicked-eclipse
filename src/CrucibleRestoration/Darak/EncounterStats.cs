using System;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace DarakDualBoss;

internal static unsafe partial class Encounter
{
    private static void ScaleStat(Frame __0, EntityRef __1, StatType __2, ref FP __result)
    {
        if (!_installed || !DarakMod.UseUnbound || __1.Raw == 0) return;
        SurvivorPolicy.Stat stat;
        switch (__2)
        {
            case StatType.MaxHealth: stat = SurvivorPolicy.Stat.Health; break;
            case StatType.Damage: stat = SurvivorPolicy.Stat.Damage; break;
            case StatType.PoiseDefense: stat = SurvivorPolicy.Stat.PoiseDefense; break;
            case StatType.PoiseDamage: stat = SurvivorPolicy.Stat.PoiseDamage; break;
            case StatType.BuildupThresholdCoefficient: stat = SurvivorPolicy.Stat.Buildup; break;
            default: return;
        }
        try
        {
            if (!BattleAssets.Ready(__0)) return;
            var npc = (NpcAttachmentComponent*)Components.Get<NpcAttachmentComponent>(__0, __1);
            if (npc == null || !BattleAssets.Npcs.Identify(npc->NpcData.m_index, out bool head, out bool plague) ||
                (!head && __2 != StatType.Damage && !(DarakMod.BlindBody && __2 == StatType.MaxHealth))) return;
            var state = Components.CombatState(__0, __1, EcsAccess.Read);
            // A late controller can arrive long after SpawnMinion's scope
            // ended. The current attachment still identifies the variant.
            // Preserve an already bound variant on earlier snapshots.
            if (state != null) plague = state->Plague;
            __result.RawValue = BattlePolicy.BuiltIn.Scale(stat, __result.RawValue, head, plague,
                state != null && state->Enraged);
        }
        catch (Exception error) { DarakMod.Report("stats", error); }
    }
}
