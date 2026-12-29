using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CrucibleRestoration.Diagnostics;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class EngineSignalTests
    {
        internal static readonly DateTime Boot = new(2026, 12, 23, 11, 0, 0, DateTimeKind.Utc);
        internal const string Header = "2026-12-23T11:00:01.000|?|12||Initialize engine version: 6000.3.30f1m1 (test)\r\n  > Build Id:               36880\r\n";
        internal const string Stamp = "2026-12-23T11:00:21.123|E|45||";
        internal const string Sample = Stamp + "[SaveDataHandler] Enqueued save cycle 7, isDesignatedProvider=True, chunks=6\n" +
            Stamp + "[SaveCycle] Cycle 7 completed successfully (utcTicks=unused)\n" +
            Stamp + "[SaveCycle] BackendSaveResult: cycle=7, success=False, utcTicks=unused\n" +
            Stamp + "Disconnected: [InvalidSaveData]\n" + Stamp + "Disconnected: [SaveCycleTimeout] No save cycle completed for 150 s\n" +
            Stamp + "Disconnected: [Desync]\n" + Stamp + "[Session] Reconnecting due to Desync | Counts: private\n" +
            Stamp + "NullReferenceException: untrusted text\n  at Quantum.ReturnSpellActionData.CanAffordAction (private)\n" +
            Stamp + "Missing loading screen background for entrance\n" + Stamp + "Crash!!!\n";

        private static MemoryStream Data(string value) => new(Encoding.UTF8.GetBytes(value));

        [Theory]
        [InlineData("36880")]
        [InlineData("37072")]
        [InlineData("37081")]
        public void OnlyCopyKnownSignalsFromTheOpenBetaProcessWindow(string build)
        {
            using var stream = Data(Header.Replace("36880", build) + Sample);
            var rows = new List<string>();
            var reader = new EngineSignals(Boot, Boot.AddSeconds(6));
            reader.Poll(stream, (ms, msg) =>
            {
                Assert.Equal(21123, ms);
                Assert.True(CoopTraceFormat.Valid(msg));
                rows.Add(msg);
            });
            Assert.True(reader.Verified);
            Assert.Equal(new[] { "[save-start] cycle=7 provider=True chunks=6", "[save-ok] cycle=7",
                "[save-result] cycle=7 success=False", "[disconnect] reason=InvalidSaveData",
                "[disconnect] reason=SaveCycleTimeout", "[disconnect] reason=Desync", "[reconnect]",
                "[error] type=NullReference", "[stack] site=ReturnSpell", "[error] type=LoadBackground",
                "[error] type=Crash" }, rows);
        }

        [Theory]
        [InlineData("36880", "12345")]
        [InlineData("36880", "370810")]
        [InlineData("6000.3.", "6000.1.")]
        [InlineData("11:00:01", "10:59:30")]
        [InlineData("11:00:01", "11:02:45")]
        [InlineData("Build Id:", "Other:")]
        public void IgnoreWrongBuildOrUnrelatedSession(string original, string wrong)
        {
            using var stream = Data(Header.Replace(original, wrong) + Sample);
            var reader = new EngineSignals(Boot, Boot.AddSeconds(6));
            reader.Poll(stream, (ms, msg) => throw new InvalidOperationException("crossed launches"));
            Assert.False(reader.Verified);
        }

        [Fact]
        public void PreservePartialLineWithoutDuplicatingOrExposingUnrecognizedData()
        {
            using var stream = new MemoryStream();
            void Append(string text)
            {
                long before = stream.Position;
                stream.Position = stream.Length;
                stream.Write(Encoding.UTF8.GetBytes(text));
                stream.Position = before;
            }
            var reader = new EngineSignals(Boot, Boot.AddSeconds(6));
            var rows = new List<string>();
            Append(Header + Stamp + "Disconnected: [Des");
            reader.Poll(stream, (_, message) => rows.Add(message));
            Assert.Empty(rows);
            Append("ync]\n" + Stamp + new string('x', 38000) + "\n" + Stamp + "Disconnected: [private]\n");
            reader.Poll(stream, (_, message) => rows.Add(message));
            reader.Poll(stream, (_, message) => rows.Add(message));
            Assert.Equal(new[] { "[disconnect] reason=Desync", "[disconnect] reason=Other" }, rows);
        }

        [Fact]
        public void CountEachRejectedStreamingWriteAndAttributeOnlyMatchingStacks()
        {
            const string error = Stamp + "InvalidOperationException: Cannot write to SharedVerifiedData on a non-verified Frame.\n";
            const string common = "  at Quantum.StreamingNodePayloadRequestsAPI.GetReadOrWrite (private)\n" +
                "  at Quantum.InfiniteDungeonDirector.UpdateStreaming (private)\n";
            const string entry = "  at Quantum.InfiniteDungeonDirector.StartRunForCharacter (private)\n";
            const string next = "  at Quantum.InfiniteDungeonDirector.TeleportToNextSpawnPoint (private)\n";
            using var source = Data(Header + error + common + entry + error + common + entry +
                error + common + next + error + next + Stamp + "InvalidOperationException: other\n" + common + next);
            var reader = new EngineSignals(Boot, Boot.AddSeconds(6));
            var rows = new List<string>();
            reader.Poll(source, (_, item) => { Assert.True(CoopTraceFormat.Valid(item)); rows.Add(item); });
            Assert.Equal(4, rows.FindAll(x => x == "[error] type=UnverifiedWrite").Count);
            Assert.Equal(2, rows.FindAll(x => x == "[stream-write] stage=Entry").Count);
            Assert.Single(rows.FindAll(x => x == "[stream-write] stage=NextFloor"));
            var report = CoopReport.FromEngine(Data(Header + error + common + entry + error + common + next));
            Assert.Contains("入场 1 次    换层 1 次", report.Summary());
        }

        [Fact]
        public void KeepFloorUiAndRoomEventsSeparateFromStreaming()
        {
            var report = CoopReport.FromEngine(Data(Header + Stamp + "IndexOutOfRangeException: private\n" +
                "  at Moon.Forsaken.RogueliteCrucibleHUD.UpdateCurrentRogueliteFloorUI (private)\n" +
                Stamp + "NullReferenceException: private\n  at Moon.Forsaken.CoreTelemetry.RecordCrucibleRoomStart (private)\n" +
                Stamp + "NullReferenceException: private\n  at Moon.Forsaken.CoreTelemetry.RecordCrucibleRoomCompletion (private)\n"));
            Assert.Contains("[stack] site=FloorUI", report.Export());
            Assert.Contains("[stack] site=RoomStart", report.Export());
            Assert.Contains("[stack] site=RoomEnd", report.Export());
            Assert.DoesNotContain("[stream-write]", report.Export());
        }

        [Fact]
        public void DoNotReadBeyondARestartedEngineWithinOneFile()
        {
            using var stream = Data(Header + Stamp + "Disconnected: [Desync]\n" + Header + Sample);
            var reader = new EngineSignals(Boot, Boot.AddSeconds(6));
            var rows = new List<string>();
            reader.Poll(stream, (_, message) => rows.Add(message));
            Assert.Equal(new[] { "[disconnect] reason=Desync" }, rows);
        }

        [Fact]
        public void FlushEmitsTrailingUnterminatedCrashLineOnce()
        {
            using var stream = Data(Header + Stamp + "Crash!!!");
            var reader = new EngineSignals(Boot, Boot.AddSeconds(6));
            var rows = new List<string>();
            reader.Poll(stream, (_, message) => rows.Add(message));
            Assert.Empty(rows);
            reader.Flush((_, message) => rows.Add(message));
            reader.Flush((_, message) => rows.Add(message));
            Assert.Equal(new[] { "[error] type=Crash" }, rows);
        }

        [Theory]
        [InlineData(2047, false, 0)]
        [InlineData(2048, true, 1)]
        [InlineData(4096, true, 1)]
        public void FlagOversizedLineWithoutSettingFatalTruncated(int lineLength, bool expectOversized, int expectDropped)
        {
            string line = Stamp + new string('a', lineLength - Stamp.Length);
            using var stream = Data(Header + line + "\n" + Stamp + "Disconnected: [Desync]\n");
            var reader = new EngineSignals(Boot, Boot.AddSeconds(6));
            var rows = new List<string>();
            reader.Poll(stream, (_, message) => rows.Add(message));
            Assert.True(reader.Verified);
            Assert.False(reader.Truncated);
            Assert.Equal(expectOversized, reader.SawOversizedLine);
            Assert.Equal(expectDropped, reader.DroppedLines);
            Assert.Equal(new[] { "[disconnect] reason=Desync" }, rows);
        }

        [Fact]
        public void FlushFlagsOverlongUnterminatedLineAsOversized()
        {
            using var stream = Data(Header + new string('x', 2048));
            var reader = new EngineSignals(Boot, Boot.AddSeconds(6));
            var rows = new List<string>();
            reader.Poll(stream, (_, message) => rows.Add(message));
            Assert.False(reader.SawOversizedLine);
            Assert.False(reader.Truncated);
            reader.Flush((_, message) => rows.Add(message));
            Assert.True(reader.SawOversizedLine);
            Assert.Equal(1, reader.DroppedLines);
            Assert.False(reader.Truncated);
            Assert.Empty(rows);
        }
    }
}
