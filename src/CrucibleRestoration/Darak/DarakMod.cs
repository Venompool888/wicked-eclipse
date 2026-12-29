using System;
using System.Collections.Concurrent;
using System.Threading;
using MelonLoader;
using UnityEngine;

namespace DarakDualBoss;

internal sealed class DarakMod
{
    private MelonLogger.Instance _log;
    private HarmonyLib.Harmony _simHarmony;
    private HarmonyLib.Harmony _hudHarmony;
    private HarmonyLib.Harmony _viewHarmony;
    private static int _errors;
    private static int _missingAssetsWarned;
    private static int _droppedDiag;
    private static readonly ConcurrentQueue<string> Evidence = new();
    private static readonly BattlePolicy Rules = BattlePolicy.BuiltIn;
    internal static bool UseUnbound => Rules.UseUnbound;
    internal static bool Balanced => Rules.Balanced;
    internal static int CooldownPercent => Rules.CooldownPercent;
    internal static bool PoisonPool => Rules.PoisonPool;
    internal static bool HeadAudio => Rules.HeadAudio;
    internal static bool SurvivorEnrage => Rules.SurvivorEnrage;
    internal static bool ParryLink => Rules.ParryLink;
    internal static bool DuoCombos => Rules.DuoCombos;
    internal static bool BlindBody => Rules.BlindBody;
    internal static bool PairRhythm => Rules.PairRhythm;
    internal static bool SynapseEscalation => Rules.SynapseEscalation;
    internal static long MemoryDuration => Rules.MemoryDuration;
    internal static bool Diagnostics => Rules.Diagnostics;
    private const string Owner = "WickedEclipse.DarakDualBoss";

    internal static void LogRules()
    {
        MelonLogger.Msg($"[Darak/kit] balanced={Rules.Balanced} cooldown={Rules.CooldownPercent}% pool={Rules.PoisonPool} audio={HeadAudio} enrage={Rules.SurvivorEnrage} hp={Rules.HeadHealth}% damage={Rules.HeadDamage}% parryLink={Rules.ParryLink} duoCombos={Rules.DuoCombos}");
        MelonLogger.Msg($"[Darak/senses] blindBody={Rules.BlindBody} memory={Rules.MemoryDuration / 65536f:F2}s pairRhythm={Rules.PairRhythm} synapse={Rules.SynapseEscalation}");
    }

    internal void Install(MelonLogger.Instance log)
    {
        if (_simHarmony != null) return;
        _log = log;
        try
        {
            // Avoid duplicate Harmony owners if a legacy standalone DLL remains loaded.
            foreach (var melon in MelonBase.RegisteredMelons)
            {
                if (!SessionPolicy.IsStandalonePlugin(melon.Info?.Name, melon.GetType().Assembly.GetName().Name))
                    continue;
                _log.Warning("[Darak] Standalone DarakDualBoss detected. Built-in module skipped. Remove the old DLL and restart.");
                return;
            }
            _log.Msg($"[Darak] Built-in Enabled=True AllowMultiplayer={Rules.Multiplayer} UseUnbound={UseUnbound} CoopDiagnostics={Diagnostics}");
            if (!Environment.Is64BitProcess || !Application.unityVersion.StartsWith("6000.3.", StringComparison.Ordinal))
                throw new NotSupportedException("Requires 64-bit OpenBeta on Unity 6000.3.");
            _simHarmony = new HarmonyLib.Harmony(Owner);
            Encounter.Install(_simHarmony);
        }
        catch (Exception error)
        {
            try { _simHarmony?.UnpatchSelf(); } catch { }
            _simHarmony = null;
            _log.Error("[Darak] Simulation hooks disabled. " + error);
            return;
        }

        // A missing UI type must not affect deterministic gameplay.
        try
        {
            _hudHarmony = new HarmonyLib.Harmony(Owner + ".Hud");
            DualHud.Install(_hudHarmony);
        }
        catch (Exception error)
        {
            try { _hudHarmony?.UnpatchSelf(); } catch { }
            _hudHarmony = null;
            _log.Warning("[Darak] Optional HUD unavailable. " + error.Message);
        }

        try
        {
            _viewHarmony = new HarmonyLib.Harmony(Owner + ".View");
            HeadView.Install(_viewHarmony);
        }
        catch (Exception error)
        {
            try { _viewHarmony?.UnpatchSelf(); } catch { }
            _viewHarmony = null;
            _log.Warning("[Darak] Head visibility hooks unavailable. " + error.Message);
        }
    }

