using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CrucibleRestoration.Diagnostics
{
    internal sealed class MainWindow : Form
    {
        private static readonly Color Ink = Color.FromArgb(29, 47, 55);
        private static readonly Color Accent = Color.FromArgb(0, 106, 98);
        private static readonly Color Paper = Color.FromArgb(242, 246, 246);
        private static readonly Color Muted = Color.FromArgb(69, 94, 104);
        private readonly ComboBox _history = new ComboBox();
        private readonly ComboBox _filter = new ComboBox();
        private readonly Label _status = new Label();
        private readonly TextBox _summary = new TextBox();
        private readonly TextBox _comparison = new TextBox();
        private readonly TabControl _tabs = new TabControl();
        private readonly DataGridView _grid = new DataGridView();
        private readonly Button _export, _pair, _savePair;
        private readonly TableLayoutPanel _top = new TableLayoutPanel();
        private string[] _paths = new string[0];
        private List<CoopRow> _visible = new List<CoopRow>();
        private CoopReport _current;
        private bool _busy;

        private const string Welcome = "还没有本机试炼记录\r\n\r\n" +
            "1    双方安装同一构建的回声试炼，使用同一套联机配置。\r\n\r\n" +
            "2    启动前在 [CrucibleRestoration] 下开启 AllowMultiplayer 和 CoopDiagnostics。\r\n" +
            "      保持 UnlockTrial1 和 DisableContentInstancing 开启。第二试炼还需开启 UnlockTrial2。\r\n\r\n" +
            "3    一起复现后再打开本工具。闪退后请尽量在重启游戏前导出。\r\n" +
            "      双方各导出一份，只需分享生成的 .echo.txt 文件。\r\n\r\n" +
            "已经有旧版记录时，点“读取引擎日志”查看本机 OpenBeta 保存和断线信息。\r\n" +
            "也可以点“打开记录”，选择 OpenBeta 的 MelonLoader 文件夹内的 Latest.log。\r\n" +
            "这里只读日志，不会启动、关闭或修改游戏。";

        internal MainWindow()
        {
            Text = "回声试炼  ·  联机日志";
            Font = new Font("Microsoft YaHei UI", 10F);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Paper;
            ForeColor = Ink;
            ShowIcon = false;
            MinimumSize = new Size(900, 620);
            ClientSize = new Size(1056, 700);

            var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = Padding.Empty };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 82, 60, 52 }) content.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            Controls.Add(content);

            var title = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Ink };
            title.Controls.Add(new Label { Text = "回声试炼   /   联机日志", AutoSize = true, ForeColor = Color.White,
                Font = new Font(Font.FontFamily, 17, FontStyle.Bold), Location = new Point(21, 11) });
            title.Controls.Add(new Label { Text = "OpenBeta  27653031 / 27544212     ·     双端复测     ·     数据仅在本机处理",
                AutoSize = true, ForeColor = Color.FromArgb(174, 219, 214), Location = new Point(24, 48) });
            content.Controls.Add(title, 0, 0);

            _top.Dock = DockStyle.Fill;
            _top.Margin = new Padding(20, 12, 18, 2);
            _top.ColumnCount = 4;
            _top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int width in new[] { 80, 122, 156 }) _top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
            _history.DropDownStyle = ComboBoxStyle.DropDownList;
            _history.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _history.SelectedIndexChanged += async (s, e) =>
            {
                int index = _history.SelectedIndex;
                if (!_busy && index >= 0 && index < _paths.Length) await LoadPath(_paths[index]);
            };
            _top.Controls.Add(_history, 0, 0);
            _top.Controls.Add(MakeButton("刷新", false, async (s, e) => await RefreshList()), 1, 0);
            _top.Controls.Add(MakeButton("打开记录", false, async (s, e) => await PickFile(false)), 2, 0);
            _top.Controls.Add(MakeButton("读取引擎日志", false, async (s, e) => await LoadEngine()), 3, 0);
            content.Controls.Add(_top, 0, 1);

            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = new Padding(20, 2, 18, 8), ColumnCount = 4 };
            foreach (int width in new[] { 150, 154, 135 }) actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, width));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _export = MakeButton("导出分享文件", true, (s, e) => Save(false));
            _pair = MakeButton("对比队友文件", false, async (s, e) => await PickFile(true));
            _savePair = MakeButton("保存对比结果", false, (s, e) => Save(true));
            actions.Controls.Add(_export, 0, 0);
            actions.Controls.Add(_pair, 1, 0);
            actions.Controls.Add(_savePair, 2, 0);
            actions.Controls.Add(new Label { Text = "只分享导出的 .echo.txt，无需原始日志", Dock = DockStyle.Fill,
                ForeColor = Muted, TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true }, 3, 0);
            content.Controls.Add(actions, 0, 2);

            _tabs.Dock = DockStyle.Fill;
            _tabs.Margin = new Padding(20, 4, 20, 0);
            _tabs.Padding = new Point(18, 6);
            var summary = NewTab("本机概况");
            var detail = NewTab("事件明细");
            var comparison = NewTab("双端对比");
            AddText(summary, _summary, Welcome);
            AddText(comparison, _comparison, "打开本机记录后，选择队友导出的 .echo.txt 文件。");
            SetupGrid(detail);
            content.Controls.Add(_tabs, 0, 3);
            _status.Dock = DockStyle.Fill;
            _status.Margin = new Padding(24, 0, 24, 0);
            _status.ForeColor = Muted;
            _status.AutoEllipsis = true;
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _status.Text = "等待选择本机记录";
            content.Controls.Add(_status, 0, 4);
            EnabledState(false);
            Shown += async (s, e) => await RefreshList();
        }

        private Button MakeButton(string title, bool primary, EventHandler action)
        {
            var button = new Button { Text = title, Dock = DockStyle.Fill, Margin = new Padding(3, 2, 3, 2),
                FlatStyle = FlatStyle.Flat, ForeColor = primary ? Color.White : Ink,
                BackColor = primary ? Accent : Color.White, Cursor = Cursors.Hand };
            button.FlatAppearance.BorderColor = primary ? Accent : Color.FromArgb(191, 207, 208);
            button.Click += action;
            return button;
        }

        private TabPage NewTab(string title)
        {
            var tab = new TabPage(title) { Padding = new Padding(16), BackColor = Color.White };
            _tabs.TabPages.Add(tab);
            return tab;
        }

        private void AddText(TabPage page, TextBox box, string initial)
        {
            box.Dock = DockStyle.Fill;
            box.BorderStyle = BorderStyle.None;
            box.Multiline = true;
            box.ReadOnly = true;
            box.ScrollBars = ScrollBars.Vertical;
            box.BackColor = Color.White;
            box.ForeColor = Ink;
            box.Font = new Font(Font.FontFamily, 10.5F);
            box.Text = initial;
            page.Controls.Add(box);
        }

        private void SetupGrid(TabPage tab)
        {
            var layout = new TableLayoutPanel { RowCount = 2, ColumnCount = 1, Dock = DockStyle.Fill };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _filter.Width = 280;
            _filter.DropDownStyle = ComboBoxStyle.DropDownList;
            _filter.Items.AddRange(new object[] { "关键事件（隐藏常规采样）", "献祭、入场与首领战", "保存与断线", "异常与采样间隔", "全部记录" });
            _filter.SelectedIndex = 0;
            _filter.SelectedIndexChanged += (s, e) => FilterRows();
            layout.Controls.Add(_filter, 0, 0);
            _grid.Dock = DockStyle.Fill;
            _grid.BackgroundColor = Color.White;
            _grid.BorderStyle = BorderStyle.None;
            _grid.AllowUserToAddRows = _grid.AllowUserToDeleteRows = false;
            _grid.ReadOnly = _grid.VirtualMode = true;
            _grid.RowHeadersVisible = false;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.DefaultCellStyle.SelectionBackColor = Accent;
            _grid.AlternatingRowsDefaultCellStyle.BackColor = Paper;
            _grid.RowTemplate.Height = 30;
            _grid.GridColor = Color.FromArgb(220, 228, 229);
            _grid.ColumnHeadersHeight = 32;
            string[] titles = { "相对时间", "事件", "模拟帧", "实体序号", "字段" };
            int[] widths = { 124, 115, 95, 92, 400 };
            for (int i = 0; i < titles.Length; i++)
                _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = titles[i], Width = widths[i], SortMode = DataGridViewColumnSortMode.NotSortable });
            _grid.Columns[4].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            _grid.Columns[4].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            _grid.CellValueNeeded += (s, e) =>
            {
                if (e.RowIndex < 0 || e.RowIndex >= _visible.Count) return;
                var row = _visible[e.RowIndex];
                switch (e.ColumnIndex)
                {
                    case 0: e.Value = row.Time; break;
                    case 1: e.Value = row.Label; break;
                    case 2: e.Value = row.Get("frame"); break;
                    case 3: e.Value = row.Get("hero"); break;
                    case 4: e.Value = string.Join("    ", row.Fields.Where(x => x.Key != "hero" && x.Key != "frame").Select(x => x.Key + "=" + x.Value)); break;
                }
            };
            layout.Controls.Add(_grid, 0, 1);
            tab.Controls.Add(layout);
        }

        private void FilterRows()
        {
            var rows = _current == null ? Enumerable.Empty<CoopRow>() : _current.Rows.OrderBy(r => r.Ms);
            switch (_filter.SelectedIndex)
            {
                case 0: rows = rows.Where(r => r.Tag != "[pulse]"); break;
                case 1: rows = rows.Where(r => r.Stage.Length > 0 || r.Tag == "[coop-ready]" || r.Tag == "[session-frame]" || r.Tag == "[stream-skip]" || r.Tag == "[stream-write]"); break;
                case 2: rows = rows.Where(r => r.Tag.StartsWith("[save-") || r.Tag == "[disconnect]" || r.Tag == "[reconnect]"); break;
                case 3: rows = rows.Where(r => new[] { "[error]", "[stack]", "[stream-write]", "[fault]", "[gap]", "[limit]", "[lost]", "[unparsed]" }.Contains(r.Tag)); break;
            }
            // Reset the virtual grid before shrinking its backing list. WinForms
            // can request the formerly selected row during automatic row sizing.
            _grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
            _grid.CurrentCell = null;
            _grid.RowCount = 0;
            _visible = rows.ToList();
            _grid.RowCount = _visible.Count;
            if (_visible.Count > 0) _grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCellsExceptHeaders;
            _grid.Invalidate();
        }

        private void EnabledState(bool busy)
        {
            _busy = busy;
            _top.Enabled = !busy;
            _export.Enabled = _pair.Enabled = !busy && _current != null;
            _export.BackColor = _export.Enabled ? Accent : Paper;
            _savePair.Enabled = !busy && _current != null && _comparison.Tag != null;
            UseWaitCursor = busy;
        }

        private void Present(CoopReport data, string source)
        {
            _current = data;
            _summary.Text = data.Summary() + "\r\n\r\n" +
                "请在“事件明细”中核对玩家操作和敌人等级。实体序号仅在本局内有效。\r\n" +
                "分享文件只含筛选后的字段及相对时间，原始日志留在本机。";
            _comparison.Tag = null;
            _comparison.Text = "点击“对比队友文件”，选择同一局的另一份分享文件。";
            _tabs.SelectedIndex = 0;
            _status.Text = source + "    ·    " + data.Rows.Count + " 条记录    ·    没有自动上传";
            FilterRows();
        }

        private void Failure(string message)
        {
            _status.Text = message;
            MessageBox.Show(this, message, "回声试炼联机日志", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private async Task RefreshList()
        {
            if (_busy) return;
            EnabledState(true);
            try
            {
                _paths = Program.Captures();
                _history.Items.Clear();
                foreach (string path in _paths)
                    _history.Items.Add("本机启动记录    " + File.GetCreationTime(path).ToString("yyyy-MM-dd  HH:mm:ss"));
                if (_paths.Length == 0)
                {
                    _history.Items.Add("未找到本机诊断记录，可手动打开分享文件");
                    _history.SelectedIndex = 0;
                    if (_current == null) _status.Text = "等待复测。旧版可以读取引擎日志，缺少试炼模拟帧。";
                    return;
                }
                _history.SelectedIndex = 0;
            }
            catch (Exception) { Failure("无法读取本机诊断目录。仍可手动打开分享文件。"); return; }
            finally { EnabledState(false); }
            await LoadPath(_paths[0]);
        }

        private async Task LoadEngine()
        {
            try { await LoadPath(EngineSignals.LogPath(false)); }
            catch (Exception) { Failure("未找到当前用户的 Unity 日志。"); }
        }

        private async Task LoadPath(string path)
        {
            EnabledState(true);
            _status.Text = "在本机读取并筛选事件…";
            try
            {
                var data = await Task.Run(() => Program.Open(path));
                int index = Array.IndexOf(_paths, path);
                if (index < 0)
                {
                    while (_history.Items.Count > _paths.Length) _history.Items.RemoveAt(_history.Items.Count - 1);
                    string kind = data.Find("[engine-only]").Length != 0 ? "OpenBeta 引擎日志" :
                        data.Find("[melon-only]").Length != 0 ? "MelonLoader 记录" : "试炼诊断或分享文件";
                    index = _history.Items.Add("手动打开    " + kind);
                }
                _history.SelectedIndex = index;
                Present(data, index >= _paths.Length ? "手动选择的记录" : "本机启动记录");
            }
            catch (Exception)
            {
                _current = null;
                _comparison.Tag = null;
                _summary.Text = Welcome;
                _comparison.Text = "";
                FilterRows();
                _tabs.SelectedIndex = 0;
                Failure("未找到有效记录。请确认选中本次 OpenBeta 记录或 .echo.txt 文件。");
            }
            finally { EnabledState(false); }
        }

        private async Task PickFile(bool peer)
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = peer ? "选择同一局队友导出的分享文件" : "打开诊断记录、分享文件或 OpenBeta 引擎日志";
                dialog.Filter = peer ? "分享文件|*.echo.txt;*.txt" : "诊断或分享文件|*.log;*.txt";
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                var path = dialog.FileName;
                if (!peer) { await LoadPath(path); return; }
                EnabledState(true);
                try
                {
                    var compared = await Task.Run(() => CoopComparison.Compare(_current, Program.Peer(path)));
                    _comparison.Text = compared.Describe();
                    _comparison.Tag = compared;
                    _tabs.SelectedIndex = 2;
                    _status.Text = compared.Aligned ? "已按模拟帧对齐，结果仅覆盖可比较的事件。" : "未能唯一对齐，请核对两侧是否来自同一局。";
                }
                catch (Exception) { _comparison.Tag = null; _comparison.Text = ""; Failure("请使用队友导出的 .echo.txt 文件。"); }
                finally { EnabledState(false); }
            }
        }

        private void Save(bool comparison)
        {
            if (_current == null || (comparison && _comparison.Tag == null)) return;
            using (var dialog = new SaveFileDialog())
            {
                dialog.Title = comparison ? "保存对比结果" : "保存筛选后的分享文件";
                dialog.Filter = "文本文件|*.txt";
                dialog.OverwritePrompt = false;
                dialog.FileName = "Echo-" + Guid.NewGuid().ToString("N").Substring(0, 8) + (comparison ? "-compare.txt" : ".echo.txt");
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    CoopReport.WriteNewFile(dialog.FileName, comparison ? _comparison.Text : _current.Export());
                    _status.Text = comparison ? "已保存对比结果。" : "已导出。只需分享刚刚保存的 .echo.txt 文件。";
                }
                catch (Exception) { Failure("无法保存。请选择可写目录并使用新的 .txt 文件名，工具不会覆盖已有文件。"); }
            }
        }
    }
}
