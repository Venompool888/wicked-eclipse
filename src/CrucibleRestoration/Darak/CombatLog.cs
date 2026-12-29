using System;
using Il2CppQuantum;
using MelonLoader;

namespace DarakDualBoss;

// Verified-only presentation must never short-circuit a simulation update.
// Keep reads used solely by messages inside the same boundary as their sink.
internal static class CombatLog
{
    private static void Emit(Action write)
    {
        try { write(); }
        catch (Exception)
        {
            // Reporting this through the same failed logger would recurse.
        }
    }

    internal static void Bound(Frame f, EntityRef body, EntityRef head, bool plague) =>
        Emit(() => MelonLogger.Msg($"[Darak] Phase 2 bound at frame {f.Number}, players={f.ActivePlayerCount} body={body.Raw} head={head.Raw} plague={plague} unbound={DarakMod.UseUnbound}."));

    internal static void Landed(Frame f, EntityRef head) =>
        Emit(() => MelonLogger.Msg($"[Darak] Head landed at frame {f.Number} head={head.Raw}."));

    internal static void Enraged(Frame f, EntityRef actor, bool head) =>
        Emit(() => MelonLogger.Msg(head
            ? $"[Darak/kit] Head enraged frame={f.Number} hHp={Components.HealthPercent(f, actor)}%."
            : $"[Darak/kit] Body enraged frame={f.Number} bHp={Components.HealthPercent(f, actor)}%."));

    internal static void Escalated(Frame f, EntityRef body, EntityRef head) =>
        Emit(() => MelonLogger.Msg($"[Darak/synapse] frame={f.Number} phase2B=True bHp={Components.HealthPercent(f, body)}% hHp={Components.HealthPercent(f, head)}%"));

    internal static void Warning(string message) => Emit(() => MelonLogger.Warning(message));
    internal static void Error(string stage, Exception error) =>
        Emit(() => MelonLogger.Error($"[Darak/{stage}] {error.GetType().Name} {error.Message}"));
}
