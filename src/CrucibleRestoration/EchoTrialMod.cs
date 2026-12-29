using System;
using System.Reflection;
using CrucibleRestoration.Diagnostics;
using DarakDualBoss;
using Il2CppMoon.TheLoop;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(CrucibleRestoration.EchoTrialMod), CrucibleRestoration.EchoTrialMod.ModName, CrucibleRestoration.EchoTrialMod.ModVersion, "Wicked Eclipse", "")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]

namespace CrucibleRestoration
{
    public sealed class EchoTrialMod : MelonMod
    {
        internal const string ModName = "Crucible Restoration";
        internal const string ModVersion = "2.0.0";

        private readonly DarakMod _darak = new();
        private readonly DiagnosticLogBuffer _logBuffer = new DiagnosticLogBuffer();
        private readonly SessionLifecycleTracker _sessionTracker = new SessionLifecycleTracker();

        private readonly EchoTrialConfig _config = EchoTrialConfig.CreateDefault().Normalize();
        private bool _hooksInstalled;
        private bool _audioAttempted;
        private bool _tornDown;
        private RecorderState _reportedRecorderState;

        public override void OnInitializeMelon()
        {
            if (_config.CoopDiagnostics) StartRecorder();

            LoggerInstance.Msg("=====================================================");
            LoggerInstance.Msg($"{ModName} v{ModVersion} initializing");
            LoggerInstance.Msg($"Build: {ReadBuildStamp()}");
            LoggerInstance.Msg($"Target: {EchoTrialPolicy.TargetBuildLabel} | CLR={Environment.Version} | x64={Environment.Is64BitProcess}");
            LoggerInstance.Msg($"Config: {_config.FormatSummary()}");
            LoggerInstance.Msg("[boss-audio] built-in scope=all-trials, waiting for first realm");
            LoggerInstance.Msg("=====================================================");
        }

        public override void OnLateInitializeMelon()
        {
            // Keep the original patch order. Darak also runs outside the trials.
            InstallTrialHooks();
            _darak.Install(LoggerInstance);
        }

        private void InstallTrialHooks()
        {
            if (_logBuffer.Recorder != null) RecordAddons();
            try
            {
                string unityVersion = SafeReadUnityVersion();
                string gameVersion = SafeReadGameVersion();
                bool interopReady = IsIl2CppInteropReady();

                var env = EchoTrialPolicy.EvaluateEnvironment(unityVersion, Environment.Is64BitProcess, interopReady);
                if (!env.IsSupported)
                {
                    LoggerInstance.Error(env.Summary);
                    return;
                }

                if (env.IsExactTargetUnity)
                    LoggerInstance.Msg(env.Summary + (string.IsNullOrEmpty(gameVersion) ? "" : $" | AppVersion={gameVersion}"));
                else
                    LoggerInstance.Warning(env.Summary + (string.IsNullOrEmpty(gameVersion) ? "" : $" | AppVersion={gameVersion}"));

                EchoTrialHooks.Install(_config, _sessionTracker, _logBuffer);
                _hooksInstalled = true;
                FlushLogs();
            }
            catch (Exception ex)
            {
                _hooksInstalled = false;
                LoggerInstance.Error($"[init] Trial hooks disabled: {ex}");
            }
            finally
            {
                string status = !_hooksInstalled ? "False" : _sessionTracker.Runtime?.Ready == true ? "True" : "Partial";
                _logBuffer.Recorder?.Record($"[hooks] installed={status}");
            }
        }

        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            _darak.OnSceneWasLoaded(sceneName);
            if (!_hooksInstalled || string.IsNullOrEmpty(sceneName)) return;

            if (EchoTrialPolicy.IsMainMenuScene(sceneName))
            {
                _logBuffer.Recorder?.Menu();
                _sessionTracker.ExitToMenu();
                BossRushAudio.InvalidateSession();
                EchoTrialHooks.ResetForSessionExit();
                LoggerInstance.Msg($"[session] Returned to '{sceneName}'; cleared per-session state and restored runtime asset overrides.");
            }
        }

