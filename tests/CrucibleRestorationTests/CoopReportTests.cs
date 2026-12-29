using System;
using System.IO;
using System.Linq;
using System.Text;
using CrucibleRestoration.Diagnostics;
using Xunit;
using static CrucibleRestorationTests.CoopTraceTests;

namespace CrucibleRestorationTests
{
    public sealed class CoopReportTests
    {
        private const string Local = "EchoTrial-27544212-local-v1 20261223110000000 20261223110005000";
        private static readonly string[] Steps = { Offer, Paid, Generated, Pool, Entry, Trigger };
        private static string Raw(int start, params string[] rows)
        {
            return Local + "\n" + string.Join("\n", new[] { Build, Rules, Addons, "[hooks] installed=True", Roster }.Concat(rows)
                .Select((s, i) => (start + 100 * i) + " " + s)) + "\n";
        }

        private static CoopReport Log(params string[] events) => CoopReport.Read(new StringReader(Raw(1000, events)));

        private const string Reentry = "[coop-reentry] frame=403 hero=4 index=7 decision=Return";
        private const string ReentryRules = Rules + " food=True noPenalties=True reentry=True";
        private const string Runtime = "[coop-runtime] requested=4096 active=4096 recovery=True entrance=True";
        private const string Partial = "[hooks] Partial installation: check [coop-runtime] before joining a shared realm.";

        [Fact]
        public void RuntimeRoundTripsBetweenMelonAndCaptureWithoutChangingFrameComparison()
        {
            string raw = Melon +
                "[00:00:00.301] [Crucible_Restoration] " + Runtime + "\n" +
                "[00:00:00.302] [Crucible_Restoration] [hooks] All OpenBeta CrucibleRestoration Harmony + NativeHook detours installed cleanly.\n";
            var melon = CoopReport.FromMelon(new StringReader(raw));
            Assert.Equal(Runtime, melon.Find("[coop-runtime]"));
            var exported = CoopReport.Read(new StringReader(melon.Export()));
            var baseline = Log(Runtime, Offer, Paid);
            var pair = CoopComparison.Compare(baseline, exported);
            Assert.Equal(2, pair.Matched);
            Assert.Equal(0, pair.Different);
            Assert.Contains("运行状态一致且就绪", pair.Describe());
            Assert.Contains("实际 4096", melon.Summary());
            var lower = Log(Runtime.Replace("4096", "144"), Offer, Paid);
            Assert.Contains("运行状态不同", CoopComparison.Compare(baseline, lower).Describe());
        }

        [Theory]
        [InlineData("active=4096", "active=81", "实际 81")]
        [InlineData("active=4096", "active=unknown", "实际未知")]
        [InlineData("recovery=True", "recovery=False", "退出恢复未就绪")]
        [InlineData("entrance=True", "entrance=False", "入口未就绪")]
        public void MatchingConfigurationCannotHideIncompleteRuntime(string from, string to, string reason)
        {
            var unhealthy = Log(Runtime.Replace(from, to));
            Assert.Contains(reason, unhealthy.Summary());
            var mismatch = CoopComparison.Compare(Log(Runtime), unhealthy).Describe();
            Assert.Contains("运行状态不同", mismatch);
            Assert.Contains(reason, mismatch);
            var both = CoopComparison.Compare(unhealthy, unhealthy).Describe();
            Assert.DoesNotContain("运行状态一致", both);
            Assert.Contains("未就绪", both);
        }

        [Theory]
        [InlineData("")]
        [InlineData("[WARNING] ")]
        public void PartialInstallIsPreservedEvenIfRuntimeLooksHealthy(string severity)
        {
            var report = CoopReport.FromMelon(new StringReader(Melon +
                "[00:00:00.303] [Crucible_Restoration] " + Runtime + "\n" +
                "[00:00:00.304] " + severity + "[Crucible_Restoration] " + Partial + "\n"));
            Assert.Equal("[hooks] installed=Partial", report.Find("[hooks]"));
            Assert.Contains("部分安装", report.Summary());
            var peer = CoopReport.Read(new StringReader(report.Export()));
            Assert.DoesNotContain("运行状态一致", CoopComparison.Compare(Log(Runtime), peer).Describe());
        }

        [Fact]
        public void MissingOrContradictoryStatusCannotCertifyAHealthyPeer()
        {
            var good = Log(Runtime);
            Assert.Contains("缺少运行状态", Log().Summary());
            Assert.Contains("挂钩成功记录", CoopReport.FromMelon(new StringReader(Melon +
                "[00:00:00.303] [Crucible_Restoration] " + Runtime + "\n")).Summary());
            var conflicting = Log(Runtime, Runtime.Replace("active=4096", "active=81"));
            Assert.Contains("矛盾", conflicting.Summary());
            Assert.Contains("矛盾", Log(Runtime, "[hooks] installed=False").Summary());
            foreach (var peer in new[] { conflicting, Log(), Log(Runtime, "[hooks] installed=Partial") })
                Assert.DoesNotContain("运行状态一致", CoopComparison.Compare(good, peer).Describe());
        }

