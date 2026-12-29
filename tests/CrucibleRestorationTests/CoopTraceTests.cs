using System;
using System.IO;
using System.Linq;
using System.Text;
using CrucibleRestoration;
using CrucibleRestoration.Diagnostics;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class CoopTraceTests
    {
        [Fact]
        public void FirstRoomTraceDistinguishesTheActualTransferFromThePoolProbe()
        {
            const string row = "[coop-arrival] frame=8148 hero=2 action=Join index=1 chunk=123 spawn=456 accepted=True";
            Assert.True(CoopTraceFormat.IsObservedEvent(row));
            Assert.True(CoopTraceFormat.Valid(row));
            Assert.False(CoopTraceFormat.Valid(row.Replace("Join", "anything")));
            Assert.False(CoopTraceFormat.Valid(row.Replace("index=1", "index=0")));
            Assert.False(CoopTraceFormat.Valid(row + " extra"));
        }

        internal const string Offer = "[coop-offer] frame=213 hero=4 players=2/2 phase=Locked pending=0 encounter=False playlist=1485587607739743779 decision=Proceed";
        internal const string Paid = "[coop-offer] frame=213 hero=4 accepted=True selected=2251363314814285506 level=1";
        internal const string Generated = "[coop-generated] frame=214 phase=Open source=1485587607739743779";
        internal const string Pool = "[coop-pool] frame=242 hero=4 decision=Proceed";
        internal const string Entry = "[coop-entry] frame=245 hero=4 index=0 floor=55 chunk=80 spawn=316 decision=Proceed";
        internal const string Trigger = "[coop-trigger] frame=252 hero=4 inRun=True phase=Locked source=1485587607739743779";
        internal const string Roster = "[session-frame] epoch=1 frame=211 isOffline=False activePlayers=2 connectedPlayers=2 isInstanced=False isMatchmaking=False allowed=True reason=multiplayer-allowed";
        internal const string Build = "[build] version=0.1.3 rev=abcde12 clean=True stamp=202612232055";
        internal const string Rules = "[rules] multiplayer=True trial=True legacy=True atrium=True blood=True shop=True";
        internal const string Addons = "[addons] interop=1.0.0 barge=none others=0";
        internal const string BossRoom = "[boss-room] frame=500 index=5 nugget=347037536032162506";
        internal const string Rebind = "[boss-rebind] frame=508 index=5 prior=12 actual=14";
        internal const string Level = "[boss-level] frame=510 hero=18 index=5 level=31 offering=2";
        internal const string Leap = "[boss-leap] frame=540 hero=21 repaired=True";

        [Fact]
        public void CaptureIsOptInAndIndependentOfGameplayAndConsoleVerbosity()
        {
            Assert.False(EchoTrialConfig.CreateDefault().CoopDiagnostics);
            Assert.False(new EchoTrialConfig { DiagnosticLogging = true }.Normalize().CoopDiagnostics);
            var cfg = new EchoTrialConfig { AllowMultiplayer = true, CoopDiagnostics = true }.Normalize();
            Assert.True(cfg.CoopDiagnostics);
            Assert.True(cfg.Cooperative.CoopDiagnostics);
            Assert.False(cfg.DiagnosticLogging);
            Assert.False(cfg.Cooperative.EnableLoopGuards);
            Assert.StartsWith(Rules + " food=True noPenalties=True reentry=True dropEchoBag=True", CoopTraceFormat.Rules(cfg));
            Assert.True(CoopTraceFormat.Valid(CoopTraceFormat.Rules(cfg)));
            var vanilla = new EchoTrialConfig { AllowMultiplayer = true, RestoreFoodHealingAndDisableTraceHeal = false, DisableStageModifierChoices = false };
            Assert.StartsWith(Rules + " food=False noPenalties=False reentry=True dropEchoBag=True", CoopTraceFormat.Rules(vanilla));
            Assert.True(CoopTraceFormat.Valid(CoopTraceFormat.Rules(vanilla)));
        }

        [Theory]
        [InlineData(Offer)]
        [InlineData(Paid)]
        [InlineData(Generated)]
        [InlineData(Pool)]
        [InlineData(Entry)]
        [InlineData(Trigger)]
        [InlineData(Roster)]
        [InlineData(Build)]
        [InlineData(Rules)]
        [InlineData(Rules + " food=True")]
        [InlineData(Rules + " food=True noPenalties=True")]
        [InlineData(Rules + " food=True noPenalties=True reentry=True")]
        [InlineData(Rules + " food=True noPenalties=True reentry=True dropEchoBag=True")]
        [InlineData(Rules + " food=True noPenalties=True reentry=True trial2=True")]
        [InlineData(BossRoom)]
        [InlineData(Rebind)]
        [InlineData(Level)]
        [InlineData(Leap)]
        [InlineData("[boss-level] frame=510 hero=18 index=5 level=31 offering=2 boss=5")]
        [InlineData("[boss-level] frame=325 hero=12 index=7 level=60 offering=4")]
        [InlineData("[boss-level] frame=325 hero=12 index=7 level=60 offering=4 boss=7")]
        [InlineData("[boss-level] frame=325 hero=12 index=7 level=60 offering=4 boss=0")]
        [InlineData("[boss-leap] frame=326 hero=12 repaired=False")]
        [InlineData("[coop-reentry] frame=403 hero=4 index=7 decision=Return")]
        [InlineData("[coop-boons] frame=403 hero=4 index=7 initialized=True ready=True")]
        [InlineData("[coop-reentry] frame=603 hero=4 index=-1 decision=NoSurvivor")]
        [InlineData(Addons)]
        [InlineData("[coop-ready] frame=10 players=2/1 decision=PlayersChanging")]
        [InlineData("[coop-entry] frame=246 hero=4 index=-1 floor=0 chunk=0 spawn=0 decision=MissingFloor")]
        [InlineData("[pulse] frame=211 active=2 connected=2")]
        [InlineData("[disconnect] reason=InvalidSaveData")]
        [InlineData("[coop-runtime] requested=81 active=81 recovery=False entrance=False")]
        [InlineData("[coop-runtime] requested=144 active=unknown recovery=True entrance=False")]
        [InlineData("[coop-runtime] requested=4096 active=4096 recovery=True entrance=True")]
        [InlineData("[hooks] installed=Partial")]
        [InlineData("[fault] site=runtime")]
        [InlineData("[fault] site=hooks")]
        [InlineData("[coop-rescue] frame=123 hero=2 allowDowned=True floor=5")]
        [InlineData("[coop-rescue] frame=123 hero=2 keptInRun=True floor=5")]
        [InlineData("[coop-rescue] frame=123 floor=5 safeGround=False")]
        [InlineData("[coop-rescue] frame=123 floor=5 safeGround=True recorded=True")]
        [InlineData("[coop-dive] frame=123 hero=2 clearedStaleTarget=99")]
        [InlineData("[boss-drop] frame=123 entity=45 originalRaw=65536 -> 0")]
        [InlineData("[boss-hud] bars=1->2 executionerSlot=0 shieldSlot=1")]
        [InlineData("[coop-arrival] frame=245 hero=4 action=Join index=1 chunk=123 spawn=456 accepted=True")]
        [InlineData("[coop-arrival] frame=245 hero=4 rimReturn=True reason=pool-state")]
        [InlineData("[coop-arrival] frame=245 hero=4 rimReturn=False reason=missing-spawn missingSpawn=True")]
        [InlineData("[coop-arrival] frame=245 hero=4 rimReturn=False reason=exception notLobby=True")]
        [InlineData("[boss-hud] bars=0->1 executionerSlot=-1 shieldSlot=-1")]
        public void KnownShapesAreAccepted(string value)
        {
            Assert.True(CoopTraceFormat.Valid(value));
        }

        [Theory]
        [InlineData("[coop-rescue] frame=123 hero=2 allowDowned=True floor=5", true)]
        [InlineData("[coop-dive] frame=123 hero=2 clearedStaleTarget=99", true)]
        [InlineData("[boss-drop] frame=123 entity=45 originalRaw=65536 -> 0", true)]
        [InlineData("[boss-drop] enemy drop override failed (NullReferenceException)", false)]
        [InlineData("[boss-hud] bars=1->2 executionerSlot=0 shieldSlot=1", true)]
        [InlineData("[boss-hud] update failed (Exception), retrying", false)]
        public void NewTraceEventObservationFilterMatchesOnlyStructuredPayloads(string value, bool expectedObserved)
        {
            Assert.Equal(expectedObserved, CoopTraceFormat.IsObservedEvent(value));
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("at secret stack")]
        [InlineData("[offerings] Stocked inventory")]
        [InlineData("[coop-entry] frame=1 unknown=private")]
        [InlineData("[coop-boons] frame=403 hero=4 index=7 initialized=True ready=False player=private")]
        [InlineData(Entry + " path=untrusted")]
        [InlineData("[disconnect] reason=AnythingElse")]
        [InlineData("[coop-runtime] requested=80 active=81 recovery=True entrance=True")]
        [InlineData("[coop-runtime] requested=081 active=81 recovery=True entrance=True")]
        [InlineData("[coop-runtime] requested=4097 active=81 recovery=True entrance=True")]
        [InlineData("[coop-runtime] requested=4096 active=4097 recovery=True entrance=True")]
        [InlineData("[coop-runtime] requested=4096 active=0 recovery=True entrance=True")]
        [InlineData("[coop-runtime] requested=unknown active=unknown recovery=True entrance=True")]
        [InlineData("[coop-runtime] requested=4096 active=4096 recovery=1 entrance=True")]
        [InlineData("[coop-runtime] requested=4096 active=4096 recovery=True entrance=True user=private")]
        [InlineData("[hooks] installed=Partial note=private")]
        [InlineData("[addons] interop=private barge=none others=0")]
        [InlineData(Rules + " dropEchoBag=True")]
        [InlineData(Rules + " food=True noPenalties=True reentry=True dropEchoBag=private")]
        [InlineData(Rules + " food=True noPenalties=True reentry=True dropEchoBag=True dropEchoBag=False")]
        [InlineData("[coop-reentry] frame=403 hero=4 index=7 decision=private")]
        [InlineData(BossRoom + " path=private")]
        [InlineData(Rebind + " extra=1")]
        [InlineData("[boss-room] frame=500 index=5 nugget=unknown")]
        [InlineData("[boss-room] frame=500 index=8 nugget=347037536032162506")]
        [InlineData("[boss-rebind] frame=508 index=8 prior=12 actual=14")]
        [InlineData("[boss-level] frame=510 hero=18 index=8 level=31 offering=2")]
        [InlineData("[boss-level] frame=510 hero=18 index=9 level=31 offering=2")]
        [InlineData("[boss-level] frame=510 hero=18 index=2 level=31 offering=99")]
        [InlineData("[boss-level] frame=510 hero=18 index=2 level=31 offering=1 boss=8")]
        [InlineData("[boss-level] frame=510 hero=18 index=2 level=31 offering=1 boss=9")]
        [InlineData("[boss-level] frame=510 hero=18 index=2 level=private offering=1")]
        [InlineData("[boss-leap] frame=510 hero=18 repaired=1")]
        [InlineData("[boss-rebind] frame=510 hero=18 index=2 prior=1 actual=2")]
        [InlineData(Level + "\n" + Leap)]
        [InlineData(Roster + "\r\n[exit]")]
        [InlineData(Paid + "\n")]
        public void RejectUnknownFieldsEvenOnKnownPrefixes(string value)
        {
            Assert.False(CoopTraceFormat.Valid(value));
        }

        [Fact]
        public void UntrustedContentNeverBecomesABuildLabelOrIdentifier()
        {
            Assert.Equal(Build, CoopTraceFormat.Build("0.1.3 | abcde12 (dev, clean) | 2026-12-23 20:55 | sensitive note"));
            Assert.DoesNotContain("sensitive", CoopTraceFormat.Build("sensitive"));
            Assert.False(CoopTraceFormat.Valid(Entry.Replace("floor=55", "floor=" + "7656119" + new string('9', 10))));
            Assert.False(CoopTraceFormat.Valid(Entry + new string('z', 50000)));
            Assert.False(CoopTraceFormat.Valid("[boss-room] frame=2 index=1 nugget=" + "7656119" + new string('7', 10)));
        }

        [Fact]
        public void PartialRuntimeSurvivesRecorderAndFilteredPeerImport()
        {
            var folder = Path.Combine(Path.GetTempPath(), "EchoRuntime-" + Guid.NewGuid().ToString("N"));
            var config = new EchoTrialConfig { AllowMultiplayer = true, CoopDiagnostics = true };
            var status = new CoopRuntimeStatus(4096, 81, false, true);
            using var capture = CoopRecorder.Start(config, "", folder, null, EngineSignalTests.Boot, EngineSignalTests.Boot);
            try
            {
                var buffer = new DiagnosticLogBuffer { Recorder = capture };
                buffer.EnqueueInfo(status.FormatLogLine());
                capture.Record("[hooks] installed=Partial");
                capture.Dispose();
                var local = CoopReport.Load(capture.FileName, false);
                var peer = CoopReport.Read(new StringReader(local.Export()));
                Assert.Equal(status.FormatLogLine(), peer.Find("[coop-runtime]"));
                Assert.Equal("[hooks] installed=Partial", peer.Find("[hooks]"));
                Assert.Contains("退出恢复未就绪", peer.Summary());
                Assert.DoesNotContain("运行状态一致", CoopComparison.Compare(local, peer).Describe());
            }
            finally
            {
                capture.Dispose();
                if (capture.FileName != null) File.Delete(capture.FileName);
                if (Directory.Exists(folder)) Directory.Delete(folder);
            }
        }

        [Fact]
        public void RecorderFiltersBossEventsBeforeExport()
        {
            var folder = Path.Combine(Path.GetTempPath(), "EchoBoss-" + Guid.NewGuid().ToString("N"));
            var config = new EchoTrialConfig { AllowMultiplayer = true, CoopDiagnostics = true, UnlockTrial2 = true };
            using var capture = CoopRecorder.Start(config, "", folder, null, EngineSignalTests.Boot, EngineSignalTests.Boot);
            try
            {
                var buffer = new DiagnosticLogBuffer { Recorder = capture };
                foreach (string message in new[] { BossRoom, Rebind, Level, Leap, Level + " name=private", "[boss-rush] private" })
                    buffer.EnqueueInfo(message);
                capture.Dispose();
                var report = CoopReport.Load(capture.FileName, false);
                Assert.EndsWith(" trial2=True", report.Find("[rules]"));
                Assert.Equal(new[] { BossRoom, Rebind, Level, Leap },
                    report.Rows.Where(row => row.Stage.Length > 0).Select(row => row.Payload));
                Assert.True(report.HasLoss);
                Assert.DoesNotContain("private", File.ReadAllText(capture.FileName));
                Assert.DoesNotContain("private", report.Export());
            }
            finally
            {
                capture.Dispose();
                if (capture.FileName != null) File.Delete(capture.FileName);
                if (Directory.Exists(folder)) Directory.Delete(folder);
            }
        }
    }
}
