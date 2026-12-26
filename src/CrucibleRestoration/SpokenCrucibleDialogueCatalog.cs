using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace CrucibleRestoration
{
    /// <summary>
    /// Presentation restoration spec for one stripped OpenBeta hex-ID Crucible /
    /// Spoken-and-Unspoken / cinematic subtitle line (#64).
    /// Reuses <see cref="SpokenMarketTexts"/> so all 13 locale fields share one schema.
    /// </summary>
    public sealed class SpokenCrucibleLine
    {
        public string Id { get; init; } = string.Empty;
        public string Group { get; init; } = string.Empty;
        public string Source { get; init; } = string.Empty;
        public SpokenMarketTexts Texts { get; init; } = new SpokenMarketTexts();
    }

    /// <summary>
    /// Pure, zero-Unity catalog of the 135 stripped OpenBeta hex-ID Crucible /
    /// Spoken-and-Unspoken / cinematic subtitles (Elsa 114, Roan 15, Seneschal 6) (#64).
    /// </summary>
    public static class SpokenCrucibleDialogueCatalog
    {
        public const string EmbeddedResourceName = "CrucibleRestoration.Resources.crucible_subtitles.json";

        private static readonly Lazy<IReadOnlyDictionary<string, SpokenCrucibleLine>> _catalog =
            new Lazy<IReadOnlyDictionary<string, SpokenCrucibleLine>>(LoadFromEmbeddedResource);

        public static int Count => _catalog.Value.Count;

        public static IEnumerable<SpokenCrucibleLine> AllLines => _catalog.Value.Values;

        public static bool TryGetLine(string messageId, out SpokenCrucibleLine line)
        {
            if (string.IsNullOrEmpty(messageId))
            {
                line = null;
                return false;
            }

            string key = messageId.Trim();
            if (key.Length != 32)
            {
                line = null;
                return false;
            }

            return _catalog.Value.TryGetValue(key, out line);
        }

        /// <summary>
        /// Pure decision helper: only restore when story entrance is enabled, the original
        /// message is still stripped (both English and SimplifiedChinese empty), and its
        /// hex ID matches a verified entry in this catalog.
        /// </summary>
        public static bool ShouldRestoreOriginal(
            string originalId,
            bool hasEnglish,
            bool hasSimplifiedChinese,
            bool storyEntranceEnabled)
        {
            if (!storyEntranceEnabled || hasEnglish || hasSimplifiedChinese)
                return false;

            return TryGetLine(originalId, out _);
        }

        /// <summary>
        /// Pure coexistence helper: preserve any non-empty locale text already present on
        /// the game's original LocalizedMessage; otherwise fill from the restored catalog.
        /// </summary>
        public static string MergeLocale(string existing, string fallback) =>
            !string.IsNullOrEmpty(existing) ? existing : (fallback ?? string.Empty);

        private static IReadOnlyDictionary<string, SpokenCrucibleLine> LoadFromEmbeddedResource()
        {
            using Stream stream = typeof(SpokenCrucibleDialogueCatalog).Assembly
                .GetManifestResourceStream(EmbeddedResourceName);
            if (stream == null)
                throw new InvalidOperationException(
                    $"Embedded subtitle catalog resource '{EmbeddedResourceName}' was not found.");

            using JsonDocument doc = JsonDocument.Parse(stream);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException(
                    $"Embedded subtitle catalog '{EmbeddedResourceName}' must be a JSON array.");

            var result = new Dictionary<string, SpokenCrucibleLine>(
                doc.RootElement.GetArrayLength(),
                StringComparer.OrdinalIgnoreCase);

            foreach (JsonElement item in doc.RootElement.EnumerateArray())
            {
                string id = ReadString(item, "id").Trim().ToLowerInvariant();
                if (!IsLowerHex32(id))
                    throw new InvalidOperationException($"Invalid hex message ID in embedded catalog: '{id}'.");

                var line = new SpokenCrucibleLine
                {
                    Id = id,
                    Group = ReadString(item, "group"),
                    Source = ReadString(item, "source"),
                    Texts = new SpokenMarketTexts
                    {
                        English = ReadString(item, "en"),
                        French = ReadString(item, "fr"),
                        Italian = ReadString(item, "it"),
                        German = ReadString(item, "de"),
                        Spanish = ReadString(item, "es"),
                        BrazilianPortuguese = ReadString(item, "pt_br"),
                        TraditionalChinese = ReadString(item, "zh_tw"),
                        SimplifiedChinese = ReadString(item, "zh_cn"),
                        Korean = ReadString(item, "ko"),
                        Russian = ReadString(item, "ru"),
                        Japanese = ReadString(item, "ja"),
                        Polish = ReadString(item, "pl"),
                        Turkish = ReadString(item, "tr"),
                    },
                };

                result.Add(id, line);
            }

            return result;
        }

        private static string ReadString(JsonElement element, string propertyName) =>
            element.TryGetProperty(propertyName, out JsonElement prop) && prop.ValueKind == JsonValueKind.String
                ? (prop.GetString() ?? string.Empty)
                : string.Empty;

        private static bool IsLowerHex32(string value)
        {
            if (value == null || value.Length != 32) return false;
            for (int i = 0; i < 32; i++)
            {
                char c = value[i];
                bool isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
                if (!isHex) return false;
            }

            return true;
        }
    }
}