        [Fact]
        public void InvalidRuntimeCannotExposeArbitraryTextOrMasqueradeAsAValidCap()
        {
            var report = CoopReport.FromMelon(new StringReader(Melon +
                "[00:00:00.303] [Crucible_Restoration] " + Runtime + " player=sensitive\n" +
                "[00:00:00.304] [Other] " + Runtime + "\n"));
            Assert.Empty(report.Find("[coop-runtime]"));
            Assert.DoesNotContain("sensitive", report.Export());
            Assert.Contains("缺少运行状态", report.Summary());
            Assert.Contains("损坏或无法解析的运行状态记录", report.Summary());
        }

        [Fact]
        public void NewBossDropAndHudAndRescueRowsParseAndRecoverFlushesUnterminatedEofLine()
        {
            var report = Log(
                "[coop-rescue] frame=10 hero=2 allowDowned=True floor=5",
                "[coop-dive] frame=11 hero=2 clearedStaleTarget=9",
                "[boss-drop] frame=12 entity=7 originalRaw=65536 -> 0",
                "[boss-hud] bars=1->2 executionerSlot=0 shieldSlot=1");
            Assert.Equal("65536", report.Rows.Single(r => r.Tag == "[boss-drop]").Get("originalRaw"));
            Assert.Equal("1->2", report.Rows.Single(r => r.Tag == "[boss-hud]").Get("bars"));
            Assert.Equal("True", report.Rows.Single(r => r.Tag == "[coop-rescue]").Get("allowDowned"));
            Assert.Equal("9", report.Rows.Single(r => r.Tag == "[coop-dive]").Get("clearedStaleTarget"));

            string engine =
                "2026-12-23T11:00:00.000||Initialize engine version: 6000.3.0f1\n" +
                "> Build Id: 36880\n" +
                "2026-12-23T11:00:06.000||Disconnected: [Desync]"; // intentionally no trailing newline
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(engine));
            var capture = CoopReport.Read(new StringReader(Raw(1000, Offer)));
            Assert.True(capture.Recover(stream));
            Assert.Contains(capture.Rows, r => r.Tag == "[disconnect]" && r.Get("reason") == "Desync");
        }

        [Fact]
        public void MalformedRuntimeAlongsideHealthyRowFailsReadinessAndComparison()
        {
            var melon = CoopReport.FromMelon(new StringReader(Melon +
                "[00:00:00.301] [Crucible_Restoration] " + Runtime + "\n" +
                "[00:00:00.302] [Crucible_Restoration] [hooks] All OpenBeta CrucibleRestoration Harmony + NativeHook detours installed cleanly.\n" +
                "[00:00:00.303] [Crucible_Restoration] [coop-runtime] requested=4096 active=81 player=sensitive\n"));
            Assert.True(melon.HasLoss);
            Assert.Contains(CoopReport.InvalidRuntimeFault, melon.Export());
            Assert.DoesNotContain("sensitive", melon.Export());
            Assert.False(new CoopReport.RuntimeCheck(melon.Rows).Ready);
            Assert.DoesNotContain("运行状态一致", CoopComparison.Compare(Log(Runtime), melon).Describe());

            var exported = CoopReport.Read(new StringReader(melon.Export()));
            Assert.False(new CoopReport.RuntimeCheck(exported.Rows).Ready);
            Assert.Contains("损坏或无法解析的运行状态记录", exported.Summary());

            var capture = Log(Runtime, "[coop-runtime] requested=4096 active=81 broken");
            Assert.False(new CoopReport.RuntimeCheck(capture.Rows).Ready);
            Assert.Contains(CoopReport.InvalidRuntimeFault, capture.Export());
            Assert.DoesNotContain("运行状态一致", CoopComparison.Compare(Log(Runtime), capture).Describe());

            // Bad timestamp / oversized envelope / leading whitespace must still emit runtime/hooks fault and fail readiness.
            var badEnvelope = CoopReport.Read(new StringReader(Raw(1000, Runtime) +
                "badms [coop-runtime] requested=4096 active=81\n" +
                "999999999999 [hooks] installed=False\n"));
            Assert.True(badEnvelope.HasRuntimeFault);
            Assert.True(badEnvelope.HasHooksFault);
            Assert.Contains(CoopReport.InvalidRuntimeFault, badEnvelope.Export());
            Assert.Contains(CoopReport.InvalidHooksFault, badEnvelope.Export());
            Assert.False(new CoopReport.RuntimeCheck(badEnvelope.Rows, badEnvelope.HasRuntimeFault, badEnvelope.HasHooksFault).Ready);

            var whitespaceHooks = CoopReport.Read(new StringReader(Raw(1000, Runtime) +
                "badms  [hooks] installed=False\n"));
            Assert.True(whitespaceHooks.HasHooksFault);
            Assert.Contains(CoopReport.InvalidHooksFault, whitespaceHooks.Export());
            Assert.False(new CoopReport.RuntimeCheck(whitespaceHooks.Rows, whitespaceHooks.HasRuntimeFault, whitespaceHooks.HasHooksFault).Ready);
        }