        public override void OnUpdate()
        {
            _darak.Update();
            if (_hooksInstalled)
            {
                SessionSafetyGate.RefreshViewSessionFromMainThread(_sessionTracker, _logBuffer);
                if (BossRushAudioPolicy.ShouldInstall(_config, _sessionTracker.InRealm, _audioAttempted))
                {
                    _audioAttempted = true;
                    BossRushAudio.Install(_logBuffer);
                }
                if (_audioAttempted) BossRushAudio.Update(_sessionTracker.InRealm, _logBuffer);
                if ((_config.CoopDiagnostics || _config.CoalesceModifierOverflow) && _sessionTracker.InRealm)
                    EchoTrialHooks.PollModifierView();
                if (_config.AllowMultiplayer && _config.AllowCoopReentry && _config.DropEchoBag)
                    EchoTrialHooks.UpdateBagView();
            }
            if (_logBuffer.Recorder != null) UpdateRecorder(_logBuffer.Recorder);
            FlushLogs();
        }

        public override void OnLateUpdate()
        {
            if (_hooksInstalled) EchoTrialHooks.LateUpdateBrokenVow();
        }

        public override void OnApplicationQuit() => Teardown();

        public override void OnDeinitializeMelon() => Teardown();

        private void Teardown()
        {
            if (_tornDown) return;
            _tornDown = true;
            try
            {
                _hooksInstalled = false;
                FlushLogs(256);
                if (_audioAttempted) BossRushAudio.Shutdown(_logBuffer);
                _sessionTracker.ExitToMenu();
                EchoTrialHooks.UninstallOnQuit();
                FlushLogs(256);
            }
            finally
            {
                _darak.Shutdown();
                var recorder = _logBuffer.Recorder;
                _logBuffer.Recorder = null;
                recorder?.Dispose();
            }
        }

        private void StartRecorder()
        {
            try
            {
                using var process = System.Diagnostics.Process.GetCurrentProcess();
                var boot = process.StartTime.ToUniversalTime();
                _logBuffer.Recorder = CoopRecorder.Start(_config, ReadBuildStamp(), CoopTraceFormat.DirectoryPath,
                    EngineSignals.LogPath(false), boot, DateTime.UtcNow);
            }
            catch (Exception)
            {
                LoggerInstance.Warning("[coop-log] Local recorder unavailable. Normal logging remains enabled.");
            }
        }

        private void RecordAddons()
        {
            try
            {
                int others = 0;
                string interop = "none", barge = "none";
                foreach (var melon in MelonBase.RegisteredMelons)
                {
                    var info = melon.Info;
                    switch (info?.Name)
                    {
                        case ModName: break;
                        case "OpenBetaInteropFix": interop = CoopTraceFormat.SafeVersion(info.Version); break;
                        case "Barge & Return Restoration": barge = CoopTraceFormat.SafeVersion(info.Version); break;
                        default: others++; break;
                    }
                }
                _logBuffer.Recorder.Record($"[addons] interop={interop} barge={barge} others={others}");
            }
            catch (Exception)
            {
                _logBuffer.Recorder.Record("[addons] interop=unknown barge=unknown others=unknown");
            }
        }

        private void UpdateRecorder(CoopRecorder recorder)
        {
            var state = recorder.State;
            if (_reportedRecorderState != state)
            {
                _reportedRecorderState = state;
                if (state == RecorderState.Recording)
                    LoggerInstance.Msg("[coop-log] Recording filtered local events. No uploads.");
                else if (state == RecorderState.Failed || state == RecorderState.Limited)
                    LoggerInstance.Warning($"[coop-log] Recording stopped. State={state}.");
            }
            if (!_hooksInstalled || !recorder.PulseDue || !_sessionTracker.InRealm) return;
            try
            {
                var frame = ViewFrame.ActiveNoAssertMaybeNull?.GetQtnVerified();
                recorder.Pulse(frame?.Number ?? -1, frame?.ActivePlayerCount ?? 0, frame?.PlayerConnectedCount ?? 0);
            }
            catch (Exception)
            {
                recorder.Pulse(-1, 0, 0);
                recorder.Fault("view");
            }
        }

        private void FlushLogs(int maxItems = 64)
        {
            _logBuffer.Flush(
                msg => LoggerInstance.Msg(msg),
                msg => LoggerInstance.Warning(msg),
                msg => LoggerInstance.Error(msg), maxItems);
        }

        private static string ReadBuildStamp()
        {
            return typeof(EchoTrialMod).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? ModVersion;
        }

        private static string SafeReadUnityVersion()
        {
            try { return Application.unityVersion ?? "unknown"; }
            catch { return "unknown"; }
        }

        private static string SafeReadGameVersion()
        {
            try { return Application.version ?? string.Empty; }
            catch { return string.Empty; }
        }

        private static bool IsIl2CppInteropReady()
        {
            try { return typeof(Il2CppInterop.Runtime.IL2CPP).Assembly != null; }
            catch { return false; }
        }
    }
}
