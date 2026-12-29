using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace CrucibleRestoration.Diagnostics
{
    // Shared with the offline .NET Framework reader. Keep this file C# 5 compatible.
    internal static class CoopTraceFormat
    {
        internal const string LocalMagic = "EchoTrial-27544212-local-v1";
        internal const string ExportMagic = "EchoTrial-27544212-pair-v1";
        internal const string DatePattern = "yyyyMMddHHmmssfff";
        internal const int MaxRows = 20000;
        internal const int MaxLine = 384;
        internal const int MaxMs = 604800000;

        internal static string DirectoryPath
        {
            get
            {
                var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (String.IsNullOrEmpty(root)) throw new IOException("Local application data unavailable");
                return Path.Combine(root, "NRFW", "WickedEclipse", "EchoCoop", "27544212");
            }
        }

        private const string N = @"[0-9]{1,10}";
        private const string Players = @"[0-9]{1,2}";
        private const string Asset = @"-?[0-9]{1,19}";
        private const string Bool = @"(?:True|False)";
        // Canonical decimal 81..4096. The standalone reader has no game or policy references.
        private const string ModifierCap = @"(?:8[1-9]|9[0-9]|[1-9][0-9]{2}|[1-3][0-9]{3}|40[0-8][0-9]|409[0-6])";
        private const string Phase = @"(?:Locked|Generating|Open|Resetting|Finished|-?[0-9]{1,10})";
        private const string Version = @"[0-9]{1,4}(?:\.[0-9]{1,5}){1,3}";
        private const string OptionalVersion = "(?:" + Version + "|none|unknown)";
        private const string Hero = "frame=" + N + " hero=" + N;
        private const string Decision = @" decision=(?:Proceed|PlayersChanging|Transition|AlreadyOffered|WrongPlaylist|MissingCharacter|MissingFloor|MissingSpawn)";
        private const string Reason = @"(?:waiting-for-session|not-in-realm|instanced-realm-skipped|matchmaking-skipped|multiplayer-safe-gated|coop-requires-trial1-and-legacy-pool|multiplayer-allowed|solo-private-realm-online|offline-or-solo-private-realm)";
        private static readonly Regex Account = Pattern(@"(?<![0-9])7656119[0-9]{10}(?![0-9])");
        private static readonly Regex BuildPattern = Pattern(@"\A(" + Version + @") \| ([0-9a-f]{7,40})(\+WIP)? \([^)\r\n]{1,80}, (clean|dirty)\) \| ([0-9]{4})-([0-9]{2})-([0-9]{2}) ([0-9]{2}):([0-9]{2}) \|");
        private static readonly Regex ModVersion = Pattern(@"\A" + Version + @"\z");
        // Keep these boolean keys in FormatSummary order. Older builds may end
        // after any complete rule, including reentry. Opt-in conditional rules
        // follow reduceTrialEnemyStats independently in fixed order.
        private static readonly string[] PrefixRules = { "dropEchoBag", "keepEchoBoons", "reduceTrialEnemyStats" };
        private static readonly string[] ConditionalRules = { "storyEntrance", "directSacrifice" };
        internal static readonly string[] AdditionalRules = { "dropEchoBag", "keepEchoBoons", "reduceTrialEnemyStats", "storyEntrance", "directSacrifice" };
        private static readonly Dictionary<string, Regex> Formats = CreateFormats();

        internal static string AdditionalRulesPattern(string separator)
        {
            string tail = "";
            for (int i = 0; i < ConditionalRules.Length; i++)
            {
                string key = ConditionalRules[i];
                tail += "(?:" + separator + key + "=(?<" + key + ">" + Bool + @")\b)?";
            }
            for (int i = PrefixRules.Length - 1; i >= 0; i--)
            {
                string key = PrefixRules[i];
                tail = "(?:" + separator + key + "=(?<" + key + ">" + Bool + @")\b" + tail + ")?";
            }
            return tail;
        }

        private static Regex Pattern(string s)
        {
            return new Regex(s, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        }

        // No catch-all message, path, scene name, exception text or free-form label.
        private static Dictionary<string, Regex> CreateFormats()
        {
            var rows = new Dictionary<string, Regex>(StringComparer.Ordinal);
            Action<string, string> add = (tag, body) => rows.Add(tag, Pattern(@"\A" + Regex.Escape(tag) + body + @"\z"));
            add("[build]", @" version=(?:" + Version + @"|unknown) rev=(?:[0-9a-f]{7,40}|unknown) clean=" + Bool + " stamp=(?:[0-9]{12}|unknown)");
            add("[rules]", " multiplayer=" + Bool + " trial=" + Bool + " legacy=" + Bool + " atrium=" + Bool + " blood=" + Bool + " shop=" + Bool +
                "(?: food=" + Bool + "(?: noPenalties=" + Bool + "(?: reentry=" + Bool + AdditionalRulesPattern(" ") + "(?: trial2=" + Bool + ")?)?)?)?");
            add("[addons]", " interop=" + OptionalVersion + " barge=" + OptionalVersion + " others=(?:" + N + "|unknown)");
            add("[coop-runtime]", " requested=" + ModifierCap + " active=(?:" + ModifierCap + "|unknown) recovery=" + Bool + " entrance=" + Bool);
            add("[session-frame]", " epoch=" + N + " frame=" + N + " isOffline=" + Bool + " activePlayers=" + Players +
                " connectedPlayers=" + Players + " isInstanced=" + Bool + " isMatchmaking=" + Bool + " allowed=" + Bool + " reason=" + Reason);
            add("[coop-offer]", " " + Hero + "(?: players=" + Players + "/" + Players + " phase=" + Phase + " pending=" + Asset +
                " encounter=" + Bool + " playlist=" + Asset + Decision + "| accepted=" + Bool + " selected=" + Asset + " level=-?" + N + ")");
            add("[coop-generated]", " frame=" + N + " phase=" + Phase + " source=" + Asset);
            add("[coop-stream]", " frame=" + N + " source=" + Asset);
            add("[coop-stats]", " " + Hero + " base=" + Asset + " percent=" + Asset + " compound=" + Asset);
            add("[stream-skip]", " count=" + N);
            add("[coop-ready]", " frame=" + N + " players=" + Players + "/" + Players + Decision);
            add("[coop-pool]", " " + Hero + Decision);
            add("[coop-entry]", " " + Hero + " index=-?" + N + " floor=" + Asset + " chunk=" + Asset + " spawn=" + Asset + Decision);
            add("[coop-trigger]", " " + Hero + " inRun=" + Bool + " phase=" + Phase + " source=" + Asset);
            add("[coop-arrival]", " " + Hero + "(?: action=(?:Start|Join|Retry|Wait) index=1 chunk=" + Asset +
                " spawn=" + Asset + " accepted=" + Bool +
                "| rimReturn=" + Bool + " reason=[A-Za-z0-9-]{1,32}(?: (?:missingSpawn|notLobby)=" + Bool + ")?)");
            add("[coop-boons]", " " + Hero + " index=" + N + " initialized=" + Bool + " ready=" + Bool);
            add("[coop-reentry]", " " + Hero + " index=-?" + N +
                " decision=(?:Return|NoSurvivor|Transition|MissingDestination|Unavailable)");
            add("[boss-room]", " frame=" + N + " index=[1-7] nugget=[1-9][0-9]{0,18}");
            add("[boss-rebind]", " frame=" + N + " index=[1-7] prior=" + N + " actual=" + N);
            add("[boss-level]", " " + Hero + " index=[1-7] level=" + N + " offering=[0-4](?: boss=[0-7])?");
            add("[boss-leap]", " " + Hero + " repaired=" + Bool);
            add("[coop-rescue]", " frame=" + N + " (?:hero=" + N + " (?:allowDowned|keptInRun)=" + Bool + " floor=-?" + N +
                "|floor=-?" + N + " safeGround=(?:True recorded=" + Bool + "|False))");
            add("[coop-dive]", " frame=" + N + " hero=" + N + " clearedStaleTarget=" + N);
            add("[boss-drop]", " frame=" + N + " entity=" + N + " originalRaw=" + Asset + " -> 0");
            add("[boss-hud]", @" bars=[0-2]->[0-2] executionerSlot=-?[0-9]{1,2} shieldSlot=-?[0-9]{1,2}");
            add("[pulse]", " frame=-?" + N + " active=" + Players + " connected=" + Players);
            add("[gap]", " ms=" + N);
            add("[legacy-roster]", " active=" + Players + " connected=" + Players + " allowed=" + Bool);
            add("[hooks]", " installed=(?:True|False|Partial)");
            add("[fault]", " site=(?:offer|generated|trigger|pool|atrium|quest|other|view|session|stream|runtime|hooks)");
            add("[lost]", " count=" + N + "(?: source=(?:queue|engine))?");
            add("[engine]", " status=(?:verified|unavailable|truncated)");
            add("[save-start]", " cycle=" + N + " provider=" + Bool + " chunks=" + N);
            add("[save-ok]", " cycle=" + N);
            add("[save-result]", " cycle=" + N + " success=" + Bool);
            add("[disconnect]", " reason=(?:Desync|InvalidSaveData|SaveCycleTimeout|ChecksumTimeout|DuplicateClientId|ConnectionTimeout|Other)");
            add("[reconnect]", "");
            add("[error]", " type=(?:NullReference|MissingReference|InvalidOperation|UnverifiedWrite|OutOfRange|AccessViolation|Memory|Crash|LoadBackground|Exception)");
            add("[stream-write]", " stage=(?:Entry|NextFloor)");
            add("[stack]", " site=(?:Dungeon|Crucible|ReturnSpell|Whisper|Teleport|Streaming|TrialMod|FloorUI|RoomStart|RoomEnd)");
            foreach (string tag in new[] { "[menu]", "[exit]", "[limit]", "[unparsed]", "[engine-only]", "[melon-only]" }) add(tag, "");
            return rows;
        }

        // Cheap selection on the simulation thread. The recorder and the offline
        // Melon reader both validate the complete payload before retaining it.
        internal static bool IsObservedEvent(string text)
        {
            return text.StartsWith("[coop-", StringComparison.Ordinal) ||
                text.StartsWith("[session-frame]", StringComparison.Ordinal) ||
                text.StartsWith("[boss-room] frame=", StringComparison.Ordinal) ||
                text.StartsWith("[boss-rebind] frame=", StringComparison.Ordinal) ||
                text.StartsWith("[boss-level] frame=", StringComparison.Ordinal) ||
                text.StartsWith("[boss-leap] frame=", StringComparison.Ordinal) ||
                text.StartsWith("[boss-drop] frame=", StringComparison.Ordinal) ||
                text.StartsWith("[boss-hud] bars=", StringComparison.Ordinal);
        }

        internal static bool Valid(string value)
        {
            if (String.IsNullOrEmpty(value) || value.Length > MaxLine) return false;
            int end = value.IndexOf(']');
            if (end < 1 || end > 20) return false;
            Regex rule;
            return Formats.TryGetValue(value.Substring(0, end + 1), out rule) && rule.IsMatch(value) && !Account.IsMatch(value);
        }

        internal static string Build(string stamp)
        {
            var m = BuildPattern.Match(stamp ?? "");
            if (!m.Success) return "[build] version=unknown rev=unknown clean=False stamp=unknown";
            var g = m.Groups;
            return "[build] version=" + g[1].Value + " rev=" + g[2].Value + " clean=" + (!g[3].Success && g[4].Value == "clean") +
                " stamp=" + g[5].Value + g[6].Value + g[7].Value + g[8].Value + g[9].Value;
        }

        internal static string SafeVersion(string value)
        {
            return value != null && ModVersion.IsMatch(value) ? value : "unknown";
        }

#if !ECHO_LOG_TOOL
        internal static string Rules(EchoTrialConfig cfg)
        {
            return "[rules] multiplayer=" + cfg.AllowMultiplayer + " trial=" + cfg.UnlockTrial1 +
                " legacy=" + cfg.DisableContentInstancing + " atrium=" + cfg.UnlockAtriumAccess +
                " blood=" + cfg.UnlockBloodDoor + " shop=" + cfg.UnlockSeneschalShop +
                " food=" + cfg.RestoreFoodHealingAndDisableTraceHeal + " noPenalties=" + cfg.DisableStageModifierChoices +
                " reentry=" + cfg.AllowCoopReentry + " dropEchoBag=" + cfg.DropEchoBag +
                " keepEchoBoons=" + cfg.KeepEchoBoons +
                " reduceTrialEnemyStats=" + cfg.ReportEnemyReduction +
                (cfg.StoryEntrance ? " storyEntrance=True" : "") +
                (cfg.DirectAltarBloodSacrifice ? " directSacrifice=True" : "") + " trial2=" + cfg.UnlockTrial2;
        }
#endif

        internal static bool TryUtc(string text, out DateTime value)
        {
            return DateTime.TryParseExact(text, DatePattern, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out value);
        }
    }
}
