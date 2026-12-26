using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using CrucibleRestoration;
using Xunit;

namespace CrucibleRestorationTests
{
    public sealed class SpokenCrucibleDialogueCatalogTests
    {
        private static readonly Regex Hex32Regex = new Regex("^[0-9a-f]{32}$", RegexOptions.Compiled);

        [Fact]
        public void EmbeddedCatalogLoadsAll135UniqueLowerHexIdsWithZeroMarketOverlap()
        {
            Assert.Equal(135, SpokenCrucibleDialogueCatalog.Count);

            var marketSourceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var marketMessageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (SpokenMarketLine m in SpokenMarketDialogueCatalog.AllLines)
            {
                marketSourceIds.Add(m.SourceMessageId);
                marketMessageIds.Add(m.MessageId);
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (SpokenCrucibleLine line in SpokenCrucibleDialogueCatalog.AllLines)
            {
                Assert.Matches(Hex32Regex, line.Id);
                Assert.True(seen.Add(line.Id), $"Duplicate ID: {line.Id}");
                Assert.False(string.IsNullOrWhiteSpace(line.Group), $"Empty group for {line.Id}");
                Assert.DoesNotContain(line.Id, marketSourceIds);
                Assert.DoesNotContain(line.Id, marketMessageIds);
            }

            Assert.Equal(135, seen.Count);
        }

        [Fact]
        public void EmbeddedCatalogPopulatesAllTwelveCoreLocalesAndLeavesTurkishEmpty()
        {
            int en = 0, fr = 0, it = 0, de = 0, es = 0, ptBr = 0;
            int zhTw = 0, zhCn = 0, ko = 0, ru = 0, ja = 0, pl = 0, tr = 0;

            foreach (SpokenCrucibleLine line in SpokenCrucibleDialogueCatalog.AllLines)
            {
                SpokenMarketTexts t = line.Texts;
                Assert.Equal(12, t.PopulatedLocaleCount);

                if (!string.IsNullOrEmpty(t.English)) en++;
                if (!string.IsNullOrEmpty(t.French)) fr++;
                if (!string.IsNullOrEmpty(t.Italian)) it++;
                if (!string.IsNullOrEmpty(t.German)) de++;
                if (!string.IsNullOrEmpty(t.Spanish)) es++;
                if (!string.IsNullOrEmpty(t.BrazilianPortuguese)) ptBr++;
                if (!string.IsNullOrEmpty(t.TraditionalChinese)) zhTw++;
                if (!string.IsNullOrEmpty(t.SimplifiedChinese)) zhCn++;
                if (!string.IsNullOrEmpty(t.Korean)) ko++;
                if (!string.IsNullOrEmpty(t.Russian)) ru++;
                if (!string.IsNullOrEmpty(t.Japanese)) ja++;
                if (!string.IsNullOrEmpty(t.Polish)) pl++;
                if (!string.IsNullOrEmpty(t.Turkish)) tr++;
            }

            Assert.Equal(135, en);
            Assert.Equal(135, fr);
            Assert.Equal(135, it);
            Assert.Equal(135, de);
            Assert.Equal(135, es);
            Assert.Equal(135, ptBr);
            Assert.Equal(135, zhTw);
            Assert.Equal(135, zhCn);
            Assert.Equal(135, ko);
            Assert.Equal(135, ru);
            Assert.Equal(135, ja);
            Assert.Equal(135, pl);
            Assert.Equal(0, tr);
        }

        [Fact]
        public void LookupHitsKnownCrucibleIdsCaseInsensitivelyAndMissesUnknown()
        {
            string[] knownIds =
            {
                "31175a968924fcb4db7565e6e7377a57",
                "6a24389d76765c6489238dde0271a359",
                "a62b985dfd9c98d46924f7f683898dd0",
            };

            foreach (string id in knownIds)
            {
                Assert.True(SpokenCrucibleDialogueCatalog.TryGetLine(id, out var lower));
                Assert.Equal(id, lower.Id);

                Assert.True(SpokenCrucibleDialogueCatalog.TryGetLine(id.ToUpperInvariant(), out var upper));
                Assert.Same(lower, upper);

                Assert.True(SpokenCrucibleDialogueCatalog.TryGetLine($"  {id}  ", out var padded));
                Assert.Same(lower, padded);
            }

            Assert.False(SpokenCrucibleDialogueCatalog.TryGetLine(null, out _));
            Assert.False(SpokenCrucibleDialogueCatalog.TryGetLine("", out _));
            Assert.False(SpokenCrucibleDialogueCatalog.TryGetLine("00000000000000000000000000000000", out _));
            Assert.False(SpokenCrucibleDialogueCatalog.TryGetLine("NPCs.quests.spokenAndUnspoken.unknown", out _));
        }

        [Theory]
        [InlineData("31175a968924fcb4db7565e6e7377a57", false, false, true, true)]
        [InlineData("31175A968924FCB4DB7565E6E7377A57", false, false, true, true)]
        [InlineData("31175a968924fcb4db7565e6e7377a57", false, false, false, false)]
        [InlineData("31175a968924fcb4db7565e6e7377a57", true, false, true, false)]
        [InlineData("31175a968924fcb4db7565e6e7377a57", false, true, true, false)]
        [InlineData("31175a968924fcb4db7565e6e7377a57", true, true, true, false)]
        [InlineData("00000000000000000000000000000000", false, false, true, false)]
        [InlineData("NPCs.quests.other.line", false, false, true, false)]
        [InlineData(null, false, false, true, false)]
        public void ShouldRestoreOriginalRespectsFlagPopulationAndMembership(
            string id, bool hasEn, bool hasZhCn, bool storyEnabled, bool expected)
        {
            Assert.Equal(
                expected,
                SpokenCrucibleDialogueCatalog.ShouldRestoreOriginal(id, hasEn, hasZhCn, storyEnabled));
        }

        [Theory]
        [InlineData("Official existing", "Catalog fallback", "Official existing")]
        [InlineData("", "Catalog fallback", "Catalog fallback")]
        [InlineData(null, "Catalog fallback", "Catalog fallback")]
        [InlineData("", null, "")]
        [InlineData(null, null, "")]
        [InlineData(" ", "Catalog fallback", " ")]
        public void MergeLocalePreservesExistingNonEmptyAndFillsEmpty(
            string existing, string fallback, string expected)
        {
            Assert.Equal(expected, SpokenCrucibleDialogueCatalog.MergeLocale(existing, fallback));
        }

        [Fact]
        public void EmbeddedResourceContainsNoPrivatePathsEmailsOrSteamIds()
        {
            using Stream stream = typeof(SpokenCrucibleDialogueCatalog).Assembly
                .GetManifestResourceStream(SpokenCrucibleDialogueCatalog.EmbeddedResourceName);
            Assert.NotNull(stream);
            using var reader = new StreamReader(stream);
            string json = reader.ReadToEnd();

            Assert.DoesNotMatch(@"[A-Za-z]:[\\/]Users[\\/]", json);
            Assert.DoesNotMatch(@"\b7656119\d{10}\b", json);
            Assert.DoesNotMatch(@"(?<!noreply)@(?!users\.noreply\.github\.com)[\w-]+\.[a-z]{2,}", json);
        }
    }
}
