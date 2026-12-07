using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ThemeLab
{
    /// <summary>
    /// 工具自身的视觉规范（OW 风格：深蓝黑、青色描边、切角几何）。
    /// 注意：这里是"实验台的皮肤"，与被调的那套变量无关，互不影响。
    /// </summary>
    internal static class Ow
    {
        // 底色沿用现有深色系，不新增背景色
        public static readonly Color BgDeep = Color.FromArgb(0x0A, 0x12, 0x1B);
        public static readonly Color Bg = Color.FromArgb(0x0F, 0x1A, 0x24);
        public static readonly Color Panel = Color.FromArgb(0x14, 0x21, 0x2D);
        public static readonly Color Panel2 = Color.FromArgb(0x0C, 0x16, 0x20);

        // 灰阶（中性，不带色相偏移）
        public static readonly Color Line = Color.FromArgb(0x24, 0x34, 0x44);
        public static readonly Color LineSoft = Color.FromArgb(0x1A, 0x26, 0x33);
        public static readonly Color Text = Color.FromArgb(0xE6, 0xEE, 0xF6);
        public static readonly Color TextDim = Color.FromArgb(0x8A, 0x9C, 0xAD);
        public static readonly Color TextMute = Color.FromArgb(0x5E, 0x70, 0x80);

        // 唯一高饱和强调色（沿用现有主强调 Cyan）
        public static readonly Color Accent = Color.FromArgb(0x46, 0xD8, 0xF5);

        // 兼容旧引用：Cyan 系列全部指向同一个强调色
        public static readonly Color Cyan = Accent;
        public static readonly Color CyanDim = Color.FromArgb(0x2A, 0x8A, 0xA0);
        public static readonly Color Warn = Text;      // 不再使用第二个彩色

        public static Font FontUI(float size, bool bold)
        {
            return new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
        }

        public static Font FontMono(float size)
        {
            return new Font("Consolas", size, FontStyle.Regular, GraphicsUnit.Point);
        }

        /// <summary>技术感标题字体：等宽 + 大写（调用方负责 ToUpper）</summary>
        public static Font FontTech(float size)
        {
            return new Font("Consolas", size, FontStyle.Bold, GraphicsUnit.Point);
        }

        /// <summary>45° 切角矩形（左上 + 右下切），FUI 统一形状</summary>
        public static GraphicsPath Chamfer(Rectangle r, int cut)
        {
            GraphicsPath p = new GraphicsPath();
            if (cut < 1) cut = 1;
            if (cut * 2 > r.Width) cut = r.Width / 2;
            if (cut * 2 > r.Height) cut = r.Height / 2;
            p.AddPolygon(new Point[] {
                new Point(r.Left + cut, r.Top),
                new Point(r.Right, r.Top),
                new Point(r.Right, r.Bottom - cut),
                new Point(r.Right - cut, r.Bottom),
                new Point(r.Left, r.Bottom),
                new Point(r.Left, r.Top + cut)
            });
            p.CloseFigure();
            return p;
        }

        /// <summary>四角切的小方块（色块/按钮用）</summary>
        public static GraphicsPath Clip(Rectangle r, int cut)
        {
            GraphicsPath p = new GraphicsPath();
            if (cut < 1) cut = 1;
            p.AddPolygon(new Point[] {
                new Point(r.Left + cut, r.Top),
                new Point(r.Right - cut, r.Top),
                new Point(r.Right, r.Top + cut),
                new Point(r.Right, r.Bottom - cut),
                new Point(r.Right - cut, r.Bottom),
                new Point(r.Left + cut, r.Bottom),
                new Point(r.Left, r.Bottom - cut),
                new Point(r.Left, r.Top + cut)
            });
            p.CloseFigure();
            return p;
        }

        /// <summary>四角括号标记：L 形，长度 len</summary>
        public static void DrawBrackets(Graphics g, Rectangle r, int len, Color c)
        {
            using (Pen pen = new Pen(c, 1f))
            {
                g.DrawLines(pen, new Point[] {
                    new Point(r.Left, r.Top + len), new Point(r.Left, r.Top), new Point(r.Left + len, r.Top) });
                g.DrawLines(pen, new Point[] {
                    new Point(r.Right - len, r.Top), new Point(r.Right, r.Top), new Point(r.Right, r.Top + len) });
                g.DrawLines(pen, new Point[] {
                    new Point(r.Left, r.Bottom - len), new Point(r.Left, r.Bottom), new Point(r.Left + len, r.Bottom) });
                g.DrawLines(pen, new Point[] {
                    new Point(r.Right - len, r.Bottom), new Point(r.Right, r.Bottom), new Point(r.Right, r.Bottom - len) });
            }
        }

        /// <summary>发光：仅描边，半径 ≤8px、透明度 ≤30%</summary>
        public static void DrawGlow(Graphics g, GraphicsPath path, Color c, int radius)
        {
            for (int i = radius; i >= 1; i -= 2)
            {
                int alpha = (int)(30 * (1.0 - (double)i / (radius + 1)));
                if (alpha < 4) continue;
                using (Pen pen = new Pen(Color.FromArgb(alpha, c), i))
                    g.DrawPath(pen, path);
            }
        }

        /// <summary>大写 + 字距（+0.05em）</summary>
        public static void DrawTracked(Graphics g, string text, Font f, Color c, Point at, float tracking)
        {
            float x = at.X;
            for (int i = 0; i < text.Length; i++)
            {
                string ch = text.Substring(i, 1);
                SizeF sz = g.MeasureString(ch, f);
                using (SolidBrush b = new SolidBrush(c))
                    g.DrawString(ch, f, b, x, at.Y);
                x += sz.Width - 2 + tracking;
            }
        }
    }

    /// <summary>
    /// 一行可调项（FUI）：名称 + 切角色块/细线滑块 + 数值 + 吸管。
    /// 交互与之前完全一致，只换视觉：
    ///   行高 32、选中 1px 强调竖条（绘制展开 180ms）、悬停底色淡入 150ms、
    ///   45° 切角、1px 描边、数值等宽 12px。
    /// </summary>
    internal sealed class RowControl : Control
    {
        public VarDef Def;
        /// <summary>三态：0 已生效 / 1 内存改动 / 2 已保存待重启</summary>
        public int State;
        private bool _selected;
        /// <summary>选中态：赋值时启动绘制动画，否则竖条不会出现</summary>
        public bool Selected
        {
            get { return _selected; }
            set
            {
                if (_selected == value) return;
                _selected = value;
                EnsureAnim();
                Invalidate();
            }
        }
        public event Action<RowControl> PickRequested;
        public event Action<RowControl> Changed;

        private bool _drag;
        private bool _hotPick;
        private bool _hotColor;
        private bool _hot;

        // 动效状态（120-200ms，ease-out）
        private float _hoverT;
        private float _selT;
        private Timer _anim;

        private static readonly Color Amb = Color.FromArgb(0xFF, 0xB6, 0x4C);   // 状态色（不是装饰色）
        private readonly Font _fName = Ow.FontUI(9f, false);       // 12px
        private readonly Font _fValue = Ow.FontMono(9f);           // 12px 等宽

        public RowControl(VarDef d)
        {
            Def = d;
            Height = 32;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            BackColor = Ow.Bg;
        }

        private Rectangle SwatchRect { get { return new Rectangle(Width - 168, 7, 30, 18); } }
        private Rectangle HexRect { get { return new Rectangle(Width - 134, 7, 62, 18); } }
        private Rectangle PickRect { get { return new Rectangle(Width - 80, 4, 34, 24); } }
        private Rectangle SliderRect { get { return new Rectangle(Width - 194, 12, 132, 8); } }

        private void EnsureAnim()
        {
            if (_anim != null) { _anim.Start(); return; }
            _anim = new Timer();
            _anim.Interval = 16;
            _anim.Tick += delegate
            {
                bool busy = false;
                _hoverT = Step(_hoverT, _hot ? 1f : 0f, 0.10f, ref busy);
                _selT = Step(_selT, Selected ? 1f : 0f, 0.085f, ref busy);
                Invalidate();
                if (!busy) _anim.Stop();
            };
            _anim.Start();
        }

        private static float Step(float cur, float target, float k, ref bool busy)
        {
            if (Math.Abs(cur - target) < 0.02f) return target;
            busy = true;
            return cur + (target - cur) * k;   // ease-out
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color bg = Blend(Ow.Bg, Ow.Panel, _hoverT * 0.75f);
            if (Selected) bg = Blend(bg, Ow.Panel, 0.6f);
            using (SolidBrush b = new SolidBrush(bg)) g.FillRectangle(b, ClientRectangle);

            if (_selT > 0.02f)
            {
                int hh = (int)((Height - 8) * _selT);
                int top = (Height - hh) / 2;
                using (SolidBrush b = new SolidBrush(Ow.Accent))
                    g.FillRectangle(b, 0, top, 1, hh);
                using (Pen pen = new Pen(Color.FromArgb((int)(70 * _selT), Ow.Accent), 1f))
                    g.DrawLine(pen, 0, 0, Width, 0);
            }

            TextRenderer.DrawText(g, Def.Label, _fName, new Rectangle(12, 0, 130, Height),
                Def.ReadOnly ? Ow.TextMute : (Selected ? Ow.Text : Ow.TextDim),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix
                | TextFormatFlags.EndEllipsis);

            if (Def.IsColor)
            {
                Rectangle sw = SwatchRect;
                using (SolidBrush b = new SolidBrush(Def.AsColor))
                using (GraphicsPath p = Ow.Clip(sw, 3))
                    g.FillPath(b, p);
                using (Pen pen = new Pen(_hotColor ? Ow.Accent : Ow.Line, 1f))
                using (GraphicsPath p = Ow.Clip(sw, 3))
                    g.DrawPath(pen, p);

                TextRenderer.DrawText(g, Def.Hex.ToUpperInvariant(), _fValue, HexRect,
                    Selected ? Ow.Text : Ow.TextDim,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                Rectangle pr = PickRect;
                Color pc = _hotPick ? Ow.Accent : Ow.TextDim;
                Point p1 = new Point(pr.Left + 6, pr.Bottom - 5);
                Point p2 = new Point(pr.Right - 4, pr.Top + 5);
                using (Pen pen = new Pen(pc, 1.6f)) g.DrawLine(pen, p1, p2);
                using (Pen pen = new Pen(pc, 1f))
                {
                    g.DrawLine(pen, p1.X, p1.Y, p1.X - 2, p1.Y + 2);
                    g.DrawRectangle(pen, p2.X - 3, p2.Y - 1, 5, 5);
                }
            }
            else
            {
                Rectangle sr = SliderRect;
                using (Pen pen = new Pen(Ow.LineSoft, 1f))
                    g.DrawRectangle(pen, sr.Left, sr.Top + sr.Height / 2 - 1, sr.Width, 2);
                double t = (Def.Value - Def.Min) / Math.Max(0.0001, Def.Max - Def.Min);
                int w = (int)(sr.Width * t);
                using (Pen pen = new Pen(Selected || _hot ? Ow.Accent : Ow.CyanDim, 1f))
                    g.DrawLine(pen, sr.Left + 1, sr.Top + sr.Height / 2, sr.Left + 1 + w, sr.Top + sr.Height / 2);
                using (SolidBrush b = new SolidBrush(Selected || _hot ? Ow.Accent : Ow.TextDim))
                    g.FillRectangle(b, sr.Left + w - 1, sr.Top - 1, 2, sr.Height + 2);

                TextRenderer.DrawText(g, Def.ValueText, _fValue,
                    new Rectangle(Width - 66, 0, 56, Height),
                    Selected ? Ow.Text : Ow.TextDim,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }

            // 三态标记：最右侧 6px 圆点
            {
                int cx = Width - 10, cy = Height / 2;
                if (State == 1)                       // 内存改动：琥珀实心
                {
                    using (SolidBrush b = new SolidBrush(Amb)) g.FillEllipse(b, cx - 3, cy - 3, 6, 6);
                }
                else if (State == 2)                  // 待重启：琥珀空心
                {
                    using (Pen pen = new Pen(Amb, 1f)) g.DrawEllipse(pen, cx - 3, cy - 3, 6, 6);
                }
                else if (State == 0 && Def.SavedText.Length > 0)   // 已生效：青色小点
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(110, Ow.Accent)))
                        g.FillEllipse(b, cx - 2, cy - 2, 4, 4);
                }
            }

            if (_selT < 0.5f)
            {
                using (Pen pen = new Pen(Ow.LineSoft, 1f))
                    g.DrawLine(pen, 12, Height - 1, Width - 12, Height - 1);
            }
        }

        private static Color Blend(Color a, Color b, float t)
        {
            if (t <= 0) return a;
            if (t >= 1) return b;
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hot = true; EnsureAnim(); Invalidate(); base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hot = false; _hotPick = false; _hotColor = false;
            EnsureAnim(); Invalidate(); base.OnMouseLeave(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool hp = Def.IsColor && PickRect.Contains(e.Location);
            bool hc = Def.IsColor && (SwatchRect.Contains(e.Location) || HexRect.Contains(e.Location));
            if (hp != _hotPick || hc != _hotColor) { _hotPick = hp; _hotColor = hc; Invalidate(); }
            Cursor = (hp || hc) ? Cursors.Hand : (Def.IsColor ? Cursors.Default : Cursors.Hand);

            if (_drag && !Def.IsColor)
            {
                Rectangle sr = SliderRect;
                double t = (double)(e.X - sr.Left) / Math.Max(1, sr.Width);
                t = Math.Max(0, Math.Min(1, t));
                double v = Def.Min + t * (Def.Max - Def.Min);
                if (Def.Step >= 1) v = Math.Round(v / Def.Step) * Def.Step;
                Def.Value = v;
                Invalidate();
                if (Changed != null) Changed(this);
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (Def.ReadOnly) return;      // 派生/文本变量：不可在此编辑
            if (Def.IsColor)
            {
                if (PickRect.Contains(e.Location))
                {
                    if (PickRequested != null) PickRequested(this);
                    return;
                }
                if (SwatchRect.Contains(e.Location) || HexRect.Contains(e.Location))
                {
                    using (ColorDialog dlg = new ColorDialog())
                    {
                        dlg.FullOpen = true;
                        dlg.Color = Def.AsColor;
                        if (dlg.ShowDialog(FindForm()) == DialogResult.OK)
                        {
                            Def.Value = dlg.Color.ToArgb();
                            Invalidate();
                            if (Changed != null) Changed(this);
                        }
                    }
                    return;
                }
            }
            else
            {
                _drag = true;
                Capture = true;
                Rectangle sr = SliderRect;
                if (e.X < sr.Left) { Def.Value = Def.Min; Invalidate(); if (Changed != null) Changed(this); }
                else if (e.X > sr.Right) { Def.Value = Def.Max; Invalidate(); if (Changed != null) Changed(this); }
                else OnMouseMove(e);
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _drag = false;
            Capture = false;
            base.OnMouseUp(e);
        }
    }

    /// <summary>分组标题（非交互）：等宽大写 + 左侧刻度线</summary>
    internal sealed class GroupHeader : Control
    {
        public string Title = "";
        private readonly Font _f = Ow.FontTech(8.5f);

        public GroupHeader()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            BackColor = Ow.Bg;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush b = new SolidBrush(Ow.Bg)) g.FillRectangle(b, ClientRectangle);

            using (SolidBrush b = new SolidBrush(Ow.Accent)) g.FillRectangle(b, 0, Height / 2 - 3, 1, 6);
            Ow.DrawTracked(g, Title.ToUpperInvariant(), _f, Ow.TextMute,
                new Point(8, Height / 2 - 8), 0.7f);
        }
    }

    /// <summary>标注层目标：预览里一个可悬停的元素</summary>
    internal sealed class HlTarget
    {
        public string Key;        // 角色键，如 home.primary
        public string Name;       // 显示名
        public string VarName;    // CSS 变量
        public Rectangle Rect;
    }

    /// <summary>
    /// 元素 → 变量的显式映射表（唯一真源）。
    /// 绘制代码只传角色键 + 矩形，名称与变量一律查这张表，不靠推断。
    /// </summary>
    internal static class ElemMap
    {
        public static readonly System.Collections.Generic.Dictionary<string, string[]> Map =
            new System.Collections.Generic.Dictionary<string, string[]>();

        static ElemMap()
        {
            // 场景 1：启动器主页
            Add("frame", "预览外框", "--c-line-2");
            Add("home.topbar", "顶部栏", "--c-bg-1");
            Add("home.side", "侧栏", "--c-bg-0");
            Add("home.sideItem", "侧栏选中项", "--c-bg-hover");
            Add("home.card", "卡片", "--c-bg-2");
            Add("home.icon", "图标块", "--c-bg-3");
            Add("home.number", "数值", "--c-green");
            Add("home.primary", "主按钮", "--c-accent");
            Add("home.secondary", "次按钮", "--c-bg-2");
            Add("home.footer", "底部条", "--c-bg-0");

            // 场景 2：设置页
            Add("set.side", "侧栏", "--c-bg-0");
            Add("set.panel", "设置面板", "--c-bg-2");
            Add("set.section", "分区标题", "--c-text-1");
            Add("set.switchOff", "开关（关）", "--c-line-1");
            Add("set.switchOn", "开关（开）", "--c-accent");
            Add("set.dropdown", "下拉框", "--c-bg-3");
            Add("set.slider", "滑块轨道", "--c-line-2");
            Add("set.save", "保存按钮", "--c-accent");
            Add("set.cancel", "取消按钮", "--c-bg-2");

            // 场景 3：弹窗
            Add("dlg.mask", "遮罩", "--c-bg-0");
            Add("dlg.box", "对话框", "--c-bg-2");
            Add("dlg.titlebar", "弹窗标题栏", "--c-bg-1");
            Add("dlg.body", "正文区", "--c-bg-3");
            Add("dlg.ok", "重新加载按钮", "--c-accent");
            Add("dlg.cancel", "稍后按钮", "--c-bg-3");
        }

        private static void Add(string key, string name, string var)
        {
            Map[key] = new string[] { name, var };
        }

        public static string NameOf(string key)
        {
            string[] v;
            return Map.TryGetValue(key, out v) ? v[0] : key;
        }

        public static string VarOf(string key)
        {
            string[] v;
            return Map.TryGetValue(key, out v) ? v[1] : "--c-bg-1";
        }
    }

    /// <summary>
    /// 右侧预览（FUI）：45° 切角外框 + 四角括号 + 边缘发光 + 4% 网格 + 顶部刻度。
    /// 另带 FUI 悬停标注层：锁定框 + 锚点 + 45° 引线 + 标签（延迟 150ms，单个，边缘翻转）。
    /// 标注层只是绘制，不是独立控件 —— 天然不拦截点击。
    /// </summary>
    internal sealed class PreviewPanel : Control
    {
        public LabState State;
        public bool ShowGrid = true;

        /// <summary>标注层开关（由 lab.txt 的 hl= 控制）</summary>
        public bool HlOn = true;
        /// <summary>当前预览场景：1 主页 / 2 设置 / 3 弹窗</summary>
        public int Scene = 1;
        /// <summary>场景被切换（外层负责持久化）</summary>
        public event Action<int> SceneChanged;
        /// <summary>预览内选中的元素键（点击元素设置，点空白清空）</summary>
        private string _selectedKey = "";
        private readonly Rectangle[] _sceneRects = new Rectangle[3];
        /// <summary>引用次数来源（读 bin\theme.css；取不到返回 -1）</summary>
        public Func<string, int> RefCounter;
        /// <summary>点击标签 → 左侧定位</summary>
        public event Action<string> LocateRequested;
        /// <summary>开关被点击（让外层持久化）</summary>
        public event Action<bool> HlToggled;

        private float _glowT = 0.25f;
        private Timer _anim;

        // —— 标注层 ——
        private readonly System.Collections.Generic.List<HlTarget> _targets =
            new System.Collections.Generic.List<HlTarget>();
        private HlTarget _hover;
        private Point _lastPt;
        private Timer _hoverTimer;
        private Rectangle _labelRect;
        private Rectangle _hlRect;

        public PreviewPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ow.Bg;
        }

        private Color C(string name, Color fallback)
        {
            VarDef d = State == null ? null : State.Find(name);
            return d == null ? fallback : d.AsColor;
        }

        private int N(string name, int fallback)
        {
            VarDef d = State == null ? null : State.Find(name);
            return d == null ? fallback : (int)Math.Round(d.Value);
        }

        private string V(string name)
        {
            VarDef d = State == null ? null : State.Find(name);
            return d == null ? "—" : d.ValueText;
        }

        /// <summary>外框发光淡入（200ms）</summary>
        public void PulseGlow()
        {
            _glowT = 1f;
            if (_anim == null)
            {
                _anim = new Timer();
                _anim.Interval = 16;
                _anim.Tick += delegate
                {
                    _glowT -= 0.06f;
                    if (_glowT <= 0f) { _glowT = 0f; _anim.Stop(); }
                    Invalidate();
                };
            }
            _anim.Start();
        }

        /// <summary>登记一个可悬停元素：只传角色键 + 矩形，名称/变量查 ElemMap</summary>
        private void Reg(string key, Rectangle r)
        {
            HlTarget t = new HlTarget();
            t.Key = key;
            t.Name = ElemMap.NameOf(key);
            t.VarName = ElemMap.VarOf(key);
            t.Rect = r;
            _targets.Add(t);
        }

        // ---------------- 悬停判定 ----------------

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _lastPt = e.Location;
            Cursor = _hlRect.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
            if (!HlOn) return;

            // 移动过程中不触发：每次移动都重置 150ms 计时
            if (_hoverTimer == null)
            {
                _hoverTimer = new Timer();
                _hoverTimer.Interval = 150;
                _hoverTimer.Tick += delegate
                {
                    _hoverTimer.Stop();
                    // 鼠标停在标签上时保持当前标注，否则一移向标签它就消失了，根本点不到
                    if (_hover != null && _labelRect.Contains(_lastPt)) return;
                    HlTarget hit = HitTest(_lastPt);
                    if (hit == _hover) return;
                    _hover = hit;
                    Invalidate();
                };
            }
            _hoverTimer.Stop();
            _hoverTimer.Start();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hoverTimer != null) _hoverTimer.Stop();
            if (_hover != null) { _hover = null; Invalidate(); }
            Cursor = Cursors.Default;
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                // 1) 场景切换按钮
                for (int i = 0; i < 3; i++)
                {
                    if (_sceneRects[i].Width > 0 && _sceneRects[i].Contains(e.Location))
                    {
                        SelectScene(i + 1);
                        return;
                    }
                }
                // 2) 标注开关
                if (_hlRect.Contains(e.Location))
                {
                    HlOn = !HlOn;
                    _hover = null;
                    if (HlToggled != null) HlToggled(HlOn);
                    Invalidate();
                    return;
                }
                // 3) 点标签 → 定位变量（保持原有行为）
                if (HlOn && _hover != null && _labelRect.Contains(e.Location))
                {
                    if (LocateRequested != null) LocateRequested(_hover.VarName);
                    return;
                }
                // 4) 点元素 → 选中 + 定位左侧
                HlTarget hit = HitTest(e.Location);
                if (hit != null && hit.Key != "frame")
                {
                    _selectedKey = hit.Key;
                    if (LocateRequested != null) LocateRequested(hit.VarName);
                    Invalidate();
                    return;
                }
                // 5) 点空白 → 取消预览内选中
                if (_selectedKey.Length > 0)
                {
                    _selectedKey = "";
                    Invalidate();
                }
                return;
            }
            base.OnMouseDown(e);
        }

        /// <summary>切换场景：清空悬停与选中，重绘</summary>
        public void SelectScene(int scene)
        {
            if (scene < 1) scene = 1;
            if (scene > 3) scene = 3;
            Scene = scene;
            _selectedKey = "";
            _hover = null;
            _targets.Clear();
            if (SceneChanged != null) SceneChanged(scene);
            Invalidate();
        }

        private HlTarget HitTest(Point pt)
        {
            // 逆序：后画的在上层
            for (int i = _targets.Count - 1; i >= 0; i--)
                if (_targets[i].Rect.Contains(pt)) return _targets[i];
            return null;
        }

        // ---------------- 绘制 ----------------

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            _targets.Clear();

            using (SolidBrush b = new SolidBrush(Ow.Bg)) g.FillRectangle(b, ClientRectangle);

            // 顶部：场景切换按钮 + 刻度尺 + 标注开关
            DrawTopBar(g);

            Rectangle frame = new Rectangle(12, 20, Width - 24, Height - 32);

            using (GraphicsPath p = Ow.Chamfer(frame, 14))
            {
                using (SolidBrush b = new SolidBrush(C("--c-bg-1", Ow.Panel))) g.FillPath(b, p);
                if (_glowT > 0.02f)
                {
                    Color glow = Color.FromArgb((int)(255 * _glowT), Ow.Accent);
                    Ow.DrawGlow(g, p, glow, 8);
                }
                using (Pen pen = new Pen(C("--c-line-2", Ow.Line), 1f)) g.DrawPath(pen, p);
            }
            Reg("frame", frame);
            Ow.DrawBrackets(g, frame, 12, Color.FromArgb(150, Ow.Accent));

            if (ShowGrid)
            {
                int step = 24;
                using (Pen pen = new Pen(Color.FromArgb(12, Ow.Line), 1f))
                {
                    for (int x = frame.Left + step; x < frame.Right; x += step)
                        g.DrawLine(pen, x, frame.Top + 2, x, frame.Bottom - 2);
                    for (int y = frame.Top + step; y < frame.Bottom; y += step)
                        g.DrawLine(pen, frame.Left + 2, y, frame.Right - 2, y);
                }
            }

            Rectangle inner = new Rectangle(frame.Left + 10, frame.Top + 10,
                frame.Width - 20, frame.Height - 20);

            // 按场景绘制内容
            if (Scene == 2) DrawSettings(g, inner);
            else if (Scene == 3) DrawDialog(g, inner);
            else DrawHome(g, inner);

            // 选中框（在悬停标注之下）
            if (_selectedKey.Length > 0)
            {
                HlTarget sel = FindKey(_selectedKey);
                if (sel != null) DrawSelection(g, sel.Rect);
            }

            // 悬停标注（最上层）
            if (HlOn && _hover != null) DrawAnnotation(g, _hover);
        }

        private HlTarget FindKey(string key)
        {
            for (int i = 0; i < _targets.Count; i++)
                if (_targets[i].Key == key) return _targets[i];
            return null;
        }

        /// <summary>顶部：场景按钮 / 刻度尺 / HL 开关</summary>
        private void DrawTopBar(Graphics g)
        {
            string[] names = new string[] { "主页", "设置", "弹窗" };
            Font f = Ow.FontUI(8f, false);
            int bw = 46, bh = 16, gap = 4;
            int x = 12;
            for (int i = 0; i < 3; i++)
            {
                Rectangle r = new Rectangle(x, 1, bw, bh);
                _sceneRects[i] = r;
                bool on = (Scene == i + 1);
                using (GraphicsPath p = Ow.Chamfer(r, 4))
                using (SolidBrush b = new SolidBrush(on ? Ow.Panel : Ow.Bg)) g.FillPath(b, p);
                using (GraphicsPath p = Ow.Chamfer(r, 4))
                using (Pen pen = new Pen(on ? Ow.Accent : Ow.Line, 1f)) g.DrawPath(pen, p);
                TextRenderer.DrawText(g, names[i], f, r, on ? Ow.Text : Ow.TextMute,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                x += bw + gap;
            }

            // 刻度尺：缩短到按钮右侧，避免与开关冲突（装饰仍是 2 处）
            int rx = x + 10;
            int rw = Width - 12 - 62 - 8 - rx;
            if (rw > 40)
            {
                Rectangle ruler = new Rectangle(rx, 6, rw, 8);
                using (Pen pen = new Pen(Ow.LineSoft, 1f))
                {
                    int seg = 10;
                    for (int i = 0; i <= seg; i++)
                    {
                        int px = ruler.Left + ruler.Width * i / seg;
                        int h = (i % 5 == 0) ? 6 : 3;
                        g.DrawLine(pen, px, ruler.Bottom - h, px, ruler.Bottom);
                    }
                }
            }

            // HL 开关
            _hlRect = new Rectangle(Width - 12 - 62, 1, 62, 16);
            using (GraphicsPath p = Ow.Clip(_hlRect, 4))
            using (Pen pen = new Pen(HlOn ? Ow.Accent : Ow.Line, 1f)) g.DrawPath(pen, p);
            using (Font fSw = Ow.FontMono(7.5f))
                TextRenderer.DrawText(g, HlOn ? "HL  ON" : "HL  OFF", fSw, _hlRect,
                    HlOn ? Ow.Accent : Ow.TextMute,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        // ---------------- 场景 1：启动器主页 ----------------

        private void DrawHome(Graphics g, Rectangle inner)
        {
            Color bg0 = C("--c-bg-0", Ow.BgDeep);
            Color bg1 = C("--c-bg-1", Ow.Panel);
            Color bg2 = C("--c-bg-2", Ow.Panel);
            Color line1 = C("--c-line-1", Ow.Line);
            Color line2 = C("--c-line-2", Ow.Line);
            Color t1 = C("--c-text-1", Ow.Text);
            Color t3 = C("--c-text-3", Ow.TextDim);
            Color accent = C("--c-accent", Ow.Accent);
            Color accent2 = C("--c-accent-2", accent);
            Color green = C("--c-green", accent);
            Color info = C("--c-info", accent);
            Color hover = C("--c-bg-hover", Ow.Panel);

            int gap = N("--sp-gap", 10);
            int pad = N("--sp-pad", 14);
            int fsSm = N("--fs-sm", 12);
            int fsMd = N("--fs-md", 13);
            int fsLg = N("--fs-lg", 17);

            int topH = 36;
            Rectangle top = new Rectangle(inner.Left, inner.Top, inner.Width, topH);
            using (SolidBrush b = new SolidBrush(bg1)) g.FillRectangle(b, top);
            using (Pen pen = new Pen(line1, 1f)) g.DrawLine(pen, top.Left, top.Bottom, top.Right, top.Bottom);
            Reg("home.topbar", top);

            using (Font fTitle = Ow.FontTech(fsLg * 0.56f))
                Ow.DrawTracked(g, "NARUTO", fTitle, t1, new Point(top.Left + pad, top.Top + 9), 1.4f);
            using (Font fSm = Ow.FontUI(fsSm * 0.72f, false))
                TextRenderer.DrawText(g, "快捷键 / 设置", fSm,
                    new Rectangle(top.Left + 108, top.Top, 120, topH), t3,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            int sideW = 92;
            Rectangle side = new Rectangle(inner.Left, top.Bottom, sideW, inner.Bottom - top.Bottom);
            using (SolidBrush b = new SolidBrush(bg0)) g.FillRectangle(b, side);
            using (Pen pen = new Pen(line1, 1f)) g.DrawLine(pen, side.Right, side.Top, side.Right, side.Bottom);
            Reg("home.side", side);

            using (Font fSm = Ow.FontUI(fsSm * 0.72f, false))
            {
                int y = side.Top + gap;
                string[] items = new string[] { "全部账号", "公测634区", "体力药水", "外观设置" };
                for (int i = 0; i < items.Length; i++)
                {
                    Rectangle ir = new Rectangle(side.Left + 4, y, sideW - 8, 22);
                    if (i == 1)
                    {
                        using (SolidBrush b = new SolidBrush(hover)) g.FillRectangle(b, ir);
                        using (SolidBrush b = new SolidBrush(accent)) g.FillRectangle(b, ir.Left, ir.Top + 3, 1, ir.Height - 6);
                        Reg("home.sideItem", ir);
                    }
                    Rectangle tr = new Rectangle(ir.Left + 7, ir.Top, ir.Width - 9, ir.Height);
                    TextRenderer.DrawText(g, items[i], fSm, tr, i == 1 ? accent2 : t3,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    y += 24;
                }
            }

            int cx = side.Right + gap;
            int cw = inner.Right - cx - gap;
            Rectangle card = new Rectangle(cx, top.Bottom + gap, cw, 58);
            using (GraphicsPath p = Ow.Chamfer(card, 8))
            using (SolidBrush b = new SolidBrush(bg2)) g.FillPath(b, p);
            using (GraphicsPath p = Ow.Chamfer(card, 8))
            using (Pen pen = new Pen(line1, 1f)) g.DrawPath(pen, p);
            Reg("home.card", card);

            Rectangle icon = new Rectangle(card.Left + 10, card.Top + 11, 36, 36);
            using (GraphicsPath p = Ow.Clip(icon, 4))
            using (SolidBrush b = new SolidBrush(bg0)) g.FillPath(b, p);
            using (GraphicsPath p = Ow.Clip(icon, 4))
            using (Pen pen = new Pen(line2, 1f)) g.DrawPath(pen, p);
            Reg("home.icon", icon);
            using (SolidBrush b = new SolidBrush(info))
                g.FillEllipse(b, icon.Left + 11, icon.Top + 10, 13, 15);

            using (Font fSm = Ow.FontUI(fsSm * 0.72f, false))
                TextRenderer.DrawText(g, "体力药水总量", fSm,
                    new Rectangle(icon.Right + 10, card.Top + 6, cw - 90, 15), t3,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            Rectangle numRect = new Rectangle(icon.Right + 10, card.Top + 21, cw - 90, 24);
            using (Font fNum = Ow.FontMono(fsMd * 0.86f))
                TextRenderer.DrawText(g, "9080", fNum, numRect, green,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            Reg("home.number", numRect);

            int by = card.Bottom + gap;
            using (Font fSm = Ow.FontUI(fsSm * 0.72f, false))
            {
                Rectangle b1 = new Rectangle(cx, by, 84, 24);
                using (GraphicsPath p = Ow.Chamfer(b1, 5))
                using (SolidBrush b = new SolidBrush(accent)) g.FillPath(b, p);
                TextRenderer.DrawText(g, "启动游戏", fSm, b1, bg1,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                Reg("home.primary", b1);

                Rectangle b2 = new Rectangle(b1.Right + gap, by, 84, 24);
                using (GraphicsPath p = Ow.Chamfer(b2, 5))
                using (SolidBrush b = new SolidBrush(bg2)) g.FillPath(b, p);
                using (GraphicsPath p = Ow.Chamfer(b2, 5))
                using (Pen pen = new Pen(line2, 1f)) g.DrawPath(pen, p);
                TextRenderer.DrawText(g, "账号管理", fSm, b2, t1,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                Reg("home.secondary", b2);
            }

            Rectangle bottom = new Rectangle(inner.Left, inner.Bottom - 24, inner.Width, 24);
            using (SolidBrush b = new SolidBrush(bg0)) g.FillRectangle(b, bottom);
            using (Pen pen = new Pen(line1, 1f)) g.DrawLine(pen, bottom.Left, bottom.Top, bottom.Right, bottom.Top);
            Reg("home.footer", bottom);
            using (Font fSm = Ow.FontMono(fsSm * 0.72f))
                TextRenderer.DrawText(g, "1.0x  2.0x  5.0x      AUX  ●      LOG", fSm,
                    new Rectangle(bottom.Left + 10, bottom.Top, bottom.Width - 20, bottom.Height), t3,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        // ---------------- 场景 2：设置页 ----------------

        private void DrawSettings(Graphics g, Rectangle inner)
        {
            Color bg0 = C("--c-bg-0", Ow.BgDeep);
            Color bg2 = C("--c-bg-2", Ow.Panel);
            Color bg3 = C("--c-bg-3", Ow.Panel2);
            Color line1 = C("--c-line-1", Ow.Line);
            Color line2 = C("--c-line-2", Ow.Line);
            Color t1 = C("--c-text-1", Ow.Text);
            Color t3 = C("--c-text-3", Ow.TextDim);
            Color accent = C("--c-accent", Ow.Accent);

            int gap = N("--sp-gap", 10);
            int pad = N("--sp-pad", 14);
            int fsSm = N("--fs-sm", 12);

            int sideW = 92;
            Rectangle side = new Rectangle(inner.Left, inner.Top, sideW, inner.Height);
            using (SolidBrush b = new SolidBrush(bg0)) g.FillRectangle(b, side);
            using (Pen pen = new Pen(line1, 1f)) g.DrawLine(pen, side.Right, side.Top, side.Right, side.Bottom);
            Reg("set.side", side);

            using (Font fSm = Ow.FontUI(fsSm * 0.72f, false))
            {
                int y = side.Top + gap;
                string[] items = new string[] { "全部账号", "公测634区", "体力药水", "外观设置" };
                for (int i = 0; i < items.Length; i++)
                {
                    Rectangle ir = new Rectangle(side.Left + 4, y, sideW - 8, 22);
                    if (i == 3)
                    {
                        using (SolidBrush b = new SolidBrush(C("--c-bg-hover", Ow.Panel))) g.FillRectangle(b, ir);
                        using (SolidBrush b = new SolidBrush(accent)) g.FillRectangle(b, ir.Left, ir.Top + 3, 1, ir.Height - 6);
                    }
                    Rectangle tr = new Rectangle(ir.Left + 7, ir.Top, ir.Width - 9, ir.Height);
                    TextRenderer.DrawText(g, items[i], fSm, tr, i == 3 ? Ow.Text : t3,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    y += 24;
                }
            }

            int cx = side.Right + gap;
            int cw = inner.Right - cx - gap;
            Rectangle panel = new Rectangle(cx, inner.Top, cw, inner.Height);

            // 分区标题
            Rectangle sec = new Rectangle(panel.Left, panel.Top + 6, panel.Width, 20);
            using (Font fSec = Ow.FontTech(fsSm * 0.78f))
                Ow.DrawTracked(g, "SETTINGS", fSec, t1, new Point(sec.Left + pad, sec.Top + 2), 1f);
            Reg("set.section", sec);

            int rowY = sec.Bottom + 12;
            int rowH = 26;

            // 开关关
            Rectangle swOff = new Rectangle(panel.Left + pad, rowY, 34, 16);
            using (GraphicsPath p = Ow.Clip(swOff, 4))
            using (Pen pen = new Pen(line2, 1f)) g.DrawPath(pen, p);
            using (SolidBrush b = new SolidBrush(line1)) g.FillEllipse(b, swOff.Left + 2, swOff.Top + 2, 12, 12);
            Reg("set.switchOff", swOff);

            // 开关开
            Rectangle swOn = new Rectangle(panel.Left + pad, rowY + rowH, 34, 16);
            using (GraphicsPath p = Ow.Clip(swOn, 4))
            using (SolidBrush b = new SolidBrush(accent)) g.FillPath(b, p);
            using (SolidBrush b = new SolidBrush(bg0)) g.FillEllipse(b, swOn.Right - 14, swOn.Top + 2, 12, 12);
            Reg("set.switchOn", swOn);

            using (Font fSm = Ow.FontUI(fsSm * 0.72f, false))
            {
                TextRenderer.DrawText(g, "自动登录", fSm,
                    new Rectangle(swOff.Right + 10, swOff.Top - 3, 120, 22), t3,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, "记住密码", fSm,
                    new Rectangle(swOn.Right + 10, swOn.Top - 3, 120, 22), t3,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }

            // 下拉框
            Rectangle dd = new Rectangle(panel.Left + pad, rowY + rowH * 2 + 6, 190, 24);
            using (GraphicsPath p = Ow.Chamfer(dd, 5))
            using (SolidBrush b = new SolidBrush(bg3)) g.FillPath(b, p);
            using (GraphicsPath p = Ow.Chamfer(dd, 5))
            using (Pen pen = new Pen(line2, 1f)) g.DrawPath(pen, p);
            Reg("set.dropdown", dd);
            using (Font fSm = Ow.FontUI(fsSm * 0.72f, false))
            {
                TextRenderer.DrawText(g, "渲染质量：高", fSm, dd, t3,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                string arrow = "▾";
                TextRenderer.DrawText(g, arrow, fSm,
                    new Rectangle(dd.Right - 18, dd.Top, 14, dd.Height), t3,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }

            // 滑块轨道
            Rectangle sl = new Rectangle(panel.Left + pad, dd.Bottom + 16, 190, 8);
            using (Pen pen = new Pen(line2, 1f)) g.DrawRectangle(pen, sl.Left, sl.Top + 2, sl.Width, 3);
            using (SolidBrush b = new SolidBrush(accent)) g.FillRectangle(b, sl.Left + 90, sl.Top, 2, sl.Height + 2);
            Reg("set.slider", new Rectangle(sl.Left, sl.Top - 3, sl.Width, sl.Height + 6));

            // 底部按钮
            Rectangle save = new Rectangle(panel.Left + pad, inner.Bottom - 34, 84, 24);
            using (GraphicsPath p = Ow.Chamfer(save, 5))
            using (SolidBrush b = new SolidBrush(accent)) g.FillPath(b, p);
            Reg("set.save", save);
            using (Font fSm = Ow.FontUI(fsSm * 0.72f, false))
                TextRenderer.DrawText(g, "保存", fSm, save, bg0,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            Rectangle cancel = new Rectangle(save.Right + 10, save.Top, 84, 24);
            using (GraphicsPath p = Ow.Chamfer(cancel, 5))
            using (SolidBrush b = new SolidBrush(bg2)) g.FillPath(b, p);
            using (GraphicsPath p = Ow.Chamfer(cancel, 5))
            using (Pen pen = new Pen(line2, 1f)) g.DrawPath(pen, p);
            Reg("set.cancel", cancel);
            using (Font fSm = Ow.FontUI(fsSm * 0.72f, false))
                TextRenderer.DrawText(g, "取消", fSm, cancel, t1,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        // ---------------- 场景 3：弹窗 ----------------

        private void DrawDialog(Graphics g, Rectangle inner)
        {
            Color bg0 = C("--c-bg-0", Ow.BgDeep);
            Color bg1 = C("--c-bg-1", Ow.Panel);
            Color bg2 = C("--c-bg-2", Ow.Panel);
            Color bg3 = C("--c-bg-3", Ow.Panel2);
            Color line1 = C("--c-line-1", Ow.Line);
            Color line2 = C("--c-line-2", Ow.Line);
            Color t1 = C("--c-text-1", Ow.Text);
            Color t3 = C("--c-text-3", Ow.TextDim);
            Color accent = C("--c-accent", Ow.Accent);

            int fsSm = N("--fs-sm", 12);
            int fsMd = N("--fs-md", 13);

            // 遮罩
            using (SolidBrush b = new SolidBrush(bg0)) g.FillRectangle(b, inner);
            Reg("dlg.mask", inner);

            // 对话框
            int dw = Math.Min(380, inner.Width - 60);
            int dh = Math.Min(190, inner.Height - 60);
            Rectangle box = new Rectangle(inner.Left + (inner.Width - dw) / 2,
                inner.Top + (inner.Height - dh) / 2, dw, dh);
            using (GraphicsPath p = Ow.Chamfer(box, 10))
            using (SolidBrush b = new SolidBrush(bg2)) g.FillPath(b, p);
            using (GraphicsPath p = Ow.Chamfer(box, 10))
            using (Pen pen = new Pen(line2, 1f)) g.DrawPath(pen, p);
            Reg("dlg.box", box);

            Rectangle tb = new Rectangle(box.Left, box.Top, box.Width, 30);
            using (SolidBrush b = new SolidBrush(bg1)) g.FillRectangle(b, tb);
            using (Pen pen = new Pen(line1, 1f)) g.DrawLine(pen, tb.Left, tb.Bottom, tb.Right, tb.Bottom);
            Reg("dlg.titlebar", tb);
            using (Font fT = Ow.FontTech(fsMd * 0.72f))
                Ow.DrawTracked(g, "NOTICE", fT, t1, new Point(tb.Left + 14, tb.Top + 8), 1f);

            Rectangle body = new Rectangle(box.Left + 14, tb.Bottom + 12, box.Width - 28, 56);
            using (GraphicsPath p = Ow.Chamfer(body, 5))
            using (SolidBrush b = new SolidBrush(bg3)) g.FillPath(b, p);
            Reg("dlg.body", body);
            using (Font fSm = Ow.FontUI(fsSm * 0.72f, false))
                TextRenderer.DrawText(g, "游戏版本已更新，是否重新加载？", fSm,
                    new Rectangle(body.Left + 10, body.Top, body.Width - 20, body.Height), t3,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix
                    | TextFormatFlags.EndEllipsis);

            int by = box.Bottom - 40;
            Rectangle ok = new Rectangle(box.Right - 14 - 84, by, 84, 26);
            using (GraphicsPath p = Ow.Chamfer(ok, 5))
            using (SolidBrush b = new SolidBrush(accent)) g.FillPath(b, p);
            Reg("dlg.ok", ok);
            using (Font fSm = Ow.FontUI(fsSm * 0.72f, false))
                TextRenderer.DrawText(g, "重新加载", fSm, ok, bg0,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            Rectangle no = new Rectangle(ok.Left - 10 - 84, by, 84, 26);
            using (GraphicsPath p = Ow.Chamfer(no, 5))
            using (SolidBrush b = new SolidBrush(bg3)) g.FillPath(b, p);
            using (GraphicsPath p = Ow.Chamfer(no, 5))
            using (Pen pen = new Pen(line2, 1f)) g.DrawPath(pen, p);
            Reg("dlg.cancel", no);
            using (Font fSm = Ow.FontUI(8.5f, false))
                TextRenderer.DrawText(g, "稍后", fSm, no, t1,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        /// <summary>选中框：1px 实线 + 四角 2×2 方点（与悬停的长括号 + 引线区分）</summary>
        private void DrawSelection(Graphics g, Rectangle r)
        {
            Rectangle box = r;
            box.Inflate(3, 3);
            using (Pen pen = new Pen(Color.FromArgb(140, Ow.Accent), 1f)) g.DrawRectangle(pen, box);
            using (SolidBrush b = new SolidBrush(Ow.Accent))
            {
                g.FillRectangle(b, box.Left - 1, box.Top - 1, 3, 3);
                g.FillRectangle(b, box.Right - 1, box.Top - 1, 3, 3);
                g.FillRectangle(b, box.Left - 1, box.Bottom - 1, 3, 3);
                g.FillRectangle(b, box.Right - 1, box.Bottom - 1, 3, 3);
            }
        }

        // ---------------- 标注层绘制 ----------------

        private void DrawAnnotation(Graphics g, HlTarget t)
        {
            Rectangle r = t.Rect;
            r.Inflate(2, 2);

            // 1) 锁定框：四角括号 + 细描边
            Ow.DrawBrackets(g, r, 14, Ow.Accent);
            using (Pen pen = new Pen(Color.FromArgb(140, Ow.Accent), 1f)) g.DrawRectangle(pen, r);

            // 2) 锚点：右边中点外 1px
            Point anchor = new Point(r.Right + 1, r.Top + r.Height / 2);
            using (SolidBrush b = new SolidBrush(Ow.Accent))
                g.FillEllipse(b, anchor.X - 1, anchor.Y - 1, 3, 3);

            // 3) 标签尺寸
            string refTxt = "引用 —";
            int rc = RefCounter == null ? -1 : RefCounter(t.VarName);
            if (rc >= 0) refTxt = "引用 " + rc + " 次";

            string[] lines = new string[] { t.Name, t.VarName, V(t.VarName), refTxt };
            Font fName = Ow.FontUI(9f, true);
            Font fMono = Ow.FontMono(9f);
            int lh = 17;
            int labelW = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                Font f = i == 0 ? fName : fMono;
                Size sz = TextRenderer.MeasureText(g, lines[i], f, new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPrefix);
                if (sz.Width > labelW) labelW = sz.Width;
            }
            labelW += 18;
            if (labelW < 118) labelW = 118;
            int labelH = lh * lines.Length + 12;

            // 4) 默认放右侧；越界翻到左侧
            bool flip = false;
            int lx = anchor.X + 24;
            int ly = anchor.Y - labelH / 2;
            if (lx + labelW > Width - 8) { flip = true; lx = anchor.X - 24 - labelW; }
            if (lx < 8) lx = 8;
            if (ly + labelH > Height - 8) ly = Height - 8 - labelH;
            if (ly < 8) ly = 8;
            Rectangle label = new Rectangle(lx, ly, labelW, labelH);
            _labelRect = label;

            // 5) 引线：先 45° 斜，再水平（翻转时方向镜像）
            int sx = anchor.X, sy = anchor.Y;
            int bx = flip ? label.Right : label.Left;
            int dy = 12;
            int ex = flip ? bx + dy : bx - dy;
            Point p1 = new Point(flip ? sx - dy : sx + dy, sy + dy);
            Point p2 = new Point(ex, sy + dy);

            Color lead = Color.FromArgb(210, Ow.Accent);
            using (Pen glow = new Pen(Color.FromArgb(26, Ow.Accent), 4f))
                g.DrawLine(glow, sx, sy, p2.X, p2.Y);
            using (Pen pen = new Pen(lead, 1f))
            {
                g.DrawLine(pen, sx, sy, p1.X, p1.Y);
                g.DrawLine(pen, p1.X, p1.Y, p2.X, p2.Y);
                g.DrawLine(pen, p2.X, p2.Y, flip ? bx : bx, sy + dy);
            }

            // 6) 标签面板
            using (GraphicsPath p = Ow.Chamfer(label, 6))
            using (SolidBrush b = new SolidBrush(C("--c-bg-3", Ow.Panel2))) g.FillPath(b, p);
            using (GraphicsPath p = Ow.Chamfer(label, 6))
            using (Pen pen = new Pen(Color.FromArgb(170, Ow.Accent), 1f)) g.DrawPath(pen, p);

            for (int i = 0; i < lines.Length; i++)
            {
                Font f = i == 0 ? fName : fMono;
                Color c = i == 0 ? Ow.Text : (i == 1 ? Ow.Accent : Ow.TextDim);
                TextRenderer.DrawText(g, lines[i], f,
                    new Rectangle(label.Left + 9, label.Top + 6 + i * lh, label.Width - 18, lh), c,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix
                    | TextFormatFlags.EndEllipsis);
            }

            fName.Dispose();
            fMono.Dispose();
        }
    }

    /// <summary>
    /// 全屏吸管：半透明遮罩 + 跟随光标的取色预览。
    /// 左键取样，右键或 Esc 取消。做法同 PS 吸管。
    /// </summary>
    internal sealed class PickOverlay : Form
    {
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);

        public int Picked = -1;
        private Point _pt;
        private readonly Timer _tm;

        public PickOverlay()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = SystemInformation.VirtualScreen;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.Black;
            Opacity = 0.35;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint, true);
            Cursor = Cursors.Cross;

            _tm = new Timer();
            _tm.Interval = 30;
            _tm.Tick += delegate { Point p = PointToClient(Cursor.Position); if (p != _pt) { _pt = p; Invalidate(); } };
            _tm.Start();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
            Focus();
        }

        protected override bool ShowWithoutActivation { get { return false; } }

        private static int Sample(int sx, int sy)
        {
            IntPtr dc = GetDC(IntPtr.Zero);
            try
            {
                uint c = GetPixel(dc, sx, sy);
                int r = (int)(c & 0xFF), gg = (int)((c >> 8) & 0xFF), b = (int)((c >> 16) & 0xFF);
                return (int)(0xFF000000u | (uint)(r << 16) | (uint)(gg << 8) | (uint)b);
            }
            finally { ReleaseDC(IntPtr.Zero, dc); }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            _pt = e.Location;
            Invalidate();
            base.OnMouseMove(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                Picked = Sample(Cursor.Position.X, Cursor.Position.Y);
                _tm.Stop();
                Close();
                return;
            }
            if (e.Button == MouseButtons.Right)
            {
                _tm.Stop();
                Close();
                return;
            }
            base.OnMouseDown(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { _tm.Stop(); Close(); return; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            int argb = Sample(Cursor.Position.X, Cursor.Position.Y);
            Color c = Color.FromArgb(argb);

            // 准星
            int x = _pt.X, y = _pt.Y;
            using (Pen pen = new Pen(Color.White, 1f))
            {
                g.DrawLine(pen, x - 12, y, x - 3, y);
                g.DrawLine(pen, x + 3, y, x + 12, y);
                g.DrawLine(pen, x, y - 12, x, y - 3);
                g.DrawLine(pen, x, y + 3, x, y + 12);
            }

            // 取色浮窗
            string hex = "#" + c.R.ToString("x2") + c.G.ToString("x2") + c.B.ToString("x2");
            Rectangle box = new Rectangle(x + 18, y + 18, 168, 56);
            if (box.Right > ClientSize.Width) box.X = x - box.Width - 18;
            if (box.Bottom > ClientSize.Height) box.Y = y - box.Height - 18;

            using (GraphicsPath p = Ow.Chamfer(box, 8))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(235, 12, 22, 32))) g.FillPath(b, p);
            using (GraphicsPath p = Ow.Chamfer(box, 8))
            using (Pen pen = new Pen(Ow.Cyan)) g.DrawPath(pen, p);

            Rectangle sw = new Rectangle(box.Left + 8, box.Top + 8, 40, 40);
            using (GraphicsPath p = Ow.Clip(sw, 4))
            using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
            using (GraphicsPath p = Ow.Clip(sw, 4))
            using (Pen pen = new Pen(Ow.Line)) g.DrawPath(pen, p);

            using (Font f = Ow.FontMono(11f))
                TextRenderer.DrawText(g, hex.ToUpperInvariant(), f,
                    new Rectangle(box.Left + 56, box.Top + 6, 106, 20), Ow.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            using (Font f = Ow.FontUI(8f, false))
            {
                TextRenderer.DrawText(g, "左键取色 · 右键取消", f,
                    new Rectangle(box.Left + 56, box.Top + 26, 110, 16), Ow.TextDim,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, "RGB " + c.R + "," + c.G + "," + c.B, f,
                    new Rectangle(box.Left + 56, box.Top + 40, 110, 14), Ow.TextDim,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            }
        }
    }

    /// <summary>
    /// 自绘标题栏按钮：—（最小化）/ ❐（最大化·还原）/ ✕（关闭）。
    /// 三种状态：常态、悬停、按下；关闭键悬停变红（沿用工程既有的危险色）。
    /// </summary>
    internal sealed class CaptionBtn : Control
    {
        public enum Kind { Minimize, Maximize, Close }

        public Kind Role;
        public bool IsRestore;      // 最大化状态下，Maximize 键画成「还原」

        private bool _hot;
        private bool _down;

        public CaptionBtn(Kind role)
        {
            Role = role;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            Cursor = Cursors.Hand;
            BackColor = Ow.Bg;
        }

        protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hot = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color back = Ow.Bg;
            Color icon = Ow.TextDim;
            if (_hot || _down)
            {
                if (Role == Kind.Close)
                {
                    back = _down ? Color.FromArgb(0xA8, 0x2E, 0x27) : Color.FromArgb(0xC9, 0x38, 0x2F);
                    icon = Color.FromArgb(0xFF, 0xFF, 0xFF);
                }
                else
                {
                    back = _down ? Ow.Panel2 : Ow.Panel;
                    icon = Ow.Text;
                }
            }
            using (SolidBrush b = new SolidBrush(back)) g.FillRectangle(b, ClientRectangle);

            // 按下时图标整体下沉 1px
            int dy = _down ? 1 : 0;
            int cx = Width / 2;
            int cy = Height / 2 + dy;
            using (Pen pen = new Pen(icon, 1.3f))
            {
                if (Role == Kind.Minimize)
                {
                    g.DrawLine(pen, cx - 5, cy, cx + 5, cy);
                }
                else if (Role == Kind.Maximize)
                {
                    if (IsRestore)
                    {
                        // 两个叠起来的方框（还原）
                        g.DrawRectangle(pen, cx - 5, cy - 4, 8, 8);
                        g.DrawLine(pen, cx - 2, cy - 6, cx + 5, cy - 6);
                        g.DrawLine(pen, cx + 5, cy - 6, cx + 5, cy + 1);
                        g.DrawLine(pen, cx + 5, cy + 1, cx + 3, cy + 1);
                    }
                    else g.DrawRectangle(pen, cx - 5, cy - 5, 10, 10);
                }
                else
                {
                    g.DrawLine(pen, cx - 4, cy - 4, cx + 4, cy + 4);
                    g.DrawLine(pen, cx + 4, cy - 4, cx - 4, cy + 4);
                }
            }
        }
    }
}
