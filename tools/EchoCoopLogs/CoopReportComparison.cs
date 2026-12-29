using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CrucibleRestoration.Diagnostics
{
    internal sealed class CoopComparison
    {
        private CoopReport _left, _right;
        private string _anchor, _onlyHint;
        private CoopRow _anchorLeft, _anchorRight;
        internal bool Aligned { get; private set; }
        internal int Matched { get; private set; }
        internal int Different { get; private set; }
        internal int OnlyLeft { get; private set; }
        internal int OnlyRight { get; private set; }
        internal string FirstDelta { get; private set; }

        // A main menu, a rollback to an earlier verified frame, or a fresh offering
        // starts a separate attempt. Ignore display queries, pulse timings and save roles.
        private static IEnumerable<List<CoopRow>> Attempts(CoopReport report)
        {
            var run = new List<CoopRow>();
            long previous = -1;
            foreach (var row in report.Rows.OrderBy(r => r.Ms))
            {
                if (row.Stage.Length == 0 && row.Tag != "[menu]" && row.Tag != "[disconnect]") continue;
                if (row.Stage.Length == 0)
                {
                    if (run.Count > 0) yield return run;
                    run = new List<CoopRow>();
                    previous = -1;
                    continue;
                }
                long number = long.Parse(row.Get("frame"), CultureInfo.InvariantCulture);
                if (run.Count > 0 && (number < previous ||
                    (row.Stage == "献祭检查" && row.Get("decision") != "AlreadyOffered" && row.Get("decision") != "Transition")))
                {
                    yield return run;
                    run = new List<CoopRow>();
                }
                previous = number;
                run.Add(row);
            }
            if (run.Count > 0) yield return run;
        }

        private static string Id(CoopRow row)
        {
            return row.Get("frame") + "/" + row.Stage + "/" + row.Get("hero");
        }

        private static bool Anchor(CoopRow row)
        {
            return row.Tag == "[coop-offer]" || row.Tag == "[coop-entry]" || row.Tag == "[coop-pool]" ||
                row.Tag == "[coop-trigger]" || row.Tag == "[boss-room]" || row.Tag == "[boss-level]";
        }

        private static string Actor(CoopRow row)
        {
            if (row.Get("hero") == "") return "";
            string label = row.Tag == "[boss-level]" || row.Tag == "[coop-stats]" ? "    敌人序号 " :
                row.Tag == "[boss-leap]" ? "    首领序号 " : "    角色序号 ";
            return label + row.Get("hero");
        }

        private static Dictionary<string, List<CoopRow>> Index(List<List<CoopRow>> runs)
        {
            var index = new Dictionary<string, List<CoopRow>>();
            foreach (var run in runs)
            {
                foreach (var row in run.Where(Anchor))
                {
                    var key = Id(row);
                    // Frame counters can restart at the same value after reconnecting.
                    index[key] = index.ContainsKey(key) ? null : run;
                }
            }
            return index;
        }

        internal static CoopComparison Compare(CoopReport left, CoopReport right)
        {
            var result = new CoopComparison { _left = left, _right = right };
            var l = Attempts(left).ToList();
            var r = Attempts(right).ToList();
            var ia = Index(l);
            var ib = Index(r);
            var rightStarts = r.ToDictionary(run => run, run => run.FirstOrDefault(Anchor));
            foreach (var attempt in l.AsEnumerable().Reverse())
            {
                var firstAnchor = attempt.FirstOrDefault(Anchor);
                foreach (var start in attempt.Where(Anchor))
                {
                    var key = Id(start);
                    List<CoopRow> pair;
                    if (ia[key] == null || !ib.TryGetValue(key, out pair) || pair == null) continue;
                    // A late join can lack an offering. Do not pair unrelated offers
                    // just because later entry frames happen to coincide.
                    // A stream refresh can precede the first room event in a
                    // snapshot. It cannot identify a run on its own.
                    if (start != firstAnchor && key != Id(rightStarts[pair])) continue;
                    if (attempt[0].Stage == "献祭检查" && pair[0].Stage == "献祭检查" &&
                        Id(attempt[0]) != Id(pair[0])) continue;
                    result.Aligned = true;
                    result._anchorLeft = start;
                    result._anchorRight = pair.First(v => Id(v) == key);
                    result._anchor = start.Stage + "    帧 " + start.Get("frame") + Actor(start);
                    result.CompareRun(attempt, pair);
                    return result;
                }
            }
            return result;
        }

        private void CompareRun(List<CoopRow> left, List<CoopRow> right)
        {
            var a = left.ToLookup(Id);
            var b = right.ToLookup(Id);
            var keys = left.Concat(right).OrderBy(r => long.Parse(r.Get("frame"), CultureInfo.InvariantCulture))
                .Select(Id).Distinct();
            foreach (var key in keys)
            {
                var la = new List<CoopRow>();
                var lb = new List<CoopRow>();
                // Two successive level changes on one entity, or two requests
                // for the same bucket, can have different final results even
                // when the sets of values match. Retain their order.
                if (a[key].Count() == b[key].Count() && a[key].Count() > 1 &&
                    (a[key].First().Tag == "[boss-level]" || a[key].First().Tag == "[boss-room]" ||
                     a[key].First().Tag == "[coop-stats]"))
                {
                    var other = new Queue<CoopRow>(b[key]);
                    foreach (var row in a[key])
                    {
                        var peer = other.Dequeue();
                        if (row.Payload == peer.Payload) Matched++;
                        else { la.Add(row); lb.Add(peer); }
                    }
                }
                else
                {
                    var grouped = b[key].GroupBy(v => v.Payload).ToDictionary(g => g.Key, g => new Queue<CoopRow>(g));
                    foreach (var row in a[key])
                    {
                        Queue<CoopRow> equal;
                        if (grouped.TryGetValue(row.Payload, out equal) && equal.Count > 0)
                        {
                            equal.Dequeue();
                            Matched++;
                        }
                        else la.Add(row);
                    }
                    foreach (var group in grouped.Values) lb.AddRange(group);
                }
                int common = Math.Min(la.Count, lb.Count);
                OnlyLeft += la.Count - common;
                OnlyRight += lb.Count - common;
                if (_onlyHint == null && la.Count != lb.Count)
                    _onlyHint = (la.Count > lb.Count ? "仅 A 有    " : "仅 B 有    ") + key;
                for (int i = 0; i < common; i++)
                {
                    Different++;
                    if (FirstDelta != null) continue;
                    var ra = la[i];
                    var rb = lb[i];
                    var fields = ra.Fields.Keys.Union(rb.Fields.Keys).Where(f => ra.Get(f) != rb.Get(f))
                        .Select(f => f + "  A=" + ra.Get(f) + "  B=" + rb.Get(f));
                    FirstDelta = ra.Stage + "    帧 " + ra.Get("frame") + Actor(ra) + "    " + string.Join("，", fields);
                }
            }
        }

        private void CompareHeader(StringBuilder result, string tag, string label)
        {
            if (_left.HasConflict(tag) || _right.HasConflict(tag))
            {
                result.AppendLine(label + "记录相互矛盾。");
                return;
            }
            string a = _left.Find(tag), b = _right.Find(tag);
            if (a.Length == 0 || b.Length == 0)
                result.AppendLine(label + "信息缺失。");
            else if (a != b)
                result.AppendLine(label + "不同" + Environment.NewLine + "  A   " + a + Environment.NewLine + "  B   " + b);
            else if (a.Contains("unknown") || a.Contains("clean=False"))
                result.AppendLine(label + "未核实。");
            else
                result.AppendLine(label + "记录一致。");
        }

        internal string Describe()
        {
            var result = new StringBuilder();
            result.AppendLine("A 为本机或先打开的记录，B 为队友记录。请确认来自同一局。");
            CompareHeader(result, "[build]", "构建");
            CompareHeader(result, "[rules]", "配置");
            var a = new CoopReport.RuntimeCheck(_left.Rows);
            var b = new CoopReport.RuntimeCheck(_right.Rows);
            if (a.Payload != null && b.Payload != null && a.Payload != b.Payload)
                result.AppendLine("双方运行状态不同，联机前请核对实际修饰器上限、退出恢复和入口状态。");
            else if (a.Ready && b.Ready)
                result.AppendLine("双方运行状态一致且就绪。");
            else
                result.AppendLine("双方运行状态未核实或未就绪，请先核对各自的启动记录。");
            CompareHeader(result, "[addons]", "已知插件");
            result.AppendLine();
            if (!Aligned)
            {
                result.AppendLine("没有可唯一对齐的同帧操作。可能选错场次、重连后帧号重复或一方记录缺失。");
            }
            else
            {
                result.AppendLine("最近可对齐的一次试炼    " + _anchor);
                result.AppendLine("同帧相同 " + Matched + " 条    不同 " + Different + " 条    仅 A " + OnlyLeft + " 条    仅 B " + OnlyRight + " 条");
                if (FirstDelta != null) result.AppendLine("首个可比差异    " + FirstDelta);
                if (_onlyHint != null) result.AppendLine("首个单边记录    " + _onlyHint + "。单边缺失不能单独证明失步。");
                result.AppendLine("A 本次    " + _left.AttemptSummary(_anchorLeft));
                result.AppendLine("B 本次    " + _right.AttemptSummary(_anchorRight));
            }
            result.AppendLine("只比较已记录的模拟事件。界面、保存分工和本地时钟不参与同帧判断。");
            result.AppendLine().AppendLine("A  ·  整次启动").AppendLine(_left.Summary());
            result.AppendLine().AppendLine("B  ·  整次启动").AppendLine(_right.Summary());
            return result.ToString().TrimEnd();
        }
    }
}
