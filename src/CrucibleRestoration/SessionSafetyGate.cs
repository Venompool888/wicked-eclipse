using System;
using Il2Cppframeworks.session;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;

namespace CrucibleRestoration
{
    // The view can disappear on only one peer during a load or reconnect.
    // It may describe a transition in the log, but never chooses simulation rules.
    internal static class SessionSafetyGate
    {
        internal static void RefreshViewSessionFromMainThread(SessionLifecycleTracker tracker, DiagnosticLogBuffer logBuffer)
        {
            if (tracker.InRealm) return;
            try
            {
                Session session = ViewFrame.ActiveNoAssertMaybeNull?.GetQtnSession();
                if (session?.Definition == null) return;
                SessionType type = session.Definition.Type;
                long epoch = tracker.EnterRealm();
                logBuffer?.EnqueueInfo($"[session] Entered realm epoch={epoch} sessionType={type} " +
                    $"isOffline={session.IsOffline} isOnline={session.IsOnline} capacity={session.PlayerCountCapacity}");
            }
            catch
            {
                // Retry on the next view update. Only a real menu transition restores assets.
            }
        }

        private static bool TryCreateSnapshot(
            Frame frame,
            out SessionSafetySnapshot snapshot,
            out string rejectReason,
            out bool offline,
            out int active,
            out int connected,
            out bool matchmaking,
            out bool instanced)
        {
            snapshot = default;
            offline = false;
            active = 0;
            connected = 0;
            matchmaking = false;
            instanced = false;

            if (frame == null || frame.Context == null)
            {
                rejectReason = "no-frame";
                return false;
            }

            RuntimeConfigUserData user = frame.RuntimeConfig?.User;
            MoonQuantumGame game = frame.Game;
            if (user == null || game == null)
            {
                rejectReason = "waiting-for-session";
                return false;
            }

            MoonGameFlags flags = user.InitialGameFlags;
            instanced = (flags & (MoonGameFlags.IsInstancedSession | MoonGameFlags.IsCrucibleSession |
                MoonGameFlags.IsEncounterSession | MoonGameFlags.IsCinematicRewatchSession | MoonGameFlags.PlayPrologue)) != 0
                || user.IsInInstancedRealm();
            matchmaking = (flags & MoonGameFlags.IsMatchmaking) != 0;
            active = frame.ActivePlayerCount;
            connected = frame.PlayerConnectedCount;
            offline = game.IsOffline;
            snapshot = SessionSafetySnapshot.FromFrame(offline, active, connected, matchmaking, instanced);
            rejectReason = string.Empty;
            return true;
        }

        internal static PolicyDecision ResolveStoryBootstrapFrame(Frame frame, EchoTrialConfig config)
        {
            if (!TryCreateSnapshot(frame, out var snapshot, out string rejectReason, out _, out _, out _, out _, out _))
                return new PolicyDecision(null, rejectReason);
            return EchoTrialPolicy.EvaluateStoryBootstrapOverrides(snapshot, config);
        }

        internal static PolicyDecision ResolveFrame(Frame frame, EchoTrialConfig config,
            SessionLifecycleTracker tracker = null, DiagnosticLogBuffer logBuffer = null)
        {
            if (!TryCreateSnapshot(frame, out var snapshot, out string rejectReason,
                out bool offline, out int active, out int connected, out bool matchmaking, out bool instanced))
                return new PolicyDecision(null, rejectReason);
            var decision = EchoTrialPolicy.EvaluateGameplayOverrides(snapshot, config);

            if (tracker != null && frame.IsVerified &&
                tracker.TryMarkFrameDiagnosticsLogged(active, connected, decision.Reason))
            {
                if (decision.IsCoop || (!offline && !instanced && !matchmaking && config != null))
                {
                    var parity = CoopConfigParity.ComputeRuntime(decision.Config ?? config, tracker.Runtime);
                    if (tracker.TryMarkCoopParityLogged(parity.Hash))
                    {
                        logBuffer?.EnqueueInfo(parity.FormatLogLine());
                        if (tracker.Runtime?.Ready != true)
                            logBuffer?.EnqueueWarning("[coop] Trial setup incomplete. Check [coop-runtime] on both peers before playing.");
                    }
                }
                logBuffer?.EnqueueInfo($"[session-frame] epoch={tracker.SessionEpoch} frame={frame.Number} " +
                    $"isOffline={offline} activePlayers={active} connectedPlayers={connected} " +
                    $"isInstanced={instanced} isMatchmaking={matchmaking} allowed={decision.Allowed} reason={decision.Reason}");
                if (decision.IsCoop)
                    logBuffer?.EnqueueInfo($"[coop] Native payment and generation. bossRush={decision.Config.UnlockTrial2} " +
                        $"foodHealNoTraceHeal={decision.Config.RestoreFoodHealingAndDisableTraceHeal} " +
                        $"noDebuffChoices={decision.Config.DisableStageModifierChoices} " +
                        $"reentry={decision.Config.AllowCoopReentry} reduceTrialEnemyStats={decision.Config.ReduceTrialEnemyStats} " +
                        $"atrium={decision.Config.UnlockAtriumAccess} bloodDoor={decision.Config.UnlockBloodDoor} " +
                        $"shop={decision.Config.UnlockSeneschalShop}" +
                        (decision.Config.DirectAltarBloodSacrifice ? " directSacrifice=True" : ""));
                if (decision.Reason == "multiplayer-safe-gated" && tracker.TryBeginMultiplayerGateNotice())
                    logBuffer?.EnqueueWarning("[multiplayer-gate] AllowMultiplayer=false. Co-op overrides are disabled.");
            }
            return decision;
        }

        internal static EchoTrialConfig ResolveTrialFrame(
            Frame frame, EchoTrialConfig config, bool localHookReady, out bool isCoop)
        {
            var decision = ResolveFrame(frame, config);
            isCoop = decision.IsCoop;
            if (!decision.CanApplyCore(localHookReady)) return null;
            // GetSourcePlaylist is also safe before the state entity exists. The
            // other two accessors require a generated dungeon in this build.
            long source = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
            if (!CoopTrialPolicy.Supported(decision.Config, source)) return null;
            return decision.TrialRules(localHookReady, (TrialPhase)InfiniteDungeonAPI.GetDungeonState(frame),
                InfiniteDungeonAPI.GetSelectedPlaylistKey(frame).Id.Value, source);
        }

        internal static EchoTrialConfig ResolveTrialFrame(Frame frame, EchoTrialConfig config, bool localHookReady) =>
            ResolveTrialFrame(frame, config, localHookReady, out _);

        internal static EchoTrialConfig ResolveView(EchoTrialConfig config, bool localHookReady, out bool isCoop)
        {
            isCoop = false;
            try
            {
                // Never reuse a stale single-player HUD policy in a newly joined world.
                Frame verified = ViewFrame.ActiveNoAssertMaybeNull?.GetQtnVerified();
                return ResolveTrialFrame(verified, config, localHookReady, out isCoop);
            }
            catch
            {
                return null;
            }
        }

        internal static EchoTrialConfig ResolveView(EchoTrialConfig config) =>
            ResolveView(config, true, out _);
    }
}
