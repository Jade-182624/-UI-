using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace ThemeLab
{
    /// <summary>OW 风格按钮：切角、悬停青色高亮</summary>
    internal sealed class OwButton : Control
    {
        public bool Primary;
        private bool _hot;
        private readonly Font _f = Ow.FontUI(9f, true);

        public OwButton(string text, bool primary)
        {
            Text = text;
            Primary = primary;
            Height = 30;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hot = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath p = Ow.Chamfer(r, 7))
            {
                Color fill = Primary
                    ? (_hot ? Ow.Cyan : Ow.CyanDim)
                    : (_hot ? Ow.Panel : Ow.Panel2);
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
                using (Pen pen = new Pen(Primary ? Ow.Cyan : (_hot ? Ow.Cyan : Ow.Line))) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, Text, _f, r,
                Primary ? Ow.BgDeep : (_hot ? Ow.Text : Ow.TextDim),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>最近 5 个颜色</summary>
    internal sealed class RecentControl : Control
    {
        public LabState State;
        public event Action<int> Picked;

        public RecentControl()
        {
            Height = 26;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint, true);
            BackColor = Ow.Bg;
        }

        private Rectangle SlotRect(int i)
        {
            int w = 30;
            return new Rectangle(i * 36, 2, w, 20);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < LabState.RecentMax; i++)
            {
                Rectangle r = SlotRect(i);
                bool has = State != null && i < State.Recent.Count;
                using (GraphicsPath p = Ow.Clip(r, 3))
                {
                    Color c = has ? Color.FromArgb(State.Recent[i]) : Ow.Panel2;
                    using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
                    using (Pen pen = new Pen(has ? Ow.Line : Color.FromArgb(0x1A, 0x24, 0x2E))) g.DrawPath(pen, p);
                }
                if (!has)
                {
                    using (Pen pen = new Pen(Color.FromArgb(0x2A, 0x38, 0x46)))
                        g.DrawLine(pen, r.Left + 11, r.Top + 10, r.Right - 11, r.Top + 10);
                }
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (State == null) return;
            for (int i = 0; i < LabState.RecentMax && i < State.Recent.Count; i++)
            {
                if (SlotRect(i).Contains(e.Location))
                {
                    if (Picked != null) Picked(State.Recent[i]);
                    return;
                }
            }
            base.OnMouseDown(e);
        }
    }

    internal sealed class LabForm : Form
    {
        [DllImport("user32.dll")] private static extern bool ReleaseCapture();
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        private readonly LabState _state = new LabState();
        private readonly List<RowControl> _rows = new List<RowControl>();
        private readonly Dictionary<string, GroupHeader> _headers = new Dictionary<string, GroupHeader>();

        private Panel _list;
        private PreviewPanel _preview;
        private RecentControl _recent;
        private Label _status;
        private RowControl _sel;
        private bool ShowGrid = true;

        // —— 项目 / 窗口 ——
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string subApp, string subIdList);

        private ComboBox _projectBox;
        private OwButton _btnBackup;
        private Timer _stateTimer;
        private OwButton _btnSaveSrc;
        private List<WindowBinding> _bindings = new List<WindowBinding>();
        private WindowBinding _binding;
        private Rectangle _dragBar;
        private bool _dragging;

        private static readonly string NL = ((char)13).ToString() + ((char)10).ToString();
        // —— 无边框窗口相关 ——
        private float _scale = 1f;                 // DPI 缩放（96dpi = 1.0）
        private bool _maximized;
        private Rectangle _restoreBounds;
        private CaptionBtn _btnMin, _btnMax, _btnX;
        private const int EdgeGrip = 6;            // 边缘拖拽热区（逻辑像素）

        private int TitleH { get { return S(46); } }
        private int StatusH { get { return S(30); } }

        /// <summary>按当前 DPI 缩放逻辑像素</summary>
        private int S(int px)
        {
            return (int)Math.Round(px * _scale);
        }

        public LabForm()
        {
            Text = "外观实验台 THEME LAB";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            // DPI 缩放：96dpi = 1.0；125% → 1.25
            try
            {
                using (Graphics g = CreateGraphics())
                    _scale = g.DpiX / 96f;
                if (_scale < 0.8f) _scale = 0.8f;
                if (_scale > 2.0f) _scale = 2.0f;
            }
            catch { _scale = 1f; }

            ClientSize = new Size(S(1040), S(660));
            MinimumSize = new Size(S(880), S(560));
            BackColor = Ow.BgDeep;
            DoubleBuffered = true;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            _state.Load();
            ShowGrid = ReadFlag("grid", true);

            // 变量列表
            _list = new Panel();
            _list.BackColor = Ow.Bg;
            _list.AutoScroll = true;
            _list.BorderStyle = BorderStyle.None;
            Controls.Add(_list);

            foreach (VarDef d in _state.Vars)
            {
                RowControl row = new RowControl(d);
                row.Width = 320;
                row.Left = 0;
                row.Top = _rows.Count * 30;
                row.PickRequested += delegate(RowControl r) { StartPick(r); };
                row.Changed += delegate(RowControl r) { OnVarChanged(r); };
                row.Click += delegate { SelectRow(row); };
                _list.Controls.Add(row);
                _rows.Add(row);
            }

            // 预览
            _preview = new PreviewPanel();
            _preview.State = _state;
            _preview.ShowGrid = ShowGrid;
            _preview.HlOn = ReadFlag("hl", true);
            _preview.RefCounter = delegate(string v) { return LabState.CountRefs(v); };
            _preview.LocateRequested += delegate(string v) { LocateVar(v); };
            _preview.HlToggled += delegate(bool on) { WriteFlag("hl", on); };
            _preview.Scene = ReadScene();
            _preview.SceneChanged += delegate(int sc) { WriteScene(sc); };
            Controls.Add(_preview);

            // 最近颜色
            _recent = new RecentControl();
            _recent.State = _state;
            _recent.Picked += delegate(int argb) { ApplyRecent(argb); };
            Controls.Add(_recent);

            // 状态条
            _status = new Label();
            _status.AutoSize = false;
            _status.BackColor = Ow.BgDeep;
            _status.ForeColor = Ow.TextDim;
            _status.Font = Ow.FontUI(8.5f, false);
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _status.Text = "吸管可在屏幕任意位置取色；最近 5 个颜色会记住。";
            Controls.Add(_status);

            // 按钮
            OwButton bExport = new OwButton("导 出  C S S", true);
            bExport.Width = 132;
            bExport.Click += delegate { DoExport(); };
            Controls.Add(bExport);

            OwButton bCopy = new OwButton("复 制", false);
            bCopy.Width = 76;
            bCopy.Click += delegate { DoCopy(); };
            Controls.Add(bCopy);

            OwButton bOpen = new OwButton("打开文件", false);
            bOpen.Width = 92;
            bOpen.Click += delegate { DoOpen(); };
            Controls.Add(bOpen);

            OwButton bReset = new OwButton("还 原", false);
            bReset.Width = 76;
            bReset.Click += delegate { DoReset(); };
            Controls.Add(bReset);

            OwButton bSave = new OwButton("保 存", false);
            bSave.Width = 76;
            bSave.Click += delegate { DoSave(); };
            Controls.Add(bSave);

            _btnClose = new OwButton("关 闭", false) { Width = 76 };
            _btnClose.Click += delegate { Close(); };
            Controls.Add(_btnClose);

            // 项目 / 窗口下拉（自绘，沿用 OW 配色）
            _projectBox = new ComboBox();
            _projectBox.DropDownStyle = ComboBoxStyle.DropDownList;
            _projectBox.DrawMode = DrawMode.OwnerDrawFixed;
            _projectBox.ItemHeight = 18;
            _projectBox.FlatStyle = FlatStyle.Flat;
            _projectBox.BackColor = Ow.Panel2;
            _projectBox.ForeColor = Ow.Text;
            _projectBox.Font = Ow.FontUI(9f, false);
            _projectBox.DrawItem += delegate(object sender, DrawItemEventArgs e)
            {
                e.DrawBackground();
                if (e.Index < 0) return;
                bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
                using (SolidBrush b = new SolidBrush(sel ? Ow.Panel : Ow.Panel2))
                    e.Graphics.FillRectangle(b, e.Bounds);
                string txt = Convert.ToString(_projectBox.Items[e.Index]);
                bool ok = e.Index < _bindings.Count && _bindings[e.Index].Editable;
                TextRenderer.DrawText(e.Graphics, txt, Ow.FontUI(9f, false), e.Bounds,
                    ok ? Ow.Text : Ow.TextMute,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            };
            _projectBox.SelectedIndexChanged += delegate { OnProjectChanged(); };
            Controls.Add(_projectBox);
            // DropDownList 默认由系统主题绘制（白底），关掉主题才能用 OW 深色
            try
            {
                SetWindowTheme(_projectBox.Handle, "", "");
                _projectBox.BackColor = Ow.Panel2;
                _projectBox.ForeColor = Ow.Text;
            }
            catch { }

            _btnSaveSrc = new OwButton("保存到源码", true) { Width = 116 };
            _btnSaveSrc.Click += delegate { DoSaveToSource(); };
            Controls.Add(_btnSaveSrc);

            _btnBackup = new OwButton("备份", false) { Width = 76 };
            _btnBackup.Click += delegate { ShowBackups(); };
            Controls.Add(_btnBackup);

            // 三态刷新：每秒比对 theme-load.log 与当前 theme.css 的哈希
            _stateTimer = new Timer();
            _stateTimer.Interval = 1000;
            _stateTimer.Tick += delegate { RefreshStates(); };
            _stateTimer.Start();

            RefreshProjects();

            // 标题栏三按钮
            _btnMin = new CaptionBtn(CaptionBtn.Kind.Minimize);
            _btnMin.Click += delegate { WindowState = FormWindowState.Minimized; };
            Controls.Add(_btnMin);

            _btnMax = new CaptionBtn(CaptionBtn.Kind.Maximize);
            _btnMax.Click += delegate { ToggleMaximize(); };
            Controls.Add(_btnMax);

            _btnX = new CaptionBtn(CaptionBtn.Kind.Close);
            _btnX.Click += delegate { Close(); };
            Controls.Add(_btnX);

            _btnMin.BringToFront();
            _btnMax.BringToFront();
            _btnX.BringToFront();

            Application.AddMessageFilter(new EdgeFilter(this));

            LayoutAll();
            SelectRow(_rows[0]);
        }

        private OwButton _btnClose;

        /// <summary>分组名：按变量名前缀归组，不改 LabState 结构</summary>
        private static string GroupOf(string name)
        {
            if (name.StartsWith("--c-")) return "颜色";
            if (name.StartsWith("--sp-")) return "间距";
            if (name.StartsWith("--r-")) return "圆角";
            if (name.StartsWith("--fs-")) return "字号";
            if (name.StartsWith("--sh-")) return "阴影";
            return "其它";
        }

        private static string LabFile
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "lab.txt"); }
        }

        /// <summary>读 lab.txt 里的布尔开关（key=1 / key=0），不存在取默认值</summary>
        private bool ReadFlag(string key, bool def)
        {
            try
            {
                string f = LabFile;
                if (!File.Exists(f)) return def;
                string prefix = key + "=";
                foreach (string raw in File.ReadAllLines(f))
                {
                    string line = raw.Trim();
                    if (line.StartsWith(prefix)) return line.Substring(prefix.Length).Trim() != "0";
                }
            }
            catch { }
            return def;
        }

        /// <summary>写回 lab.txt 的布尔开关，保留其它行与顺序；没有该行就追加</summary>
        private void WriteFlag(string key, bool on)
        {
            try
            {
                string f = LabFile;
                List<string> lines = new List<string>();
                if (File.Exists(f)) lines.AddRange(File.ReadAllLines(f));

                string prefix = key + "=";
                bool found = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    if (lines[i].Trim().StartsWith(prefix))
                    {
                        lines[i] = prefix + (on ? "1" : "0");
                        found = true;
                        break;
                    }
                }
                if (!found) lines.Add(prefix + (on ? "1" : "0"));
                File.WriteAllText(f, string.Join(NL, lines.ToArray()) + NL, new UTF8Encoding(true));
            }
            catch { }
        }

        // ---------------- 三态刷新 ----------------

        /// <summary>当前 theme.css 的 md5（小写）</summary>
        private string ThemeFileHash()
        {
            try
            {
                if (_binding == null) return "";
                string f = ProjectRegistry.ThemeFileOf(_binding.Project);
                if (f.Length == 0 || !File.Exists(f)) return "";
                using (FileStream fs = File.OpenRead(f))
                using (var md5 = System.Security.Cryptography.MD5.Create())
                    return BitConverter.ToString(md5.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
            }
            catch { return ""; }
        }

        /// <summary>目标程序最近一次加载的主题哈希（写 theme-load.log 的最后一行）</summary>
        private string LastLoadedHash()
        {
            try
            {
                string log = Path.GetFullPath(Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory, @"..\..\归档\临时\theme-load.log"));
                if (!File.Exists(log)) return "";
                string[] lines = File.ReadAllLines(log, Encoding.UTF8);
                for (int i = lines.Length - 1; i >= 0; i--)
                {
                    string[] parts = lines[i].Split('\t');
                    if (parts.Length >= 3) return parts[2].Trim();
                }
            }
            catch { }
            return "";
        }

        /// <summary>
        /// 三态：0 已生效 / 1 内存有改动 / 2 已保存待重启。
        /// "已生效"用哈希判定：目标程序启动时写入的哈希 == 当前文件哈希。
        /// </summary>
        private void RefreshStates()
        {
            try
            {
                string fileHash = ThemeFileHash();
                string loaded = LastLoadedHash();
                bool applied = fileHash.Length > 0 && fileHash == loaded;

                for (int i = 0; i < _rows.Count; i++)
                {
                    RowControl r = _rows[i];
                    VarDef d = r.Def;
                    string now = d.IsColor ? d.Hex : (d.Step >= 1
                        ? ((int)Math.Round(d.Value)).ToString() + d.Unit
                        : d.Value.ToString("0.0") + d.Unit);

                    int st;
                    if (d.ReadOnly) st = 3;                       // 只读：不显示状态点
                    else if (!string.Equals(now, d.SavedText, StringComparison.OrdinalIgnoreCase)) st = 1;
                    else if (!applied) st = 2;
                    else st = 0;

                    if (r.State != st) { r.State = st; r.Invalidate(); }
                }
            }
            catch { }
        }

        // ---------------- 备份列表 ----------------

        private void ShowBackups()
        {
            try
            {
                List<string> dirs = SourceWriter.ListBackups();
                Lg("ShowBackups 备份数=" + dirs.Count);
                using (BackupForm f = new BackupForm(dirs))
                {
                    f.ShowDialog(this);
                    if (f.Restored)
                    {
                        _state.LoadFromTheme();
                        RebuildRows();
                        RefreshStates();
                        _status.Text = "✔ 已从备份恢复：" + Path.GetFileName(f.RestoredDir)
                            + "（重启目标程序后生效）";
                    }
                }
            }
            catch (Exception ex) { _status.Text = "✘ 打开备份列表失败：" + ex.Message; Lg("ShowBackups ERR " + ex.Message); }
        }

        /// <summary>变量表变化后重建左侧行（保持滚动位置尽量不变）</summary>
        private void RebuildRows()
        {
            try
            {
                foreach (RowControl r in _rows) { _list.Controls.Remove(r); r.Dispose(); }
                _rows.Clear();
                List<Control> olds = new List<Control>();
                foreach (Control c in _list.Controls) if (c is GroupHeader) olds.Add(c);
                foreach (Control c in olds) { _list.Controls.Remove(c); c.Dispose(); }
                _headers.Clear();

                foreach (VarDef d in _state.Vars)
                {
                    RowControl row = new RowControl(d);
                    row.Width = 320; row.Left = 0; row.Top = _rows.Count * 30;
                    row.PickRequested += delegate(RowControl r) { StartPick(r); };
                    row.Changed += delegate(RowControl r) { OnVarChanged(r); };
                    row.Click += delegate { SelectRow(row); };
                    _list.Controls.Add(row);
                    _rows.Add(row);
                }
                LayoutAll();
                if (_rows.Count > 0) SelectRow(_rows[0]);
            }
            catch { }
        }

        /// <summary>枚举注册表进程的顶层窗口，填进下拉</summary>
        private void RefreshProjects()
        {
            try
            {
                _bindings = ProjectRegistry.EnumerateWindows();
                _projectBox.Items.Clear();
                for (int i = 0; i < _bindings.Count; i++)
                {
                    WindowBinding b = _bindings[i];
                    string label;
                    if (b.Hwnd == IntPtr.Zero)
                        label = b.Project.Name + " · " + b.Reason;
                    else
                        label = b.Project.Name + " · " + (b.Editable ? "可编辑" : "只读");
                    _projectBox.Items.Add(label);
                }
                int pick = 0;
                for (int i = 0; i < _bindings.Count; i++)
                    if (_bindings[i].Editable && _bindings[i].Hwnd != IntPtr.Zero) { pick = i; break; }
                if (_bindings.Count > 0) _projectBox.SelectedIndex = pick;
            }
            catch { }
        }

        private void OnProjectChanged()
        {
            try
            {
                int i = _projectBox.SelectedIndex;
                if (i < 0 || i >= _bindings.Count) return;
                _binding = _bindings[i];

                if (_binding.Warnings.Count > 0)
                    _status.Text = "⚠ " + _binding.Warnings[0];
                else if (!_binding.Editable)
                    _status.Text = _binding.Project.Name + "：只读 —— " + _binding.Reason;
                else
                    _status.Text = _binding.Project.Name + " · " + _binding.Project.ProcessName
                        + " · 目标 " + System.IO.Path.GetFileName(ProjectRegistry.ThemeFileOf(_binding.Project));

                if (_btnSaveSrc != null) _btnSaveSrc.Enabled = _binding.Editable;

                // 变量拼写检查：引用但未定义
                if (_binding.Editable)
                {
                    string theme = ProjectRegistry.ThemeFileOf(_binding.Project);
                    string html = System.IO.Path.Combine(_binding.Project.Dir, "ui.html");
                    List<string> miss = SourceWriter.CheckUndefinedVars(html, theme);
                    if (miss.Count > 0)
                        _status.Text += "   ⚠ 未定义变量 " + miss.Count + " 个：" + string.Join(", ", miss.ToArray());
                }
            }
            catch { }
        }

        /// <summary>把当前变量值写回源码（备份 + 校验 + 失败还原）</summary>
        private void DoSaveToSource()
        {
            try
            {
                if (_binding == null || !_binding.Editable)
                {
                    _status.Text = "当前项目不可编辑，未写入。";
                    return;
                }
                string file = ProjectRegistry.ThemeFileOf(_binding.Project);

                // 只写"有值"的变量：颜色写 hex，数值写 数字+px
                Dictionary<string, string> vals = new Dictionary<string, string>();
                foreach (VarDef d in _state.Vars)
                {
                    if (d.Name == "--sh-alpha") continue;
                    vals[d.Name] = d.IsColor ? d.Hex : ((int)Math.Round(d.Value)).ToString() + "px";
                }

                // 派生变量同步：--c-accent 变了，--c-accent-rgb 必须跟着变，
                // 否则 rgba(var(--c-accent-rgb), .1) 这类元素仍是旧色。
                // 其余 --c-*-rgb 是独立色阶（深红/文字高光/白/黑/遮罩/亮橙），不派生。
                VarDef acc = _state.Find("--c-accent");
                if (acc != null)
                {
                    System.Drawing.Color c = acc.AsColor;
                    vals["--c-accent-rgb"] = c.R + "," + c.G + "," + c.B;
                }

                WriteResult r = SourceWriter.Write(file, vals, _binding.Project.Id);
                if (r.Ok)
                {
                    _status.Text = "✔ " + r.Message + " → " + System.IO.Path.GetFileName(file)
                        + "   备份：" + System.IO.Path.GetFileName(r.BackupDir)
                        + "   重启 " + _binding.Project.Name + " 后生效";
                }
                else
                {
                    _status.Text = "✘ " + r.Message;
                    Lg("SAVE FAIL " + r.Message);
                }
            }
            catch (Exception ex)
            {
                _status.Text = "✘ 保存失败：" + ex.Message;
            }
        }

        /// <summary>预览场景：lab.txt 的 scene=1/2/3</summary>
        private int ReadScene()
        {
            try
            {
                string f = LabFile;
                if (!File.Exists(f)) return 1;
                foreach (string raw in File.ReadAllLines(f))
                {
                    string line = raw.Trim();
                    if (!line.StartsWith("scene=")) continue;
                    int n;
                    if (int.TryParse(line.Substring(6).Trim(), out n) && n >= 1 && n <= 3) return n;
                }
            }
            catch { }
            return 1;
        }

        private void WriteScene(int scene)
        {
            try
            {
                string f = LabFile;
                List<string> lines = new List<string>();
                if (File.Exists(f)) lines.AddRange(File.ReadAllLines(f));
                bool found = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    if (lines[i].Trim().StartsWith("scene="))
                    {
                        lines[i] = "scene=" + scene;
                        found = true;
                        break;
                    }
                }
                if (!found) lines.Add("scene=" + scene);
                File.WriteAllText(f, string.Join(NL, lines.ToArray()) + NL, new UTF8Encoding(true));
            }
            catch { }
        }

        /// <summary>点击标注标签 → 把左侧列表滚到对应变量并选中</summary>
        private void LocateVar(string varName)
        {
            try
            {
                for (int i = 0; i < _rows.Count; i++)
                {
                    if (_rows[i].Def.Name != varName) continue;
                    RowControl row = _rows[i];
                    _list.AutoScrollPosition = new Point(0, Math.Max(0, row.Top - S(40)));
                    SelectRow(row);
                    _list.ScrollControlIntoView(row);
                    row.Invalidate();
                    _status.Text = "已定位到 " + row.Def.Name + "（" + row.Def.Label + "）";
                    return;
                }
            }
            catch { }
        }

        private string ExportPath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "export-theme.css"); }
        }

        private string CssPath
        {
            get
            {
                try
                {
                    return Path.GetFullPath(Path.Combine(
                        AppDomain.CurrentDomain.BaseDirectory, @"..\..\bin\theme.css"));
                }
                catch { return ""; }
            }
        }

        private void LayoutAll()
        {
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            int listW = S(340);
            int pad = S(16);
            int titleH = TitleH;
            int statusH = StatusH;

            // 标题栏三按钮（从右往左：关闭 / 最大化 / 最小化）
            int bw = S(36), bh = S(26);
            int bx = w - bw - S(2);
            int by = (titleH - bh) / 2;
            if (_btnX != null)
            {
                _btnX.SetBounds(bx, by, bw, bh);
                bx -= bw;
                _btnMax.SetBounds(bx, by, bw, bh);
                bx -= bw;
                _btnMin.SetBounds(bx, by, bw, bh);
                _btnMax.IsRestore = _maximized;
                _btnMax.Invalidate();
            }

            // 底部新增「项目下拉 + 保存到源码」工具行，列表要让出这段高度
            _list.SetBounds(pad, titleH + pad, listW, h - titleH - statusH - pad * 2 - S(34));

            // FUI 分组：组标题独占一行，组与组之间留 24px
            int innerW = _list.ClientSize.Width - (_list.VerticalScroll.Visible ? S(18) : 0);
            int top = 0;
            string lastGroup = null;
            for (int i = 0; i < _rows.Count; i++)
            {
                string g = GroupOf(_rows[i].Def.Name);
                if (g != lastGroup)
                {
                    if (lastGroup != null) top += S(24);
                    GroupHeader hd;
                    if (!_headers.TryGetValue(g, out hd))
                    {
                        hd = new GroupHeader();
                        hd.Title = g;
                        _headers[g] = hd;
                        _list.Controls.Add(hd);
                    }
                    hd.Visible = true;
                    hd.SetBounds(0, top, innerW, S(18));
                    top += S(18);
                    lastGroup = g;
                }
                _rows[i].Visible = true;
                _rows[i].Width = innerW;
                _rows[i].Left = 0;
                _rows[i].Top = top;
                top += S(32);
            }

            int rightX = pad + listW + pad;
            int rightW = w - rightX - pad;
            _preview.SetBounds(rightX, titleH + pad, rightW,
                h - titleH - statusH - pad * 2 - S(70));

            _recent.SetBounds(rightX + S(46), _preview.Bottom + S(12), S(180), S(26));

            int rowY = h - statusH - S(38);
            if (_projectBox != null)
                _projectBox.SetBounds(pad, rowY + S(3), S(210), S(24));
            if (_btnSaveSrc != null)
                _btnSaveSrc.SetBounds(pad + S(218), rowY, S(116), S(30));
            if (_btnBackup != null)
                _btnBackup.SetBounds(pad + S(342), rowY, S(76), S(30));

            int right = w - pad;
            List<OwButton> btns = new List<OwButton>();
            foreach (Control c in Controls)
            {
                OwButton b = c as OwButton;
                // 保存到源码固定在左侧工具行，不参与右对齐排布
                if (b != null && b != _btnClose && b != _btnSaveSrc && b != _btnBackup) btns.Add(b);
            }
            if (_btnClose != null) btns.Add(_btnClose);
            for (int i = btns.Count - 1; i >= 0; i--)
            {
                right -= btns[i].Width;
                btns[i].SetBounds(right, rowY, btns[i].Width, S(30));
                right -= S(8);
            }

            _status.SetBounds(pad, h - statusH, w - pad * 2, statusH);
            _dragBar = new Rectangle(0, 0, w - (_btnX != null ? 3 * bw + 6 : 0), titleH);
        }

        // ---------------- 无边框窗口：圆角 / 阴影 / 缩放 / 最大化 ----------------

        private const int CS_DROPSHADOW = 0x00020000;
        private const int WM_NCHITTEST = 0x0084;
        private const int WM_NCLBUTTONDBLCLK = 0x00A3;
        private const int WM_NCLBUTTONDOWN = 0x00A1;
        private const int WM_ENTERSIZEMOVE = 0x0231;
        private int _msgCount;
        private DateTime _ncDownAt = DateTime.MinValue;
        private Point _ncDownPt;
        private const int HTCLIENT = 1, HTCAPTION = 2;
        private const int HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTTOPLEFT = 13,
                          HTTOPRIGHT = 14, HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= CS_DROPSHADOW;   // 系统阴影
                return cp;
            }
        }

        /// <summary>圆角：最大化时保持直角</summary>
        private void ApplyRound()
        {
            try
            {
                if (Environment.GetEnvironmentVariable("LAB_NORGN") == "1") { Region = null; return; }
                if (_maximized || WindowState == FormWindowState.Maximized) { Region = null; return; }
                int r = S(10);
                Rectangle b = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height);
                using (GraphicsPath p = new GraphicsPath())
                {
                    int d = r * 2;
                    if (d > b.Width) d = b.Width;
                    if (d > b.Height) d = b.Height;
                    p.AddArc(b.Left, b.Top, d, d, 180, 90);
                    p.AddArc(b.Right - d, b.Top, d, d, 270, 90);
                    p.AddArc(b.Right - d, b.Bottom - d, d, d, 0, 90);
                    p.AddArc(b.Left, b.Bottom - d, d, d, 90, 90);
                    p.CloseFigure();
                    Region old = Region;
                    Region = new Region(p);
                    if (old != null) old.Dispose();
                }
            }
            catch { }
        }

        /// <summary>最大化 / 还原：手动改 Bounds，避免无边框窗体最大化后覆盖任务栏</summary>
        private void ToggleMaximize()
        {
            if (_maximized)
            {
                _maximized = false;
                if (_restoreBounds.Width > S(200) && _restoreBounds.Height > S(150))
                    Bounds = _restoreBounds;
                if (_btnMax != null) _btnMax.IsRestore = false;
            }
            else
            {
                _restoreBounds = Bounds;
                _maximized = true;
                Bounds = Screen.FromControl(this).WorkingArea;
                if (_btnMax != null) _btnMax.IsRestore = true;
            }
            ApplyRound();
            LayoutAll();
            Invalidate(true);
            if (_btnMax != null) _btnMax.Invalidate();
        }

        /// <summary>
        /// 边缘缩放过滤器：底部/右侧有全宽子控件（状态栏、列表）挡着，
        /// 鼠标落在子控件上时 Form 收不到 WM_NCHITTEST，缩放会失效。
        /// 做法：在子控件上按下鼠标时，若位置在窗体最外一圈，主动转入系统缩放循环。
        /// </summary>
        private sealed class EdgeFilter : IMessageFilter
        {
            [DllImport("user32.dll")] private static extern bool ReleaseCapture();
            [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

            private readonly LabForm _f;
            public EdgeFilter(LabForm f) { _f = f; }

            private int EdgeHT(Point sp)
            {
                if (_f._maximized) return 0;
                Rectangle b = _f.Bounds;
                if (!b.Contains(sp)) return 0;
                int g = _f.S(6);
                bool left = sp.X <= b.Left + g;
                bool right = sp.X >= b.Right - g - 1;
                bool top = sp.Y <= b.Top + g;
                bool bottom = sp.Y >= b.Bottom - g - 1;
                if (!(left || right || top || bottom)) return 0;
                if (top && left) return HTTOPLEFT;
                if (top && right) return HTTOPRIGHT;
                if (bottom && left) return HTBOTTOMLEFT;
                if (bottom && right) return HTBOTTOMRIGHT;
                if (left) return HTLEFT;
                if (right) return HTRIGHT;
                if (top) return HTTOP;
                return HTBOTTOM;
            }

            public bool PreFilterMessage(ref Message m)
            {
                // 只在"鼠标左键按下"时判断：此时还没交给子控件处理，可以改走缩放
                if (m.Msg != 0x0201) return false;
                int ht = EdgeHT(Cursor.Position);
                if (ht == 0) return false;
                ReleaseCapture();
                SendMessage(_f.Handle, 0x00A1, (IntPtr)ht, IntPtr.Zero);   // WM_NCLBUTTONDOWN
                return true;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && (int)m.WParam == HOTKEY_PICK)
            {
                FinishPick(true);
                return;
            }
            if (m.Msg == WM_NCHITTEST)
            {
                Point sp = new Point((short)((long)m.LParam & 0xFFFF), (short)(((long)m.LParam >> 16) & 0xFFFF));
                Point p = PointToClient(sp);
                int g = S(EdgeGrip);
                bool left = p.X <= g, right2 = p.X >= ClientSize.Width - g;
                bool top = p.Y <= g, bottom = p.Y >= ClientSize.Height - g;

                if (!_maximized)
                {
                    if (top && left) { m.Result = (IntPtr)HTTOPLEFT; return; }
                    if (top && right2) { m.Result = (IntPtr)HTTOPRIGHT; return; }
                    if (bottom && left) { m.Result = (IntPtr)HTBOTTOMLEFT; return; }
                    if (bottom && right2) { m.Result = (IntPtr)HTBOTTOMRIGHT; return; }
                    if (left) { m.Result = (IntPtr)HTLEFT; return; }
                    if (right2) { m.Result = (IntPtr)HTRIGHT; return; }
                    if (top) { m.Result = (IntPtr)HTTOP; return; }
                    if (bottom) { m.Result = (IntPtr)HTBOTTOM; return; }
                }
                if (_dragBar.Contains(p))
                {
                    m.Result = (IntPtr)HTCAPTION; return;
                }
                m.Result = (IntPtr)HTCLIENT;
                return;
            }
            // 拖动开始就清掉双击计数，避免"拖完立刻点"被误判
            if (m.Msg == WM_ENTERSIZEMOVE)
            {
                _ncDownAt = DateTime.MinValue;
                base.WndProc(ref m);
                return;
            }

            // 系统在 HTCAPTION 上不会发 WM_NCLBUTTONDBLCLK（无 WS_CAPTION 样式），
            // 所以自己数：两次按下间隔 < 420ms 且位置几乎不动 → 视为双击
            if (m.Msg == WM_NCLBUTTONDOWN)
            {
                Point sp2 = new Point((short)((long)m.LParam & 0xFFFF), (short)(((long)m.LParam >> 16) & 0xFFFF));
                Point cp2 = PointToClient(sp2);
                if (_dragBar.Contains(cp2))
                {
                    DateTime now = DateTime.Now;
                    if (_ncDownAt != DateTime.MinValue
                        && (now - _ncDownAt).TotalMilliseconds < 420
                        && Math.Abs(cp2.X - _ncDownPt.X) < 6 && Math.Abs(cp2.Y - _ncDownPt.Y) < 6)
                    {
                        _ncDownAt = DateTime.MinValue;
                        ToggleMaximize();
                        m.Result = IntPtr.Zero;
                        return;
                    }
                    _ncDownAt = now;
                    _ncDownPt = cp2;
                }
            }

            if (m.Msg == WM_NCLBUTTONDBLCLK)
            {
                Point sp = new Point((short)((long)m.LParam & 0xFFFF), (short)(((long)m.LParam >> 16) & 0xFFFF));
                if (_dragBar.Contains(PointToClient(sp)))
                {
                    ToggleMaximize();
                    m.Result = IntPtr.Zero;
                    return;
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_list != null) { LayoutAll(); ApplyRound(); }
        }

        private void SelectRow(RowControl row)
        {
            if (row == null) return;
            _sel = row;
            foreach (RowControl r in _rows) r.Selected = (r == row);
            _list.Invalidate(true);
        }

        private void OnVarChanged(RowControl row)
        {
            if (row.Def.IsColor) _state.PushRecent((int)row.Def.Value);
            _preview.Invalidate();
            _recent.Invalidate();
            if (_sel != row) SelectRow(row);
        }

        private void ApplyRecent(int argb)
        {
            if (_sel == null || !_sel.Def.IsColor)
            {
                _status.Text = "先在左侧选择一个「颜色」项，再点最近颜色。";
                return;
            }
            _sel.Def.Value = argb;
            _sel.Invalidate();
            _state.PushRecent(argb);
            _recent.Invalidate();
            _preview.Invalidate();
            _status.Text = "已应用最近颜色 " + _sel.Def.Hex.ToUpperInvariant() + " → " + _sel.Def.Name;
        }

        private static void Lg(string m)
        {
            try
            {
                File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "lab.log"),
                    DateTime.Now.ToString("HH:mm:ss.fff ") + m + NL, Encoding.UTF8);
            }
            catch { }
        }

        // ---------------- 吸管：全局热键 F2 取色 ----------------
        // 不用全屏遮罩（layered 窗口在部分合成环境下不可见），改成：
        // 点吸管 → 进入待命 → 状态栏每 100ms 显示鼠标处的颜色 → 按 F2 确认，Esc 取消。

        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point p);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);

        private const int WM_HOTKEY = 0x0312;
        private const int HOTKEY_PICK = 0x4C41;
        private bool _picking;
        private bool _hotkeyOk;
        private RowControl _pickRow;
        private Timer _pickTimer;

        private static Color SampleScreen(int x, int y)
        {
            IntPtr dc = GetDC(IntPtr.Zero);
            try
            {
                uint c = GetPixel(dc, x, y);
                return Color.FromArgb(255, (int)(c & 0xFF), (int)((c >> 8) & 0xFF), (int)((c >> 16) & 0xFF));
            }
            finally { ReleaseDC(IntPtr.Zero, dc); }
        }

        private void StartPick(RowControl row)
        {
            SelectRow(row);
            _pickRow = row;
            _picking = true;

            if (!_hotkeyOk)
            {
                _hotkeyOk = RegisterHotKey(Handle, HOTKEY_PICK, 0, 0x71);   // F2
            }
            if (_pickTimer == null)
            {
                _pickTimer = new Timer();
                _pickTimer.Interval = 100;
                _pickTimer.Tick += delegate
                {
                    if (!_picking || _pickRow == null) { _pickTimer.Stop(); return; }
                    Point mp;
                    if (!GetCursorPos(out mp)) return;
                    Color c = SampleScreen(mp.X, mp.Y);
                    _status.Text = "取色待命：鼠标处 " + ToHex(c) + "  RGB(" + c.R + "," + c.G + "," + c.B
                        + ")  坐标 " + mp.X + "," + mp.Y
                        + (_hotkeyOk ? "   —— 按 F2 确认，Esc 取消" : "   —— 按 F2（需切回本窗口）确认，Esc 取消");
                };
            }
            _pickTimer.Start();
            Lg("pick start row=" + row.Def.Name + " hotkeyOk=" + _hotkeyOk);
            _status.Text = "取色待命：把鼠标移到目标颜色上" + (_hotkeyOk ? "，按 F2 确认" : "，切回本窗口按 F2 确认");
            Lg("picking start hotkeyOk=" + _hotkeyOk);
        }

        private static string ToHex(Color c)
        {
            return "#" + c.R.ToString("x2") + c.G.ToString("x2") + c.B.ToString("x2");
        }

        private void FinishPick(bool apply)
        {
            if (!_picking) return;
            _picking = false;
            if (_pickTimer != null) _pickTimer.Stop();
            if (_hotkeyOk) { try { UnregisterHotKey(Handle, HOTKEY_PICK); } catch { } _hotkeyOk = false; }

            if (apply && _pickRow != null)
            {
                Point mp;
                if (GetCursorPos(out mp))
                {
                    Color c = SampleScreen(mp.X, mp.Y);
                    _pickRow.Def.Value = c.ToArgb();
                    _pickRow.Invalidate();
                    _state.PushRecent(c.ToArgb());
                    _recent.Invalidate();
                    _preview.Invalidate();
                    _status.Text = "吸管取色 " + ToHex(c).ToUpperInvariant() + " → " + _pickRow.Def.Name;
                    Lg("picked " + ToHex(c) + " -> " + _pickRow.Def.Name);
                    Lg("picked " + ToHex(c));
                    return;
                }
            }
            _status.Text = "吸管已取消。";
        }

        private void DoExport()
        {
            try
            {
                string css = _state.ExportCss();
                string path = CssPath;
                if (path.Length > 0 && Directory.Exists(Path.GetDirectoryName(path)))
                    File.WriteAllText(path, css, new UTF8Encoding(false));
                File.WriteAllText(ExportPath, css, new UTF8Encoding(false));
                Clipboard.SetText(css);
                _status.Text = "已导出：写入 " + (path.Length > 0 ? "bin\\theme.css" : "export-theme.css")
                    + " 并复制到剪贴板（可直接贴给助手）。";
            }
            catch (Exception ex)
            {
                _status.Text = "导出失败：" + ex.Message;
            }
        }

        private void DoCopy()
        {
            try
            {
                Clipboard.SetText(_state.ExportCss());
                _status.Text = "CSS 已复制到剪贴板。";
            }
            catch (Exception ex) { _status.Text = "复制失败：" + ex.Message; }
        }

        private void DoOpen()
        {
            try
            {
                string p = File.Exists(ExportPath) ? ExportPath : CssPath;
                if (p.Length > 0 && File.Exists(p)) Process.Start("notepad.exe", "\"" + p + "\"");
                else _status.Text = "还没有导出过文件。";
            }
            catch (Exception ex) { _status.Text = "打开失败：" + ex.Message; }
        }

        private void DoReset()
        {
            LabState fresh = new LabState();
            for (int i = 0; i < _rows.Count && i < fresh.Vars.Count; i++)
            {
                _rows[i].Def.Value = fresh.Vars[i].Value;
                _rows[i].Invalidate();
            }
            _preview.Invalidate();
            _status.Text = "已还原为内置默认值（未写文件）。点「保存」才会落盘。";
        }

        private void DoSave()
        {
            _state.Save();
            _status.Text = "已保存到工具目录 lab.txt。";
        }

        // ---------------- 自绘：窗口外框与标题栏 ----------------

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle frame = new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            using (SolidBrush b = new SolidBrush(Ow.BgDeep)) g.FillRectangle(b, frame);

            // 标题栏
            Rectangle title = new Rectangle(0, 0, ClientSize.Width, TitleH);
            using (SolidBrush b = new SolidBrush(Ow.Bg)) g.FillRectangle(b, title);

            using (SolidBrush b = new SolidBrush(Ow.Cyan)) g.FillRectangle(b, S(16), S(14), S(3), S(18));
            using (Font f = Ow.FontUI(12f, true))
                Ow.DrawTracked(g, "THEME LAB", f, Ow.Text, new Point(S(28), S(11)), 3.2f * _scale);
            using (Font f = Ow.FontUI(8.5f, false))
                TextRenderer.DrawText(g, "外观参数实验台 · 独立工具，不影响启动器", f,
                    new Rectangle(S(210), S(12), S(320), S(24)), Ow.TextDim,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

            // 最近颜色标题（画在色块左侧，位置避开列表）
            using (Font f = Ow.FontUI(8f, false))
            {
                TextRenderer.DrawText(g, "最近颜色", f,
                    new Rectangle(_recent.Left - S(44), _recent.Top, S(40), S(26)),
                    Ow.TextDim, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, "（点一下应用到当前选中项）", f,
                    new Rectangle(_recent.Right + S(6), _recent.Top, S(200), S(26)),
                    Color.FromArgb(0x4E, 0x63, 0x75), TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            }

            // 分割线
            using (Pen pen = new Pen(Ow.Line))
            {
                g.DrawLine(pen, 0, TitleH, ClientSize.Width, TitleH);
                g.DrawLine(pen, 0, ClientSize.Height - StatusH, ClientSize.Width, ClientSize.Height - StatusH);
                g.DrawLine(pen, _list.Right + S(8), TitleH + S(8), _list.Right + S(8), ClientSize.Height - StatusH - S(8));
            }
            using (Pen pen = new Pen(Ow.Cyan))
                g.DrawLine(pen, S(16), TitleH, S(120), TitleH);

            // 外框
            using (Pen pen = new Pen(Ow.Line)) g.DrawRectangle(pen, frame);
            // 右下角缩放提示（三条斜线）
            using (Pen pen = new Pen(Ow.Line))
            {
                int bx = ClientSize.Width - 4, by = ClientSize.Height - 4;
                for (int i = 0; i < 3; i++)
                    g.DrawLine(pen, bx - 4 - i * 4, by, bx, by - 4 - i * 4);
            }
        }

        // 拖动与缩放统一由 WM_NCHITTEST 交给系统处理：
        // HTCAPTION 保留 Aero Snap（拖到屏幕边缘半屏吸附）与双击最大化。

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                if (_picking) { FinishPick(false); return; }
                Close();
                return;
            }
            if (e.KeyCode == Keys.F2 && _picking) { FinishPick(true); return; }
            base.OnKeyDown(e);
        }
    }
}
