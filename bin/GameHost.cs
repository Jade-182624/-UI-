using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace GameHost
{
    /// <summary>系统消息常量与命中测试</summary>
    internal static class Native
    {
        public const int WM_NCHITTEST = 0x0084;
        public const int WM_NCLBUTTONDOWN = 0x00A1;
        public const int WM_LBUTTONDOWN = 0x0201;

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out Point p);

        public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr lParam);

        public const int HTTRANSPARENT = -1;
        public const int HTCLIENT = 1;
        public const int HTCAPTION = 2;
        public const int HTLEFT = 10;
        public const int HTRIGHT = 11;
        public const int HTTOP = 12;
        public const int HTTOPLEFT = 13;
        public const int HTTOPRIGHT = 14;
        public const int HTBOTTOM = 15;
        public const int HTBOTTOMLEFT = 16;
        public const int HTBOTTOMRIGHT = 17;

        public const int Edge = 3;

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        /// <summary>lParam 里的屏幕坐标</summary>
        public const uint SWP_NOZORDER = 0x0004;
        public const uint SWP_NOACTIVATE = 0x0010;

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern IntPtr GetAncestor(IntPtr hWnd, int flags);

        [DllImport("user32.dll")]
        public static extern short GetKeyState(int vKey);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc fn, IntPtr hMod, uint threadId);

        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        public static Point ScreenPoint(IntPtr lParam)
        {
            long v = lParam.ToInt64();
            int x = (short)(v & 0xFFFF);
            int y = (short)((v >> 16) & 0xFFFF);
            return new Point(x, y);
        }

        /// <summary>判断屏幕坐标是否落在窗口边缘，返回 HT* 或 0</summary>
        public static int EdgeHit(Rectangle r, Point p, int m)
        {
            bool left = p.X < r.Left + m;
            bool right = p.X >= r.Right - m;
            bool top = p.Y < r.Top + m;
            bool bottom = p.Y >= r.Bottom - m;

            if (top && left) return HTTOPLEFT;
            if (top && right) return HTTOPRIGHT;
            if (bottom && left) return HTBOTTOMLEFT;
            if (bottom && right) return HTBOTTOMRIGHT;
            if (left) return HTLEFT;
            if (right) return HTRIGHT;
            if (top) return HTTOP;
            if (bottom) return HTBOTTOM;
            return 0;
        }
    }

    /// <summary>
    /// 一个游戏标签 = 一个容器 Panel + 一个 GameProc.exe 子进程。
    /// 子进程把自己的窗口 SetParent 进这个 Panel，所以标签内容其实在另一个进程里，
    /// 崩一个不会连累别的，各自的 2GB 地址空间也互不相干。
    /// </summary>
    internal sealed class GameTab
    {
        public Panel Host;
        public Label Overlay;
        public System.Diagnostics.Process Proc;
        public IntPtr Child = IntPtr.Zero;
        public int Token;

        public string Zone = "";
        public string Name = "";
        public string Uin = "";
        public Dictionary<string, string> Cookies = new Dictionary<string, string>();

        public bool Ready;
        public bool Closing;
    }

    /// <summary>窗口底部工具栏：目前只放变速（胶囊样式，档位 1.0 / 2.0 / 5.0 / 自定义）</summary>
    internal sealed class BottomBar : Control
    {
        public const int BarH = 34;

        // 与启动器统一的深色：底 #151B23、分隔线 #21262D、强调色 #FF8A3D
        private static readonly Color CBar = Color.FromArgb(0x15, 0x1B, 0x23);
        private static readonly Color CLine = Color.FromArgb(0x21, 0x26, 0x2D);
        private static readonly Color CChip = Color.FromArgb(0x1B, 0x23, 0x2D);
        private static readonly Color CChipHot = Color.FromArgb(0x23, 0x2C, 0x37);
        private static readonly Color CBorder = Color.FromArgb(0x2D, 0x33, 0x3B);
        private static readonly Color CText = Color.FromArgb(0x8B, 0x94, 0x9E);
        private static readonly Color CAccent = Color.FromArgb(0xFF, 0x8A, 0x3D);

        private static readonly double[] Presets = { 1.0, 2.0, 5.0 };

        private const int PillH = 22;
        private const int PillGap = 6;
        private const int LeftText = 12;
        private const int LabelW = 42;

        // 右侧侧栏开关：与变速胶囊同高，右边缘留 12px，和左侧文字留白对称
        private const int PanelBtn = 22;
        private const int RightPad = 12;

        private readonly Font _font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        private readonly Font _fontOn = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold, GraphicsUnit.Point);

        private double _cur = 1.0;
        private double _custom = 3.5;
        private int _hover = -1;
        private bool _hoverIcon;
        private bool _panelOn;

        public event Action<double> SpeedChanged;

        /// <summary>点击右下角侧栏图标</summary>
        public event Action PanelToggle;

        public BottomBar()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            BackColor = CBar;
            Height = BarH;
        }

        public double Speed
        {
            get { return _cur; }
            set
            {
                if (value < 0.1) value = 0.1;
                if (value > 20) value = 20;
                _cur = value;
                bool isPreset = false;
                for (int i = 0; i < Presets.Length; i++)
                    if (Math.Abs(Presets[i] - value) < 0.01) isPreset = true;
                if (!isPreset) _custom = value;
                Invalidate();
            }
        }

        // ---------- 布局 ----------

        private string PillText(int i)
        {
            if (i < Presets.Length) return Presets[i].ToString("0.0") + "x";
            bool customOn = true;
            for (int k = 0; k < Presets.Length; k++)
                if (Math.Abs(Presets[k] - _cur) < 0.01) customOn = false;
            return customOn ? ("自定义 " + _cur.ToString("0.0") + "x") : "自定义";
        }

        private Rectangle PillRect(int i)
        {
            int x = LeftText + LabelW;
            for (int k = 0; k < i; k++)
                x += PillWidth(k) + PillGap;
            return new Rectangle(x, (BarH - PillH) / 2, PillWidth(i), PillH);
        }

        private int PillWidth(int i)
        {
            // 固定宽度：布局稳定，也方便按坐标点（不用每次量文字宽度）
            if (i < Presets.Length) return 58;
            return 82;
        }

        private int PillCount { get { return Presets.Length + 1; } }

        /// <summary>侧栏开关的矩形（变速行最右侧）</summary>
        internal Rectangle PanelRect
        {
            get { return new Rectangle(Width - RightPad - PanelBtn, (BarH - PanelBtn) / 2, PanelBtn, PanelBtn); }
        }

        /// <summary>侧栏是否展开：展开时图标常亮，便于一眼看出状态</summary>
        public bool PanelOn
        {
            get { return _panelOn; }
            set { if (_panelOn != value) { _panelOn = value; Invalidate(); } }
        }

        private int PillAt(Point p)
        {
            for (int i = 0; i < PillCount; i++)
                if (PillRect(i).Contains(p)) return i;
            return -1;
        }

        private bool IsActive(int i)
        {
            double v = (i < Presets.Length) ? Presets[i] : _cur;
            for (int k = 0; k < Presets.Length; k++)
            {
                if (i < Presets.Length) return Math.Abs(Presets[i] - _cur) < 0.01;
            }
            // 自定义：不在任何预设档位时算激活
            for (int k = 0; k < Presets.Length; k++)
                if (Math.Abs(Presets[k] - _cur) < 0.01) return false;
            return true;
        }

        private static GraphicsPath Pill(Rectangle r)
        {
            var path = new GraphicsPath();
            int d = r.Height;
            path.AddArc(r.X, r.Y, d, d, 90, 180);
            path.AddArc(r.Right - d - 1, r.Y, d, d, 270, 180);
            path.CloseFigure();
            return path;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(CBar)) g.FillRectangle(b, ClientRectangle);
            using (var p = new Pen(CLine)) g.DrawLine(p, 0, 0, Width, 0);

            TextRenderer.DrawText(g, "变速", _font, new Rectangle(LeftText, 0, LabelW, BarH), CText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

            for (int i = 0; i < PillCount; i++)
            {
                Rectangle r = PillRect(i);
                bool on = IsActive(i);
                using (GraphicsPath path = Pill(r))
                {
                    using (var b = new SolidBrush(on ? CAccent : (i == _hover ? CChipHot : CChip)))
                        g.FillPath(b, path);
                    if (!on) using (var p = new Pen(CBorder)) g.DrawPath(p, path);
                }
                TextRenderer.DrawText(g, PillText(i), on ? _fontOn : _font, r,
                    on ? Color.FromArgb(0x15, 0x1B, 0x23) : CText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }

            DrawPanelButton(g);
        }

        /// <summary>
        /// 侧栏开关图标：一个矩形边框 + 右侧一条实心栏，语义就是「侧边栏」。
        /// 线宽 1px、圆角 3px，与喇叭那组图标同一套观感；悬停/展开时提亮并加底色。
        /// </summary>
        private void DrawPanelButton(Graphics g)
        {
            Rectangle r = PanelRect;
            bool hot = _hoverIcon || _panelOn;

            if (hot)
            {
                using (var path = Round(new Rectangle(r.Left + 2, r.Top + 2, r.Width - 4, r.Height - 4), 5))
                using (var b = new SolidBrush(_panelOn ? CChipHot : CChip))
                    g.FillPath(b, path);
            }

            Color c = _panelOn ? Color.FromArgb(0xD7, 0xDE, 0xE6) : (_hoverIcon ? Color.FromArgb(0xB8, 0xC0, 0xCA) : CText);
            Rectangle box = new Rectangle(r.Left + 4, r.Top + 5, r.Width - 8, r.Height - 10);
            using (var path = Round(box, 3))
            {
                using (var p = new Pen(c, 1f)) g.DrawPath(p, path);
                // 右侧实心栏：宽 4px，四周留 2px，避免贴边显得像缺口
                int barW = 4;
                Rectangle bar = new Rectangle(box.Right - 2 - barW, box.Top + 2, barW, box.Height - 5);
                using (var b = new SolidBrush(c)) g.FillRectangle(b, bar);
            }
        }

        private static GraphicsPath Round(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = PillAt(e.Location);
            bool icon = PanelRect.Contains(e.Location);
            if (h != _hover || icon != _hoverIcon)
            {
                _hover = h;
                _hoverIcon = icon;
                Cursor = (h >= 0 || icon) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hover != -1 || _hoverIcon) { _hover = -1; _hoverIcon = false; Cursor = Cursors.Default; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                if (PanelRect.Contains(e.Location))
                {
                    if (PanelToggle != null) PanelToggle();
                    return;
                }
                int i = PillAt(e.Location);
                if (i < 0) return;

                double v;
                if (i < Presets.Length)
                {
                    v = Presets[i];
                    if (Math.Abs(v - _cur) < 0.01) return;
                }
                else
                {
                    double? input = SpeedInput.Ask(FindForm(), _custom);
                    if (input == null) return;
                    v = input.Value;
                    _custom = v;
                    if (Math.Abs(v - _cur) < 0.01) { Invalidate(); return; }
                }

                _cur = v;
                Invalidate();
                if (SpeedChanged != null) SpeedChanged(_cur);
                return;
            }
            base.OnMouseDown(e);
        }
    }

    /// <summary>
    /// 音量浮层：参照系统音量面板 —— 喇叭 + 一道轨道 + 右侧数字。
    /// 十阶吸附，拖到 0 就是静音；点喇叭图标本身是静音 / 恢复。
    /// </summary>
    internal sealed class VolumeFlyout : Control
    {
        private const int PanelW = 208;
        private const int PanelH = 52;
        private const int TrackH = 4;
        private const int ThumbW = 6;
        private const int ThumbH = 14;

        private static readonly Color CBack = Color.FromArgb(0x16, 0x1B, 0x22);
        private static readonly Color CEdge = Color.FromArgb(0x2B, 0x33, 0x3D);
        private static readonly Color CTrack = Color.FromArgb(0x2D, 0x33, 0x3B);
        private static readonly Color CFill1 = Color.FromArgb(0xFF, 0x8A, 0x3D);
        private static readonly Color CFill2 = Color.FromArgb(0xFF, 0xB6, 0x4C);
        private static readonly Color CThumb = Color.FromArgb(0xFF, 0xC0, 0x6A);
        private static readonly Color CNum = Color.FromArgb(0xE6, 0xED, 0xF3);
        private static readonly Color CSpk = Color.FromArgb(0xC9, 0xD1, 0xD9);
        private static readonly Color CSpkOff = Color.FromArgb(0xD0, 0x5B, 0x50);

        private TabStrip _owner;
        private int _outTicks;
        private bool _drag;
        private bool _hoverSpk;
        private readonly Timer _watch;

        public VolumeFlyout()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            Size = new Size(PanelW, PanelH);
            Visible = false;

            // 鼠标离开面板和喇叭键之后自动收起，免得挡着游戏画面
            _watch = new Timer();
            _watch.Interval = 260;
            _watch.Tick += delegate
            {
                if (!Visible || _owner == null || _drag) return;
                bool inside = ClientRectangle.Contains(PointToClient(Cursor.Position));
                Point sp = _owner.PointToClient(Cursor.Position);
                if (inside || _owner.SpkRect.Contains(sp)) { _outTicks = 0; return; }
                if (++_outTicks >= 3) HidePanel();      // 约 800ms 宽限
            };
            _watch.Start();
        }

        public void ShowNear(TabStrip owner)
        {
            _owner = owner;
            _outTicks = 0;
            // 以喇叭键为中心展开，下沿紧贴标签栏
            Rectangle br = owner.SpkRect;
            Point p = owner.PointToScreen(new Point(
                br.Left + br.Width / 2 - PanelW / 2, br.Bottom));
            Form f = owner.FindForm();
            if (f != null)
            {
                Rectangle wa = Screen.FromControl(f).WorkingArea;
                // 先夹在窗口客户区内，再夹在工作区内，免得贴边时露出窗口外
                int left = f.PointToScreen(Point.Empty).X + 6;
                int right = left + f.ClientSize.Width - 12;
                if (p.X < left) p.X = left;
                if (p.X + PanelW > right) p.X = right - PanelW;
                if (p.X < wa.Left + 8) p.X = wa.Left + 8;
                if (p.X + PanelW > wa.Right - 8) p.X = wa.Right - 8 - PanelW;
            }
            Location = f != null ? f.PointToClient(p) : p;
            Visible = true;
            BringToFront();
            Invalidate();
        }

        public void HidePanel()
        {
            if (!Visible) return;
            _drag = false;
            Visible = false;
        }

        // ---------- 布局 ----------
        private Rectangle SpkBox { get { return new Rectangle(9, PanelH / 2 - 11, 22, 22); } }

        private Rectangle Track
        {
            get
            {
                int left = SpkBox.Right + 9;
                int right = PanelW - 42;
                return new Rectangle(left, PanelH / 2 - TrackH / 2, right - left, TrackH);
            }
        }

        private int LevelAt(int x)
        {
            Rectangle tr = Track;
            float f = (x - tr.Left) / (float)(tr.Width - 1);
            if (f < 0) f = 0;
            if (f > 1) f = 1;
            return (int)Math.Round(f * TabStrip.VolStepsPub);
        }

        // ---------- 绘制 ----------
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            // 直角、只描左/右/下三条边：上沿和标签栏无缝相接
            g.Clear(CBack);
            using (var p = new Pen(CEdge, 1f))
            {
                g.DrawLine(p, 0, 0, 0, Height - 1);
                g.DrawLine(p, Width - 1, 0, Width - 1, Height - 1);
                g.DrawLine(p, 0, Height - 1, Width - 1, Height - 1);
            }

            bool muted = TabStrip.VolumePub <= 0;
            DrawSpk(g, SpkBox, muted);

            Rectangle tr = Track;
            using (GraphicsPath bp = Round(tr, TrackH / 2 + 1))
            using (var b = new SolidBrush(CTrack))
                g.FillPath(b, bp);

            int w = (int)Math.Round((tr.Width - 1) * (TabStrip.VolumePub / (float)TabStrip.VolStepsPub));
            if (w > 2)
            {
                var fr = new Rectangle(tr.Left, tr.Top, w, tr.Height);
                using (GraphicsPath fp = Round(fr, TrackH / 2 + 1))
                using (var b = new LinearGradientBrush(
                           new Rectangle(fr.Left, fr.Top, Math.Max(2, fr.Width), fr.Height),
                           CFill1, CFill2, LinearGradientMode.Horizontal))
                    g.FillPath(b, fp);
            }

            int cx = tr.Left + w;
            var th = new Rectangle(cx - ThumbW / 2, PanelH / 2 - ThumbH / 2, ThumbW, ThumbH);
            using (GraphicsPath tp = Round(th, ThumbW / 2))
            using (var b = new SolidBrush(CThumb))
                g.FillPath(b, tp);

            // 右侧数字 0 ~ 100
            string num = (TabStrip.VolumePub * 10).ToString();
            using (var f2 = new Font("Segoe UI", 13f, FontStyle.Regular))
                TextRenderer.DrawText(g, num, f2,
                    new Rectangle(PanelW - 38, 0, 30, PanelH),
                    muted ? CSpkOff : CNum,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        private void DrawSpk(Graphics g, Rectangle box, bool muted)
        {
            Color c = muted ? CSpkOff : CSpk;
            float cy = box.Top + box.Height / 2f;
            float cx = box.Left + box.Width / 2f;
            var pts = new PointF[] {
                new PointF(cx - 7f, cy - 2.8f),
                new PointF(cx - 3.6f, cy - 2.8f),
                new PointF(cx + 0.2f, cy - 7f),
                new PointF(cx + 0.2f, cy + 7f),
                new PointF(cx - 3.6f, cy + 2.8f),
                new PointF(cx - 7f, cy + 2.8f)
            };
            using (var b = new SolidBrush(c)) g.FillPolygon(b, pts);
            using (var p = new Pen(c, 1.5f))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                if (muted)
                {
                    g.DrawLine(p, cx + 2.6f, cy - 4.6f, cx + 8.2f, cy + 4.6f);
                    g.DrawLine(p, cx + 2.6f, cy + 4.6f, cx + 8.2f, cy - 4.6f);
                }
                else
                {
                    g.DrawArc(p, cx + 1f, cy - 4.6f, 7f, 9.5f, -58f, 116f);
                    g.DrawArc(p, cx + 0.2f, cy - 8f, 12f, 16.5f, -58f, 116f);
                }
            }
        }

        private static GraphicsPath Round(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ---------- 交互 ----------
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_drag)
            {
                if (_owner != null) _owner.SetVolume(LevelAt(e.Location.X));
                Invalidate();
                return;
            }
            bool hs = SpkBox.Contains(e.Location);
            if (hs != _hoverSpk)
            {
                _hoverSpk = hs;
                Cursor = hs ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (SpkBox.Contains(e.Location))
            {
                if (_owner != null) _owner.ToggleMute();
                Invalidate();
                return;
            }
            Rectangle tr = Track;
            if (e.Location.X >= tr.Left - 8 && e.Location.X <= tr.Right + 8
                && e.Location.Y >= tr.Top - 12 && e.Location.Y <= tr.Bottom + 12)
            {
                _drag = true;
                Capture = true;
                if (_owner != null) _owner.SetVolume(LevelAt(e.Location.X));
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _drag = false;
            if (Capture) Capture = false;
            base.OnMouseUp(e);
        }
    }


    /// <summary>
    /// 深色二次确认框 —— 完全照启动器那个 HTML 弹窗的样子画：
    /// 340 宽、圆角 12、标题 13.5 加粗、说明 12.5 灰、右下角两个 74×32 圆角按钮
    /// （取消是描边灰底，确认是红底白字）。
    /// ESC = 取消，回车 = 确认，按住卡片可以拖动。
    /// </summary>
    internal sealed class ConfirmBox : Form
    {
        private const int W = 340, H = 190;
        private const int PadX = 22;
        private const int BtnW = 74, BtnH = 32, BtnGap = 10, PadBottom = 20;

        private static readonly Color CCard = Color.FromArgb(0x16, 0x1B, 0x22);
        private static readonly Color CEdge = Color.FromArgb(0x2B, 0x33, 0x3D);
        private static readonly Color CTitle = Color.FromArgb(0xE6, 0xED, 0xF3);
        private static readonly Color CMsg = Color.FromArgb(0x99, 0xA3, 0xAE);
        private static readonly Color CBtnBack = Color.FromArgb(0x1C, 0x23, 0x2C);
        private static readonly Color CBtnBackHot = Color.FromArgb(0x23, 0x2B, 0x35);
        private static readonly Color CBtnEdge = Color.FromArgb(0x30, 0x36, 0x3D);
        private static readonly Color CBtnEdgeHot = Color.FromArgb(0x3D, 0x44, 0x4D);
        private static readonly Color CBtnText = Color.FromArgb(0xC9, 0xD1, 0xD9);
        private static readonly Color COk = Color.FromArgb(0xC9, 0x38, 0x2F);
        private static readonly Color COkHot = Color.FromArgb(0xD9, 0x43, 0x39);

        private readonly string _title, _message, _okText;
        private bool _hotCancel, _hotOk;

        private ConfirmBox(string title, string message, string okText)
        {
            _title = title; _message = message; _okText = okText;

            Text = title;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            ClientSize = new Size(W, H);
            BackColor = CCard;
            DoubleBuffered = true;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            using (GraphicsPath path = Round(new Rectangle(0, 0, Width, Height), 12))
                Region = new Region(path);
        }

        // ---------- 布局 ----------
        private Rectangle OkRect
        {
            get { return new Rectangle(W - PadX - BtnW, H - PadBottom - BtnH, BtnW, BtnH); }
        }

        private Rectangle CancelRect
        {
            get { return new Rectangle(OkRect.Left - BtnGap - BtnW, OkRect.Top, BtnW, BtnH); }
        }

        // ---------- 绘制 ----------
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using (GraphicsPath card = Round(new Rectangle(0, 0, Width - 1, Height - 1), 12))
            {
                using (var b = new SolidBrush(CCard)) g.FillPath(b, card);
                using (var p = new Pen(CEdge, 1f)) g.DrawPath(p, card);
            }

            using (var f = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold))
                TextRenderer.DrawText(g, _title, f, new Rectangle(PadX, 22, W - PadX * 2, 22),
                    CTitle, TextFormatFlags.Left | TextFormatFlags.NoPrefix);

            using (var f = new Font("Microsoft YaHei UI", 9f))
                TextRenderer.DrawText(g, _message, f,
                    new Rectangle(PadX, 54, W - PadX * 2, 72), CMsg,
                    TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);

            DrawButton(g, CancelRect, "取消", _hotCancel, false);
            DrawButton(g, OkRect, _okText, _hotOk, true);
        }

        private void DrawButton(Graphics g, Rectangle r, string text, bool hot, bool primary)
        {
            Color back = primary ? (hot ? COkHot : COk) : (hot ? CBtnBackHot : CBtnBack);
            using (GraphicsPath path = Round(r, 7))
            {
                using (var b = new SolidBrush(back)) g.FillPath(b, path);
                if (!primary)
                    using (var p = new Pen(hot ? CBtnEdgeHot : CBtnEdge, 1f)) g.DrawPath(p, path);
            }
            using (var f = new Font("Microsoft YaHei UI", 9f))
                TextRenderer.DrawText(g, text, f, r, primary ? Color.White : CBtnText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        private static GraphicsPath Round(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ---------- 交互 ----------
        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool hc = CancelRect.Contains(e.Location), ho = OkRect.Contains(e.Location);
            if (hc != _hotCancel || ho != _hotOk)
            {
                _hotCancel = hc; _hotOk = ho;
                Cursor = (hc || ho) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (OkRect.Contains(e.Location)) { DialogResult = DialogResult.OK; Close(); return; }
            if (CancelRect.Contains(e.Location)) { DialogResult = DialogResult.Cancel; Close(); return; }

            // 点卡片空白处可以拖动（无系统标题栏）
            Native.ReleaseCapture();
            Native.SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
            base.OnMouseDown(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); return true; }
            if (keyData == Keys.Enter) { DialogResult = DialogResult.OK; Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        public static bool Ask(Form owner, string title, string message, string okText)
        {
            using (var f = new ConfirmBox(title, message, okText))
            {
                DialogResult r = owner == null ? f.ShowDialog() : f.ShowDialog(owner);
                return r == DialogResult.OK;
            }
        }
    }

    /// <summary>自定义倍率输入框</summary>
    internal sealed class SpeedInput : Form
    {
        private readonly TextBox _box;
        private double _value;

        private SpeedInput(double current)
        {
            Text = "自定义变速";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(220, 92);
            BackColor = Color.FromArgb(0x1B, 0x1B, 0x1B);
            ForeColor = Color.White;

            var tip = new Label
            {
                Text = "倍率（0.1 ~ 20），1.0 为原速",
                ForeColor = Color.FromArgb(0xB0, 0xB0, 0xB0),
                Font = new Font("Microsoft YaHei UI", 8.5f),
                Bounds = new Rectangle(14, 10, 200, 18)
            };
            Controls.Add(tip);

            _box = new TextBox
            {
                Text = current.ToString("0.0"),
                Bounds = new Rectangle(14, 32, 192, 24),
                Font = new Font("Microsoft YaHei UI", 10f),
                BorderStyle = BorderStyle.FixedSingle
            };
            _box.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Commit(); }
                else if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
            };
            Controls.Add(_box);

            var ok = new Button
            {
                Text = "确定",
                Bounds = new Rectangle(146, 62, 60, 24),
                FlatStyle = FlatStyle.System
            };
            ok.Click += (s, e) => Commit();
            Controls.Add(ok);

            var cancel = new Button
            {
                Text = "取消",
                Bounds = new Rectangle(80, 62, 60, 24),
                FlatStyle = FlatStyle.System
            };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
        }

        private void Commit()
        {
            double v;
            if (!double.TryParse(_box.Text.Trim(), out v))
            {
                MessageBox.Show(this, "请输入数字，例如 3.5", "提示");
                return;
            }
            if (v < 0.1 || v > 20)
            {
                MessageBox.Show(this, "倍率范围 0.1 ~ 20", "提示");
                return;
            }
            _value = v;
            DialogResult = DialogResult.OK;
            Close();
        }

        public static double? Ask(Form owner, double current)
        {
            using (var f = new SpeedInput(current))
            {
                DialogResult r = (owner == null) ? f.ShowDialog() : f.ShowDialog(owner);
                if (r != DialogResult.OK) return null;
                return f._value;
            }
        }
    }

    /// <summary>无边框窗口：带一圈系统投影</summary>
    internal sealed class GameForm : Form
    {
        private const int CS_DROPSHADOW = 0x00020000;

        public GameForm()
        {
            DoubleBuffered = true;
        }

        /// <summary>最大化时铺满工作区（不盖任务栏）</summary>
        public void FitScreen(Rectangle work)
        {
            MaximizedBounds = work;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= CS_DROPSHADOW;
                return cp;
            }
        }
    }

    /// <summary>
    /// Edge 风格的标签栏，直接占据窗口最顶一行（没有系统标题栏）。
    /// 底色 #E3E3E3，标签 36 高、圆角上 8 下 4、未选中 #F4F4F4、选中 #FFFFFF，
    /// 右侧是自绘的最小化 / 最大化 / 关闭，空白处可拖动窗口。
    /// </summary>
    /// <summary>
    /// 按进程静音：枚举默认播放设备上的音频会话，
    /// 把属于我们 GameProc 的会话静音 / 取消静音（不影响别的程序）。
    /// </summary>
    internal static class Audio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int flow, int mask, out IntPtr list);
            int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice dev);
            int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice dev);
            int RegisterEndpointNotificationCallback(IntPtr cb);
            int UnregisterEndpointNotificationCallback(IntPtr cb);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            int Activate(ref Guid iid, int ctx, IntPtr prm,
                         [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            int OpenPropertyStore(int access, out IntPtr store);
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            int GetState(out int state);
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionManager2
        {
            int GetAudioSessionControl(ref Guid id, int flags, out IntPtr ctl);
            int GetSimpleAudioVolume(ref Guid id, int flags, out IntPtr vol);
            int GetSessionEnumerator(out IAudioSessionEnumerator e);
            int RegisterSessionNotification(IntPtr cb);
            int UnregisterSessionNotification(IntPtr cb);
            int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr cb);
            int UnregisterDuckNotification(IntPtr cb);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionEnumerator
        {
            int GetCount(out int count);
            int GetSession(int index, out IAudioSessionControl2 ctl);
        }

        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioSessionControl2
        {
            // --- IAudioSessionControl ---
            int GetState(out int state);
            int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid ctx);
            int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
            int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid ctx);
            int GetGroupingParam(out Guid g);
            int SetGroupingParam(ref Guid g, ref Guid ctx);
            int RegisterAudioSessionNotification(IntPtr cb);
            int UnregisterAudioSessionNotification(IntPtr cb);
            // --- IAudioSessionControl2 ---
            int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
            int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
            int GetProcessId(out int pid);
            int IsSystemSoundsSession();
            int SetDuckingPreference(int enable);
        }

        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISimpleAudioVolume
        {
            int SetMasterVolume(float level, IntPtr ctx);
            int GetMasterVolume(out float level);
            int SetMute(int mute, IntPtr ctx);
            int GetMute(out int mute);
        }

        /// <summary>把 pids 里这些进程的音频会话设成 mute，返回动过的会话数</summary>
        /// <summary>按进程设置音量：level 0..1，0 时顺带静音（不会影响别的程序）</summary>
        public static int SetVolume(List<int> pids, float level)
        {
            if (pids == null || pids.Count == 0) return 0;
            if (level < 0) level = 0;
            if (level > 1) level = 1;
            int done = 0;
            object devEnumObj = null;
            object mgrObj = null;
            try
            {
                devEnumObj = new MMDeviceEnumerator();
                IMMDeviceEnumerator devEnum = (IMMDeviceEnumerator)devEnumObj;

                IMMDevice dev;
                if (devEnum.GetDefaultAudioEndpoint(0, 0, out dev) != 0 || dev == null) return 0;

                Guid iid = typeof(IAudioSessionManager2).GUID;
                object o;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out o) != 0 || o == null) return 0;
                mgrObj = o;
                IAudioSessionManager2 mgr = (IAudioSessionManager2)o;

                IAudioSessionEnumerator en;
                if (mgr.GetSessionEnumerator(out en) != 0 || en == null) return 0;

                int count;
                en.GetCount(out count);
                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl2 ctl;
                    if (en.GetSession(i, out ctl) != 0 || ctl == null) continue;

                    int pid;
                    if (ctl.GetProcessId(out pid) != 0) continue;
                    if (!pids.Contains(pid)) continue;

                    ISimpleAudioVolume vol = ctl as ISimpleAudioVolume;
                    if (vol == null) continue;

                    vol.SetMasterVolume(level, IntPtr.Zero);
                    vol.SetMute(level <= 0.0001f ? 1 : 0, IntPtr.Zero);
                    done++;
                }
            }
            catch { }
            finally
            {
                try { if (mgrObj != null) Marshal.ReleaseComObject(mgrObj); } catch { }
                try { if (devEnumObj != null) Marshal.ReleaseComObject(devEnumObj); } catch { }
            }
            return done;
        }

        public static int Mute(List<int> pids, bool mute)
        {
            if (pids == null || pids.Count == 0) return 0;
            int done = 0;
            object devEnumObj = null;
            object mgrObj = null;
            try
            {
                devEnumObj = new MMDeviceEnumerator();
                IMMDeviceEnumerator devEnum = (IMMDeviceEnumerator)devEnumObj;

                IMMDevice dev;
                if (devEnum.GetDefaultAudioEndpoint(0, 0, out dev) != 0 || dev == null) return 0;

                Guid iid = typeof(IAudioSessionManager2).GUID;
                object o;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out o) != 0 || o == null) return 0;
                mgrObj = o;
                IAudioSessionManager2 mgr = (IAudioSessionManager2)o;

                IAudioSessionEnumerator en;
                if (mgr.GetSessionEnumerator(out en) != 0 || en == null) return 0;

                int count;
                en.GetCount(out count);
                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl2 ctl;
                    if (en.GetSession(i, out ctl) != 0 || ctl == null) continue;

                    int pid;
                    if (ctl.GetProcessId(out pid) != 0) continue;
                    if (!pids.Contains(pid)) continue;

                    ISimpleAudioVolume vol = ctl as ISimpleAudioVolume;
                    if (vol == null) continue;

                    int cur;
                    if (vol.GetMute(out cur) != 0) cur = -1;
                    if ((cur != 0) != mute) vol.SetMute(mute ? 1 : 0, IntPtr.Zero);
                    done++;
                }
            }
            catch { }
            finally
            {
                try { if (mgrObj != null) Marshal.ReleaseComObject(mgrObj); } catch { }
                try { if (devEnumObj != null) Marshal.ReleaseComObject(devEnumObj); } catch { }
            }
            return done;
        }
    }

    internal sealed class TabStrip : Control
    {
        public const int StripH = 40;
        private const int TabTop = 4;
        private const int TabH = StripH - TabTop;
        private const int LeftPad = 3;
        private const int Gap = 4;
        private const int TabDefaultW = 178;
        private const int TabMinW = 96;
        private const int CloseBox = 18;
        private const int CapBtn = 38;      // 每个窗口按钮（与启动器一致 38×38）
        private const int CapGap = 4;       // 按钮间距
        private const int CapRight = 8;     // 右侧留白
        private const int MuteGap = 10;     // 音量键与最小化之间多留一点
        private const int SpkGap = 12;      // 喇叭键与最小化之间留白
        private const int VolSteps = 10;    // 十阶
        internal const int CaptionW0 = 0;   // 占位（保持常量表完整）
        // 关闭 / 最大化 / 最小化 / 溢出菜单 / 喇叭 = 5 个按钮，4 段间距（喇叭前留白更大）
        private const int CaptionW = CapBtn * 5 + CapGap * 3 + SpkGap;

        // 与启动器深色主题统一
        private static readonly Color CStrip = Color.FromArgb(0x15, 0x1B, 0x23);
        private static readonly Color CLine = Color.FromArgb(0x21, 0x26, 0x2D);
        private static readonly Color CInactive = Color.FromArgb(0x1A, 0x22, 0x2C);
        private static readonly Color CInactiveHot = Color.FromArgb(0x21, 0x2B, 0x36);
        private static readonly Color CActive = Color.FromArgb(0x20, 0x2C, 0x3A);
        private static readonly Color CActiveTop = Color.FromArgb(0x25, 0x32, 0x42);
        private static readonly Color CBorder = Color.FromArgb(0x2D, 0x33, 0x3B);
        private static readonly Color CBorderActive = Color.FromArgb(0xFF, 0x8A, 0x3D);
        private static readonly Color CTextOff = Color.FromArgb(0x8B, 0x94, 0x9E);
        private static readonly Color CTextOn = Color.FromArgb(0xFF, 0xBE, 0x6D);
        // 和启动器的窗口按钮同一组颜色：#7D8590 常态、#E6EDF3 悬停
        private static readonly Color CGlyph = Color.FromArgb(0x7D, 0x85, 0x90);
        private static readonly Color CGlyphHot = Color.FromArgb(0xE6, 0xED, 0xF3);
        private static readonly Color CClose = Color.FromArgb(0x8B, 0x94, 0x9E);
        private static readonly Color CCloseHot = Color.FromArgb(0xF0, 0xF6, 0xFC);
        private static readonly Color CCloseBox = Color.FromArgb(0x30, 0x36, 0x3D);
        private static readonly Color CCapHot = Color.FromArgb(0x21, 0x26, 0x2D);
        private static readonly Color CWinClose = Color.FromArgb(0xC9, 0x38, 0x2F);
        private static readonly Color CCloseBoxHot = Color.FromArgb(0xC9, 0x38, 0x2F);
        private static readonly Color CMuteGlyph = Color.FromArgb(0xD0, 0x5B, 0x50);
        private static readonly Color CTrack = Color.FromArgb(0x2D, 0x33, 0x3B);      // 音量轨道底
        private static readonly Color CFill1 = Color.FromArgb(0xFF, 0x8A, 0x3D);      // 已选轨道
        private static readonly Color CFill2 = Color.FromArgb(0xFF, 0xB6, 0x4C);
        private static readonly Color CThumb = Color.FromArgb(0xFF, 0xB6, 0x4C);       // 滑块
        private static readonly Color CThumbHot = Color.FromArgb(0xFF, 0xD1, 0x8A);

        public event Action<GameTab> ActivateRequested;
        public event Action<GameTab> CloseRequested;

        private readonly List<GameTab> _tabs = new List<GameTab>();
        private readonly Font _font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular, GraphicsUnit.Point);

        private GameTab _active;
        private GameTab _hoverTab;
        private GameTab _hoverClose;
        private bool _hoverMin, _hoverMax, _hoverCloseWin, _hoverSpk, _hoverMore;

        /// <summary>音量档位 0..10（0 = 静音）。每个标签进程独立会话，按进程设置。</summary>
        public static int Volume = VolSteps;
        /// <summary>静音前的档位，用来"点喇叭恢复"</summary>
        public static int LastVolume = VolSteps;

        private bool _mayDrag;
        private Point _dragOrigin;

        public TabStrip()
        {
            Dock = DockStyle.Top;
            Height = StripH;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            // 关键：点标签栏/工具栏不能把键盘焦点从游戏窗口抢走，
            // 否则 ESC、方向键、空格这些游戏按键会全部失效。
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            BackColor = CStrip;

            try
            {
                string vf = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "volume.txt");
                if (System.IO.File.Exists(vf))
                {
                    string[] parts = System.IO.File.ReadAllText(vf).Trim().Split(',');
                    int v;
                    if (int.TryParse(parts[0], out v)) Volume = Math.Max(0, Math.Min(VolSteps, v));
                    if (parts.Length > 1 && int.TryParse(parts[1], out v))
                        LastVolume = Math.Max(1, Math.Min(VolSteps, v));
                    if (Volume > 0) LastVolume = Volume;
                }
            }
            catch { }

            _muteTimer = new Timer();
            _muteTimer.Interval = 2000;
            _muteTimer.Tick += delegate
            {
                // 新开的标签是新会话，音量默认是 100%，所以周期性地补一刀
                if (Volume < VolSteps) EnforceVolume();
            };
            _muteTimer.Start();
        }

        private readonly Timer _muteTimer;

        internal void SetVolume(int lv)
        {
            if (lv < 0) lv = 0;
            if (lv > VolSteps) lv = VolSteps;
            if (lv > 0) LastVolume = lv;
            bool changed = (lv != Volume);
            Volume = lv;
            try
            {
                System.IO.File.WriteAllText(
                    System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "volume.txt"),
                    Volume + "," + LastVolume);
            }
            catch { }
            int n = EnforceVolume();
            if (changed) ALog("AUDIO volume=" + Volume + "/" + VolSteps + " sessions=" + n);
            Invalidate();
            if (_flyout != null) _flyout.Invalidate();
        }

        /// <summary>点喇叭：有声音就静音（记住当前档），静音中就恢复到之前的档</summary>
        internal void ToggleMute()
        {
            if (Volume > 0) { LastVolume = Volume; SetVolume(0); ALog("AUDIO mute (was " + LastVolume + ")"); }
            else SetVolume(LastVolume > 0 ? LastVolume : VolSteps);
        }

        internal void ShowVolumeFlyout()
        {
            if (_flyout == null) return;
            if (_menu != null) _menu.HidePanel();   // 两个浮层不同时开
            _flyout.ShowNear(this);
        }

        internal void HideVolumeFlyout()
        {
            if (_flyout != null) _flyout.HidePanel();
        }

        internal void BindFlyout(VolumeFlyout f) { _flyout = f; }

        internal const int VolStepsPub = VolSteps;
        internal static int VolumePub { get { return Volume; } }
        private static VolumeFlyout _flyout;

        private int EnforceVolume()
        {
            var pids = new List<int>();
            foreach (GameTab t in _tabs)
            {
                try { if (t.Proc != null && !t.Proc.HasExited) pids.Add(t.Proc.Id); }
                catch { }
            }
            return Audio.SetVolume(pids, Volume / (float)VolSteps);
        }

        private static void ALog(string msg)
        {
            try
            {
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gamehost.log"),
                    DateTime.Now.ToString("HH:mm:ss.fff ") + msg + "\r\n", Encoding.UTF8);
            }
            catch { }
        }

        public IList<GameTab> Tabs { get { return _tabs; } }

        public GameTab Active
        {
            get { return _active; }
            set { _active = value; Invalidate(); }
        }

        public void Add(GameTab t) { _tabs.Add(t); Invalidate(); }

        public void Remove(GameTab t)
        {
            _tabs.Remove(t);
            if (_hoverTab == t) _hoverTab = null;
            if (_hoverClose == t) _hoverClose = null;
            Invalidate();
        }

        public void RefreshChrome() { Invalidate(); }

        // ---------- 布局 ----------

        /// <summary>
        /// 右侧让出的宽度（侧栏展开时的宽度）。
        /// 标题栏那组按钮（喇叭 / ⋯ / 最小化 / 最大化 / 关闭）跟的是**游戏区**右边缘，
        /// 不是外壳右边缘，所以要把侧栏宽度扣掉。
        /// </summary>
        internal int RightInset
        {
            get { return _rightInset; }
            set { if (_rightInset != value) { _rightInset = value; Invalidate(); } }
        }
        private int _rightInset;

        private int CaptionLeft { get { return Width - CaptionW - _rightInset; } }

        private static int CapTop { get { return (StripH - CapBtn) / 2; } }
        private Rectangle CloseWinRect { get { return new Rectangle(CaptionLeft + CaptionW - CapRight - CapBtn, CapTop, CapBtn, CapBtn); } }
        private Rectangle MaxRect { get { return new Rectangle(CloseWinRect.Left - CapGap - CapBtn, CapTop, CapBtn, CapBtn); } }
        private Rectangle MinRect { get { return new Rectangle(MaxRect.Left - CapGap - CapBtn, CapTop, CapBtn, CapBtn); } }
        /// <summary>溢出菜单键：夹在喇叭与最小化之间</summary>
        internal Rectangle MoreRect { get { return new Rectangle(MinRect.Left - CapGap - CapBtn, CapTop, CapBtn, CapBtn); } }
        /// <summary>喇叭键（点一下静音/恢复，并展开音量面板）</summary>
        internal Rectangle SpkRect { get { return new Rectangle(MoreRect.Left - SpkGap - CapBtn, CapTop, CapBtn, CapBtn); } }

        private int TabWidth()
        {
            if (_tabs.Count == 0) return TabDefaultW;
            int avail = CaptionLeft - LeftPad * 2 - Gap * (_tabs.Count - 1) - 12;
            int w = avail / _tabs.Count;
            if (w > TabDefaultW) w = TabDefaultW;
            if (w < TabMinW) w = TabMinW;
            return w;
        }

        private Rectangle TabRect(int index)
        {
            int w = TabWidth();
            return new Rectangle(LeftPad + index * (w + Gap), TabTop, w, TabH);
        }

        private Rectangle CloseRect(Rectangle tab)
        {
            return new Rectangle(tab.Right - CloseBox - 4, tab.Top + (tab.Height - CloseBox) / 2, CloseBox, CloseBox);
        }

        // ---------- 绘制 ----------

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;   // 关键：像素对齐，线条不再发虚
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(CStrip);

            // 底部一条分隔线（选中的标签会盖住它）
            // 只画到游戏区右边缘：侧栏那一列是独立区域，不需要这条线
            using (var p = new Pen(CLine))
                g.DrawLine(p, 0, StripH - 1, Width - _rightInset, StripH - 1);

            for (int i = 0; i < _tabs.Count; i++)
                DrawTab(g, _tabs[i], TabRect(i));

            DrawCaption(g);

            base.OnPaint(e);
        }

        private static GraphicsPath TabPath(Rectangle r, int rt, int rb)
        {
            var p = new GraphicsPath();
            if (rt > 0) p.AddArc(r.Left, r.Top, rt * 2, rt * 2, 180, 90);
            p.AddLine(r.Left + rt, r.Top, r.Right - rt, r.Top);
            if (rt > 0) p.AddArc(r.Right - rt * 2, r.Top, rt * 2, rt * 2, 270, 90);
            p.AddLine(r.Right, r.Top + rt, r.Right, r.Bottom - rb);
            if (rb > 0) p.AddArc(r.Right - rb * 2, r.Bottom - rb * 2, rb * 2, rb * 2, 0, 90);
            p.AddLine(r.Right - rb, r.Bottom, r.Left + rb, r.Bottom);
            if (rb > 0) p.AddArc(r.Left, r.Bottom - rb * 2, rb * 2, rb * 2, 90, 90);
            p.AddLine(r.Left, r.Bottom - rb, r.Left, r.Top + rt);
            p.CloseFigure();
            return p;
        }

        private void DrawTab(Graphics g, GameTab t, Rectangle r)
        {
            bool on = (t == _active);

            // 参考图二：只有上圆角、没有描边，标签一直落到标签栏底部，
            // 和下面的内容区连成一片（所以底部那条分隔线会被白色盖掉）
            Rectangle rr = r;
            rr.Height = r.Height + 1;      // 多画 1px，压住分隔线

            // 未选中标签保留一层很淡的填充，不然一排标签会变成"光秃秃的文字"
            Color bg = on ? CActive : (t == _hoverTab ? CInactiveHot : CInactive);
            using (GraphicsPath path = TabPath(rr, 8, 0))
            {
                if (on)
                {
                    // 选中标签：先铺一层柔和的投影（多层递减透明度的粗描边 = 廉价高斯模糊），
                    // 再填竖向渐变，最后补一条极淡的顶部高光，
                    // 靠明暗层次把标签"抬"起来，而不是用彩色的硬描边。
                    DrawSoftShadow(g, path, 7, 96);
                    using (var b = new LinearGradientBrush(
                               new Rectangle(rr.Left, rr.Top, rr.Width, rr.Height),
                               CActiveTop, CActive, LinearGradientMode.Vertical))
                        g.FillPath(b, path);
                    // 不描任何亮边：上沿那条白线就是它画出来的，
                    // 层次完全交给渐变填充 + 外侧投影。
                }
                else
                {
                    using (var b = new SolidBrush(bg)) g.FillPath(b, path);
                }
            }

            DrawSiteIcon(g, new Rectangle(r.Left + 10, r.Top + (r.Height - 14) / 2, 14, 14));

            Rectangle tr = new Rectangle(r.Left + 30, r.Top, r.Width - 30 - CloseBox - 10, r.Height);
            TextRenderer.DrawText(g, t.Name, _font, tr,
                on ? CTextOn : CTextOff,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter
                | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            Rectangle cr = CloseRect(r);
            bool hot = (t == _hoverClose);
            if (hot)
            {
                using (GraphicsPath cp = Round(cr, 4))
                using (var b = new SolidBrush(CCloseBoxHot))
                    g.FillPath(b, cp);
            }
            DrawCross(g, cr, hot ? CCloseHot : CClose, 3.5f, 1.3f);
        }

        private void DrawSiteIcon(Graphics g, Rectangle r)
        {
            using (var p = new Pen(CGlyph, 1.4f))
            {
                using (GraphicsPath path = Round(r, 2))
                    g.DrawPath(p, path);
                float midY = r.Top + 4.5f;
                g.DrawLine(p, r.Left, midY, r.Right, midY);
                g.DrawLine(p, r.Left + 5.5f, r.Top, r.Left + 5.5f, midY);
            }
            using (var b = new SolidBrush(CGlyph))
            {
                int cy = r.Top + 9;
                for (int i = 0; i < 3; i++)
                    g.FillRectangle(b, r.Left + 3 + i * 4, cy, 2, 2);
            }
        }

        /// <summary>
        /// 用多层递减透明度的粗描边模拟柔和投影。
        /// layers 越多越柔，alpha 是总浓度（每层摊薄）。
        /// </summary>
        private static void DrawSoftShadow(Graphics g, GraphicsPath path, int layers, int alpha)
        {
            // 外层淡、内层浓：叠加后形成一圈由内向外渐淡的暗影
            for (int i = layers; i >= 1; i--)
            {
                int a = alpha * (layers - i + 1) / (layers * layers);
                if (a < 1) a = 1;
                using (var p = new Pen(Color.FromArgb(a, 0, 0, 0), i * 2f))
                {
                    p.LineJoin = LineJoin.Round;
                    g.DrawPath(p, path);
                }
            }
        }

        private static void DrawCross(Graphics g, Rectangle box, Color color, float s, float w)
        {
            float cx = box.Left + box.Width / 2f, cy = box.Top + box.Height / 2f;
            using (var p = new Pen(color, w))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                g.DrawLine(p, cx - s, cy - s, cx + s, cy + s);
                g.DrawLine(p, cx + s, cy - s, cx - s, cy + s);
            }
        }

        /// <summary>画一个小喇叭；静音时加一道斜杠</summary>
        private void DrawSpeaker(Graphics g, float cx, float cy, bool muted)
        {
            Color c = muted ? CMuteGlyph : (_hoverSpk ? CGlyphHot : CGlyph);
            // 喇叭本体：左边小方块 + 右边喇叭口
            var pts = new PointF[] {
                new PointF(cx - 8f, cy - 3f),
                new PointF(cx - 4.5f, cy - 3f),
                new PointF(cx - 0.5f, cy - 7f),
                new PointF(cx - 0.5f, cy + 7f),
                new PointF(cx - 4.5f, cy + 3f),
                new PointF(cx - 8f, cy + 3f)
            };
            using (var b = new SolidBrush(c)) g.FillPolygon(b, pts);
            using (var p = new Pen(c, 1.5f))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                if (muted)
                {
                    g.DrawLine(p, cx + 2f, cy - 5f, cx + 8f, cy + 5f);
                    g.DrawLine(p, cx + 2f, cy + 5f, cx + 8f, cy - 5f);
                }
                else
                {
                    g.DrawArc(p, cx - 1f, cy - 4.5f, 6f, 9f, -55f, 110f);
                    g.DrawArc(p, cx - 2f, cy - 7.5f, 11f, 15f, -55f, 110f);
                }
            }
        }

        /// <summary>画一个 38×38 的圆角悬停块（和启动器窗口按钮同一套）</summary>
        private static void CapHover(Graphics g, Rectangle r, Color fill)
        {
            using (GraphicsPath path = Round(r, 7))
            using (var b = new SolidBrush(fill))
                g.FillPath(b, path);
        }

        private void DrawCaption(Graphics g)
        {
            Form f = FindForm();
            bool maxed = (f != null && f.WindowState == FormWindowState.Maximized);

            // 溢出菜单：三个点，线宽/颜色和旁边四键同一套
            Rectangle qr = MoreRect;
            if (_hoverMore) CapHover(g, qr, CCapHot);
            float qx = qr.Left + qr.Width / 2f, qy = qr.Top + qr.Height / 2f;
            using (var b = new SolidBrush(_hoverMore ? CGlyphHot : CGlyph))
            {
                for (int i = -1; i <= 1; i++)
                    g.FillEllipse(b, qx + i * 5.2f - 1.35f, qy - 1.35f, 2.7f, 2.7f);
            }

            // 喇叭键：点击静音/恢复，同时展开音量面板
            Rectangle sr = SpkRect;
            if (_hoverSpk) CapHover(g, sr, CCapHot);
            DrawSpeaker(g, sr.Left + sr.Width / 2f, sr.Top + sr.Height / 2f, Volume <= 0);

            // 最小化：13px 横线
            Rectangle mr = MinRect;
            if (_hoverMin) CapHover(g, mr, CCapHot);
            float mx = mr.Left + mr.Width / 2f, my = mr.Top + mr.Height / 2f;
            // 启动器：<rect x=1 y=4.4 w=8 h=1.2 /> on 10 → 13px
            // 即 10.4px 长、1.56px 粗，这里按同比例落笔
            using (var p = new Pen(_hoverMin ? CGlyphHot : CGlyph, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(p, mx - 5.2f, my, mx + 5.2f, my);

            // 最大化 / 还原：13px 方框
            Rectangle xr = MaxRect;
            if (_hoverMax) CapHover(g, xr, CCapHot);
            float cx = xr.Left + xr.Width / 2f, cy = xr.Top + xr.Height / 2f;
            // 启动器：<rect x=1.4 y=1.4 w=7.2 h=7.2 stroke=1.1 /> on 10 → 13px
            // 即 9.36px 见方、1.43px 描边
            using (var p = new Pen(_hoverMax ? CGlyphHot : CGlyph, 1.55f))
            {
                if (maxed)
                {
                    // 还原：后面那个框只露左上两条边，前面那个框先擦干净再画
                    g.DrawLine(p, cx - 4.2f, cy - 4.2f, cx + 1.6f, cy - 4.2f);
                    g.DrawLine(p, cx - 4.2f, cy - 4.2f, cx - 4.2f, cy + 1.6f);
                    using (var b = new SolidBrush(_hoverMax ? CCapHot : CStrip))
                        g.FillRectangle(b, cx - 1.8f, cy - 1.8f, 9.5f, 9.5f);
                    g.DrawRectangle(p, cx - 0.6f, cy - 0.6f, 7.2f, 7.2f);
                }
                else
                {
                    g.DrawRectangle(p, cx - 4.68f, cy - 4.68f, 9.36f, 9.36f);
                }
            }

            // 关闭：悬停变红底白叉（和启动器的关闭键一致）
            Rectangle wr = CloseWinRect;
            if (_hoverCloseWin) CapHover(g, wr, CWinClose);
            float bx = wr.Left + wr.Width / 2f, by = wr.Top + wr.Height / 2f;
            // 启动器：M1.6 1.6 → 8.4 8.4，stroke 1.2 on 10 → 13px
            // 即跨度 8.84px、1.56px 粗、圆头
            using (var p = new Pen(_hoverCloseWin ? Color.White : CGlyph, 1.7f))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                g.DrawLine(p, bx - 4.42f, by - 4.42f, bx + 4.42f, by + 4.42f);
                g.DrawLine(p, bx + 4.42f, by - 4.42f, bx - 4.42f, by + 4.42f);
            }
        }

        private static GraphicsPath Round(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ---------- 交互 ----------

        private void CaptionState(Point p, out bool isMin, out bool isMax, out bool isClose)
        {
            isMin = MinRect.Contains(p);
            isMax = MaxRect.Contains(p);
            isClose = CloseWinRect.Contains(p);
        }

        private bool OnSpeaker(Point p) { return SpkRect.Contains(p); }
        private bool OnMore(Point p) { return MoreRect.Contains(p); }

        /// <summary>溢出菜单：只列启动器里已开启的辅助功能</summary>
        internal void BindMenu(OverflowMenu m) { _menu = m; }
        internal void HideAssistMenu() { if (_menu != null) _menu.HidePanel(); }
        private static OverflowMenu _menu;

        private GameTab TabAt(Point p, out bool onClose)
        {
            onClose = false;
            for (int i = 0; i < _tabs.Count; i++)
            {
                Rectangle r = TabRect(i);
                if (!r.Contains(p)) continue;
                onClose = CloseRect(r).Contains(p);
                return _tabs[i];
            }
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool hm, hx, hcl;
            CaptionState(e.Location, out hm, out hx, out hcl);
            bool sm = OnSpeaker(e.Location);
            bool mm = OnMore(e.Location);
            bool overCaption = hm || hx || hcl || sm || mm;

            bool onClose = false;
            GameTab ht = overCaption ? null : TabAt(e.Location, out onClose);
            bool hc = ht != null && onClose;

            if (_mayDrag && _dragOrigin != Point.Empty)
            {
                Size d = new Size(Math.Abs(e.Location.X - _dragOrigin.X), Math.Abs(e.Location.Y - _dragOrigin.Y));
                if (d.Width > 4 || d.Height > 4)
                {
                    _mayDrag = false;
                    Form f = FindForm();
                    if (f != null)
                    {
                        Capture = false;
                        Native.ReleaseCapture();
                        Native.SendMessage(f.Handle, Native.WM_NCLBUTTONDOWN, (IntPtr)Native.HTCAPTION, IntPtr.Zero);
                    }
                }
            }

            GameTab hoverClose = hc ? ht : null;
            if (ht != _hoverTab || hoverClose != _hoverClose
                || hm != _hoverMin || hx != _hoverMax || hcl != _hoverCloseWin || sm != _hoverSpk || mm != _hoverMore)
            {
                _hoverTab = ht;
                _hoverClose = hoverClose;
                _hoverMin = hm; _hoverMax = hx; _hoverCloseWin = hcl; _hoverSpk = sm; _hoverMore = mm;
                Cursor = (ht != null || overCaption) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hoverTab = null; _hoverClose = null;
            _hoverMin = _hoverMax = _hoverCloseWin = _hoverSpk = _hoverMore = false;
            _mayDrag = false;
            Cursor = Cursors.Default;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left && e.Button != MouseButtons.Middle)
            {
                base.OnMouseDown(e);
                return;
            }

            // 窗口四周 5px 让给缩放
            Form form = FindForm();
            if (form != null && Native.EdgeHit(form.Bounds, PointToScreen(e.Location), Native.Edge) != 0)
            {
                int edge = Native.EdgeHit(form.Bounds, PointToScreen(e.Location), Native.Edge);
                _mayDrag = false;
                if (Capture) Capture = false;
                Native.ReleaseCapture();
                Native.SendMessage(form.Handle, Native.WM_NCLBUTTONDOWN, (IntPtr)edge, IntPtr.Zero);
                return;
            }

            if (OnMore(e.Location))
            {
                if (e.Button != MouseButtons.Left) return;
                if (_menu != null) _menu.Toggle(this);
                return;
            }

            if (OnSpeaker(e.Location))
            {
                if (e.Button != MouseButtons.Left) return;
                ToggleMute();        // 有声音→静音（记住档位）；静音中→恢复
                ShowVolumeFlyout();  // 同时把音量面板展开
                return;
            }

            bool hm, hx, hcl;
            CaptionState(e.Location, out hm, out hx, out hcl);
            if (hm || hx || hcl)
            {
                if (e.Button != MouseButtons.Left) return;
                Form f = FindForm();
                if (f == null) return;
                if (hm) f.WindowState = FormWindowState.Minimized;
                else if (hx) ToggleMax();
                else f.Close();
                return;
            }

            bool onClose;
            GameTab t = TabAt(e.Location, out onClose);
            if (t != null)
            {
                if (e.Button == MouseButtons.Middle || onClose)
                {
                    if (CloseRequested != null) CloseRequested(t);
                    return;
                }
                if (ActivateRequested != null) ActivateRequested(t);
                return;
            }

            // 空白处：按住可拖动窗口（移动超过 4px 才真的拖，便于双击最大化）
            if (e.Button == MouseButtons.Left)
            {
                _mayDrag = true;
                _dragOrigin = e.Location;
                Capture = true;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _mayDrag = false;
            if (Capture) Capture = false;
            base.OnMouseUp(e);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            bool hm, hx, hcl;
            CaptionState(e.Location, out hm, out hx, out hcl);
            // 任何"有实际功能的控件"上的双击都不该顺带把窗口最大化：
            // 音量键、三个窗口按钮、标签（含关闭叉）通通排除。
            bool sm = OnSpeaker(e.Location);
            bool mm = OnMore(e.Location);
            bool onClose;
            GameTab t = TabAt(e.Location, out onClose);
            if (!hm && !hx && !hcl && !sm && !mm && t == null)
                ToggleMax();
            base.OnMouseDoubleClick(e);
        }

        private void ToggleMax()
        {
            Form f = FindForm();
            if (f == null) return;
            if (f.WindowState == FormWindowState.Maximized)
            {
                f.WindowState = FormWindowState.Normal;
            }
            else
            {
                GameForm gf = f as GameForm;
                if (gf != null) gf.FitScreen(Screen.FromControl(f).WorkingArea);
                f.WindowState = FormWindowState.Maximized;
            }
            Invalidate();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_NCHITTEST)
            {
                Point sp = Native.ScreenPoint(m.LParam);
                Point cp = PointToClient(sp);

                // 窗口按钮整块可点，不能被边缘缩放区抢走
                bool hm, hx, hcl;
                CaptionState(cp, out hm, out hx, out hcl);
                if (hm || hx || hcl) { m.Result = (IntPtr)Native.HTCLIENT; return; }

                Rectangle r = Bounds;
                r.Location = PointToScreen(Point.Empty);
                if (Native.EdgeHit(r, sp, Native.Edge) != 0)
                {
                    // 交给父窗口处理，让它变成真正的窗口缩放
                    m.Result = (IntPtr)Native.HTTRANSPARENT;
                    return;
                }
            }
            base.WndProc(ref m);
        }
    }

    /// <summary>挂在 WebBrowser / 空面板上：让窗口四周仍然可以拖动改变大小。</summary>
    internal sealed class ResizeHook : NativeWindow
    {
        private readonly Form _form;

        public ResizeHook(Form form) { _form = form; }

        public void Attach(IntPtr handle)
        {
            if (handle != IntPtr.Zero) AssignHandle(handle);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_NCHITTEST)
            {
                Point sp = Native.ScreenPoint(m.LParam);
                if (Native.EdgeHit(_form.Bounds, sp, Native.Edge) != 0)
                {
                    m.Result = (IntPtr)Native.HTTRANSPARENT;
                    return;
                }
            }
            else if (m.Msg == Native.WM_LBUTTONDOWN)
            {
                Point sp;
                if (Native.GetCursorPos(out sp))
                {
                    int hit = Native.EdgeHit(_form.Bounds, sp, Native.Edge);
                    if (hit != 0)
                    {
                        Native.ReleaseCapture();
                        Native.SendMessage(_form.Handle, Native.WM_NCLBUTTONDOWN, (IntPtr)hit, IntPtr.Zero);
                        m.Result = IntPtr.Zero;
                        return;
                    }
                }
            }
            base.WndProc(ref m);
        }
    }

    /// <summary>
    /// 游戏窗口（多标签）。
    /// 每个标签一个 IE + ActiveX Flash 实例，进服后 WebBrowser 全部保持叠加可见
    /// （用 Z 序切换，不用 Visible），这样后台标签的 Flash 不会停止渲染、游戏不断线。
    /// </summary>
    internal static class Program
    {
        private const int WM_COPYDATA = 0x004A;
        private const int WM_NEWTAB = 0x8007;   // 登录器通知"有新标签要开"
        private const int WM_TABREADY = 0x8001; // 子进程：我的窗口好了
        private const int WM_FOCUS = 0x8003;    // 让子进程把键盘焦点接回去
        private const int WM_SPEED = 0x8004;
        private const int WM_CLOSETAB = 0x8005;  // 子进程请求关掉自己这个标签

        private const string WinTitle = "火影忍者 游戏";
        private const string LauncherTitle = "火影忍者 Online";

        [StructLayout(LayoutKind.Sequential)]
        private struct COPYDATASTRUCT
        {
            public IntPtr dwData;
            public int cbData;
            public IntPtr lpData;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, ref COPYDATASTRUCT lParam);

        [DllImport("wininet.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool InternetSetCookie(string url, string name, string data);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        private static GameForm _form;
        private static TabStrip _tabs;
        private static Panel _host;
        private static BottomBar _bar;
        private static Label _empty;
        private static AssistPanel _panel;
        private static bool _panelOpen;
        private static int _panelW = 232;   // 侧栏宽度，可拖动调整，随布局一起持久化
        private static int _panelH = 0;     // 侧栏高度，0 = 占满窗口（panel.txt 里改）
        private static int _clientWNoPanel;
        private static VolumeFlyout _vol;
        private static OverflowMenu _menu;
        private static bool _confirmedClose;
        private static GameTab _active;
        private static int _tokenSeq;

        // 开标签的队列：IE 的 cookie 库是全用户共享的，
        // 同一个账号可以一起开（cookie 完全一样），不同账号之间要隔开一点时间。
        // 排队泵已删除：来一个开一个，不再按账号分批放行


        [STAThread]
        private static void Main(string[] args)
        {
            // 参数可以是一个 JSON 文件路径（命令行引号太容易搞坏 JSON）
            string first = null;
            if (args.Length > 0)
            {
                string a0 = args[0];
                if (!a0.TrimStart().StartsWith("{") && System.IO.File.Exists(a0))
                {
                    try { first = System.IO.File.ReadAllText(a0, Encoding.UTF8); }
                    catch { }
                }
                else first = BuildPayload(args);
            }

            // 单实例：已有窗口就把请求发过去，让它开新标签
            IntPtr exist = FindWindow(null, WinTitle);
            if (exist == IntPtr.Zero)
            {
                foreach (Process p in Process.GetProcessesByName("GameHost"))
                {
                    if (p.Id != Process.GetCurrentProcess().Id && p.MainWindowHandle != IntPtr.Zero)
                    { exist = p.MainWindowHandle; break; }
                }
            }
            if (exist != IntPtr.Zero)
            {
                if (!string.IsNullOrEmpty(first)) Send(exist, first);
                ShowWindow(exist, 9);   // SW_RESTORE
                SetForegroundWindow(exist);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            BuildWindow();

            if (!string.IsNullOrEmpty(first))
                _form.Shown += (s, e) => Enqueue(first);

            Application.Run(_form);
        }

        private static string BuildPayload(string[] args)
        {
            if (args.Length == 0) return null;
            if (args[0].TrimStart().StartsWith("{")) return args[0];

            var sb = new StringBuilder();
            sb.Append("{\"zone\":\"").Append(Esc(args[0])).Append("\",");
            sb.Append("\"name\":\"").Append(Esc(args.Length > 1 ? args[1] : args[0])).Append("\",");
            sb.Append("\"uin\":\"").Append(Esc(args.Length > 2 ? args[2] : "")).Append("\",");
            sb.Append("\"cookies\":{}}");
            return sb.ToString();
        }

        private static void Send(IntPtr hWnd, string payload)
        {
            if (string.IsNullOrEmpty(payload)) return;
            byte[] bytes = Encoding.Unicode.GetBytes(payload + "\0");
            IntPtr p = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, p, bytes.Length);
                var cds = new COPYDATASTRUCT { dwData = (IntPtr)1, cbData = bytes.Length, lpData = p };
                SendMessage(hWnd, WM_COPYDATA, IntPtr.Zero, ref cds);
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        private static void BuildWindow()
        {
            LayoutState.LoadState();
            LayoutState.LoadConfig();
            _panelW = LayoutState.Clamp(LayoutState.PanelWidth);
            _form = new GameForm
            {
                Text = WinTitle,
                FormBorderStyle = FormBorderStyle.None,
                BackColor = Color.FromArgb(0x15, 0x1B, 0x23),
                StartPosition = FormStartPosition.CenterScreen,
                KeyPreview = true,
                Font = new Font("Microsoft YaHei UI", 9f),
                MinimumSize = new Size(760, 520)
            };

            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            const int chromeW = 16, chromeH = 80;
            int w = Math.Min(1920, wa.Width - chromeW);
            int h = (int)(w * 9.0 / 16.0);
            if (h > wa.Height - chromeH) { h = wa.Height - chromeH; w = (int)(h * 16.0 / 9.0); }
            _form.ClientSize = new Size(w, h + TabStrip.StripH);

            // 布局持久化：有保存的位置/尺寸就照着还原（前提是那块屏幕还在）
            if (LayoutState.IsWindowVisibleOnSomeScreen())
            {
                _form.StartPosition = FormStartPosition.Manual;
                _form.Bounds = LayoutState.Window;
            }

            _tabs = new TabStrip();
            _form.Controls.Add(_tabs);

            _vol = new VolumeFlyout();
            _form.Controls.Add(_vol);
            _tabs.BindFlyout(_vol);

            _menu = new OverflowMenu();
            _form.Controls.Add(_menu);
            _tabs.BindMenu(_menu);

            _bar = new BottomBar();
            _form.Controls.Add(_bar);
            _bar.SpeedChanged += ApplySpeed;
            _bar.PanelToggle += delegate { TogglePanel(!_panelOpen); };
            try
            {
                string sf = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "speed.txt");
                if (System.IO.File.Exists(sf))
                {
                    double f;
                    if (double.TryParse(System.IO.File.ReadAllText(sf).Trim(), out f)) _bar.Speed = f;
                }
            }
            catch { }

            // 上次若是异常退出，先把倍率复位再加钩子：
            // 高倍率下的崩溃会污染下一次加载，先确保这次是干净的 1x。
            CheckLastRunAbnormal();
            MarkRunning();

            // 游戏区留 5px 边框（就是窗口自己的颜色）：
            // 无边框窗口靠这圈边距来接收边缘拖动，否则鼠标全落在 IE 控件里，窗口改不了大小。
            _host = new Panel { BackColor = Color.Black };
            _form.Controls.Add(_host);
            _form.Resize += (s2, e2) => { LayoutHost(); SchedulePersist(); };
            _form.Move += (s2, e2) => SchedulePersist();

            // 外壳自身双缓冲：缩放窗口那一帧不会先刷底色再画内容，减少闪烁
            try
            {
                typeof(Control).GetProperty("DoubleBuffered",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .SetValue(_form, true, null);
            }
            catch { }

            // 辅助功能侧栏：外壳内、游戏区右侧之外的一列。展开时外壳加宽，
            // 游戏区尺寸完全不变（见 TogglePanel / LayoutHost）
            _panel = new AssistPanel();
            _form.Controls.Add(_panel);
            _clientWNoPanel = _form.ClientSize.Width;
            _panel.ResizeRequested = delegate(int want)
            {
                // 侧栏变宽/变窄：外壳同量增减，游戏区宽度保持不变
                if (!_panelOpen) return;
                int delta = want - _panelW;
                if (delta == 0) return;
                _panelW = want;
                try { _form.ClientSize = new Size(_form.ClientSize.Width + delta, _form.ClientSize.Height); }
                catch { }
                LayoutHost();
            };
            _panel.ResizeFinished = delegate
            {
                PersistLayout();
                LayoutState.SaveConfig(_panelW, _panelH);   // 拖完把宽度写回 panel.txt
            };

            _vol.BringToFront();

            _empty = new Label
            {
                Dock = DockStyle.Fill,
                Text = "没有打开的游戏标签\r\n在登录器里选一个区服，就会开一个新标签",
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.FromArgb(0x6E, 0x76, 0x81),
                BackColor = Color.FromArgb(0x0D, 0x11, 0x17)
            };
            _host.Controls.Add(_empty);


            _tabs.ActivateRequested += Activate;
            _tabs.CloseRequested += CloseTab;

            // 点完标签栏/工具栏，焦点要还给游戏。
            // 这是 ESC 能不能关掉"游戏内窗口"的关键：焦点留在外壳时，
            // 按键会被低级钩子截下来改成 PostMessage 投给 Flash，
            // 而 Flash 处理 ESC 依赖真实键盘状态，投递的消息它不认。
            _tabs.MouseUp += (s3, e3) => { GiveFocus(_active); if (_vol != null && !_vol.Visible) _vol.HidePanel(); };
            _bar.MouseUp += (s3, e3) => GiveFocus(_active);
            _form.MouseUp += (s3, e3) => GiveFocus(_active);

            _form.FitScreen(Screen.PrimaryScreen.WorkingArea);
            _form.Resize += (s, e) => _tabs.RefreshChrome();
            LayoutHost();

            // 注意：绝对不能把 ESC 绑成"关标签"。
            // ESC 是游戏里最常用的键（关弹窗/关面板），焦点偶尔回到外壳时
            // 就会把游戏标签直接关掉。关标签只保留 Ctrl+W、标签上的 × 、中键。
            _form.KeyDown += (s, e) =>
            {
                if (e.Control && e.KeyCode == Keys.Tab) { Cycle(e.Shift ? -1 : 1); return; }
                if (e.KeyCode == Keys.F5 && _active != null) { Reconnect(_active); return; }

                // 焦点意外落在外壳时，别把按键吞掉：先还给游戏，再补发这一次按键。
                if (_active != null)
                {
                    GiveFocus(_active);
                    ForwardKey(e.KeyCode, true);
                    ForwardKey(e.KeyCode, false);
                }
            };

            new FormHook(_form, payload => Enqueue(payload), DrainQueue, OnTabReady).Attach();
            _form.Shown += (s2, e2) => DrainQueue();

            // 关窗口＝关掉所有游戏进程，不留残兵
            _form.FormClosing += (s2, e2) =>
            {
                if (_tabs == null) return;

                // 只有"用户真的要关窗口"才需要确认；程序内部退出 / 已经确认过的不再问
                if (e2.CloseReason == CloseReason.UserClosing && !_confirmedClose)
                {
                    bool ok = ConfirmBox.Ask(_form, "关闭游戏窗口",
                        "关闭窗口会结束所有游戏标签。" + Environment.NewLine + "确定要关闭吗？", "关闭");
                    if (!ok) { e2.Cancel = true; return; }
                    _confirmedClose = true;
                }

                foreach (GameTab t in new List<GameTab>(_tabs.Tabs))
                {
                    t.Closing = true;
                    KillProc(t);
                }
                ClearRunning();
                Log("SHELL CLOSE");
            };

            Watchdog.Start(_form);
            InstallHotkeys();
            RefreshSpeedKey(true);   // 启动即读一次 settings.json 的 key_speedToggle

            _form.Activated += (s2, e2) => GiveFocus(_active);
            _form.MouseDown += (s2, e2) => { if (_vol != null) _vol.HidePanel(); if (_menu != null) _menu.HidePanel(); };

            // 界面状态持久化：恢复上次关闭时的侧栏开合状态
            RestorePanelState();

            // 药水数值：读 GameProc 写的状态文件（tt=总量 b/m/c=三档数量）
            _potionTimer = new Timer();
            _potionTimer.Interval = 1000;
            _potionTimer.Tick += delegate { PollPotionStatus(); };
            _potionTimer.Start();

            // panel.txt 热加载：记事本改完一保存，1 秒内生效，不用重启
            if (_panel != null)
            {
                _panel.SetIconSize(LayoutState.ClampIcon(LayoutState.IconSize));
                _panel.SetFontSizes(LayoutState.NumFont, LayoutState.DetailFont);
            }
            _panelCfgStamp = LayoutState.ConfigStamp;
            _panelCfgTimer = new Timer();
            _panelCfgTimer.Interval = 1000;
            _panelCfgTimer.Tick += delegate { PollPanelConfig(); };
            _panelCfgTimer.Start();
        }

        // ---------------- 界面状态持久化（UI state persistence） ----------------
        // 单独一个文件，不和启动器维护的 settings.json 抢写。
        // 现在只记侧栏开合；将来要记宽度/滚动位置等，都往这里加。

        private static void SavePanelState(bool open)
        {
            LayoutState.PanelOpen = open;
            LayoutState.PanelWidth = _panelW;
            PersistLayout();
        }

        private static Timer _persistTimer;

        private static Timer _potionTimer;

        /// <summary>读 binssist\potion.status，把数值交给侧栏卡片</summary>
        private static void PollPotionStatus()
        {
            try
            {
                if (_panel == null) return;
                string f = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    System.IO.Path.Combine("assist", "potion.status"));
                if (!System.IO.File.Exists(f)) return;
                string txt = "";
                using (var fs = new System.IO.FileStream(f, System.IO.FileMode.Open,
                           System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite))
                using (var sr = new System.IO.StreamReader(fs, Encoding.UTF8))
                    txt = sr.ReadToEnd();

                int tt = -1, b = 0, m = 0, c = 0;
                foreach (string kv in txt.Split(' '))
                {
                    int eq = kv.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = kv.Substring(0, eq), v = kv.Substring(eq + 1);
                    int n;
                    if (!int.TryParse(v, out n)) continue;
                    if (k == "tt") tt = n;
                    else if (k == "b") b = n;
                    else if (k == "m") m = n;
                    else if (k == "c") c = n;
                }
                if (tt >= 0) _panel.SetPotion(tt, b, m, c);
            }
            catch { }
        }

        private static Timer _panelCfgTimer;
        private static string _panelCfgStamp = "";

        /// <summary>
        /// panel.txt 热应用：用户改完保存 → 1 秒内重新读并重排。
        /// 只处理尺寸，不动窗口位置，避免手改配置把窗口挤走。
        /// </summary>
        private static void PollPanelConfig()
        {
            try
            {
                string stamp = LayoutState.ConfigStamp;
                if (stamp == _panelCfgStamp) return;
                _panelCfgStamp = stamp;

                int oldW = _panelW, oldH = _panelH;
                LayoutState.LoadConfig();
                _panelW = LayoutState.Clamp(LayoutState.PanelWidth);
                _panelH = LayoutState.PanelHeight;
                if (_panel != null)
                {
                    _panel.SetIconSize(LayoutState.ClampIcon(LayoutState.IconSize));
                    _panel.SetFontSizes(LayoutState.NumFont, LayoutState.DetailFont);
                }
                if (_panelW == oldW && _panelH == oldH) { PersistLayout(); return; }

                if (_panelOpen)
                {
                    int delta = _panelW - oldW;
                    if (delta != 0)
                    {
                        _form.SuspendLayout();
                        try { _form.ClientSize = new Size(_form.ClientSize.Width + delta, _form.ClientSize.Height); }
                        catch { }
                        LayoutHost();
                        _form.ResumeLayout(true);
                    }
                    else LayoutHost();
                }
                PersistLayout();
                Log("PANEL 配置已更新：宽=" + _panelW + " 高=" + (_panelH <= 0 ? "占满" : _panelH.ToString()));
            }
            catch { }
        }

        /// <summary>布局变动后 600ms 再写，避免拖动窗口时每帧写盘</summary>
        private static void SchedulePersist()
        {
            try
            {
                if (_persistTimer == null)
                {
                    _persistTimer = new Timer();
                    _persistTimer.Interval = 600;
                    _persistTimer.Tick += delegate
                    {
                        _persistTimer.Stop();
                        PersistLayout();
                    };
                }
                _persistTimer.Stop();
                _persistTimer.Start();
            }
            catch { }
        }

        /// <summary>把当前窗口位置/尺寸与侧栏状态一起落盘（节流：布局变动期间不狂写文件）</summary>
        private static void PersistLayout()
        {
            try
            {
                if (_form == null) return;
                int baseW = _form.ClientSize.Width - (_panelOpen ? _panelW : 0);
                LayoutState.Window = new Rectangle(_form.Left, _form.Top, baseW, _form.ClientSize.Height);
                LayoutState.PanelWidth = _panelW;
                LayoutState.PanelHeight = _panelH;
                LayoutState.PanelOpen = _panelOpen;
                LayoutState.SaveState();
            }
            catch { }
        }

        private static void RestorePanelState()
        {
            try
            {
                _panelW = LayoutState.Clamp(LayoutState.PanelWidth);
                if (!LayoutState.PanelOpen) return;
                if (_panel == null) return;
                TogglePanel(true);
                Log("PANEL 恢复上次状态：展开 宽=" + _panelW);
            }
            catch { }
        }

        /// <summary>
        /// 展开/收起辅助功能侧栏。
        /// 展开时外壳自己加宽 AssistPanel.PanelW，所以游戏区宽高都不变 ——
        /// 侧栏占的是 1920 右边额外的 232，而不是从 1920 里切一块。
        /// 加宽优先向右；右边不够就先把窗口左移，仍不够才受屏幕限制（此时才可能压到游戏区）。
        /// </summary>
        private static void TogglePanel(bool open)
        {
            if (_panel == null || _panelOpen == open) return;
            int pw = _panelW;
            _form.SuspendLayout();
            try
            {
                if (open)
                {
                    _clientWNoPanel = _form.ClientSize.Width;
                    Rectangle wa = Screen.FromControl(_form).WorkingArea;
                    int left = _form.PointToScreen(Point.Empty).X;
                    int want = _clientWNoPanel + pw + (Native.Edge * 2);
                    // 右边不够宽就把窗口整体左移，保证游戏区不被压缩
                    if (left + want > wa.Right - 4)
                    {
                        int shift = left + want - (wa.Right - 4);
                        _form.Left = Math.Max(wa.Left + 4, _form.Left - shift);
                    }
                    _panelOpen = true;
                    if (_tabs != null) _tabs.RightInset = pw;
                    _form.ClientSize = new Size(_form.ClientSize.Width + pw, _form.ClientSize.Height);
                }
                else
                {
                    // 关键顺序：先把侧栏藏掉并把占位清零，再缩窗口。
                    // 反过来的话，缩窗口那一帧侧栏还在旧位置，会被挤进可视区闪一下。
                    _panel.Visible = false;
                    _panel.Bounds = new Rectangle(0, 0, 0, 0);
                    _panelOpen = false;
                    if (_tabs != null) _tabs.RightInset = 0;
                    int back = _clientWNoPanel > 0 ? _clientWNoPanel : _form.ClientSize.Width - pw;
                    _form.ClientSize = new Size(back, _form.ClientSize.Height);
                }
            }
            catch { }
            if (_bar != null) _bar.PanelOn = open;
            LayoutHost();
            if (open)
            {
                // 位置算好之后再显示：避免先出现在旧位置再跳动
                _panel.Visible = true;
                _panel.BringToFront();
            }
            _form.ResumeLayout(true);
            _host.Invalidate(true);
            SavePanelState(open);
        }

        /// <summary>游戏区跟随窗口大小，四周留出 5px 给窗口缩放用</summary>
        private static void LayoutHost()
        {
            if (_form == null || _host == null) return;
            const int m = Native.Edge;
            int pw = _panelOpen ? _panelW : 0;
            int w = _form.ClientSize.Width - m * 2 - pw;
            int h = _form.ClientSize.Height - TabStrip.StripH - BottomBar.BarH - m;
            if (w < 1) w = 1;
            if (h < 1) h = 1;
            _host.Bounds = new Rectangle(m, TabStrip.StripH, w, h);
            if (_panel != null && _panelOpen)
            {
                // 从窗口顶部一直到最底：侧栏是独立一列，上方不再留标签栏残条。
                // 左边再让出和窗口边距一样宽的一条缝：侧栏的左边缘线就不会压在游戏画面上。
                const int gap = Native.Edge;
                int panelTop = 0;
                int avail = Math.Max(80, _form.ClientSize.Height - panelTop);
                // panel.txt 的高=0 时占满；否则按给定高度，超出可用高度就自动收敛
                int panelH = _panelH <= 0 ? avail : Math.Min(_panelH, avail);
                _panel.Bounds = new Rectangle(m + w + gap, panelTop, Math.Max(60, pw - gap), panelH);

                // 侧栏一开，游戏窗口必须显式重排一次（跨进程窗口不归 WinForms 管，
                // 只改父容器尺寸时它可能还留着旧尺寸，看起来就像被侧栏压住）
                if (_tabs != null)
                    foreach (GameTab t in _tabs.Tabs) LayoutChild(t);
            }
            if (_bar != null)
                _bar.Bounds = new Rectangle(m, TabStrip.StripH + h,
                                           w, Math.Min(BottomBar.BarH, _form.ClientSize.Height - TabStrip.StripH - h));


            // 每个标签的容器铺满游戏区，里面的子进程窗口要自己跟着改大小
            // （跨进程子窗口不归 WinForms 管，只能逐个 SetWindowPos）
            if (_tabs == null) return;
            foreach (GameTab t in _tabs.Tabs)
            {
                if (t.Host == null) continue;
                t.Host.Bounds = new Rectangle(0, 0, w, h);
                LayoutChild(t);
            }
        }

        private static void LayoutChild(GameTab t)
        {
            if (t == null || t.Child == IntPtr.Zero || t.Host == null) return;
            int w = Math.Max(1, t.Host.ClientSize.Width);
            int h = Math.Max(1, t.Host.ClientSize.Height);
            Native.SetWindowPos(t.Child, IntPtr.Zero, 0, 0, w, h,
                Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }

        /// <summary>
        /// 游戏内容现在在别的进程里，键盘全落在子窗口上，本窗体的 KeyDown 根本收不到。
        /// 所以装一个低级键盘钩子，仅当本窗口（含其子窗口）是前台时才接管几个全局快捷键。
        /// </summary>
        private static Native.LowLevelKeyboardProc _kbProc;

        private static void InstallHotkeys()
        {
            _kbProc = KbHook;
            Native.SetWindowsHookEx(13, _kbProc, IntPtr.Zero, 0);   // WH_KEYBOARD_LL
        }

        [DllImport("user32.dll")]
        private static extern int GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

        /// <summary>
        /// 当前按键会不会落在我们外壳自己身上（而不是游戏子进程）。
        /// 用 GetGUIThreadInfo 查前台线程的焦点窗口，再看它属于哪个进程 ——
        /// GetFocus() 只对调用线程有效，从钩子里调永远是 0，不能用。
        /// </summary>
        private static bool FocusInShell()
        {
            try
            {
                if (_form == null || _form.IsDisposed) return false;
                IntPtr fg = Native.GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                bool mine = (fg == _form.Handle) || (Native.GetAncestor(fg, 2) == _form.Handle);
                if (!mine) return false;

                uint fgPid;
                int tid = GetWindowThreadProcessId(fg, out fgPid);
                if (tid == 0) return false;
                var gi = new GUITHREADINFO();
                gi.cbSize = Marshal.SizeOf(typeof(GUITHREADINFO));
                if (!GetGUIThreadInfo(tid, ref gi)) return false;

                // hwndFocus == 0 说明前台线程（我们）已经没有焦点窗口，
                // 焦点其实在别的进程 —— 也就是游戏子进程手里。
                // 这里必须返回 false，否则每个键都会被当成"焦点在外壳"而截获转发，
                // 结果就是游戏里 ESC 关不掉窗口（投递的消息 Flash 不认）。
                if (gi.hwndFocus == IntPtr.Zero) return false;
                uint pid;
                GetWindowThreadProcessId(gi.hwndFocus, out pid);
                return pid == (uint)Process.GetCurrentProcess().Id;
            }
            catch { return false; }
        }

        // 低级键盘钩子里 GetKeyState 取不到修饰键的状态（不同输入队列），
        // 必须自己在钩子里跟踪修饰键：低级钩子里 GetKeyState 拿不到别的输入队列的状态。
        // Alt / Win 也要跟，不然没法判断"这键是不是系统组合键"。
        private static bool _ctrlDown, _shiftDown, _altDown, _winDown;

        private const int VK_ALT = 0x12, VK_LALT = 0xA4, VK_RALT = 0xA5;
        private const int VK_LWIN = 0x5B, VK_RWIN = 0x5C;

        private static IntPtr KbHook(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0)
                {
                    int msg = wParam.ToInt32();
                    bool down = (msg == 0x0100 || msg == 0x0104);   // KEYDOWN / SYSKEYDOWN
                    bool up = (msg == 0x0101 || msg == 0x0105);     // KEYUP / SYSKEYUP

                    if (down || up)
                    {
                        int mvk = Marshal.ReadInt32(lParam);
                        // 只记录修饰键、永不拦截：Alt 单独按下就放行，
                        // Alt+Tab / Win+D 这类系统组合键才能到得了系统。
                        // 注意：真实键盘按修饰键时，低级钩子给的是"左右"具体键码
                        // （Ctrl=0xA2/0xA3、Shift=0xA0/0xA1、Alt=0xA4/0xA5），
                        // 只认 0x11/0x10/0x12 的话状态永远记录不到，组合键就失效。
                        if (mvk == 0x11 || mvk == 0xA2 || mvk == 0xA3) { _ctrlDown = down; return Native.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam); }
                        if (mvk == 0x10 || mvk == 0xA0 || mvk == 0xA1) { _shiftDown = down; return Native.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam); }
                        if (mvk == VK_ALT || mvk == VK_LALT || mvk == VK_RALT) { _altDown = down; return Native.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam); }
                        if (mvk == VK_LWIN || mvk == VK_RWIN) { _winDown = down; return Native.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam); }

                        IntPtr fg = Native.GetForegroundWindow();
                        bool mine = fg != IntPtr.Zero && _form != null && !_form.IsDisposed
                                    && (fg == _form.Handle || Native.GetAncestor(fg, 2) == _form.Handle);

                        if (mine && down)
                        {
                            bool ctrl = _ctrlDown;
                            bool shift = _shiftDown;

                            // 变速快捷键优先：用户可能配了 Alt+某键，
                            // 所以要先于"Alt/Win 放行"这条规则判断。
                            RefreshSpeedKey(false);
                            if (IsSpeedKey(mvk, ctrl, _altDown, shift, _winDown))
                            {
                                ToggleSpeed();
                                return (IntPtr)1;
                            }

                            // 带 Alt / Win 的组合键一律交还系统：
                            // Alt+Tab、Alt+F4、Win+D、Win+数字……我们不能吞。
                            if (_altDown || _winDown) return Native.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
                            // Ctrl+Esc（开始菜单）和 Ctrl+Shift+Esc（任务管理器）同理
                            if (ctrl && (mvk == 0x1B || (shift && mvk == 0x1B))) return Native.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);

                            if (mvk == 0x74) { Reconnect(_active); return (IntPtr)1; }                 // F5
                            if (ctrl && mvk == 0x09) { Cycle(shift ? -1 : 1); return (IntPtr)1; }        // Ctrl+Tab

                            // 点到标签栏/工具栏后焦点会留在外壳里，游戏就再也收不到键盘。
                            // 这里兜底：只要焦点还在我们自己的进程里，就把这次按键投给游戏。
                            if (_active != null && FocusInShell())
                            {
                                if (mvk == 0x1B) Log("KEY ESC 被外壳截获并转发（焦点在外壳里）");
                                ForwardKey(mvk, true);
                                GiveFocus(_active);    // 立刻把焦点还给游戏，下一次就是原生按键
                                return (IntPtr)1;      // 吞掉，避免外壳再处理一遍
                            }
                        }
                        else if (mine && up && _active != null
                                 && !_altDown && !_winDown && !_ctrlDown && FocusInShell())
                        {
                            // 按下被我们吞掉了，抬起也要补投给游戏，否则按键会"卡住"（人物一直走）
                            ForwardKey(Marshal.ReadInt32(lParam), false);
                            return (IntPtr)1;
                        }
                    }
                }
            }
            catch { }
            return Native.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        /// <summary>子进程报告“我的窗口好了”</summary>
        // ---- 运行状态标记：用来判断上一次是不是异常退出 ----
        private static string StateFile
        {
            get { return System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "run-state.txt"); }
        }

        /// <summary>上一次的宿主进程是否还没被正常关掉（被强杀/崩溃）</summary>
        private static void CheckLastRunAbnormal()
        {
            try
            {
                string f = StateFile;
                if (!System.IO.File.Exists(f)) return;

                string text = System.IO.File.ReadAllText(f).Trim();
                int pid;
                if (int.TryParse(text, out pid) && pid > 0)
                {
                    // 那个进程还活着 → 是另一个窗口在跑，别动它的状态
                    try
                    {
                        System.Diagnostics.Process p = System.Diagnostics.Process.GetProcessById(pid);
                        if (p != null && !p.HasExited) { Log("STATE 另一个窗口在运行 pid=" + pid + "，跳过复位"); return; }
                    }
                    catch { /* 进程已退出 */ }
                }

                Log("STATE 上次异常退出（残留 pid=" + text + "），倍率复位为 1.0x");
                if (_bar != null && Math.Abs(_bar.Speed - 1.0) > 0.001)
                {
                    _bar.Speed = 1.0;
                    ApplySpeed(1.0);       // 触发 speed.txt 重写 + 广播
                }
            }
            catch (Exception ex) { Log("STATE 检查失败 " + ex.Message); }
        }

        private static void MarkRunning()
        {
            try
            {
                System.IO.File.WriteAllText(StateFile,
                    System.Diagnostics.Process.GetCurrentProcess().Id.ToString());
            }
            catch { }
        }

        private static void ClearRunning()
        {
            try { if (System.IO.File.Exists(StateFile)) System.IO.File.Delete(StateFile); }
            catch { }
        }

        // ================= 变速记忆 + 快捷键 =================

        /// <summary>
        /// 快捷键切回去的目标倍率。规则（用户定）：
        ///   · 每次启动重置为 2.0（所以是内存变量，不落盘）
        ///   · 任何一次把倍率设成"非 1.0"的操作（手动点按钮 / 自定义 / 快捷键）都会更新它
        ///   · 快捷键只做 toggle：当前不是 1.0 就回 1.0，当前是 1.0 就跳到这个记忆值
        /// </summary>
        private static double _speedMemory = 2.0;

        // 从 settings.json 解析出来的快捷键（默认 Space）
        private static int _skVk = 0x20;
        private static bool _skCtrl, _skAlt, _skShift, _skWin;
        private static DateTime _cfgCheckedAt = DateTime.MinValue;
        private static DateTime _cfgStamp = DateTime.MinValue;

        private const int VK_CTRL = 0x11, VK_SHIFT = 0x10;
        private const int VK_LCONTROL = 0xA2, VK_RCONTROL = 0xA3;
        private const int VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1;
        private const int VK_ALT2 = 0x12, VK_LALT2 = 0xA4, VK_RALT2 = 0xA5;
        private const int VK_LWIN2 = 0x5B, VK_RWIN2 = 0x5C;

        /// <summary>把 "Ctrl+Alt+S" / "Space" / "F9" 这类字符串解析成 vk + 修饰键</summary>
        private static void ParseSpeedKey(string combo)
        {
            int vk = 0x20;              // 解析失败就退回 Space
            bool ctrl = false, alt = false, shift = false, win = false;
            if (!string.IsNullOrEmpty(combo))
            {
                string[] parts = combo.Split('+');
                bool ok = true;
                for (int i = 0; i < parts.Length; i++)
                {
                    string t = parts[i].Trim();
                    if (t.Length == 0) continue;
                    string low = t.ToLowerInvariant();
                    if (low == "ctrl" || low == "control") { ctrl = true; continue; }
                    if (low == "alt") { alt = true; continue; }
                    if (low == "shift") { shift = true; continue; }
                    if (low == "win" || low == "meta") { win = true; continue; }
                    int v = KeyNameToVk(low);
                    if (v == 0) { ok = false; break; }
                    vk = v;
                }
                if (!ok) { vk = 0x20; ctrl = alt = shift = win = false; }
            }
            _skVk = vk; _skCtrl = ctrl; _skAlt = alt; _skShift = shift; _skWin = win;
            Log("SPEED 快捷键 = " + (combo ?? "") + "  vk=0x" + vk.ToString("X2")
                + (ctrl ? " +Ctrl" : "") + (alt ? " +Alt" : "") + (shift ? " +Shift" : "") + (win ? " +Win" : ""));
        }

        private static int KeyNameToVk(string name)
        {
            if (name.Length == 1)
            {
                char c = name[0];
                if (c >= 'a' && c <= 'z') return 0x41 + (c - 'a');
                if (c >= '0' && c <= '9') return 0x30 + (c - '0');
                switch (c)
                {
                    case '`': return 0xC0;
                    case '-': return 0xBD;
                    case '=': return 0xBB;
                    case '[': return 0xDB;
                    case ']': return 0xDD;
                    case '\\': return 0xDC;
                    case ';': return 0xBA;
                    case '\'': return 0xDE;
                    case ',': return 0xBC;
                    case '.': return 0xBE;
                    case '/': return 0xBF;
                }
                return 0;
            }
            if (name.Length >= 2 && name[0] == 'f')
            {
                int n;
                if (int.TryParse(name.Substring(1), out n) && n >= 1 && n <= 24) return 0x6F + n;
                return 0;
            }
            switch (name)
            {
                case "space": return 0x20;
                case "tab": return 0x09;
                case "enter": case "return": return 0x0D;
                case "esc": case "escape": return 0x1B;
                case "backspace": return 0x08;
                case "insert": return 0x2D;
                case "delete": case "del": return 0x2E;
                case "home": return 0x24;
                case "end": return 0x23;
                case "pageup": return 0x21;
                case "pagedown": return 0x22;
                case "up": return 0x26;
                case "down": return 0x28;
                case "left": return 0x25;
                case "right": return 0x27;
                case "capslock": return 0x14;
                case "printscreen": return 0x2C;
                case "pause": return 0x13;
                case "numlock": return 0x90;
            }
            return 0;
        }

        /// <summary>重新读 settings.json 里的 key_speedToggle（最多每秒查一次文件时间戳）</summary>
        private static void RefreshSpeedKey(bool force)
        {
            try
            {
                DateTime now = DateTime.UtcNow;
                if (!force && (now - _cfgCheckedAt).TotalMilliseconds < 1000) return;
                _cfgCheckedAt = now;

                string path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json");
                if (!System.IO.File.Exists(path)) { if (force) ParseSpeedKey("Space"); return; }
                DateTime stamp = System.IO.File.GetLastWriteTimeUtc(path);
                if (!force && stamp == _cfgStamp) return;
                _cfgStamp = stamp;

                string raw = System.IO.File.ReadAllText(path);
                string key = "key_speedToggle";
                int i = raw.IndexOf("\"" + key + "\"");
                if (i < 0) { ParseSpeedKey("Space"); return; }
                int colon = raw.IndexOf(':', i);
                if (colon < 0) { ParseSpeedKey("Space"); return; }
                int q1 = raw.IndexOf('"', colon);
                if (q1 < 0) { ParseSpeedKey("Space"); return; }
                int q2 = raw.IndexOf('"', q1 + 1);
                if (q2 < 0) { ParseSpeedKey("Space"); return; }
                ParseSpeedKey(raw.Substring(q1 + 1, q2 - q1 - 1));
            }
            catch { }
        }

        /// <summary>快捷键动作：在 1.0 和记忆值之间切换</summary>
        private static void ToggleSpeed()
        {
            if (_bar == null) return;
            double cur = _bar.Speed;
            double target = Math.Abs(cur - 1.0) < 0.001 ? _speedMemory : 1.0;
            if (target < 0.1) target = 0.1;
            if (target > 20) target = 20;
            _bar.Speed = target;
            ApplySpeed(target);
            Log("SPEED 快捷键切换 -> x" + target.ToString("0.0")
                + "（记忆 x" + _speedMemory.ToString("0.0") + "）");
        }

        /// <summary>当前这次按键是不是配置的变速快捷键</summary>
        private static bool IsSpeedKey(int vk, bool ctrl, bool alt, bool shift, bool win)
        {
            if (vk != _skVk) return false;
            return ctrl == _skCtrl && alt == _skAlt && shift == _skShift && win == _skWin;
        }

        /// <summary>把倍率广播给所有子进程，并记到 speed.txt</summary>
        private static void ApplySpeed(double f)
        {
            // 任何一次"设成非 1.0"都要更新记忆值，手动点击/自定义/快捷键都走这里
            if (Math.Abs(f - 1.0) > 0.0001) _speedMemory = f;
            try
            {
                System.IO.File.WriteAllText(
                    System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "speed.txt"),
                    f.ToString("0.0"));
            }
            catch { }

            int n = 0;
            foreach (GameTab t in _tabs.Tabs)
            {
                if (t.Child == IntPtr.Zero) continue;
                Native.PostMessage(t.Child, WM_SPEED, (IntPtr)(int)(f * 1000), IntPtr.Zero);
                n++;
            }
            Log("SPEED x" + f.ToString("0.0") + " -> " + n + " 个标签");
        }

        private static void OnTabReady(int token, IntPtr child)
        {
            GameTab tab = null;
            foreach (GameTab t in _tabs.Tabs)
            {
                if (t.Token == token) { tab = t; break; }
            }
            if (tab == null) { Log("READY unknown token " + token); return; }

            tab.Child = child;
            tab.Ready = true;
            Log("READY " + tab.Zone + " hwnd=" + child.ToInt32());
            try { Watchdog.Bind(tab.Proc, child); } catch { }
            if (_bar != null)
                Native.PostMessage(child, WM_SPEED, (IntPtr)(int)(_bar.Speed * 1000), IntPtr.Zero);
            LayoutChild(tab);
            if (tab.Overlay != null) tab.Overlay.Visible = false;
            if (tab == _active && tab.Host != null) tab.Host.BringToFront();
        }

        /// <summary>窗口级拦截：边缘缩放 + WM_COPYDATA</summary>
        private sealed class FormHook : NativeWindow
        {
            private readonly Form _f;
            private readonly Action<string> _onPayload;
            private readonly Action _onNewTab;
            private readonly Action<int, IntPtr> _onReady;

            public FormHook(Form f, Action<string> onPayload, Action onNewTab, Action<int, IntPtr> onReady)
            {
                _f = f;
                _onPayload = onPayload;
                _onNewTab = onNewTab;
                _onReady = onReady;
            }

            public void Attach() { AssignHandle(_f.Handle); }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == Native.WM_NCHITTEST)
                {
                    Point sp = Native.ScreenPoint(m.LParam);
                    int hit = Native.EdgeHit(_f.Bounds, sp, Native.Edge);
                    if (hit != 0) { m.Result = (IntPtr)hit; return; }
                }
                else if (m.Msg == WM_NEWTAB)
                {
                    try { if (_onNewTab != null) _onNewTab(); }
                    catch { }
                    m.Result = IntPtr.Zero;
                    return;
                }
                else if (m.Msg == WM_CLOSETAB)
                {
                    int tk = m.WParam.ToInt32();
                    GameTab hit = null;
                    foreach (GameTab t in _tabs.Tabs) if (t.Token == tk) { hit = t; break; }
                    if (hit != null) CloseTab(hit);
                    return;
                }
                else if (m.Msg == WM_TABREADY)
                {
                    try { if (_onReady != null) _onReady(m.LParam.ToInt32(), m.WParam); }
                    catch { }
                    m.Result = IntPtr.Zero;
                    return;
                }
                else if (m.Msg == WM_COPYDATA)
                {
                    try
                    {
                        var cds = (COPYDATASTRUCT)Marshal.PtrToStructure(m.LParam, typeof(COPYDATASTRUCT));
                        string s = Marshal.PtrToStringUni(cds.lpData);
                        if (!string.IsNullOrEmpty(s) && _onPayload != null) _onPayload(s);
                    }
                    catch { }
                    m.Result = (IntPtr)1;
                    return;
                }
                base.WndProc(ref m);
            }
        }

        /// <summary>处理登录器投递到 queue 目录的标签请求</summary>
        private static void DrainQueue()
        {
            try
            {
                string dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "queue");
                if (!System.IO.Directory.Exists(dir)) return;
                string[] files = System.IO.Directory.GetFiles(dir, "*.json");
                Array.Sort(files, StringComparer.Ordinal);
                foreach (string f in files)
                {
                    string payload = null;
                    try { payload = System.IO.File.ReadAllText(f, Encoding.UTF8); }
                    catch { }
                    try { System.IO.File.Delete(f); } catch { }
                    if (!string.IsNullOrEmpty(payload)) Enqueue(payload);
                }
            }
            catch { }
        }

        /// <summary>加号：把登录器叫到前面来选区服</summary>
        private static void ShowLauncher()
        {
            IntPtr h = FindWindow(null, LauncherTitle);
            if (h != IntPtr.Zero)
            {
                if (IsIconic(h)) ShowWindow(h, 9);
                SetForegroundWindow(h);
                return;
            }
            try
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                var psi = new ProcessStartInfo(System.IO.Path.Combine(dir, "ALauncher.exe"));
                psi.WorkingDirectory = dir;
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开登录器失败：" + ex.Message, "错误");
            }
        }

        private static void Cycle(int dir)
        {
            if (_tabs.Tabs.Count == 0) return;
            int i = _tabs.Tabs.IndexOf(_active);
            i = (i + dir + _tabs.Tabs.Count) % _tabs.Tabs.Count;
            Activate(_tabs.Tabs[i]);
        }

        /// <summary>把每个标签的加载状态写到 bin\gamehost.log，出问题时有据可查</summary>
        internal static void Log(string s)
        {
            try
            {
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gamehost.log"),
                    DateTime.Now.ToString("HH:mm:ss.fff ") + s + "\r\n", Encoding.UTF8);
            }
            catch { }
        }

        /// <summary>收到开标签请求就立刻开（不排队、不分批）</summary>
        private static void Enqueue(string payload)
        {
            if (string.IsNullOrEmpty(payload)) return;
            AddTab(payload);
        }

        private static void AddTab(string payload)
        {
            string zone = Field(payload, "zone");
            string name = Field(payload, "name");
            string uin = Field(payload, "uin");
            if (string.IsNullOrEmpty(zone)) return;

            // 同一个区服 + 同一个账号已经开着就切过去
            foreach (GameTab t in _tabs.Tabs)
            {
                if (t.Zone == zone && t.Uin == uin) { Activate(t); return; }
            }

            Dictionary<string, string> ck = ParseCookies(payload);
            Log("ADD zone=" + zone + " uin=" + uin + " cookies=" + ck.Count);

            var tab = new GameTab();
            tab.Zone = zone;
            tab.Name = string.IsNullOrEmpty(name) ? zone : name;
            tab.Uin = uin;
            tab.Cookies = ck;
            tab.Token = ++_tokenSeq;

            // 容器：子进程的窗口会被塞进这里
            tab.Host = new Panel();
            tab.Host.BackColor = Color.Black;
            tab.Host.Bounds = new Rectangle(0, 0,
                Math.Max(1, _host.ClientSize.Width), Math.Max(1, _host.ClientSize.Height));

            tab.Overlay = new Label();
            tab.Overlay.Dock = DockStyle.Fill;
            tab.Overlay.TextAlign = ContentAlignment.MiddleCenter;
            tab.Overlay.ForeColor = Color.FromArgb(0x8B, 0x94, 0x9E);
            tab.Overlay.BackColor = Color.FromArgb(0x0D, 0x11, 0x17);
            tab.Overlay.Text = "正在启动游戏进程…";
            tab.Host.Controls.Add(tab.Overlay);

            _host.Controls.Add(tab.Host);
            _tabs.Add(tab);
            Activate(tab);
            _empty.Visible = false;

            // IE 的 cookie 库是整个用户共享的，先写一遍（子进程启动后自己还会再写一遍）
            WriteCookies(tab);
            Launch(tab);
        }

        /// <summary>拉起一个标签自己的游戏进程</summary>
        private static void Launch(GameTab tab)
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string exe = System.IO.Path.Combine(dir, "GameProc.exe");
            if (!System.IO.File.Exists(exe))
            {
                Log("MISSING GameProc.exe");
                Overlay(tab, "缺少 GameProc.exe");
                return;
            }

            var psi = new ProcessStartInfo(exe);
            psi.WorkingDirectory = dir;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.Arguments = "--parent=" + tab.Host.Handle.ToInt32()
                          + " --notify=" + _form.Handle.ToInt32()
                          + " --token=" + tab.Token
                          + " --zone=" + tab.Zone
                          + " --uin=" + tab.Uin
                          + " --ck=" + EncodeCookies(tab.Cookies, tab.Uin);

            try
            {
                Process p = Process.Start(psi);
                tab.Proc = p;
                tab.Ready = false;
                tab.Closing = false;
                tab.Child = IntPtr.Zero;
                Log("SPAWN " + tab.Zone + " pid=" + p.Id);
                p.EnableRaisingEvents = true;
                int pid = p.Id;
                p.Exited += delegate { OnProcExit(tab, pid); };
            }
            catch (Exception ex)
            {
                Log("SPAWN FAIL " + ex.Message);
                Overlay(tab, "启动游戏进程失败\r\n" + ex.Message);
            }
        }

        private static void Overlay(GameTab tab, string text)
        {
            if (tab == null || tab.Overlay == null) return;
            tab.Overlay.Text = text;
            tab.Overlay.Visible = true;
            tab.Overlay.BringToFront();
        }

        private static void OnProcExit(GameTab tab, int pid)
        {
            try
            {
                if (_form == null || _form.IsDisposed) return;
                _form.BeginInvoke((MethodInvoker)delegate { HandleProcExit(tab, pid); });
            }
            catch { }
        }

        private static void HandleProcExit(GameTab tab, int pid)
        {
            // 已经被新进程替掉（F5 重连）就不管了
            if (tab.Proc != null && tab.Proc.Id != pid) return;
            tab.Ready = false;
            tab.Child = IntPtr.Zero;
            if (tab.Closing) return;
            if (!_tabs.Tabs.Contains(tab)) return;
            Log("EXIT " + tab.Zone + " pid=" + pid);

            // 游戏进程在非主动关闭、也非 F5 重连的情况下退出 = 崩溃。
            // 把倍率降回 1x，避免同一个高倍率连着把后续加载也带崩。
            if (_bar != null && Math.Abs(_bar.Speed - 1.0) > 0.001)
            {
                Log("SPEED 游戏进程异常退出，倍率从 x" + _bar.Speed.ToString("0.0") + " 复位为 1.0x");
                _bar.Speed = 1.0;
                ApplySpeed(1.0);
            }
            Overlay(tab, "游戏进程已退出\r\n按 F5 重新连接");
        }

        private static void Activate(GameTab tab)
        {
            _active = tab;
            _tabs.Active = tab;
            if (tab == null) { if (_form != null) _form.Text = WinTitle; return; }
            // 不用 Visible=false：隐藏窗口会让 Flash 停止渲染，后台的号会掉线。
            // 只用 z 序把它压到最下面，窗口仍然“可见”，游戏照常跑。
            if (tab.Host != null) tab.Host.BringToFront();
            GiveFocus(tab);
            _form.Text = WinTitle + " - " + tab.Name;
        }

        /// <summary>键盘焦点在子进程手里，得提醒它一下（否则切回来打不了字）</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct GUITHREADINFO
        {
            public int cbSize;
            public int flags;
            public IntPtr hwndActive;
            public IntPtr hwndFocus;
            public IntPtr hwndCapture;
            public IntPtr hwndMenuOwner;
            public IntPtr hwndMoveSize;
            public IntPtr hwndCaret;
            public Rectangle rcCaret;
        }

        [DllImport("user32.dll")]
        private static extern bool GetGUIThreadInfo(int threadId, ref GUITHREADINFO info);

        [DllImport("user32.dll")]
        private static extern int GetWindowThreadProcessId(IntPtr hwnd, IntPtr pid);

        /// <summary>找子进程里真正持有键盘焦点的那个窗口（通常就是 IE 的 Internet Explorer_Server）</summary>
        private static IntPtr ChildFocusWnd(GameTab tab)
        {
            if (tab == null || tab.Child == IntPtr.Zero) return IntPtr.Zero;
            try
            {
                int tid = GetWindowThreadProcessId(tab.Child, IntPtr.Zero);
                if (tid == 0) return IntPtr.Zero;
                var gi = new GUITHREADINFO();
                gi.cbSize = Marshal.SizeOf(typeof(GUITHREADINFO));
                if (GetGUIThreadInfo(tid, ref gi) && gi.hwndFocus != IntPtr.Zero) return gi.hwndFocus;
            }
            catch { }
            return tab.Child;
        }

        /// <summary>把按键直接投给游戏窗口（焦点被外壳拿走时用来兜底）</summary>
        private static void ForwardKey(Keys key, bool down)
        {
            ForwardKey((int)key, down);
        }

        private static void ForwardKey(int vk, bool down)
        {
            GameTab tab = _active;
            if (tab == null || tab.Child == IntPtr.Zero) return;
            IntPtr target = ChildFocusWnd(tab);
            if (target == IntPtr.Zero) target = tab.Child;
            Native.PostMessage(target, down ? 0x0100 : 0x0101, (IntPtr)vk, IntPtr.Zero);
        }

        private static void GiveFocus(GameTab tab)
        {
            if (tab == null || tab.Child == IntPtr.Zero) return;
            Native.PostMessage(tab.Child, WM_FOCUS, IntPtr.Zero, IntPtr.Zero);
        }

        private static void CloseTab(GameTab tab)
        {
            if (tab == null) return;
            Log("CLOSE " + tab.Zone);
            tab.Closing = true;
            KillProc(tab);

            _tabs.Remove(tab);
            if (tab.Host != null)
            {
                _host.Controls.Remove(tab.Host);
                try { tab.Host.Dispose(); } catch { }
                tab.Host = null;
            }

            if (_tabs.Tabs.Count == 0)
            {
                _active = null;
                _tabs.Active = null;
                _empty.Visible = true;
                _form.Text = WinTitle;
                return;
            }
            if (_active == tab) Activate(_tabs.Tabs[_tabs.Tabs.Count - 1]);
        }

        private static void KillProc(GameTab tab)
        {
            try
            {
                if (tab.Proc != null && !tab.Proc.HasExited) tab.Proc.Kill();
            }
            catch { }
            tab.Proc = null;
        }

        /// <summary>F5：杀掉进程重开一个（Flash 崩了也能救回来）</summary>
        private static void Reconnect(GameTab tab)
        {
            if (tab == null) return;
            tab.Closing = true;
            KillProc(tab);
            tab.Closing = false;
            tab.Child = IntPtr.Zero;
            tab.Ready = false;

            Log("RECONNECT " + tab.Zone);
            Overlay(tab, "正在重新连接…");
            WriteCookies(tab);
            Launch(tab);
        }

        /// <summary>把标签的 cookie 打包传给子进程（base64，避免命令行引号问题）</summary>
        private static string EncodeCookies(Dictionary<string, string> ck, string uin)
        {
            var sb = new StringBuilder();
            if (ck != null)
            {
                foreach (KeyValuePair<string, string> kv in ck)
                {
                    if (string.IsNullOrEmpty(kv.Key) || string.IsNullOrEmpty(kv.Value)) continue;
                    sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\n');
                }
            }
            if (!string.IsNullOrEmpty(uin))
            {
                sb.Append("uin=").Append(uin).Append('\n');
                sb.Append("fake_id=").Append(uin).Append('\n');
            }
            sb.Append("skey=@cWv1f4n5gvvss\n");
            sb.Append("p_skey=@cWv1f4n5gvvss\n");
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(sb.ToString()));
        }

        /// <summary>把这个标签的会话写进系统 WinINET（必须持久化，否则会话 cookie 会被清）</summary>
        private static void WriteCookies(GameTab tab)
        {
            const string EXP = "; path=/; expires=Thu, 31 Dec 2099 23:59:59 GMT";
            try
            {
                foreach (KeyValuePair<string, string> kv in tab.Cookies)
                {
                    if (string.IsNullOrEmpty(kv.Key) || string.IsNullOrEmpty(kv.Value)) continue;
                    InternetSetCookie("https://game.huoying.qq.com/", null, kv.Key + "=" + kv.Value + EXP);
                }
                if (!string.IsNullOrEmpty(tab.Uin))
                {
                    InternetSetCookie("https://game.huoying.qq.com/", null, "uin=" + tab.Uin + EXP);
                    InternetSetCookie("https://game.huoying.qq.com/", null, "fake_id=" + tab.Uin + EXP);
                }
                InternetSetCookie("https://game.huoying.qq.com/", null, "skey=@cWv1f4n5gvvss" + EXP);
                InternetSetCookie("https://game.huoying.qq.com/", null, "p_skey=@cWv1f4n5gvvss" + EXP);
            }
            catch { }
        }

        private static Dictionary<string, string> ParseCookies(string json)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int i = json.IndexOf("\"cookies\"");
            if (i < 0) return d;
            int start = json.IndexOf('{', i);
            if (start < 0) return d;
            int depth = 0, end = -1;
            for (int j = start; j < json.Length; j++)
            {
                if (json[j] == '{') depth++;
                else if (json[j] == '}') { depth--; if (depth == 0) { end = j; break; } }
            }
            if (end < 0) return d;
            string body = json.Substring(start + 1, end - start - 1);

            int idx = 0;
            while (idx < body.Length)
            {
                int q1 = body.IndexOf('"', idx);
                if (q1 < 0) break;
                int q2 = body.IndexOf('"', q1 + 1);
                if (q2 < 0) break;
                string key = body.Substring(q1 + 1, q2 - q1 - 1);

                int colon = body.IndexOf(':', q2);
                if (colon < 0) break;
                int vq1 = body.IndexOf('"', colon);
                if (vq1 < 0) break;
                int vq2 = body.IndexOf('"', vq1 + 1);
                if (vq2 < 0) break;
                string val = body.Substring(vq1 + 1, vq2 - vq1 - 1);

                d[key] = val;
                idx = vq2 + 1;
            }
            return d;
        }

        private static string Field(string json, string key)
        {
            if (string.IsNullOrEmpty(json)) return "";
            string pat = "\"" + key + "\"";
            int i = json.IndexOf(pat);
            if (i < 0) return "";
            i = json.IndexOf(':', i + pat.Length);
            if (i < 0) return "";
            int st = json.IndexOf('"', i + 1);
            if (st < 0) return "";
            int en = json.IndexOf('"', st + 1);
            if (en < 0) return "";
            return json.Substring(st + 1, en - st - 1);
        }

        private static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }

    /// <summary>
    /// 溢出菜单：原用于列出启动器「辅助功能」里已开启的项，现已清空——
    /// 辅助功能统一改到右下角侧栏展示，这里只留一行提示。
    /// 风格照抄音量浮层：直角、只描左/右/下三条边，上沿与标签栏无缝相接；
    /// 行高/圆角/字号与标签栏同一套，悬停用同一块 #21262D。
    /// 每次展开都重新读 settings.json，所以在启动器里改完开关，下一次展开就生效，不用重启。
    /// </summary>
    internal sealed class OverflowMenu : Control
    {
        private const int RowH = 30;
        private const int PadY = 6;
        private const int PadX = 14;
        private const int PanelW = 244;

        private static readonly Color CBack = Color.FromArgb(0x16, 0x1B, 0x22);
        private static readonly Color CEdge = Color.FromArgb(0x2B, 0x33, 0x3D);
        private static readonly Color CText = Color.FromArgb(0xD7, 0xDE, 0xE6);
        private static readonly Color CTextOff = Color.FromArgb(0x77, 0x7F, 0x89);
        private static readonly Color CHot = Color.FromArgb(0x21, 0x26, 0x2D);
        private static readonly Color CDot = Color.FromArgb(0x4C, 0xC2, 0x8F);

        // 顺序与 ui.html 的「辅助功能」区一致；只放布尔开关（倍率类、已停用项不在内）
        private static readonly string[] Keys = {
            "dailyTasks", "meowQuizAssist", "mailAssist", "fragmentDetails", "skillTooltipScroll",
            "combatChangeDetails", "fashionFilters", "assistLevels", "isolateMapPlayers",
            "autoEightGates", "autoDamo", "autoNinjaJigsaw", "missionCardsAssist",
            "autoMerchantPotions", "shopAutoPurchase", "autoFairyActivity",
            "autoOnlineGifts", "autoFestivalGifts", "recordPotionGains", "operationRecording"
        };
        private static readonly string[] Names = {
            "自动日常", "喵问答辅助", "邮箱辅助", "碎片明细", "技能说明滚动",
            "战力变动详情", "时装筛选", "忍者培养 / 协助 / 密卷", "屏蔽其他玩家",
            "八门遁甲自动修炼", "一键达摩", "忍者拼图一键完成", "任务总动员辅助",
            "商人体力药水自动购买", "杂货屋自动购买", "自动报名仙界战场 / 竞技场",
            "领取在线礼包", "自动领取节日礼包", "记录体力药水", "鼠标记忆"
        };

        private readonly List<string> _rows = new List<string>();
        private readonly Font _font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        private readonly Timer _watch;

        private TabStrip _owner;
        private int _outTicks;
        private int _hoverRow = -1;
        private bool _empty;


        public OverflowMenu()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            Visible = false;

            // 鼠标离开菜单和溢出键之后自动收起，和音量面板同一套宽限
            _watch = new Timer();
            _watch.Interval = 260;
            _watch.Tick += delegate
            {
                if (!Visible || _owner == null) return;
                bool inside = ClientRectangle.Contains(PointToClient(Cursor.Position));
                Point sp = _owner.PointToClient(Cursor.Position);
                if (inside || _owner.MoreRect.Contains(sp)) { _outTicks = 0; return; }
                if (++_outTicks >= 3) HidePanel();
            };
            _watch.Start();
        }

        public void Toggle(TabStrip owner)
        {
            if (Visible) { HidePanel(); return; }
            ShowNear(owner);
        }

        public void ShowNear(TabStrip owner)
        {
            _owner = owner;
            _outTicks = 0;
            _hoverRow = -1;
            Reload();

            int h = PadY * 2 + _rows.Count * RowH;
            Size = new Size(PanelW, h);

            Form f = owner.FindForm();
            // 以溢出键为中心展开，下沿紧贴标签栏
            Rectangle br = owner.MoreRect;
            Point p = owner.PointToScreen(new Point(
                br.Left + br.Width / 2 - PanelW / 2, br.Bottom));
            if (f != null)
            {
                Rectangle wa = Screen.FromControl(f).WorkingArea;
                int left = f.PointToScreen(Point.Empty).X + 6;
                int right = left + f.ClientSize.Width - 12;
                if (p.X < left) p.X = left;
                if (p.X + PanelW > right) p.X = right - PanelW;
                if (p.X < wa.Left + 8) p.X = wa.Left + 8;
                if (p.X + PanelW > wa.Right - 8) p.X = wa.Right - 8 - PanelW;
                Location = f.PointToClient(p);
            }
            else Location = p;

            Visible = true;
            BringToFront();
            Invalidate();
        }

        public void HidePanel()
        {
            if (!Visible) return;
            _hoverRow = -1;
            Visible = false;
        }

        /// <summary>重新读 settings.json，只收已开启的项</summary>
        private void Reload()
        {
            _rows.Clear();
            // 辅助功能清单已改为在右下角侧栏展示（AssistPanel），
            // 这里不再列出任何项，只留一行提示，避免弹出空面板。
            // Keys / Names 两份清单保留：侧栏直接复用，避免两处维护。
            _empty = true;
            _rows.Add("辅助功能已移至右下角侧栏");
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            // 直角、只描左/右/下三条边：上沿和标签栏无缝相接（与音量浮层一致）
            g.Clear(CBack);
            using (var p = new Pen(CEdge, 1f))
            {
                g.DrawLine(p, 0, 0, 0, Height - 1);
                g.DrawLine(p, Width - 1, 0, Width - 1, Height - 1);
                g.DrawLine(p, 0, Height - 1, Width - 1, Height - 1);
            }

            for (int i = 0; i < _rows.Count; i++)
            {
                Rectangle r = new Rectangle(1, PadY + i * RowH, Width - 2, RowH);
                bool hot = (!_empty && i == _hoverRow);

                if (hot)
                {
                    Rectangle hr = new Rectangle(r.Left + 6, r.Top + 2, r.Width - 12, r.Height - 4);
                    using (var path = Round(hr, 6))
                    using (var b = new SolidBrush(CHot))
                        g.FillPath(b, path);
                }

                int textLeft = PadX;
                if (!_empty)
                {
                    // 左侧一颗小圆点表示“已开启”
                    using (var b = new SolidBrush(CDot))
                        g.FillEllipse(b, r.Left + 14, r.Top + r.Height / 2f - 2.5f, 5f, 5f);
                    textLeft = r.Left + 28;
                }

                TextRenderer.DrawText(g, _rows[i], _font,
                    new Rectangle(textLeft, r.Top, Width - textLeft - PadX, r.Height),
                    _empty ? CTextOff : CText,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        private static GraphicsPath Round(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private int RowAt(Point p)
        {
            if (_empty) return -1;
            int i = (p.Y - PadY) / RowH;
            if (i < 0 || i >= _rows.Count) return -1;
            return i;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int row = RowAt(e.Location);
            if (row != _hoverRow)
            {
                _hoverRow = row;
                Cursor = row >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            _outTicks = 0;
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hoverRow != -1)
            {
                _hoverRow = -1;
                Cursor = Cursors.Default;
                Invalidate();
            }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && RowAt(e.Location) >= 0)
            {
                // 功能本身还没接入，先只做收起；接入后在这里派发到对应标签
                HidePanel();
                return;
            }
            base.OnMouseUp(e);
        }
    }

    /// <summary>
    /// 辅助功能侧栏：外壳内部、位于游戏区**右侧之外**的一列。
    /// 展开时外壳自身加宽 232px，游戏区宽度与高度都不变（游戏窗口尺寸不受影响）。
    /// 因为不压在游戏区上，用普通 WinForms 子控件即可，不存在 airspace 问题。
    /// </summary>
    internal sealed class AssistPanel : Control
    {
        public const int PanelW = 232;
        private const int HeadH = 34;
        private const int RowH = 26;
        private const int PadX = 12;

        private static readonly Color CBack = Color.FromArgb(0x16, 0x1B, 0x22);
        private static readonly Color CEdge = Color.FromArgb(0x2B, 0x33, 0x3D);
        private static readonly Color CText = Color.FromArgb(0xD7, 0xDE, 0xE6);
        private static readonly Color CTextOff = Color.FromArgb(0x77, 0x7F, 0x89);
        private static readonly Color CDot = Color.FromArgb(0x4C, 0xC2, 0x8F);
        private static readonly Color CTitle = Color.FromArgb(0x8B, 0x94, 0x9E);

        // 顺序与 ui.html 的「辅助功能」区一致；从溢出菜单迁移过来，一份清单只维护一处
        private static readonly string[] Keys = {
            "dailyTasks", "meowQuizAssist", "mailAssist", "fragmentDetails", "skillTooltipScroll",
            "combatChangeDetails", "fashionFilters", "assistLevels", "isolateMapPlayers",
            "autoEightGates", "autoDamo", "autoNinjaJigsaw", "missionCardsAssist",
            "autoMerchantPotions", "shopAutoPurchase", "autoFairyActivity",
            "autoOnlineGifts", "autoFestivalGifts", "recordPotionGains", "operationRecording"
        };
        private static readonly string[] Names = {
            "自动日常", "喵问答辅助", "邮箱辅助", "碎片明细", "技能说明滚动",
            "战力变动详情", "时装筛选", "忍者培养 / 协助 / 密卷", "屏蔽其他玩家",
            "八门遁甲自动修炼", "一键达摩", "忍者拼图一键完成", "任务总动员辅助",
            "商人体力药水自动购买", "杂货屋自动购买", "自动报名仙界战场 / 竞技场",
            "领取在线礼包", "自动领取节日礼包", "记录体力药水", "鼠标记忆"
        };

        private readonly List<string> _rows = new List<string>();
        private readonly Font _font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
        private readonly Font _titleFont = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold, GraphicsUnit.Point);
        private readonly Font _smallFont = new Font("Microsoft YaHei UI", 8f, FontStyle.Regular, GraphicsUnit.Point);
        private Font _numFont = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold, GraphicsUnit.Point);
        private Font _detailFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold, GraphicsUnit.Point);

        // 体力药水卡片：图标 + 可恢复总量（数值由 GameProc 写状态文件提供）
        private Image _icon;
        private int _tt = -1, _tb, _tm, _tc;
        private int _iconSz = 30;
        private int _numFontPt = 13;
        private int _detailFontPt = 9;

        private const float CardRadius = 6f;
        private static readonly Color CCardBack = Color.FromArgb(0x1B, 0x23, 0x2D);
        private static readonly Color CCardHot = Color.FromArgb(0x23, 0x2C, 0x37);
        private static readonly Color CGreen = Color.FromArgb(0x7B, 0xFF, 0x2D);

        private Rectangle _cardRect;
        private bool _cardHover;
        private bool _flipped;
        private float _flip;          // 0 = 正面，1 = 背面
        private int _flipDir;         // +1 翻到背面，-1 翻回正面
        private Timer _flipTimer;

        public void SetIconSize(int px)
        {
            if (px == _iconSz) return;
            _iconSz = px;
            Invalidate();
        }

        /// <summary>正文字号与背文字号（panel.txt 控制）</summary>
        public void SetFontSizes(int numPt, int detailPt)
        {
            if (numPt == _numFontPt && detailPt == _detailFontPt) return;
            _numFontPt = numPt;
            _detailFontPt = detailPt;
            // Font 不可变，只能换一个新的
            Font oldN = _numFont, oldD = _detailFont;
            _numFont = new Font("Microsoft YaHei UI", numPt, FontStyle.Bold, GraphicsUnit.Point);
            _detailFont = new Font("Microsoft YaHei UI", detailPt, FontStyle.Bold, GraphicsUnit.Point);
            try { oldN.Dispose(); oldD.Dispose(); } catch { }
            Invalidate();
        }

        /// <summary>点击卡片：翻转（正面 ↔ 背面）</summary>
        private void ToggleCard()
        {
            _flipped = !_flipped;
            _flipDir = _flipped ? 1 : -1;
            if (_flipTimer == null)
            {
                _flipTimer = new Timer();
                _flipTimer.Interval = 15;
                _flipTimer.Tick += delegate
                {
                    _flip += _flipDir * 0.12f;
                    if (_flip >= 1f) { _flip = 1f; _flipTimer.Stop(); }
                    if (_flip <= 0f) { _flip = 0f; _flipTimer.Stop(); }
                    Invalidate(_cardRect);
                };
            }
            _flipTimer.Start();
        }

        /// <summary>
        /// 画双面卡片：正面 = 总量大数字；背面 = 大/小两种药水的数量。
        /// 翻转动画用横向压缩模拟绕竖轴旋转（cos 曲线），过半程切换面。
        /// </summary>
        private void DrawPotionCard(Graphics g, Rectangle r)
        {
            float t = _flip;
            // 用余弦做缓动：0°→90° 收缩，90°→0° 展开
            double ang = t * Math.PI;
            float sx = (float)Math.Abs(Math.Cos(ang));
            if (sx < 0.02f) sx = 0.02f;

            int faceW = Math.Max(4, (int)(r.Width * sx));
            int faceX = r.Left + (r.Width - faceW) / 2;
            Rectangle face = new Rectangle(faceX, r.Top, faceW, r.Height);

            g.SmoothingMode = SmoothingMode.AntiAlias;

            // 卡片底 + 悬浮高亮
            using (GraphicsPath path = RoundRect(r, (int)CardRadius))
            {
                using (var b = new SolidBrush(_cardHover ? CCardHot : CCardBack)) g.FillPath(b, path);
                using (var p = new Pen(_cardHover ? Color.FromArgb(0x3A, 0x46, 0x55) : CEdge)) g.DrawPath(p, path);
            }

            bool showBack = t >= 0.5f;
            // 翻转过程中内容跟着横向压缩，看起来像贴在旋转的卡片上
            var state = g.Save();
            g.SetClip(face);
            g.TranslateTransform(faceX + faceW / 2f, r.Top + r.Height / 2f);
            g.ScaleTransform(Math.Max(0.05f, sx), 1f);
            g.TranslateTransform(-(r.Left + r.Width / 2f), -(r.Top + r.Height / 2f));

            if (!showBack) DrawCardFront(g, r);
            else DrawCardBack(g, r);

            g.Restore(state);
        }

        private void DrawCardFront(Graphics g, Rectangle r)
        {
            int iconSz = Math.Min(_iconSz, r.Height - 12);
            if (_icon != null && iconSz > 0)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(_icon, new Rectangle(r.Left + 6, r.Top + (r.Height - iconSz) / 2, iconSz, iconSz));
            }
            int tx = r.Left + 6 + iconSz + 8;
            int tw = r.Right - tx - 6;
            TextRenderer.DrawText(g, "体力药水总量", _smallFont,
                new Rectangle(tx, r.Top + 2, tw, 14), CTextOff,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, _tt.ToString(), _numFont,
                new Rectangle(tx, r.Top + 14, tw, r.Height - 16), CGreen,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        /// <summary>
        /// 背面一行：标签靠左、数值靠右。先量数值宽度，剩下的给标签；
        /// 标签放不下就自动缩字号（最小 7pt），保证任何字号设置下都不重叠、不裁字。
        /// </summary>
        private void DrawCardRow(Graphics g, Rectangle r, string label, int value)
        {
            string num = value.ToString();
            Size numSz = TextRenderer.MeasureText(g, num, _detailFont, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPrefix);
            int numW = numSz.Width + 6;
            Rectangle numRect = new Rectangle(r.Right - numW, r.Top, numW, r.Height);
            TextRenderer.DrawText(g, num, _detailFont, numRect, CGreen,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            int labelW = Math.Max(20, r.Width - numW - 8);
            Font f = _detailFont;
            Font tmp = null;
            Size labelSz = TextRenderer.MeasureText(g, label, f, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPrefix);
            float size = f.Size;
            while (labelSz.Width > labelW && size > 7f)
            {
                size -= 0.5f;
                if (tmp != null) tmp.Dispose();
                tmp = new Font("Microsoft YaHei UI", size, FontStyle.Bold, GraphicsUnit.Point);
                f = tmp;
                labelSz = TextRenderer.MeasureText(g, label, f, new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPrefix);
            }
            TextRenderer.DrawText(g, label, f, new Rectangle(r.Left, r.Top, labelW, r.Height), CGreen,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix
                | TextFormatFlags.EndEllipsis);
            if (tmp != null) tmp.Dispose();
        }

        private void DrawCardBack(Graphics g, Rectangle r)
        {
            int iconSz = Math.Min(_iconSz, r.Height - 12);
            if (_icon != null && iconSz > 0)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(_icon, new Rectangle(r.Left + 6, r.Top + (r.Height - iconSz) / 2, iconSz, iconSz));
            }
            int tx = r.Left + 6 + iconSz + 8;
            int tw = r.Right - tx - 6;
            int rowH = Math.Max(16, (r.Height - 8) / 2);
            // 游戏里只有大(10200009)与小(10200010)两种
            DrawCardRow(g, new Rectangle(tx, r.Top + 2, tw, rowH), "体力药水（大）", _tm);
            DrawCardRow(g, new Rectangle(tx, r.Top + 2 + rowH, tw, rowH), "体力药水（小）", _tc);
        }

        private static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private bool _empty;

        /// <summary>拖动左边缘改宽度（参数是新宽度）</summary>
        public Action<int> ResizeRequested;
        /// <summary>松手：该落盘了</summary>
        public Action ResizeFinished;

        private bool _dragging;
        private int _dragStartX;
        private int _dragStartW;

        public AssistPanel()
        {
            BackColor = CBack;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            Visible = false;
            try
            {
                string p = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"assist\potion.png");
                if (System.IO.File.Exists(p))
                {
                    // 先读进内存再释放文件句柄，否则图片会被锁住
                    using (var fs = new System.IO.FileStream(p, System.IO.FileMode.Open, System.IO.FileAccess.Read))
                    using (var tmp = Image.FromStream(fs))
                        _icon = new Bitmap(tmp);
                }
            }
            catch { }
            Reload();
        }

        /// <summary>由外壳每秒同步一次药水数值；值变了才重绘</summary>
        public void SetPotion(int tt, int b, int m, int c)
        {
            if (tt == _tt && b == _tb && m == _tm && c == _tc) return;
            _tt = tt; _tb = b; _tm = m; _tc = c;
            Invalidate();
        }

        /// <summary>重新读 settings.json，只列已开启的项</summary>
        public void Reload()
        {
            _rows.Clear();
            _empty = false;
            try
            {
                string path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json");
                string json = System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path) : "";
                for (int i = 0; i < Keys.Length; i++)
                {
                    if (Keys[i] == "recordPotionGains") continue;   // 药水改由上面的卡片显示
                    if (IsTrue(json, Keys[i])) _rows.Add(Names[i]);
                }
            }
            catch { }
            if (_rows.Count == 0) { _empty = true; }
            Invalidate();
        }

        /// <summary>够用的 JSON 布尔扫描：找 "key" 后面的 : true</summary>
        private static bool IsTrue(string json, string key)
        {
            if (string.IsNullOrEmpty(json)) return false;
            string q = "\"" + key + "\"";
            int at = json.IndexOf(q, StringComparison.Ordinal);
            if (at < 0) return false;
            int c = json.IndexOf(':', at + q.Length);
            if (c < 0) return false;
            int t = c + 1;
            while (t < json.Length && char.IsWhiteSpace(json[t])) t++;
            return t + 4 <= json.Length && string.CompareOrdinal(json, t, "true", 0, 4) == 0;
        }

        public int RowCount { get { return _rows.Count; } }

        private const int Gripper = 5;   // 左边缘可拖区

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_dragging)
            {
                int dx = Cursor.Position.X - _dragStartX;
                int want = LayoutState.Clamp(_dragStartW - dx);
                if (ResizeRequested != null) ResizeRequested(want);
                Cursor = Cursors.SizeWE;
                return;
            }
            bool hot = _tt >= 0 && _cardRect.Contains(e.Location);
            if (hot != _cardHover)
            {
                _cardHover = hot;
                Invalidate(_cardRect);
            }
            Cursor = e.X <= Gripper ? Cursors.SizeWE : (hot ? Cursors.Hand : Cursors.Default);
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_cardHover) { _cardHover = false; Invalidate(_cardRect); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && _tt >= 0 && _cardRect.Contains(e.Location))
            {
                ToggleCard();
                return;
            }
            base.OnMouseClick(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && e.X <= Gripper)
            {
                _dragging = true;
                _dragStartX = Cursor.Position.X;
                _dragStartW = Width;
                Capture = true;
                return;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_dragging)
            {
                _dragging = false;
                Capture = false;
                Cursor = Cursors.Default;
                if (ResizeFinished != null) ResizeFinished();
                return;
            }
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            g.Clear(CBack);
            // 只保留左侧竖线做分隔；上、下两条线都去掉，让侧栏和外壳融成一片
            using (var p = new Pen(CEdge, 1f))
                g.DrawLine(p, 0, 0, 0, Height - 1);

            // 标题贴顶：从顶部 8px 处开始，不再留一大块空白
            TextRenderer.DrawText(g, "辅助功能", _titleFont,
                new Rectangle(PadX, 8, Width - PadX * 2, 22), CTitle,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            using (var p = new Pen(CEdge, 1f))
                g.DrawLine(p, PadX, HeadH - 1, Width - PadX, HeadH - 1);

            int listTop = HeadH + 6;

            // ---- 体力药水双面卡片 ----
            if (_tt >= 0)
            {
                // 高度取三者的最大值：图标、正面数字、背面两行文字，避免大字号被裁
                int needH = _iconSz + 16;
                int byNum = (int)(_numFontPt * 1.9f) + 18;
                int byDetail = (int)(_detailFontPt * 2.3f) + 14;
                if (byNum > needH) needH = byNum;
                if (byDetail > needH) needH = byDetail;
                _cardRect = new Rectangle(PadX, listTop, Math.Max(60, Width - PadX * 2), needH);
                DrawPotionCard(g, _cardRect);
                listTop += _cardRect.Height;
            }

            for (int i = 0; i < _rows.Count; i++)
            {
                int top = listTop + i * RowH;
                using (var b = new SolidBrush(CDot))
                    g.FillEllipse(b, PadX + 2, top + RowH / 2f - 2.5f, 5f, 5f);
                TextRenderer.DrawText(g, _rows[i], _font,
                    new Rectangle(PadX + 14, top, Width - PadX * 2 - 14, RowH), CText,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }
}
