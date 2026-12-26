using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CrucibleRestoration;
using CrucibleRestoration.Diagnostics;
using Xunit;
using static CrucibleRestorationTests.CoopTraceTests;

namespace CrucibleRestorationTests
{
    public sealed class CoopRecorderTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "EchoUnit-" + Guid.NewGuid().ToString("N"));
        private readonly EchoTrialConfig _config = new() { CoopDiagnostics = true, AllowMultiplayer = true };
        private static string ReadLive(string name)
        {
            using var file = EngineSignals.Open(name);
            using var reader = new StreamReader(file);
            return reader.ReadToEnd();
        }
        private CoopRecorder Start(int limit = 1000, string engine = null, int capacity = 256)
        {
            return CoopRecorder.Start(_config, "0.1.3 | abcde12 (dev, clean) | 2026-12-23 20:55 | private data",
                _dir, engine, EngineSignalTests.Boot, EngineSignalTests.Boot.AddSeconds(5), limit, capacity);
        }

        [Fact]
        public void DefaultNeverCreatesDirectoryOrRecorder()
        {
            Assert.Null(CoopRecorder.Start(EchoTrialConfig.CreateDefault(), null, _dir, null, DateTime.UtcNow, DateTime.UtcNow));
            Assert.False(Directory.Exists(_dir));
        }

        [Fact]
        public void RecentSimulationEventsReachDiskEvenWithoutUpdateOrQuitAndNeverWriteRawDetails()
        {
            using var capture = Start();
            var buffer = new DiagnosticLogBuffer(16) { Recorder = capture };
            for (int i = 0; i < 20; i++) buffer.EnqueueInfo("untrusted message");
            buffer.EnqueueInfo(Offer);
            buffer.EnqueueInfo(Paid);
            buffer.EnqueueInfo("[coop-offer] Result unavailable: sensitive");
            buffer.EnqueueInfo(Entry);
            buffer.EnqueueError("[coop-entry] unrelated sensitive message");
            Assert.True(SpinWait.SpinUntil(() => capture.FileName != null && File.Exists(capture.FileName)
                && ReadLive(capture.FileName).Contains(Entry), 5000));
            var partial = ReadLive(capture.FileName);
            Assert.Contains(Offer, partial);
            Assert.Contains(Paid, partial);
            Assert.DoesNotContain("[exit]", partial);
            capture.Dispose();
            var text = File.ReadAllText(capture.FileName);
            Assert.Contains(Build, text);
            Assert.Contains(Rules, text);
            Assert.Contains("[fault] site=offer", text);
            Assert.Contains("[exit]", text);
            Assert.DoesNotContain("sensitive", text);
            Assert.DoesNotContain("untrusted", text);
            Assert.DoesNotContain("private", text);
            buffer.EnqueueInfo(Trigger);
            Assert.DoesNotContain(Trigger, File.ReadAllText(capture.FileName));
            Assert.Equal(RecorderState.Finished, capture.State);
        }

        [Fact]
        public void SeparateFilesPerLaunchEvenWhenStartTimeMatchesAndRowsAreBounded()
        {
            using var first = Start(16);
            for (int i = 0; i < 60; i++) first.Record(Pool);
            first.Dispose();
            Assert.Equal(RecorderState.Limited, first.State);
            var lines = File.ReadAllLines(first.FileName);
            Assert.True(lines.Length <= 17);
            Assert.EndsWith("[limit]", lines.Last());
            using var second = Start();
            second.Dispose();
            Assert.NotEqual(first.FileName, second.FileName);
            Assert.Equal(lines, File.ReadAllLines(first.FileName));
        }

        [Fact]
        public void FailingToOpenASidecarCannotBreakTheNormalDiagnosticQueue()
        {
            Directory.CreateDirectory(_dir);
            string file = Path.Combine(_dir, "blocked");
            File.WriteAllText(file, "do not overwrite");
            using var capture = CoopRecorder.Start(_config, "", file, null, EngineSignalTests.Boot, EngineSignalTests.Boot.AddSeconds(6));
            var buffer = new DiagnosticLogBuffer(16) { Recorder = capture };
            buffer.EnqueueInfo(Entry);
            capture.Dispose();
            Assert.Equal(RecorderState.Failed, capture.State);
            string sent = null;
            Assert.Equal(1, buffer.Flush(msg => sent = msg, null, null));
            Assert.Equal(Entry, sent);
            Assert.Equal("do not overwrite", File.ReadAllText(file));
        }

        [Fact]
        public void CapacityIsBoundedAndReportsLossUnderConcurrentLoad()
        {
            using var capture = Start(18000, capacity: 1);
            Parallel.For(0, 12000, new ParallelOptions { MaxDegreeOfParallelism = 3 }, _ => capture.Record(Pool));
            capture.Dispose();
            string text = File.ReadAllText(capture.FileName);
            Assert.Contains("[lost] count=", text);
            Assert.EndsWith("[exit]", text.TrimEnd());
        }

        [Fact]
        public void PredictedRetriesAreCountedSeparatelyFromConfirmedStreaming()
        {
            using var capture = Start();
            var buffer = new DiagnosticLogBuffer { Recorder = capture };
            buffer.EnqueueInfo(Offer);
            for (int i = 0; i < 156; i++) capture.CountSkippedStreaming();
            buffer.EnqueueInfo("[coop-stream] frame=245 source=1485587607739743779");
            capture.Dispose();
            var local = CoopReport.Load(capture.FileName, false);
            var skipped = local.Rows.Where(r => r.Tag == "[stream-skip]").ToArray();
            Assert.Equal(156, skipped.Sum(r => int.Parse(r.Get("count"))));
            Assert.True(skipped.Length < 156);
            Assert.Contains("预测帧跳过 156 次    确认帧完成 1 次", local.Summary());
            var remote = CoopReport.Read(new StringReader(local.Export().Replace("[stream-skip] count=156", "[stream-skip] count=12")));
            var compared = CoopComparison.Compare(local, remote);
            Assert.Equal(0, compared.Different);
            Assert.Equal(2, compared.Matched);
        }

        [Fact]
        public void TwoRealRecorderFilesRoundTripThroughShareAndCompare()
        {
            using var a = Start();
            using var b = Start();
            var left = new DiagnosticLogBuffer { Recorder = a };
            var right = new DiagnosticLogBuffer { Recorder = b };
            foreach (var line in new[] { Addons, "[hooks] installed=True", Roster, Offer, Paid, Generated, Pool, Entry, Trigger })
            {
                left.EnqueueInfo(line);
                if (line != Trigger) right.EnqueueInfo(line.Replace("spawn=316", "spawn=404"));
            }
            a.Dispose();
            b.Dispose();
            var first = CoopReport.Load(a.FileName, false);
            var second = CoopReport.Load(b.FileName, false);
            var path = Path.Combine(_dir, "peer.echo.txt");
            CoopReport.WriteNewFile(path, second.Export());
            Assert.Throws<IOException>(() => CoopReport.WriteNewFile(path, "overwrite"));
            var peer = CoopReport.Load(path, false);
            Assert.False(peer.IsLocal);
            Assert.True(first.HasExit && peer.HasExit);
            var comparison = CoopComparison.Compare(first, peer);
            Assert.Equal(4, comparison.Matched);
            Assert.Equal(1, comparison.Different);
            Assert.Equal(1, comparison.OnlyLeft);
            Assert.Contains("spawn", comparison.FirstDelta);
            Assert.DoesNotContain("private data", comparison.Describe());
        }

        [Fact]
        public void PollsMatchingEngineSignalsAndPreservesPartialLines()
        {
            Directory.CreateDirectory(_dir);
            string engine = Path.Combine(_dir, "test-engine.txt");
            File.WriteAllText(engine, EngineSignalTests.Header + EngineSignalTests.Sample);
            using var capture = Start(engine: engine);
            capture.Pulse(981, 2, 2);
            capture.Dispose();
            string text = File.ReadAllText(capture.FileName);
            Assert.Contains("[disconnect] reason=Desync", text);
            Assert.Contains("[engine] status=verified", text);
            Assert.Contains("[pulse] frame=981 active=2 connected=2", text);
            Assert.DoesNotContain("private", text);
            Assert.DoesNotContain("untrusted", text);
        }

        public void Dispose()
        {
            if (!Directory.Exists(_dir)) return;
            foreach (string file in Directory.EnumerateFiles(_dir)) File.Delete(file);
            Directory.Delete(_dir);
        }
    }
}
