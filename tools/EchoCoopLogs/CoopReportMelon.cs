using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace CrucibleRestoration.Diagnostics
{
    internal sealed partial class CoopReport
    {
        private const string Prefix = "[Crucible_Restoration] ";
        private const string LegacyPrefix = "[Echo_Trial_Restoration] ";
        private static readonly Regex Config = new Regex(
            @"^Config: legacyPool=(True|False), atrium=(True|False), trials=\[1:(True|False),(?:2:(?<trial2>True|False)(?=,|\]))?[^\]]{0,100}\], bloodDoor=(True|False), seneschalShop=(True|False), .{0,350}allowMultiplayer=(True|False)\b");
        // Older builds also printed the two solo preferences even though they
        // forced both off in co-op. Only expand the new, complete rule set.
        private static readonly Regex TrialRules = new Regex(
            @"\bnoDebuffChoices=(True|False), foodHealNoTraceHeal=(True|False), loopGuards=(?:True|False), allowMultiplayer=(?:True|False), allowCoopReentry=(True|False)\b" +
            CoopTraceFormat.AdditionalRulesPattern(", "));
        private static readonly Regex OldRoster = new Regex(
            @"^\[session-frame\] epoch=[0-9]+ isOffline=(?:True|False) .{0,180}activePlayers=([0-9]{1,2}) connectedPlayers=([0-9]{1,2}) .{0,180}-> allowed=(True|False)\b");

        // Manual fallback only. A Melon wall-clock timestamp cannot identify a
        // matching Unity launch, so this mode never opens other logs automatically.
        internal static CoopReport FromMelon(TextReader reader)
        {
            var report = new CoopReport();
            report.Rows.Add(new CoopRow(0, "[melon-only]"));
            bool game = false, unity = false, target = false;
            string version = null, stamp = null, barge = "unknown", interop = "unknown";
            int baseline = -1, previous = -1, day = 0;
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (report.Rows.Count >= CoopTraceFormat.MaxRows - 4) { report.MarkLoss(); break; }
                if (line.Length < 16 || line.Length > 2048 || line[0] != '[' || line[13] != ']' || line[14] != ' ') continue;
                TimeSpan time;
                if (!TimeSpan.TryParseExact(line.Substring(1, 12), @"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture, out time)) continue;
                int clock = (int)time.TotalMilliseconds;
                if (baseline < 0) baseline = clock;
                if (previous - clock > 43200000) day += 86400000;
                previous = clock;
                int elapsed = Math.Max(0, clock + day - baseline);
                if (elapsed > CoopTraceFormat.MaxMs) { report.MarkLoss(); break; }
                string body = line.Substring(15);
                if (body == "Game Name: NoRestForTheWicked") game = true;
                else if (body.StartsWith("Unity Version: 6000.3.", StringComparison.Ordinal)) unity = true;
                else if (body.StartsWith("OpenBetaInteropFix v", StringComparison.Ordinal))
                    interop = CoopTraceFormat.SafeVersion(body.Substring("OpenBetaInteropFix v".Length));
                else if (body.StartsWith("Barge & Return Restoration v", StringComparison.Ordinal))
                    barge = CoopTraceFormat.SafeVersion(body.Substring("Barge & Return Restoration v".Length));
                if (body.StartsWith("[WARNING] ", StringComparison.Ordinal)) body = body.Substring("[WARNING] ".Length);
                else if (body.StartsWith("[ERROR] ", StringComparison.Ordinal)) body = body.Substring("[ERROR] ".Length);
                if (body.StartsWith(Prefix, StringComparison.Ordinal))
                    body = body.Substring(Prefix.Length);
                else if (body.StartsWith(LegacyPrefix, StringComparison.Ordinal))
                    body = body.Substring(LegacyPrefix.Length);
                else
                    continue;
                const string init = "Crucible Restoration v";
                const string legacyInit = "Echo Trial Restoration v";
                if (body.StartsWith(init, StringComparison.Ordinal) && body.EndsWith(" initializing", StringComparison.Ordinal))
                {
                    version = CoopTraceFormat.SafeVersion(body.Substring(init.Length, body.Length - init.Length - " initializing".Length));
                    continue;
                }
                if (body.StartsWith(legacyInit, StringComparison.Ordinal) && body.EndsWith(" initializing", StringComparison.Ordinal))
                {
                    version = CoopTraceFormat.SafeVersion(body.Substring(legacyInit.Length, body.Length - legacyInit.Length - " initializing".Length));
                    continue;
                }
                if (body.StartsWith("Build: ", StringComparison.Ordinal))
                {
                    stamp = CoopTraceFormat.Build(body.Substring(7));
                    continue;
                }
                if (body.StartsWith("Target: OpenBeta Build 27544212 |", StringComparison.Ordinal) ||
                    body.StartsWith("Target: OpenBeta Build 27653031 |", StringComparison.Ordinal))
                {
                    if (target) throw new InvalidDataException();
                    target = true;
                    continue;
                }
                if (!game || !unity || !target) continue;
                string safe = null;
                Match m;
                if ((m = Config.Match(body)).Success)
                {
                    safe = "[rules] multiplayer=" + m.Groups[6].Value + " trial=" + m.Groups[3].Value + " legacy=" + m.Groups[1].Value +
                        " atrium=" + m.Groups[2].Value + " blood=" + m.Groups[4].Value + " shop=" + m.Groups[5].Value;
                    var rules = TrialRules.Match(body);
                    if (rules.Success)
                    {
                        safe += " food=" + rules.Groups[2].Value + " noPenalties=" + rules.Groups[1].Value + " reentry=" + rules.Groups[3].Value;
                        foreach (string key in CoopTraceFormat.AdditionalRules)
                            if (rules.Groups[key].Success) safe += " " + key + "=" + rules.Groups[key].Value;
                        // Older builds printed the solo Trial 2 setting but
                        // always disabled it in shared worlds.
                        Version parsed;
                        if (m.Groups["trial2"].Success && Version.TryParse(version, out parsed) && parsed >= new Version(0, 3, 1))
                            safe += " trial2=" + m.Groups["trial2"].Value;
                    }
                }
                else if ((m = OldRoster.Match(body)).Success)
                    safe = "[legacy-roster] active=" + m.Groups[1].Value + " connected=" + m.Groups[2].Value + " allowed=" + m.Groups[3].Value;
                else if (body == "[hooks] All OpenBeta CrucibleRestoration Harmony + NativeHook detours installed cleanly." ||
                         body == "[hooks] All OpenBeta EchoTrialRestoration Harmony + NativeHook detours installed cleanly.")
                    safe = "[hooks] installed=True";
                else if (body == "[hooks] Partial installation: check [coop-runtime] before joining a shared realm.")
                    safe = "[hooks] installed=Partial";
                else if (body.StartsWith("[init] Failed to install hooks", StringComparison.Ordinal))
                    safe = "[hooks] installed=False";
                else if (body.StartsWith("[hooks]", StringComparison.Ordinal))
                    safe = InvalidHooksFault;
                else if (body.StartsWith("[coop-runtime]", StringComparison.Ordinal))
                    safe = CoopTraceFormat.Valid(body) ? body : InvalidRuntimeFault;
                else if (body.StartsWith("[session] Returned to ", StringComparison.Ordinal)) safe = "[menu]";
                else if (CoopTraceFormat.IsObservedEvent(body))
                    safe = CoopTraceFormat.Valid(body) ? body : "[unparsed]";
                if (safe != null) report.Rows.Add(new CoopRow(elapsed, safe));
            }
            if (!target || !game || !unity || version == null) throw new InvalidDataException();
            report.Rows.Insert(1, new CoopRow(0, stamp ?? ("[build] version=" + version + " rev=unknown clean=False stamp=unknown")));
            report.Rows.Insert(2, new CoopRow(0, "[addons] interop=" + interop + " barge=" + barge + " others=unknown"));
            return report;
        }
    }
}