    internal void OnSceneWasLoaded(string sceneName)
    {
        if (_simHarmony == null || !SessionPolicy.IsMainMenuScene(sceneName)) return;
        try
        {
            ResetSessionState();
            _log.Msg($"[Darak] Returned to '{sceneName}'; cleared runtime assets and HUD state.");
        }
        catch (Exception error) { Report("menu", error); }
    }

    internal void Shutdown()
    {
        if (_simHarmony == null) return;
        try
        {
            Encounter.Uninstall();
            ResetSessionState();
        }
        catch (Exception error) { Report("shutdown", error); }
        finally
        {
            try { _viewHarmony?.UnpatchSelf(); } catch { }
            _viewHarmony = null;
            try { _hudHarmony?.UnpatchSelf(); } catch { }
            _hudHarmony = null;
            try { _simHarmony.UnpatchSelf(); } catch { }
            _simHarmony = null;
        }
    }

    private static void ResetSessionState()
    {
        BattleAssets.ResetForMenuExit();
        HeadView.Reset();
        DualHud.Reset();
        Encounter.ResetSession();
        Encounter.ResetDiagnostics();
        Tempo.ResetDiagnostics();
        BlindDamage.ResetDiagnostics();
        BlindCombat.ResetDiagnostics();
        UnboundCombat.ResetDiagnostics();
        Interlocked.Exchange(ref _errors, 0);
        Interlocked.Exchange(ref _missingAssetsWarned, 0);
        Interlocked.Exchange(ref _droppedDiag, 0);
        while (Evidence.TryDequeue(out _)) { }
    }

    internal static void TryLogMissingAssets(int frame, bool? offline)
    {
        if (Interlocked.Exchange(ref _missingAssetsWarned, 1) == 0)
        {
            CombatLog.Warning($"[Darak] Active encounter skipped at frame={frame} (offline={offline}): runtime assets not ready (verify OnInit ran on this peer).");
        }
    }

    internal static void LogDiag(string line)
    {
        if (!Diagnostics) return;
        if (Evidence.Count >= 2048)
        {
            Interlocked.Increment(ref _droppedDiag);
            return;
        }
        int dropped = Interlocked.Exchange(ref _droppedDiag, 0);
        if (dropped > 0) Evidence.Enqueue($"[Darak/diag] dropped={dropped}");
        Evidence.Enqueue(line);
    }

    internal static void Record(int frame, int players, bool paired, TempoPolicy.Fighter body, TempoPolicy.Fighter head, TempoPolicy.Gates gates, string extra = null)
    {
        if (!Diagnostics) return;
        if (Evidence.Count >= 2048)
        {
            Interlocked.Increment(ref _droppedDiag);
            return;
        }
        int dropped = Interlocked.Exchange(ref _droppedDiag, 0);
        if (dropped > 0) Evidence.Enqueue($"[Darak/diag] dropped={dropped}");
        Evidence.Enqueue($"[Darak/coop] f={frame} p={players} paired={paired} " +
            $"body={DiagPolicy.ActionName(body.Action)}({body.HasTarget},{body.Allowed}->{gates.Body}) " +
            $"head={DiagPolicy.ActionName(head.Action)}({head.HasTarget},{head.Allowed}->{gates.Head})" +
            (string.IsNullOrEmpty(extra) ? string.Empty : " " + extra));
    }

    internal void Update()
    {
        if (_simHarmony == null) return;
        try
        {
            HeadView.PumpPending();
            if (UseUnbound && HeadAudio) HeadView.PumpSounds();
            if (!Diagnostics) return;
            for (int i = 0; i < 64 && Evidence.TryDequeue(out string line); i++) _log.Msg(line);
        }
        catch (Exception error) { Report("update", error); }
    }

    internal static void Report(string stage, Exception error)
    {
        if (Interlocked.Increment(ref _errors) <= 8)
            CombatLog.Error(stage, error);
    }
}