        [Fact]
        public void RecoverDoesNotDoubleCountLiveOversizedEngineLines()
        {
            string engine =
                "2026-12-23T11:00:00.000||Initialize engine version: 6000.3.0f1\n" +
                "> Build Id: 36880\n" +
                new string('x', 2200) + "\n";
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(engine));
            var capture = CoopReport.Read(new StringReader(Raw(1000, Offer, "[lost] count=1")));
            Assert.True(capture.Recover(stream));
            Assert.Single(capture.Rows, r => r.Tag == "[lost]");
        }

        [Fact]
        public void MalformedHookLineAlongsideHealthyRowFailsReadinessAndComparison()
        {
            var melon = CoopReport.FromMelon(new StringReader(Melon +
                "[00:00:00.301] [Crucible_Restoration] " + Runtime + "\n" +
                "[00:00:00.302] [Crucible_Restoration] [hooks] All OpenBeta CrucibleRestoration Harmony + NativeHook detours installed cleanly.\n" +
                "[00:00:00.303] [Crucible_Restoration] [hooks] truncated private\n"));
            Assert.True(melon.HasLoss);
            Assert.Contains(CoopReport.InvalidHooksFault, melon.Export());
            Assert.DoesNotContain("private", melon.Export());
            Assert.False(new CoopReport.RuntimeCheck(melon.Rows).Ready);
            Assert.DoesNotContain("运行状态一致", CoopComparison.Compare(Log(Runtime), melon).Describe());
        }

        [Fact]
        public void ConflictingBuildOrRulesHeadersAreFlaggedInComparison()
        {
            var conflict = Log(Runtime, Build.Replace("abcde12", "9999999"), Rules.Replace("legacy=True", "legacy=False"));
            var text = CoopComparison.Compare(Log(Runtime), conflict).Describe();
            Assert.Contains("构建记录相互矛盾", text);
            Assert.Contains("配置记录相互矛盾", text);
        }

        [Fact]
        public void TruncatedHookAnnouncementIsNotSuccessfulInstallation()
        {
            var report = CoopReport.FromMelon(new StringReader(Melon +
                "[00:00:00.303] [Crucible_Restoration] " + Runtime + "\n" +
                "[00:00:00.304] [Crucible_Restoration] [hooks] All OpenBeta CrucibleRestoration\n"));
            Assert.Empty(report.Find("[hooks]"));
            Assert.DoesNotContain("运行状态一致", CoopComparison.Compare(Log(Runtime), report).Describe());
        }

        [Fact]
        public void MelonAndRecordedRulesAgreeOnStoryEntranceAndDistinguishShortcutPeers()
        {
            var config = new CrucibleRestoration.EchoTrialConfig
                { AllowMultiplayer = true };
            int start = Melon.IndexOf("legacyPool=", StringComparison.Ordinal);
            string log = Melon.Substring(0, start).Replace("v0.1.2 initializing", "v0.3.7 initializing") +
                config.FormatSummary() + Melon.Substring(Melon.IndexOf('\n', start));
            var report = CoopReport.FromMelon(new StringReader(log));
            Assert.Equal(CoopTraceFormat.Rules(config.Cooperative), report.Find("[rules]"));
            var other = CoopReport.FromMelon(new StringReader(log.Replace("storyEntrance=True, ", "")));
            Assert.Contains("配置不同", CoopComparison.Compare(report, other).Describe());
        }

        [Fact]
        public void AcceptedTransfersAreNotOfferingsAndDoNotRestartSaveTracking()
        {
            var report = Log(Offer, Paid, "[save-ok] cycle=2", Entry,
                "[coop-arrival] frame=3692 hero=4 action=Start index=1 chunk=123 spawn=456 accepted=True",
                "[coop-arrival] frame=3708 hero=5 action=Join index=1 chunk=123 spawn=456 accepted=True",
                "[engine] status=verified", "[disconnect] reason=Desync", "[reconnect]", "[disconnect] reason=Desync");
            var summary = report.Summary();
            Assert.Contains("献祭受理 1 次", summary);
            Assert.Contains("已记录保存完成 1 个周期    首次断线 Desync", summary);
        }

        [Fact]
        public void QuietAndDiagnosticPeersCompareActualSharedScalingEvenWithDifferentOfflineSettings()
        {
            var config = new CrucibleRestoration.EchoTrialConfig { AllowMultiplayer = true, ReduceTrialEnemyStats = true };
            int start = Melon.IndexOf("legacyPool=", StringComparison.Ordinal);
            string text = Melon.Substring(0, start).Replace("v0.1.2 initializing", "v0.3.4 initializing") +
                config.FormatSummary() + Melon.Substring(Melon.IndexOf('\n', start));
            var quiet = CoopReport.FromMelon(new StringReader(text));
            string effective = CoopTraceFormat.Rules(new CrucibleRestoration.EchoTrialConfig { AllowMultiplayer = true });
            Assert.Equal(effective, quiet.Find("[rules]"));
            Assert.Equal(effective, CoopTraceFormat.Rules(config));
            Assert.Contains("敌人血量与伤害降至 75% False", quiet.Summary());
        }

        [Fact]
        public void QuietMelonAndDetailedCaptureCanCompareFirstRoomEnemyStats()
        {
            const string sample = "[coop-stats] frame=3780 hero=48 base=10240 percent=-100 compound=49152";
            Assert.True(CoopTraceFormat.Valid(sample));
            Assert.False(CoopTraceFormat.Valid(sample + " extra"));
            var quiet = CoopReport.FromMelon(new StringReader(Melon +
                "[00:00:00.540] [Crucible_Restoration] " + sample + "\n"));
            var same = CoopComparison.Compare(Log(Offer, Paid, sample), quiet);
            Assert.Equal(3, same.Matched);
            Assert.Equal(0, same.Different);
            var changed = CoopComparison.Compare(Log(Offer, Paid, sample.Replace("49152", "65536")), quiet);
            Assert.Equal(1, changed.Different);
            Assert.Contains("compound", changed.FirstDelta);
        }

        [Fact]
        public void MatchingPoolProbesCannotHideDifferentFirstRoomTransfers()
        {
            const string join = "[coop-arrival] frame=252 hero=4 action=Join index=1 chunk=123 spawn=456 accepted=True";
            var comparison = CoopComparison.Compare(Log(Entry, join, Trigger),
                Log(Entry, join.Replace("Join", "Start"), Trigger));
            Assert.True(comparison.Aligned);
            Assert.Equal(1, comparison.Different);
            Assert.Contains("action", comparison.FirstDelta);
        }

        private const string Melon = "[23:59:59.123] Game Name: NoRestForTheWicked\n" +
            "[23:59:59.124] Unity Version: 6000.3.30f1\n" +
            "[23:59:59.127] OpenBetaInteropFix v1.0.0\n" +
            "[23:59:59.131] Barge & Return Restoration v0.1.0\n" +
            "[23:59:59.134] [Crucible_Restoration] Crucible Restoration v0.1.2 initializing\n" +
            "[23:59:59.137] [Crucible_Restoration] Build: 0.1.3 | abcde12 (dev, clean) | 2026-12-23 20:55 | private\n" +
            "[23:59:59.145] [Crucible_Restoration] Target: OpenBeta Build 27544212 | test\n" +
            "[23:59:59.160] [Crucible_Restoration] Config: legacyPool=True, atrium=True, trials=[1:True,2:False], bloodDoor=True, seneschalShop=True, more, allowMultiplayer=True, more\n" +
            "[00:00:00.120] [Crucible_Restoration] " + Offer + "\n" +
            "[00:00:00.123] [Crucible_Restoration] " + Paid + "\n" +
            "[00:00:00.140] [Other] " + Entry + "\n" +
            "[00:00:00.150] [Crucible_Restoration] " + Entry + " private\n";

        [Fact]
        public void LegacyEchoTrialRestorationPrefixStillParsesForBackwardsCompatibility()
        {
            string legacyLog = string.Join("\n", new[]
            {
                "[00:00:01.000] Game Name: NoRestForTheWicked",
                "[00:00:01.001] Unity Version: 6000.3.30f1",
                "[00:00:02.000] [Echo_Trial_Restoration] Echo Trial Restoration v0.3.15 initializing",
                "[00:00:02.001] [Echo_Trial_Restoration] Build: 0.3.15 | abc1234 (main, clean) | 2026-12-26 04:00 |",
                "[00:00:02.002] [Echo_Trial_Restoration] Target: OpenBeta Build 27653031 | CLR=6.0.0 | x64=True",
                "[00:00:02.003] [Echo_Trial_Restoration] Config: " + CrucibleRestoration.EchoTrialConfig.CreateDefault().FormatSummary(),
                "[00:00:02.100] [Echo_Trial_Restoration] [hooks] All OpenBeta EchoTrialRestoration Harmony + NativeHook detours installed cleanly.",
                "[00:00:03.000] [Echo_Trial_Restoration] " + Offer,
                "[00:00:03.001] [Echo_Trial_Restoration] " + Paid,
            });

            var report = CoopReport.FromMelon(new StringReader(legacyLog));
            Assert.False(report.HasLoss);
            Assert.Contains("[hooks] installed=True", report.Export());
            Assert.Contains(Paid, report.Export());
        }

        [Fact]
        public void MelonFallbackChecksTargetAndHandlesMidnightWithoutExposingText()
        {
            var report = CoopReport.FromMelon(new StringReader(Melon));
            string text = report.Export();
            Assert.Contains(Build, text);
            Assert.Contains(Build, CoopReport.FromMelon(new StringReader(Melon.Replace("27544212", "27653031"))).Export());
            Assert.Contains(Rules, text);
            Assert.Contains("interop=1.0.0 barge=0.1.0", text);
            Assert.Contains("1000 " + Paid, text);
            Assert.DoesNotContain("private", text);
            Assert.DoesNotContain(Entry, text);
            Assert.DoesNotContain("23:59", text);
            Assert.Throws<InvalidDataException>(() => CoopReport.FromMelon(new StringReader(Melon.Replace("27544212", "12345678"))));
            Assert.Throws<InvalidDataException>(() => CoopReport.FromMelon(new StringReader(Melon.Replace("6000.3", "6000.1"))));
        }

        [Fact]
        public void MelonFallbackReadsNewRulesWithoutInventingThemForOlderBuilds()
        {
            var config = new CrucibleRestoration.EchoTrialConfig { AllowMultiplayer = true, AllowCoopReentry = true };
            var start = Melon.IndexOf("legacyPool=", StringComparison.Ordinal);
            var end = Melon.IndexOf('\n', start);
            var updated = Melon.Substring(0, start).Replace("v0.1.2 initializing", "v0.3.1 initializing") + config.FormatSummary() + Melon.Substring(end);
            var current = CoopReport.FromMelon(new StringReader(updated));
            Assert.Equal(CoopTraceFormat.Rules(config), current.Find("[rules]"));
            var older = updated.Replace("v0.3.1 initializing", "v0.3.0 initializing").Substring(0, updated.IndexOf(", dropEchoBag=", StringComparison.Ordinal)) +
                ", coopDiagnostics=False" + Melon.Substring(end);
            var previous = CoopReport.FromMelon(new StringReader(older));
            Assert.Equal(ReentryRules, previous.Find("[rules]"));
            Assert.DoesNotContain("钱袋", previous.Summary());
            Assert.Equal(Rules, CoopReport.FromMelon(new StringReader(Melon)).Find("[rules]"));
            Assert.Contains("重进 True", current.Summary());
            Assert.Contains("配置不同", CoopComparison.Compare(current,
                CoopReport.FromMelon(new StringReader(updated.Replace("allowCoopReentry=True", "allowCoopReentry=False")))).Describe());
        }

        [Fact]
        public void BagRuleMatchesBetweenCaptureAndMelonAndHighlightsMismatchedPeers()
        {
            var config = new CrucibleRestoration.EchoTrialConfig
                { AllowMultiplayer = true, AllowCoopReentry = true, DropEchoBag = true }.Normalize().Cooperative;
            var rules = CoopTraceFormat.Rules(config);
            Assert.Contains("dropEchoBag=True", rules);
            var capture = CoopReport.Read(new StringReader(Raw(1000, Offer, Paid).Replace(Rules, rules)));
            var start = Melon.IndexOf("legacyPool=", StringComparison.Ordinal);
            var updated = Melon.Substring(0, start).Replace("v0.1.2 initializing", "v0.3.1 initializing") + config.FormatSummary() + Melon.Substring(Melon.IndexOf('\n', start));
            var same = CoopReport.FromMelon(new StringReader(updated));
            Assert.Contains("死亡回声钱袋 True", same.Summary());
            Assert.Contains("配置记录一致", CoopComparison.Compare(capture, same).Describe());
            var other = CoopReport.FromMelon(new StringReader(updated.Replace("dropEchoBag=True", "dropEchoBag=False")));
            var diff = CoopComparison.Compare(capture, other).Describe();
            Assert.Contains("配置不同", diff);
            Assert.Contains("dropEchoBag=False", diff);
            Assert.Contains("死亡回声钱袋 False", diff);
        }

        [Fact]
        public void MelonFallbackIncludesBossRulesForSupportingBuildsAndOnlyValidatedFields()
        {
            var config = new CrucibleRestoration.EchoTrialConfig
            {
                AllowMultiplayer = true,
                AllowCoopReentry = true,
                UnlockTrial2 = true,
                DropEchoBag = false,
                KeepEchoBoons = false,
            };
            int start = Melon.IndexOf("legacyPool=", StringComparison.Ordinal);
            string text = Melon.Substring(0, start) + config.FormatSummary() +
                "\n[23:59:59.170] [Crucible_Restoration] " + BossRoom +
                "\n[23:59:59.180] [Crucible_Restoration] " + Level +
                "\n[23:59:59.190] [Crucible_Restoration] " + Leap + " extra=private";
            var old = CoopReport.FromMelon(new StringReader(text));
            Assert.Equal(ReentryRules + " dropEchoBag=False keepEchoBoons=False reduceTrialEnemyStats=False storyEntrance=True directSacrifice=True", old.Find("[rules]"));
            Assert.Contains("第二试炼 未记录", old.Summary());
            string current = text.Replace("v0.1.2 initializing", "v0.3.1 initializing");
            var left = CoopReport.FromMelon(new StringReader(current));
            var right = CoopReport.FromMelon(new StringReader(current.Replace("2:True", "2:False")));
            Assert.Equal(ReentryRules + " dropEchoBag=False keepEchoBoons=False reduceTrialEnemyStats=False storyEntrance=True directSacrifice=True trial2=True", left.Find("[rules]"));
            Assert.Contains("第二试炼 True", left.Summary());
            Assert.Contains("配置不同", CoopComparison.Compare(left, right).Describe());
            Assert.Equal(BossRoom, left.Find("[boss-room]"));
            Assert.Equal(Level, left.Find("[boss-level]"));
            var wrongBoss = CoopReport.FromMelon(new StringReader(current.Replace(Level, Level + " boss=4")));
            Assert.Contains("第 5 层出现第 4 层的首领", wrongBoss.Summary());
            var unknownBoss = CoopReport.FromMelon(new StringReader(current.Replace(Level, Level + " boss=0")));
            Assert.DoesNotContain("出场顺序异常", unknownBoss.Summary());
            Assert.DoesNotContain("private", left.Export());
            Assert.Empty(left.Find("[boss-leap]"));
            Assert.True(left.HasLoss);
        }

        [Theory]
        [InlineData(BossRoom, "nugget=347037536032162506", "nugget=4088593489119459626")]
        [InlineData(Rebind, "actual=14", "actual=15")]
        [InlineData(Level, "level=31", "level=32")]
        [InlineData(Level, "offering=2", "offering=3")]
        [InlineData(Level, "index=5", "index=6")]
        [InlineData(Level + " boss=5", "boss=5", "boss=4")]
        [InlineData(Leap, "repaired=True", "repaired=False")]
        public void CompareBossEventsByFrameAndEntity(string row, string from, string to)
        {
            var comparison = CoopComparison.Compare(Log(Entry, row), Log(Entry, row.Replace(from, to)));
            Assert.True(comparison.Aligned);
            Assert.Equal(1, comparison.Different);
            Assert.Contains(from.Split('=')[0], comparison.FirstDelta);
            if (row == Level) Assert.Contains("敌人序号", comparison.FirstDelta);
            if (row == Leap) Assert.Contains("首领序号", comparison.FirstDelta);
        }

        [Fact]
        public void DistinguishSameFrameLevelChangesFromInterleavedBossEntities()
        {
            var higher = Level.Replace("level=31", "level=35");
            var other = Level.Replace("hero=18", "hero=20");
            var initial = Log(BossRoom, Level, other, higher);
            var reversed = CoopComparison.Compare(initial, Log(BossRoom, higher, Level, other));
            Assert.Equal(2, reversed.Different);
            Assert.Contains("level", reversed.FirstDelta);
            var interleaved = CoopComparison.Compare(initial, Log(BossRoom, other, Level, higher));
            Assert.Equal(4, interleaved.Matched);
            var missing = CoopComparison.Compare(initial, Log(BossRoom, Level, higher));
            Assert.Equal(1, missing.OnlyLeft);
            Assert.Equal(0, missing.Different);
        }

        [Fact]
        public void LateJoinCanAlignByAUniqueRoomOrBossWithNoEarlierOffering()
        {
            var full = Log(Offer, Entry, BossRoom, Rebind, Level, Leap);
            var partial = Log("[coop-stream] frame=500 source=5973112006018325", BossRoom, Rebind, Level, Leap);
            var compared = CoopComparison.Compare(full, partial);
            Assert.True(compared.Aligned);
            Assert.Equal(4, compared.Matched);
            Assert.Equal(2, compared.OnlyLeft);
            Assert.Equal(1, compared.OnlyRight);
            Assert.Contains("等级 31    供品档 2", full.Summary());
            Assert.Contains("沃里克大跳修正", full.Summary());
            Assert.True(CoopComparison.Compare(full, Log(Level, Leap)).Aligned);
            Assert.False(CoopComparison.Compare(Log(BossRoom, "[menu]", BossRoom), Log(BossRoom)).Aligned);
            Assert.False(CoopComparison.Compare(full, Log(Offer.Replace("213", "219"), BossRoom, Level)).Aligned);
        }

        [Fact]
        public void ReentryWithNoCardsIsDistinguishableFromATeleportRejection()
        {
            const string cards = "[coop-boons] frame=403 hero=4 index=7 initialized=True ready=True";
            var ok = Log(Offer, Entry, cards, Reentry);
            var empty = Log(Offer, Entry, cards.Replace("ready=True", "ready=False"), Reentry);
            Assert.Contains("重进补发回声选项 1 次    选项仍不可用 0 次", ok.Summary());
            Assert.Contains("选项仍不可用 1 次", empty.Summary());
            Assert.DoesNotContain("未放行", empty.Summary());
            var diff = CoopComparison.Compare(ok, empty);
            Assert.Equal(1, diff.Different);
            Assert.Contains("ready", diff.FirstDelta);
        }

        [Fact]
        public void ReturnIsAnAdmissionAndComparesTheFloorOnBothPeers()
        {
            var left = Log(Offer, Entry, Trigger, Reentry);
            Assert.DoesNotContain("未放行", left.Summary());
            Assert.Contains("复活重进 1 次", left.Summary());
            var otherFloor = CoopComparison.Compare(left, Log(Offer, Entry, Trigger, Reentry.Replace("index=7", "index=8")));
            Assert.Equal(1, otherFloor.Different);
            Assert.Contains("index", otherFloor.FirstDelta);
            string wipe = "[coop-reentry] frame=403 hero=4 index=-1 decision=NoSurvivor";
            Assert.Contains("未放行或未入场    " + wipe, Log(Offer, Entry, wipe).Summary());
        }

        [Fact]
        public void SeparateSamplingStallFromNoCaptureOrLoading()
        {
            string pulse = "[pulse] frame=932 active=2 connected=2";
            Assert.Contains("模拟帧未变化", CoopReport.Read(new StringReader(Raw(10, Offer) + "5000 " + pulse +
                "\n10000 " + pulse + "\n15000 " + pulse + "\n20000 " + pulse)).Summary());
            Assert.DoesNotContain("模拟帧未变化", CoopReport.Read(new StringReader(Raw(10, Offer) + "5000 " + pulse +
                "\n10000 [menu]\n25000 " + pulse)).Summary());
        }

        [Fact]
        public void CompareUniqueLateJoinWithoutEnforcingLocalTimes()
        {
            var joined = CoopComparison.Compare(Log(Steps), Log(Entry, Trigger));
            Assert.True(joined.Aligned);
            Assert.Equal(2, joined.Matched);
            Assert.Equal(4, joined.OnlyLeft);
        }

        [Fact]
        public void DuplicateObservationDoesNotCreateASpuriousValueMismatch()
        {
            var partial = Generated.Replace("phase=Open", "phase=Generating");
            var diff = CoopComparison.Compare(Log(Offer, partial, Generated), Log(Offer, Generated));
            Assert.Equal(0, diff.Different);
            Assert.Equal(1, diff.OnlyLeft);
            Assert.Equal(2, diff.Matched);
        }

        [Fact]
        public void ExportDropsMachineTimesAndPartialOrUntrustedLines()
        {
            var report = CoopReport.Read(new StringReader(Raw(1000, Steps) +
                "99 a private line\n55 " + Entry + " extra=private\n100 [coop-pool] frame=partial"));
            var safe = report.Export();
            Assert.DoesNotContain("private", safe);
            Assert.DoesNotContain("202612231100", safe);
            Assert.DoesNotContain("partial", safe);
            Assert.Contains(Trigger, safe);
            Assert.Contains("[unparsed]", safe);
            Assert.False(report.HasExit);
            Assert.True(report.HasLoss);
            Assert.Equal(safe, CoopReport.Read(new StringReader(safe)).Export());
        }

        [Fact]
        public void CannotImportArbitraryTextAsACapture()
        {
            Assert.Throws<InvalidDataException>(() => CoopReport.Read(new StringReader("untrusted\n" + Offer)));
            Assert.Throws<InvalidDataException>(() => CoopReport.Read(new StringReader(Local + "\n")));
            Assert.Throws<InvalidDataException>(() => CoopReport.Read(new StringReader(Local + "\n3 randomness")));
        }

        [Fact]
        public void MergeCrashTailOnlyFromSameLaunchAndWithoutDoubleCounting()
        {
            var report = Log(Offer, Paid);
            using var other = new MemoryStream(Encoding.UTF8.GetBytes(EngineSignalTests.Header.Replace("36880", "99999") + EngineSignalTests.Sample));
            Assert.False(report.Recover(other));
            Assert.DoesNotContain("[save-ok]", report.Export());
            using var right = new MemoryStream(Encoding.UTF8.GetBytes(EngineSignalTests.Header + EngineSignalTests.Sample));
            Assert.True(report.Recover(right));
            right.Position = 0;
            Assert.True(report.Recover(right));
            Assert.Equal(1, report.Rows.Count(r => r.Tag == "[save-ok]"));
            Assert.Equal(3, report.Rows.Count(r => r.Tag == "[disconnect]"));
            Assert.Contains("Desync", report.Summary());
            // Anonymous exports have no authority to request local files.
            var peer = CoopReport.Read(new StringReader(report.Export()));
            Assert.False(peer.Recover(right));
        }

        [Fact]
        public void LegacyInputMustIdentifyOpenBetaAndCannotClaimATrialAction()
        {
            var text = EngineSignalTests.Header + EngineSignalTests.Sample;
            var legacy = CoopReport.FromEngine(new MemoryStream(Encoding.UTF8.GetBytes(text)));
            Assert.Contains("InvalidSaveData", legacy.Summary());
            Assert.DoesNotContain(Offer, legacy.Export());
            Assert.False(CoopComparison.Compare(legacy, Log(Steps)).Aligned);
            Assert.Throws<InvalidDataException>(() => CoopReport.FromEngine(
                new MemoryStream(Encoding.UTF8.GetBytes(text.Replace("36880", "99999")))));
        }

        [Fact]
        public void SameConfirmedFramesAlignDespiteClockOffsetAndLocalHudQueries()
        {
            var left = CoopReport.Read(new StringReader(Raw(20, Steps)));
            var right = CoopReport.Read(new StringReader(Raw(210000, Steps.Concat(new[]
            {
                "[coop-ready] frame=241 players=2/2 decision=Proceed", "[menu]", "[exit]"
            }).ToArray())));
            var diff = CoopComparison.Compare(left, right);
            Assert.True(diff.Aligned);
            Assert.Equal(6, diff.Matched);
            Assert.Equal(0, diff.Different);
            Assert.Equal(0, diff.OnlyLeft + diff.OnlyRight);
            Assert.True(right.HasExit);
            Assert.False(left.HasExit);
            Assert.Contains("未记录退出", diff.Describe());
        }

        [Fact]
        public void NamesTheFirstDivergentFieldAndDoesNotMislabelMissingTail()
        {
            var a = Log(Steps);
            var b = Log(Offer, Paid, Generated, Pool, Entry.Replace("spawn=316", "spawn=778"));
            var diff = CoopComparison.Compare(a, b);
            Assert.True(diff.Aligned);
            Assert.Equal(1, diff.Different);
            Assert.Equal(1, diff.OnlyLeft);
            Assert.Equal(0, diff.OnlyRight);
            Assert.Contains("245", diff.FirstDelta);
            Assert.Contains("spawn", diff.FirstDelta);
            Assert.Contains("316", diff.FirstDelta);
            Assert.Contains("778", diff.FirstDelta);
            var lost = CoopComparison.Compare(a, Log(Offer, Paid, Generated));
            Assert.Equal(0, lost.Different);
            Assert.Equal(3, lost.OnlyLeft);
        }

        [Fact]
        public void KeepDifferentPlayersSeparateEvenOnTheSameFrame()
        {
            var second = Entry.Replace("hero=4", "hero=5");
            var diff = CoopComparison.Compare(Log(Offer, Paid, Entry, second), Log(Offer, Paid, second, Entry));
            Assert.Equal(0, diff.Different);
            Assert.Equal(4, diff.Matched);
        }

        [Fact]
        public void WithoutASharedAttemptNeverConcludeThePeersAgree()
        {
            var diff = CoopComparison.Compare(Log(Offer, Entry), Log(Offer.Replace("213", "215"), Entry));
            Assert.False(diff.Aligned);
            Assert.False(CoopComparison.Compare(Log(Offer, Entry, "[menu]", Offer, Entry), Log(Offer, Entry)).Aligned);
            Assert.False(CoopComparison.Compare(Log("[menu]"), Log("[menu]")).Aligned);
        }

        [Fact]
        public void SelectLatestSharedRunWithoutMergingPreviousOrLaterAttempts()
        {
            var other = Offer.Replace("frame=213", "frame=3100");
            var diff = CoopComparison.Compare(Log(Offer, Paid, "[menu]", other), Log(Steps));
            Assert.True(diff.Aligned);
            Assert.Equal(2, diff.Matched);
            Assert.Equal(0, diff.OnlyLeft);
            Assert.Equal(4, diff.OnlyRight);
        }

        [Fact]
        public void UnknownSaveDataIsNotReportedAsZero()
        {
            string report = Log(Steps).Summary();
            Assert.Contains("保存和断线情况未知", report);
            Assert.DoesNotContain("保存排队 0", report);
            Assert.DoesNotContain("0 个不同的保存完成周期", report);
        }

        [Fact]
        public void ComparisonSeparatesTheCurrentAttemptFromOlderDisconnects()
        {
            var a = Log("[disconnect] reason=Desync", "[menu]", Offer, Paid, Entry, Trigger,
                "[save-ok] cycle=5", "[save-ok] cycle=6", "[disconnect] reason=SaveCycleTimeout", "[menu]");
            var b = Log(Offer, Paid, Entry, "[disconnect] reason=InvalidSaveData", "[menu]");
            var diff = CoopComparison.Compare(a, b);
            Assert.Contains("A 本次    已记录保存完成 2 个周期    首次断线 SaveCycleTimeout", diff.Describe());
            Assert.Contains("B 本次    已记录保存完成 0 个周期    首次断线 InvalidSaveData", diff.Describe());
        }

        [Fact]
        public void WarnIfVersionSettingsOrAddonSetsDiffer()
        {
            var modified = Raw(400, Steps).Replace("rev=abcde12", "rev=cde4567")
                .Replace("legacy=True", "legacy=False").Replace("barge=none", "barge=0.1.0");
            string text = CoopComparison.Compare(Log(Steps), CoopReport.Read(new StringReader(modified))).Describe();
            Assert.Contains("构建不同", text);
            Assert.Contains("配置不同", text);
            Assert.Contains("插件不同", text);
        }

        [Fact]
        public void MalformedTabAndLeadingSpaceRuntimeAndHooksLinesFailReadiness()
        {
            string rawTabHooks = Raw(20, Runtime) + "badms\t[hooks] installed=False\n";
            var tabReport = CoopReport.Read(new StringReader(rawTabHooks));
            Assert.True(tabReport.HasHooksFault);
            Assert.True(tabReport.HasLoss);
            Assert.Contains(CoopReport.InvalidHooksFault, tabReport.Export());
            Assert.False(new CoopReport.RuntimeCheck(tabReport.Rows, tabReport.HasRuntimeFault, tabReport.HasHooksFault).Ready);

            string rawSpaceRuntime = Raw(20, Runtime) + "  badms [coop-runtime] active=81\n";
            var spaceReport = CoopReport.Read(new StringReader(rawSpaceRuntime));
            Assert.True(spaceReport.HasRuntimeFault);
            Assert.True(spaceReport.HasLoss);
            Assert.Contains(CoopReport.InvalidRuntimeFault, spaceReport.Export());
            Assert.False(new CoopReport.RuntimeCheck(spaceReport.Rows, spaceReport.HasRuntimeFault, spaceReport.HasHooksFault).Ready);
        }

        [Fact]
        public void RecoverDoesNotSubtractRecorderQueueLostFromOversizedEngineDrops()
        {
            string engine =
                "2026-12-23T11:00:00.000||Initialize engine version: 6000.3.0f1\n" +
                "> Build Id: 36880\n" +
                new string('x', 2200) + "\n";
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(engine));
            var capture = CoopReport.Read(new StringReader(Raw(1000, Offer, "[lost] count=3 source=queue")));
            Assert.True(capture.Recover(stream));
            Assert.Contains(capture.Rows, r => r.Tag == "[lost]" && r.Get("source") == "queue" && r.Get("count") == "3");
            Assert.Contains(capture.Rows, r => r.Tag == "[lost]" && r.Get("source") == "engine" && r.Get("count") == "1");
        }
    }
}
