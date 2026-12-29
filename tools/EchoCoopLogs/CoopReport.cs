using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace CrucibleRestoration.Diagnostics
{
    // This tool opens only the local capture format, its filtered exports, or a
    // specifically selected OpenBeta engine log. No original line is exported.
    internal sealed class CoopRow
    {
        internal readonly int Ms;
        internal readonly string Tag, Payload;
        internal readonly Dictionary<string, string> Fields = new Dictionary<string, string>(StringComparer.Ordinal);

        internal CoopRow(int ms, string text)
        {
            if (ms < 0 || ms > CoopTraceFormat.MaxMs || !CoopReport.IsValidRowPayload(text)) throw new InvalidDataException();
            Ms = ms;
            Payload = text;
            var words = text.Split(' ');
            Tag = words[0];
            for (int i = 1; i < words.Length; i++)
            {
                int sep = words[i].IndexOf('=');
                if (sep <= 0) continue;
                Fields.Add(words[i].Substring(0, sep), words[i].Substring(sep + 1));
            }
        }

        internal string Get(string field)
        {
            string result;
            return Fields.TryGetValue(field, out result) ? result : "";
        }

        internal string Key { get { return Ms.ToString(CultureInfo.InvariantCulture) + " " + Payload; } }
        internal string Time { get { return String.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}.{3:000}",
            Ms / 3600000, Ms / 60000 % 60, Ms / 1000 % 60, Ms % 1000); } }

        internal string Stage
        {
            get
            {
                switch (Tag)
                {
                    case "[coop-offer]": return Fields.ContainsKey("accepted") ? "扣费结果" : "献祭检查";
                    case "[coop-generated]": return "生成";
                    case "[coop-stream]": return "确认帧资源更新";
                    case "[coop-stats]": return "试炼敌人生命属性";
                    case "[coop-pool]": return "入池";
                    case "[coop-entry]": return "目标楼层";
                    case "[coop-reentry]": return "复活重进";
                    case "[coop-boons]": return "重进回声选项";
                    case "[coop-trigger]": return "传送触发";
                    case "[coop-arrival]": return "首层传送";
                    case "[boss-room]": return "首领房请求";
                    case "[boss-rebind]": return "清层重绑";
                    case "[boss-level]": return "首领战敌人等级";
                    case "[boss-leap]": return "沃里克大跳";
                    default: return "";
                }
            }
        }

        internal string Label
        {
            get
            {
                if (Stage.Length != 0) return Stage;
                switch (Tag)
                {
                    case "[coop-ready]": return "入口状态";
                    case "[coop-rescue]": return "坠落救援";
                    case "[coop-dive]": return "入池目标清理";
                    case "[boss-drop]": return "首领战掉落抑制";
                    case "[boss-hud]": return "首领血条";
                    case "[coop-runtime]": return "运行状态";
                    case "[session-frame]": return "人数与规则";
                    case "[legacy-roster]": return "旧版人数";
                    case "[melon-only]": return "仅加载器记录";
                    case "[pulse]": return "画面更新";
                    case "[gap]": return "更新间隔";
                    case "[exit]": return "退出";
                    case "[menu]": return "主菜单";
                    case "[save-start]": return "保存排队";
                    case "[save-ok]": return "保存完成";
                    case "[save-result]": return "保存回执";
                    case "[disconnect]": return "断线";
                    case "[reconnect]": return "重连";
                    case "[error]": return "异常分类";
                    case "[stream-write]": return "资源写入被拒";
                    case "[stream-skip]": return "跳过预测帧写入";
                    case "[stack]": return "相关调用";
                    case "[addons]": return "插件";
                    case "[rules]": return "配置";
                    case "[build]": return "构建";
                    case "[hooks]": return "挂钩";
                    case "[fault]": return "诊断异常";
                    case "[engine]": return "引擎记录";
                    case "[engine-only]": return "仅引擎记录";
                    case "[unparsed]": return "不完整记录";
                    case "[lost]": return "队列丢弃";
                    case "[limit]": return "达到上限";
                    default: return "";
                }
            }
        }
    }

    internal sealed partial class CoopReport
    {
        // Privacy-safe markers emitted when a [coop-runtime] or [hooks] line fails
        // strict validation so RuntimeCheck never certifies a corrupted peer ready.
        internal const string InvalidRuntimeFault = "[fault] site=runtime";
        internal const string InvalidHooksFault = "[fault] site=hooks";

        internal static bool IsValidRowPayload(string text)
        {
            return text == InvalidRuntimeFault || text == InvalidHooksFault || CoopTraceFormat.Valid(text);
        }

        // Installation is process-wide. Never infer an effective cap from [rules],
        // or silently select the first of two contradictory installation reports.
        internal sealed class RuntimeCheck
        {
            internal readonly string Payload;
            internal readonly string Description;
            internal readonly bool Ready;

            internal RuntimeCheck(List<CoopRow> rows, bool forceInvalidRuntime = false, bool forceInvalidHooks = false)
            {
                var messages = new List<string>();
                bool hasInvalidHooks = forceInvalidHooks || rows.Any(r => r.Payload == InvalidHooksFault);
                bool hasInvalidRuntime = forceInvalidRuntime || rows.Any(r => r.Payload == InvalidRuntimeFault);
                var hooks = rows.Where(r => r.Tag == "[hooks]").Select(r => r.Get("installed")).Distinct().Take(2).ToArray();
                if (hasInvalidHooks) messages.Add("存在损坏或无法解析的挂钩记录");
                if (hooks.Length == 0) messages.Add("缺少挂钩成功记录");
                else if (hooks.Length > 1) messages.Add("挂钩安装记录相互矛盾");
                else if (hooks[0] == "Partial") messages.Add("挂钩仅部分安装");
                else if (hooks[0] == "False") messages.Add("挂钩安装失败");

                if (hasInvalidRuntime) messages.Add("存在损坏或无法解析的运行状态记录");
                var first = rows.FirstOrDefault(r => r.Tag == "[coop-runtime]");
                if (first == null)
                    messages.Add("缺少运行状态记录，修饰器上限、退出恢复和入口状态未知");
                else if (rows.Any(r => r.Tag == first.Tag && r.Payload != first.Payload))
                    messages.Add("运行状态记录相互矛盾");
                else
                {
                    Payload = first.Payload;
                    string requested = first.Get("requested"), active = first.Get("active");
                    bool recovery = first.Get("recovery") == "True", entrance = first.Get("entrance") == "True";
                    Ready = !hasInvalidHooks && !hasInvalidRuntime && messages.Count == 0 &&
                        active == requested && recovery && entrance;
                    messages.Add("修饰器上限目标 " + requested + "，实际" + (active == "unknown" ? "未知" : " " + active));
                    messages.Add(recovery ? "退出恢复已就绪" : "退出恢复未就绪");
                    messages.Add(entrance ? "入口已就绪" : "入口未就绪");
                }
                Description = string.Join("，", messages) + (Ready ? "。" : "。运行状态未核实或未就绪，联机前请核对。");
            }
        }

        internal readonly List<CoopRow> Rows = new List<CoopRow>();
        internal bool HasRuntimeFault { get; private set; }
        internal bool HasHooksFault { get; private set; }
        private DateTime _boot, _start;
        internal bool IsLocal { get; private set; }
        internal bool HasExit { get { return Rows.Any(r => r.Tag == "[exit]"); } }
        internal bool HasEngine { get { return Rows.Any(r => r.Get("status") == "verified" ||
            r.Tag == "[disconnect]" || r.Tag == "[save-ok]" || r.Tag == "[save-start]" || r.Tag == "[save-result]"); } }
        internal bool HasLoss { get { return HasRuntimeFault || HasHooksFault || Rows.Any(r => r.Tag == "[unparsed]" || r.Tag == "[lost]" ||
            r.Tag == "[limit]" || r.Get("status") == "truncated" ||
            r.Payload == InvalidRuntimeFault || r.Payload == InvalidHooksFault); } }

        internal string Find(string tag)
        {
            var row = Rows.FirstOrDefault(r => r.Tag == tag);
            return row == null ? "" : row.Payload;
        }

        internal bool HasConflict(string tag)
        {
            return Rows.Where(r => r.Tag == tag).Select(r => r.Payload).Distinct(StringComparer.Ordinal).Skip(1).Any();
        }

        internal static CoopReport Load(string path, bool supplement)
        {
            CoopReport report;
            using (var file = EngineSignals.Open(path))
            {
                if (file.Length > 8 * 1024 * 1024) throw new InvalidDataException();
                using (var reader = new StreamReader(file, Encoding.UTF8)) report = Read(reader);
            }
            // Never let an imported file select a local path or trigger unrelated file reads.
            if (supplement && report.IsLocal && string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)),
                CoopTraceFormat.DirectoryPath, StringComparison.OrdinalIgnoreCase))
            {
                foreach (bool previous in new[] { false, true })
                {
                    try
                    {
                        using (var engine = EngineSignals.Open(EngineSignals.LogPath(previous)))
                            if (report.Recover(engine)) break;
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            return report;
        }

        internal static CoopReport Read(TextReader reader)
        {
            var report = new CoopReport();
            string header = reader.ReadLine();
            if (header == null || header.Length > 96) throw new InvalidDataException();
            if (header != CoopTraceFormat.ExportMagic)
            {
                var parts = header.Split(' ');
                if (parts.Length != 3 || parts[0] != CoopTraceFormat.LocalMagic ||
                    !CoopTraceFormat.TryUtc(parts[1], out report._boot) || !CoopTraceFormat.TryUtc(parts[2], out report._start))
                    throw new InvalidDataException();
                report.IsLocal = true;
            }
            bool invalid = false, invalidRuntime = false, invalidHooks = false;
            string line;
            int count = 0;
            while ((line = reader.ReadLine()) != null)
            {
                if (++count > CoopTraceFormat.MaxRows) { invalid = true; break; }
                int ms, sep = line.IndexOf(' ');
                string candidatePayload = sep >= 0 ? line.Substring(sep + 1) : line;
                if (sep <= 0 || sep > 9 || line.Length > CoopTraceFormat.MaxLine + 10 ||
                    !int.TryParse(line.Substring(0, sep), NumberStyles.None, CultureInfo.InvariantCulture, out ms) ||
                    ms > CoopTraceFormat.MaxMs)
                {
                    ClassifyInvalidLine(candidatePayload, line, ref invalidRuntime, ref invalidHooks, ref invalid);
                    continue;
                }
                if (!IsValidRowPayload(candidatePayload))
                {
                    ClassifyInvalidLine(candidatePayload, line, ref invalidRuntime, ref invalidHooks, ref invalid);
                    continue;
                }
                report.Rows.Add(new CoopRow(ms, candidatePayload));
            }
            if (report.Rows.Count == 0 && !invalidRuntime && !invalidHooks) throw new InvalidDataException();
            report.HasRuntimeFault = invalidRuntime;
            report.HasHooksFault = invalidHooks;
            if (invalidRuntime) report.AddMarker(InvalidRuntimeFault);
            if (invalidHooks) report.AddMarker(InvalidHooksFault);
            if (invalid) report.MarkLoss();
            return report;
        }

        private static void ClassifyInvalidLine(string payload, string rawLine,
            ref bool invalidRuntime, ref bool invalidHooks, ref bool invalid)
        {
            string trimmedPayload = payload.TrimStart();
            string trimmedRaw = rawLine.TrimStart();
            string afterFirstWs = string.Empty;
            int ws = trimmedRaw.IndexOfAny(new[] { ' ', '\t' });
            if (ws >= 0) afterFirstWs = trimmedRaw.Substring(ws + 1).TrimStart();
            if (trimmedPayload.StartsWith("[coop-runtime]", StringComparison.Ordinal) ||
                trimmedRaw.StartsWith("[coop-runtime]", StringComparison.Ordinal) ||
                afterFirstWs.StartsWith("[coop-runtime]", StringComparison.Ordinal))
                invalidRuntime = true;
            else if (trimmedPayload.StartsWith("[hooks]", StringComparison.Ordinal) ||
                trimmedRaw.StartsWith("[hooks]", StringComparison.Ordinal) ||
                afterFirstWs.StartsWith("[hooks]", StringComparison.Ordinal))
                invalidHooks = true;
            else
                invalid = true;
        }

        private static bool IsProtectedMarkerRow(CoopRow row)
        {
            return row.Tag == "[coop-runtime]" || row.Tag == "[hooks]" ||
                row.Payload == InvalidRuntimeFault || row.Payload == InvalidHooksFault;
        }

        private void AddMarker(string payload)
        {
            if (Rows.Count >= CoopTraceFormat.MaxRows)
            {
                int victim = -1;
                for (int i = Rows.Count - 1; i >= 0; i--)
                {
                    if (!IsProtectedMarkerRow(Rows[i])) { victim = i; break; }
                }
                if (victim >= 0) Rows.RemoveAt(victim);
                else return;
            }
            Rows.Add(new CoopRow(Rows.Count == 0 ? 0 : Rows.Last().Ms, payload));
        }

        private void MarkLoss()
        {
            AddMarker("[unparsed]");
        }

        internal static CoopReport FromEngine(Stream stream)
        {
            var boot = EngineSignals.ReadBoot(stream);
            var report = new CoopReport { IsLocal = true, _boot = boot, _start = boot };
            report.Rows.Add(new CoopRow(0, "[engine-only]"));
            if (!report.Recover(stream)) throw new InvalidDataException();
            report.IsLocal = false;
            return report;
        }

        // Recover the crash tail from the matching Unity launch. Preserve multiplicity
        // when more than one identical event occurred within the same millisecond.
        internal bool Recover(Stream stream)
        {
            if (!IsLocal) return false;
            var reader = new EngineSignals(_boot, _start);
            var seen = Rows.GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.Count());
            bool overflow = false;
            long reportedEngineLost = 0;
            foreach (var row in Rows)
            {
                int parsedLost;
                if (row.Tag == "[lost]" && row.Get("source") != "queue" &&
                    int.TryParse(row.Get("count"), NumberStyles.None, CultureInfo.InvariantCulture, out parsedLost))
                    reportedEngineLost += parsedLost;
            }
            Action<int, string> add = (ms, message) =>
            {
                var item = new CoopRow(ms, message);
                int left;
                if (seen.TryGetValue(item.Key, out left) && left > 0) { seen[item.Key] = left - 1; return; }
                if (Rows.Count < CoopTraceFormat.MaxRows - 1) Rows.Add(item);
                else overflow = true;
            };
            // Snapshot the input boundary, including when the player is still running.
            long length = stream.Length;
            while (!reader.Stopped && stream.Position < length && !overflow)
            {
                long before = stream.Position;
                reader.Poll(stream, add);
                if (stream.Position <= before) break;
            }
            if (!reader.Stopped && !overflow) reader.Flush(add);
            if (!reader.Verified) return false;
            if (!Rows.Any(r => r.Get("status") == "verified")) add(0, "[engine] status=verified");
            if (reader.DroppedLines > 0)
            {
                long missingLost = reader.DroppedLines - reportedEngineLost;
                if (missingLost > 0)
                    add(CoopTraceFormat.MaxMs, "[lost] count=" + missingLost.ToString(CultureInfo.InvariantCulture) + " source=engine");
            }
            if (reader.Truncated) add(CoopTraceFormat.MaxMs, "[engine] status=truncated");
            if (overflow) MarkLoss();
            return true;
        }

        internal string Export()
        {
            var output = new StringBuilder();
            output.AppendLine(CoopTraceFormat.ExportMagic);
            foreach (var row in Rows)
            {
                if (!IsValidRowPayload(row.Payload)) throw new InvalidDataException();
                output.AppendLine(row.Key);
            }
            return output.ToString();
        }

        internal static void WriteNewFile(string path, string body)
        {
            if (!path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(file, new UTF8Encoding(true))) writer.Write(body);
        }

        private string Tally(string tag, string field)
        {
            var values = Rows.Where(r => r.Tag == tag).GroupBy(r => r.Get(field))
                .Select(g => g.Key + " × " + g.Count()).ToArray();
            return values.Length == 0 ? "没有记录" : string.Join("，", values);
        }

        private int LongestFramePause()
        {
            string previous = null;
            int since = 0, last = 0, longest = 0;
            foreach (var row in Rows.OrderBy(r => r.Ms))
            {
                if (row.Tag == "[menu]" || row.Tag == "[disconnect]" || row.Tag == "[reconnect]") previous = null;
                if (row.Tag != "[pulse]") continue;
                string frame = row.Get("frame");
                if (frame != previous || frame == "-1" || frame == "0" || row.Ms - last >= 10000) since = row.Ms;
                previous = frame;
                last = row.Ms;
                longest = Math.Max(longest, last - since);
            }
            return longest;
        }

        internal string AttemptSummary(CoopRow anchor)
        {
            if (!HasEngine) return "保存和断线情况未知";
            string reason = "未记录";
            var cycles = new HashSet<string>(StringComparer.Ordinal);
            bool started = false;
            foreach (var row in Rows.OrderBy(r => r.Ms))
            {
                if (row == anchor) { started = true; continue; }
                if (!started) continue;
                if (row.Tag == "[menu]" || row.Tag == "[exit]" ||
                    (row.Tag == "[coop-offer]" && row.Get("decision") == "Proceed")) break;
                if (row.Tag == "[disconnect]") { reason = row.Get("reason"); break; }
                if (row.Tag == "[save-ok]") cycles.Add(row.Get("cycle"));
            }
            return "已记录保存完成 " + cycles.Count + " 个周期    首次断线 " + reason;
        }

        internal string Summary()
        {
            var result = new StringBuilder();
            var build = Rows.FirstOrDefault(r => r.Tag == "[build]");
            bool engineOnly = Rows.Any(r => r.Tag == "[engine-only]");
            if (engineOnly) result.AppendLine("仅有 OpenBeta 引擎记录，无法确认试炼版本、献祭或入场帧。");
            else if (build != null) result.AppendLine("回声试炼 " + build.Get("version") + "    " + build.Get("rev") +
                (build.Get("clean") == "True" ? "" : "    构建未核实"));
            else result.AppendLine("缺少构建信息。");
            if (!engineOnly)
            {
                var rules = Rows.FirstOrDefault(r => r.Tag == "[rules]");
                bool melonOnly = Rows.Any(r => r.Tag == "[melon-only]");
                if (melonOnly)
                    result.AppendLine("仅有 MelonLoader 打印过的事件。缺少详细采样和游戏保存记录。");
                if (rules != null)
                {
                    result.AppendLine("联机 " + rules.Get("multiplayer") + "    第一试炼 " + rules.Get("trial") +
                        "    第二试炼 " + (rules.Get("trial2") == "" ? "未记录" : rules.Get("trial2")) +
                        "    同世界入口 " + rules.Get("legacy"));
                    if (rules.Get("food") != "") result.AppendLine("食物回血 " + rules.Get("food") +
                        (rules.Get("noPenalties") == "" ? "" : "    跳过惩罚 " + rules.Get("noPenalties")) +
                        (rules.Get("reentry") == "" ? "" : "    允许重进 " + rules.Get("reentry")));
                    if (rules.Get("dropEchoBag") != "") result.AppendLine("死亡回声钱袋 " + rules.Get("dropEchoBag"));
                    if (rules.Get("keepEchoBoons") != "") result.AppendLine("重进恢复增益 " + rules.Get("keepEchoBoons"));
                    if (rules.Get("reduceTrialEnemyStats") != "") result.AppendLine("敌人血量与伤害降至 75% " + rules.Get("reduceTrialEnemyStats"));
                }
                var addons = Rows.FirstOrDefault(r => r.Tag == "[addons]");
                if (addons != null)
                    result.AppendLine("启动兼容插件 " + addons.Get("interop") + "    肩撞插件 " + addons.Get("barge") + "    其他插件数 " + addons.Get("others"));
                var lastRoster = Rows.LastOrDefault(r => r.Tag == "[session-frame]" || r.Tag == "[legacy-roster]");
                if (lastRoster != null)
                {
                    string people = lastRoster.Tag == "[session-frame]" ?
                        lastRoster.Get("activePlayers") + " / " + lastRoster.Get("connectedPlayers") :
                        lastRoster.Get("active") + " / " + lastRoster.Get("connected");
                    result.AppendLine("最后记录人数（活跃 / 已连接）    " + people + "    " + lastRoster.Get("reason"));
                }
                if (rules != null && (rules.Get("multiplayer") != "True" || rules.Get("trial") != "True" || rules.Get("legacy") != "True"))
                    result.AppendLine("请核对联机开关、第一试炼和同世界入口，至少一项未开启。");
                result.AppendLine(new RuntimeCheck(Rows, HasRuntimeFault, HasHooksFault).Description);
                if (!melonOnly) result.AppendLine(HasExit ? "已记录正常退出回调。" : "未记录退出。可能仍在运行、日志不完整或进程中断。");
            }
            if (!HasEngine) result.AppendLine("未匹配本次引擎日志，保存和断线情况未知。");
            if (HasLoss) result.AppendLine("记录存在缺口或达到上限，缺失的事件不能作为判断依据。");

            var stages = Rows.Where(r => r.Stage.Length != 0).ToList();
            if (stages.Count > 0)
            {
                var last = stages.Last();
                result.AppendLine("最近试炼事件    " + last.Stage + "    帧 " + last.Get("frame") + "    " + last.Time);
                var offers = stages.Where(r => r.Tag == "[coop-offer]" && r.Get("accepted") == "True").ToList();
                result.AppendLine("献祭受理 " + offers.Count +
                    " 次    生成开放 " + stages.Count(r => r.Tag == "[coop-generated]" && r.Get("phase") == "Open") +
                    " 次    触发后在试炼中 " + stages.Count(r => r.Get("inRun") == "True") + " 次");
                var lastOffer = offers.LastOrDefault();
                if (lastOffer != null && HasEngine) result.AppendLine("最近一次献祭受理后    " + AttemptSummary(lastOffer));
                if (stages.Any(r => r.Tag == "[coop-reentry]"))
                    result.AppendLine("已发起复活重进 " + stages.Count(r => r.Get("decision") == "Return") + " 次");
                if (stages.Any(r => r.Tag == "[coop-boons]"))
                    result.AppendLine("重进补发回声选项 " + stages.Count(r => r.Get("initialized") == "True") +
                        " 次    选项仍不可用 " + stages.Count(r => r.Tag == "[coop-boons]" && r.Get("ready") == "False") + " 次");
                if (stages.Any(r => r.Tag.StartsWith("[boss-", StringComparison.Ordinal)))
                {
                    result.AppendLine("首领房请求 " + stages.Count(r => r.Tag == "[boss-room]") +
                        " 次    清层重绑 " + stages.Count(r => r.Tag == "[boss-rebind]") + " 次");
                    var level = stages.LastOrDefault(r => r.Tag == "[boss-level]");
                    var wrong = stages.LastOrDefault(r => r.Tag == "[boss-level]" && r.Get("boss") != "" &&
                        r.Get("boss") != "0" && r.Get("boss") != r.Get("index"));
                    if (wrong != null)
                        result.AppendLine("出场顺序异常    第 " + wrong.Get("index") + " 层出现第 " + wrong.Get("boss") +
                            " 层的首领    帧 " + wrong.Get("frame"));
                    if (level != null)
                        result.AppendLine("最近一次首领战敌人等级    第 " + level.Get("index") + " 层    实体 " + level.Get("hero") +
                            "    等级 " + level.Get("level") + "    供品档 " + level.Get("offering"));
                    if (stages.Any(r => r.Tag == "[boss-leap]"))
                        result.AppendLine("沃里克大跳修正    " + Tally("[boss-leap]", "repaired"));
                }
                var denied = stages.LastOrDefault(r => (r.Get("decision") != "" && r.Get("decision") != "Proceed" && r.Get("decision") != "Return") ||
                    r.Get("accepted") == "False" || r.Get("inRun") == "False");
                if (denied != null) result.AppendLine("最近一次未放行或未入场    " + denied.Payload);
            }
            else if (!engineOnly) result.AppendLine("未采集到已确认的试炼操作。");
            if (Rows.Any(r => r.Tag == "[stream-skip]" || r.Tag == "[coop-stream]"))
            {
                long skipped = Rows.Where(r => r.Tag == "[stream-skip]").Sum(r => long.Parse(r.Get("count"), CultureInfo.InvariantCulture));
                int verified = Rows.Count(r => r.Tag == "[coop-stream]");
                result.AppendLine("试炼资源更新    预测帧跳过 " + skipped + " 次    确认帧完成 " + verified + " 次");
            }
            if (HasEngine)
            {
                result.AppendLine("整次启动    保存排队 " + Rows.Count(r => r.Tag == "[save-start]") +
                    " 次    完成 " + Rows.Count(r => r.Tag == "[save-ok]") +
                    " 次    失败回执 " + Rows.Count(r => r.Get("success") == "False") + " 次");
                result.AppendLine("断线    " + Tally("[disconnect]", "reason") + "    重连 " + Rows.Count(r => r.Tag == "[reconnect]") + " 次");
                result.AppendLine("引擎异常与提示    " + Tally("[error]", "type"));
                int deniedWrites = Rows.Count(r => r.Get("type") == "UnverifiedWrite");
                if (deniedWrites > 0)
                {
                    int onEntry = Rows.Count(r => r.Get("stage") == "Entry");
                    int onNext = Rows.Count(r => r.Get("stage") == "NextFloor");
                    result.AppendLine("未确认帧写入被拒    入场 " + onEntry + " 次    换层 " + onNext +
                        " 次    未定位 " + Math.Max(0, deniedWrites - onEntry - onNext) + " 次（按异常条数统计）");
                }
            }
            if (Rows.Any(r => r.Tag == "[stack]")) result.AppendLine("相关调用    " + Tally("[stack]", "site"));
            if (Rows.Any(r => r.Tag == "[fault]")) result.AppendLine("插件异常    " + Tally("[fault]", "site"));
            if (Rows.Any(r => r.Tag == "[gap]"))
                result.AppendLine("最长画面更新采样间隔 " + Rows.Where(r => r.Tag == "[gap]").Max(r => long.Parse(r.Get("ms"), CultureInfo.InvariantCulture)) + " 毫秒，加载也可能造成间隔。");
            int pause = LongestFramePause();
            if (pause >= 15000)
                result.AppendLine("持续采样期间有 " + pause / 1000 + " 秒模拟帧未变化。请结合暂停和加载情况判断。");
            return result.ToString().TrimEnd();
        }
    }
}
