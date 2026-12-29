using System;
using System.Collections.Generic;
using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class SpokenMarketDialogueTests
    {
        private static EchoTrialConfig Story => new EchoTrialConfig
        {
            AllowMultiplayer = true,
            UnlockTrial2 = true
        }.Normalize();

        [Fact]
        public void DefaultConfigEnablesBuiltInStoryEntranceAndResolvesAllMarketLines()
        {
            var def = EchoTrialConfig.CreateDefault();
            Assert.True(def.RestoreSpokenAndUnspoken);
            Assert.True(def.StoryEntrance);

            foreach (SpokenMarketLine spec in SpokenMarketDialogueCatalog.AllLines)
            {
                Assert.True(SpokenMarketDialogueCatalog.TryGetLine(def, spec.ActionGuid, out _));
                Assert.False(SpokenMarketDialogueCatalog.TryGetLine(null, spec.ActionGuid, out _));
            }

            var noAtrium = new EchoTrialConfig { UnlockAtriumAccess = false };
            Assert.True(noAtrium.RestoreSpokenAndUnspoken);
            Assert.False(noAtrium.StoryEntrance);
            Assert.False(SpokenMarketDialogueCatalog.TryGetLine(noAtrium, SpokenMarketDialogueCatalog.EndGameLine1, out _));
        }

        [Fact]
        public void StoryModeResolvesAllSevenMarketplaceLinesAndIgnoresUnrelatedActions()
        {
            long[] expectedActions =
            {
                SpokenMarketDialogueCatalog.EndGameLine1,
                SpokenMarketDialogueCatalog.EndGameLine2,
                SpokenMarketDialogueCatalog.EndGameLine3,
                SpokenMarketDialogueCatalog.EndGameLine4,
                SpokenMarketDialogueCatalog.RetalkLine1,
                SpokenMarketDialogueCatalog.RetalkLine2,
                SpokenMarketDialogueCatalog.RetalkLine3,
            };

            Assert.Equal(7, SpokenMarketDialogueCatalog.AllLines.Count);

            foreach (var cfg in new[] { Story, Story.Cooperative })
            {
                foreach (long actionGuid in expectedActions)
                {
                    Assert.True(SpokenMarketDialogueCatalog.TryGetLine(cfg, actionGuid, out var line));
                    Assert.NotNull(line);
                    Assert.Equal(actionGuid, line.ActionGuid);
                }

                // Other Elsa lines and invalid IDs must pass through untouched.
                Assert.False(SpokenMarketDialogueCatalog.TryGetLine(cfg, 0L, out _));
                Assert.False(SpokenMarketDialogueCatalog.TryGetLine(cfg, 912497395479228355L, out _));
                Assert.False(SpokenMarketDialogueCatalog.TryGetLine(cfg, 2093760668891026730L, out _));
                Assert.False(SpokenMarketDialogueCatalog.TryGetLine(cfg, 4484020138517905851L, out _));
            }
        }

        [Fact]
        public void LocaleCoverageAndGenderTagsMatchVerifiedOfficialAssets()
        {
            var expectedLocaleCounts = new Dictionary<long, int>
            {
                [SpokenMarketDialogueCatalog.EndGameLine1] = 13,
                [SpokenMarketDialogueCatalog.EndGameLine2] = 13,
                [SpokenMarketDialogueCatalog.EndGameLine3] = 12,
                [SpokenMarketDialogueCatalog.EndGameLine4] = 12,
                [SpokenMarketDialogueCatalog.RetalkLine1] = 12,
                [SpokenMarketDialogueCatalog.RetalkLine2] = 13,
                [SpokenMarketDialogueCatalog.RetalkLine3] = 13,
            };

            var seenMessageIds = new HashSet<string>(StringComparer.Ordinal);
            var seenEventIds = new HashSet<uint>();

            foreach (SpokenMarketLine line in SpokenMarketDialogueCatalog.AllLines)
            {
                Assert.Equal(expectedLocaleCounts[line.ActionGuid], line.Texts.PopulatedLocaleCount);

                // All 12 core locales must be populated on every line.
                Assert.False(string.IsNullOrWhiteSpace(line.Texts.English));
                Assert.False(string.IsNullOrWhiteSpace(line.Texts.French));
                Assert.False(string.IsNullOrWhiteSpace(line.Texts.Italian));
                Assert.False(string.IsNullOrWhiteSpace(line.Texts.German));
                Assert.False(string.IsNullOrWhiteSpace(line.Texts.Spanish));
                Assert.False(string.IsNullOrWhiteSpace(line.Texts.BrazilianPortuguese));
                Assert.False(string.IsNullOrWhiteSpace(line.Texts.TraditionalChinese));
                Assert.False(string.IsNullOrWhiteSpace(line.Texts.SimplifiedChinese));
                Assert.False(string.IsNullOrWhiteSpace(line.Texts.Korean));
                Assert.False(string.IsNullOrWhiteSpace(line.Texts.Russian));
                Assert.False(string.IsNullOrWhiteSpace(line.Texts.Japanese));
                Assert.False(string.IsNullOrWhiteSpace(line.Texts.Polish));

                if (expectedLocaleCounts[line.ActionGuid] == 13)
                    Assert.False(string.IsNullOrWhiteSpace(line.Texts.Turkish));
                else
                    Assert.Equal(string.Empty, line.Texts.Turkish);

                // Synthetic MessageId must be unique and distinct from SourceMessageId to avoid LocalizationSystem cache collisions.
                Assert.False(string.IsNullOrWhiteSpace(line.MessageId));
                Assert.NotEqual(line.SourceMessageId, line.MessageId);
                Assert.True(seenMessageIds.Add(line.MessageId));
                Assert.True(seenEventIds.Add(line.ExpectedWwiseEventId));
            }

            // Verify <%g ... | ... %> native gender tags are preserved verbatim.
            Assert.True(SpokenMarketDialogueCatalog.TryGetLine(SpokenMarketDialogueCatalog.EndGameLine3, out var eg3));
            Assert.Contains("<%g 你们 | 妳们 %>", eg3.Texts.SimplifiedChinese);
            Assert.Contains("<%g 你 | 妳 %>", eg3.Texts.TraditionalChinese);

            Assert.True(SpokenMarketDialogueCatalog.TryGetLine(SpokenMarketDialogueCatalog.EndGameLine4, out var eg4));
            Assert.Contains("<%g 你们 | 妳们 %>", eg4.Texts.SimplifiedChinese);
            Assert.Contains("<%g 你 | 妳 %>", eg4.Texts.TraditionalChinese);
            Assert.Contains("<%g сам | сама %>", eg4.Texts.Russian);

            Assert.True(SpokenMarketDialogueCatalog.TryGetLine(SpokenMarketDialogueCatalog.RetalkLine1, out var rt1));
            Assert.Contains("<%g 你 | 妳 %>", rt1.Texts.SimplifiedChinese);
            Assert.Contains("<%g 你 | 妳 %>", rt1.Texts.TraditionalChinese);
        }

        [Theory]
        [InlineData(SpokenMarketDialogueCatalog.EndGameLine1, 0x4C6B00B7C988BE97UL, 0x40C78B08C2E45FBFUL, 3167023188u)]
        [InlineData(SpokenMarketDialogueCatalog.EndGameLine2, 0x414EFA97C86DBA9BUL, 0x0135B790CE6C82BCUL, 2239352428u)]
        [InlineData(SpokenMarketDialogueCatalog.EndGameLine3, 0x4C4E2F6A26147C31UL, 0x692CCCA1763B58B7UL, 3961206956u)]
        [InlineData(SpokenMarketDialogueCatalog.RetalkLine1, 0x40B4AA37956BAC85UL, 0xBB120A62F137779EUL, 568164079u)]
        public void FourFallbackLinesProduceExactSoundbanksTableSerializableGuidHalves(
            long actionGuid, ulong expectedData1, ulong expectedData2, uint expectedEventId)
        {
            Assert.True(SpokenMarketDialogueCatalog.TryGetLine(actionGuid, out var line));
            Assert.False(line.UsesNativeAudio);
            Assert.True(line.HasAudioFallback);
            Assert.Equal(expectedEventId, line.ExpectedWwiseEventId);
            Assert.True(line.TryGetAudioGuidParts(out ulong data1, out ulong data2));
            Assert.Equal(expectedData1, data1);
            Assert.Equal(expectedData2, data2);
        }

        [Theory]
        [InlineData(SpokenMarketDialogueCatalog.EndGameLine4, 3682985441u)]
        [InlineData(SpokenMarketDialogueCatalog.RetalkLine2, 3659293234u)]
        [InlineData(SpokenMarketDialogueCatalog.RetalkLine3, 3250213289u)]
        public void ThreeVerbatimLinesLeaveAudioEventUnsetSoNativeVoicePckPlaysUntouched(
            long actionGuid, uint expectedEventId)
        {
            Assert.True(SpokenMarketDialogueCatalog.TryGetLine(actionGuid, out var line));
            Assert.True(line.UsesNativeAudio);
            Assert.False(line.HasAudioFallback);
            Assert.Null(line.AudioEventGuid);
            Assert.Equal(expectedEventId, line.ExpectedWwiseEventId);
            Assert.False(line.TryGetAudioGuidParts(out ulong data1, out ulong data2));
            Assert.Equal(0UL, data1);
            Assert.Equal(0UL, data2);
        }

        [Theory]
        [InlineData("DDE33351-B2F0-4C88-9586-CBB8FAEBCDCD", 0x4C88B2F0DDE33351UL, 0xCDCDEBFAB8CB8695UL)]
        [InlineData("73273A1A-287B-4052-BAD9-6CD689E84919", 0x4052287B73273A1AUL, 0x1949E889D66CD9BAUL)]
        [InlineData("103C1F5E-89F0-4567-A3FD-11C4C9856796", 0x456789F0103C1F5EUL, 0x966785C9C411FDA3UL)]
        public void ToSerializableGuidPartsMatchesSoundbanksTableLayoutForNativeReferenceGuids(
            string guidText, ulong expectedData1, ulong expectedData2)
        {
            var (data1, data2) = SpokenMarketDialogueCatalog.ToSerializableGuidParts(Guid.Parse(guidText));
            Assert.Equal(expectedData1, data1);
            Assert.Equal(expectedData2, data2);
        }

        [Fact]
        public void AllSevenAudioClipsFitStrictlyInsideTheirTimelineSlots()
        {
            foreach (SpokenMarketLine line in SpokenMarketDialogueCatalog.AllLines)
            {
                Assert.True(line.AudioDurationMs > 0, $"{line.LineName} audio duration must be positive");
                Assert.True(line.SlotDurationMs > 0, $"{line.LineName} slot duration must be positive");
                Assert.InRange(line.AudioDurationMs, 1, line.SlotDurationMs);
            }
        }

        [Fact]
        public void RestoreTrackerPreservesOriginalOnRetalkRefreshesDestroyedAndNeverCapturesRuntimeMessage()
        {
            var tracker = new SpokenMarketRestoreTracker<FakeSubtitle, FakeMessage, FakeTimeline>();
            var originalMsg = new FakeMessage("hidden_original");
            var runtimeMsg = new FakeMessage("runtime_restored");
            var sub1 = new FakeSubtitle { Alive = true };
            var tl1 = new FakeTimeline();
            var key = new IntPtr(0x1234);

            // First touch records original.
            Assert.True(tracker.Track(key, sub1, originalMsg, null, s => s.Alive, m => ReferenceEquals(m, runtimeMsg)));
            Assert.Equal(1, tracker.Count);

            // Second touch (retalk) on same alive subtitle does not overwrite original, but backfills timeline.
            Assert.False(tracker.Track(key, sub1, runtimeMsg, tl1, s => s.Alive, m => ReferenceEquals(m, runtimeMsg)));
            Assert.Equal(1, tracker.Count);

            // If subtitle was destroyed and a new one reused the pointer, never capture our runtime message.
            sub1.Alive = false;
            var sub2 = new FakeSubtitle { Alive = true };
            Assert.False(tracker.Track(key, sub2, runtimeMsg, tl1, s => s.Alive, m => ReferenceEquals(m, runtimeMsg)));

            // Replacing destroyed subtitle with a real original succeeds.
            var originalMsg2 = new FakeMessage("hidden_original_2");
            Assert.True(tracker.Track(key, sub2, originalMsg2, tl1, s => s.Alive, m => ReferenceEquals(m, runtimeMsg)));

            var drained = tracker.DrainAll();
            Assert.Single(drained);
            Assert.Same(sub2, drained[0].Subtitle);
            Assert.Same(originalMsg2, drained[0].OriginalMessage);
            Assert.Same(tl1, drained[0].Timeline);
            Assert.Equal(0, tracker.Count);
            Assert.Empty(tracker.DrainAll());
        }

        [Fact]
        public void RestoreTrackerShouldRestoreOnlyWhenCurrentMessageMatchesInstalledRuntimeMessage()
        {
            var tracker = new SpokenMarketRestoreTracker<FakeSubtitle, FakeMessage, FakeTimeline>();
            var originalMsg = new FakeMessage("original");
            var runtimeMsg = new FakeMessage("runtime");
            var foreignMsg = new FakeMessage("third_party");
            var sub = new FakeSubtitle { Alive = true };

            Assert.True(tracker.Track(new IntPtr(0x5555), sub, originalMsg, null, s => s.Alive, m => ReferenceEquals(m, runtimeMsg), runtimeMsg));
            var entry = tracker.DrainAll()[0];

            Assert.True(SpokenMarketRestoreTracker<FakeSubtitle, FakeMessage, FakeTimeline>.ShouldRestore(entry, runtimeMsg, ReferenceEquals));
            Assert.False(SpokenMarketRestoreTracker<FakeSubtitle, FakeMessage, FakeTimeline>.ShouldRestore(entry, foreignMsg, ReferenceEquals));
            Assert.False(SpokenMarketRestoreTracker<FakeSubtitle, FakeMessage, FakeTimeline>.ShouldRestore(entry, null, ReferenceEquals));
        }

        [Fact]
        public void MarketDialogueCircuitBreakerTripsAndResetsCleanly()
        {
            long tick = 0;
            var breaker = new HookCircuitBreaker(
                "MarketDialoguePresentation",
                maxErrors: 3,
                rateLimitMs: 1000,
                timestampProvider: () => tick,
                ticksPerSecond: 1000);
            Assert.True(breaker.CanExecute);

            tick = 100;
            Assert.False(breaker.RecordFailure("err1").JustTripped);
            Assert.True(breaker.CanExecute);
            tick = 200;
            Assert.False(breaker.RecordFailure("err2").JustTripped);
            Assert.True(breaker.CanExecute);
            tick = 300;
            Assert.True(breaker.RecordFailure("err3").JustTripped);
            Assert.False(breaker.CanExecute);

            breaker.Reset();
            Assert.True(breaker.CanExecute);
            Assert.Equal(0, breaker.ErrorCount);
        }

        [Fact]
        public void PooledSubtitleReusedWithNewNativeMessageUpdatesOriginalMessage()
        {
            var tracker = new SpokenMarketRestoreTracker<FakeSubtitle, FakeMessage, FakeTimeline>();
            var subtitle = new FakeSubtitle { Alive = true };
            var nativeA = new FakeMessage("nativeA");
            var runtimeA = new FakeMessage("runtimeA");
            var nativeB = new FakeMessage("nativeB");
            var runtimeB = new FakeMessage("runtimeB");

            bool IsRuntime(FakeMessage m) => ReferenceEquals(m, runtimeA) || ReferenceEquals(m, runtimeB);

            Assert.True(tracker.Track(new IntPtr(10), subtitle, nativeA, new FakeTimeline(), s => s.Alive, IsRuntime, runtimeA));
            // Same pooled subtitle still showing runtimeA must keep original nativeA.
            Assert.False(tracker.Track(new IntPtr(10), subtitle, runtimeA, null, s => s.Alive, IsRuntime, runtimeA));
            // Reused pooled subtitle showing a different native message B must update OriginalMessage to B.
            Assert.True(tracker.Track(new IntPtr(10), subtitle, nativeB, new FakeTimeline(), s => s.Alive, IsRuntime, runtimeB));

            var entries = tracker.DrainAll();
            Assert.Single(entries);
            Assert.Same(nativeB, entries[0].OriginalMessage);
            Assert.Same(runtimeB, entries[0].InstalledMessage);
        }

        private sealed class FakeSubtitle
        {
            public bool Alive { get; set; }
        }

        private sealed class FakeMessage
        {
            public string Name { get; }
            public FakeMessage(string name) => Name = name;
        }

        private sealed class FakeTimeline
        {
        }
    }
}
