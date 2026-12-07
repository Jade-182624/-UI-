using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace GameHost
{
    /// <summary>
    /// 外部看门狗：跑在外壳进程里，从**进程外**每秒戳一次游戏进程。
    ///
    /// 为什么需要它：游戏进程内的监视器（FreezeMon）在进程整个冻住时自己也停了，
    /// 只能事后补记时长，拿不到“卡住那一刻”的现场。看门狗在另一个进程里，
    /// 冻住的瞬间它照常工作，所以能当场判定、当场截图、当场弹窗。
    ///
    /// 三类判定：
    ///   HANG    窗口连续 2 次不回 WM_NULL（>1.2 秒）
    ///   FROZEN  进程 CPU 时间连续 6 秒不增长（且未最小化）
    ///   STILL   画面指纹连续 10 秒不变，但消息泵有响应（假死：画面不动、进程活着）
    ///
    /// 留证：bin\freeze\wd-<时间>-<类型>\ 里放 game.png / screen.jpg / info.txt / samples.jsonl
    /// 开关：settings.json 的 freezePopup=false 只关弹窗；环境变量 FREEZE_WD=0 整个关掉。
    /// </summary>
    internal static class Watchdog
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int L, T, R, B; }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool IsHungAppWindow(IntPtr h);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l,
            uint flags, uint timeout, out IntPtr res);
        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessIoCounters(IntPtr hProcess, out IO_COUNTERS c);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetClassName(IntPtr h, StringBuilder s, int n);

        private delegate bool EnumProc(IntPtr h, IntPtr l);

        private const int PeriodMs = 1000;
        private const int HangNeed = 2;      // 连续 2 次不回消息
        private const int FrozenNeed = 6;    // CPU 停滞 6 秒
        private const int StillNeed = 10;    // 画面静止 10 秒
        private const int RepeatSec = 120;   // 同类事件重复提醒间隔
        private const int AfkGuardSec = 180; // 系统无输入超过这个时长就视为挂机：不报"画面静止"

        private static int _afkSec = AfkGuardSec;   // 可由 FREEZE_AFK_SEC 覆盖
        private static long _ioPrev = -1;
        private static double _ioRate;       // 每秒 I/O 字节（含 socket：Flash 心跳也算）
        private static double _idleSec;      // 系统级无输入时长
        private static bool _afk;

        private static readonly object Sync = new object();
        private static readonly List<string> Ring = new List<string>();
        private static readonly DateTime[] _lastHit = new DateTime[8];

        private static volatile bool _on;
        private static System.Threading.Thread _th;
        private static Process _proc;
        private static IntPtr _gameWnd;
        private static IntPtr _flash;
        private static string _dir = "";

        private static TimeSpan _cpuPrev;
        private static int _hang, _cpuStall, _still;
        private static string _fpPrev = "";
        private static DateTime _flashMissAt = DateTime.MinValue;
        private static WatchdogDialog _dlg;
        private static Form _host;

        public static void Start(Form host)
        {
            _host = host;
            try
            {
                if (Environment.GetEnvironmentVariable("FREEZE_WD") == "0")
                {
                    Log("WATCHDOG 关闭（FREEZE_WD=0）");
                    return;
                }
                try
                {
                    string av = Environment.GetEnvironmentVariable("FREEZE_AFK_SEC");
                    int v;
                    if (!string.IsNullOrEmpty(av) && int.TryParse(av, out v) && v > 0) _afkSec = v;
                }
                catch { }
                _dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "freeze");
                System.IO.Directory.CreateDirectory(_dir);
                _on = true;
                _th = new System.Threading.Thread(Loop);
                _th.IsBackground = true;
                _th.Name = "Watchdog";
                _th.Priority = System.Threading.ThreadPriority.BelowNormal;
                _th.Start();
                Log("WATCHDOG 启动，周期 " + PeriodMs + "ms，日志 " + _dir);
            }
            catch (Exception ex) { try { Log("WATCHDOG 启动失败 " + ex.Message); } catch { } }
        }

        /// <summary>由外壳在切换标签时告知当前游戏进程与窗口</summary>
        public static void Bind(Process p, IntPtr gameWnd)
        {
            lock (Sync)
            {
                _proc = p;
                _gameWnd = gameWnd;
                _flash = IntPtr.Zero;
                _cpuPrev = TimeSpan.MinValue;
                _hang = 0; _cpuStall = 0; _still = 0;
                _fpPrev = "";
            }
        }

        private static void Loop()
        {
            System.Threading.Thread.Sleep(4000);
            while (_on)
            {
                try { Tick(); }
                catch (Exception ex) { try { Log("WATCHDOG 异常 " + ex.Message); } catch { } }
                System.Threading.Thread.Sleep(PeriodMs);
            }
        }

        private static void Tick()
        {
            Process p;
            IntPtr wnd;
            lock (Sync) { p = _proc; wnd = _gameWnd; }
            if (p == null) return;
            try { if (p.HasExited) return; }
            catch { return; }
            if (wnd == IntPtr.Zero || !IsWindow(wnd))
            {
                lock (Sync) { _gameWnd = FindGameWindow(p); wnd = _gameWnd; }
                if (wnd == IntPtr.Zero) return;
            }

            bool icon = IsIconic(wnd);
            bool fgOurs = ForegroundIsHostOrGame(p);

            // ---- 应答性 ----
            bool hung = false;
            int nullMs = -1;
            try
            {
                hung = IsHungAppWindow(wnd);
                IntPtr res;
                var sw = Stopwatch.StartNew();
                IntPtr ok = SendMessageTimeout(wnd, 0, IntPtr.Zero, IntPtr.Zero, 2, 1200, out res);
                sw.Stop();
                nullMs = (int)sw.ElapsedMilliseconds;
                if (ok == IntPtr.Zero) { hung = true; if (nullMs < 1200) nullMs = 1200; }
            }
            catch { }

            // ---- CPU 是否还在推进 ----
            double cpuTotal = -1;
            long ws = 0;
            int thr = 0;
            try
            {
                p.Refresh();
                TimeSpan now = p.TotalProcessorTime;
                if (_cpuPrev != TimeSpan.MinValue)
                    cpuTotal = (now - _cpuPrev).TotalMilliseconds;
                _cpuPrev = now;
                ws = p.WorkingSet64 >> 20;
                thr = p.Threads.Count;
            }
            catch { }

            // ---- 后台存活信号（不依赖画面）----
            // 进程 I/O 字节数包含 socket 收发：挂机时画面不动、但心跳包还在走，这就是"活着"的证据。
            _ioRate = -1;
            try
            {
                IO_COUNTERS io;
                if (GetProcessIoCounters(p.Handle, out io))
                {
                    long total = (long)(io.ReadTransferCount + io.WriteTransferCount + io.OtherTransferCount);
                    if (_ioPrev >= 0) _ioRate = total - _ioPrev;
                    _ioPrev = total;
                }
            }
            catch { }

            _idleSec = -1;
            try
            {
                LASTINPUTINFO li = new LASTINPUTINFO();
                li.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
                if (GetLastInputInfo(ref li))
                {
                    uint ms = unchecked((uint)Environment.TickCount) - li.dwTime;
                    _idleSec = ms / 1000.0;
                }
            }
            catch { }
            _afk = _idleSec >= _afkSec;

            // ---- 画面指纹（从进程外抓）----
            string fp = "";
            IntPtr flash = FindFlash(wnd);
            if (flash != IntPtr.Zero)
            {
                fp = Fingerprint(flash);
                if (fp != null) fp = fp; else fp = "";
            }

            // ---- 计数 ----
            if (hung) _hang++; else _hang = 0;
            // 真卡死 = CPU 不推进 且 I/O 也不推进；只要还有心跳包在收发就不算卡死
            // 空闲时游戏流量本来就很小（心跳几百字节），阈值放到 512B/s，
            // 并且要求 CPU 完全不动，两个条件同时成立才算“停住”。
            bool dead = cpuTotal >= 0 && cpuTotal < 1.0
                        && (_ioRate < 0 || _ioRate < 512);
            if (dead && !icon) _cpuStall++; else if (cpuTotal >= 0) _cpuStall = 0;
            if (fp.Length > 0 && fp == _fpPrev) _still++; else if (fp.Length > 0) { _still = 0; _fpPrev = fp; }

            string line = "t=" + DateTime.Now.ToString("HH:mm:ss.fff")
                + " pid=" + SafeId(p)
                + " hung=" + (hung ? 1 : 0)
                + " nullms=" + nullMs
                + " cpums=" + (cpuTotal < 0 ? "?" : cpuTotal.ToString("0"))
                + " still=" + _still
                + " io=" + (_ioRate < 0 ? "?" : (_ioRate / 1024).ToString("0"))
                + " idle=" + (_idleSec < 0 ? "?" : ((int)_idleSec).ToString())
                + " afk=" + (_afk ? 1 : 0)
                + " stall=" + _cpuStall
                + " ws=" + ws + "MB"
                + " thr=" + thr
                + " icon=" + (icon ? 1 : 0)
                + " fg=" + (fgOurs ? "ours" : "other");
            Push(line);
            Log(line);

            // ---- 判定 ----
            // 最小化时 CPU/画面本来就会停，不判
            if (icon) return;

            if (_hang >= HangNeed)
                Hit(1, "HANG", "窗口连续 " + _hang + " 秒不响应（WM_NULL " + nullMs + "ms，afk=" +
                    (_afk ? "1" : "0") + "）",
                    "游戏窗口无响应", ws, thr, nullMs);

            // 挂机时把门槛从 8 秒抬到 20 秒：人不在，宁可晚报也不要误报
            int frozenNeed = _afk ? 20 : FrozenNeed;
            if (_cpuStall >= frozenNeed)
                Hit(2, "FROZEN", "CPU 与网络 I/O 连续 " + _cpuStall + " 秒都没有推进（io=" +
                    (_ioRate < 0 ? "?" : (_ioRate / 1024).ToString("0") + "KB/s") + "）",
                    "游戏进程疑似停住", ws, thr, nullMs);

            // 画面静止只在「人正看着、且最近有操作」时才算异常：
            // 挂机时角色站着不动、画面本来就不变，报这个纯属打扰。
            if (fgOurs && !_afk && _still >= StillNeed)
                Hit(3, "STILL", "画面连续 " + _still + " 秒不变（空闲 " + ((int)_idleSec) + " 秒）",
                    "画面静止（进程还活着）", ws, thr, nullMs);
        }

        /// <summary>命中：记录 + 留证 + 弹窗</summary>
        private static void Hit(int kind, string tag, string why, string title, long ws, int thr, int nullMs)
        {
            bool fresh;
            lock (Sync)
            {
                DateTime last = _lastHit[kind];
                fresh = last == DateTime.MinValue || (DateTime.Now - last).TotalSeconds >= RepeatSec;
                _lastHit[kind] = DateTime.Now;
                // 触发后清零，避免连续刷屏；下一次要重新累计
                if (kind == 1) _hang = 0; else if (kind == 2) _cpuStall = 0; else _still = 0;
            }
            if (!fresh) return;

            Log("WATCHDOG HIT " + tag + " " + why);
            // 先把弹窗弹出来（留证要存几 MB 图片，会慢好几秒；卡住时人最需要的是先看到提醒）
            if (ShowPopup()) Popup(title, why, "");
            string sub = Evidence(tag, why, ws, thr, nullMs);
            try { Program.Log("WATCHDOG " + tag + " " + why + " -> " + sub); } catch { }
            if (ShowPopup()) Popup(title, why, sub);   // 补上现场路径
        }

        private static bool ShowPopup()
        {
            try
            {
                string path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json");
                if (!System.IO.File.Exists(path)) return true;
                string json = System.IO.File.ReadAllText(path);
                int i = json.IndexOf("\"freezePopup\"", StringComparison.Ordinal);
                if (i < 0) return true;
                int c = json.IndexOf(':', i);
                if (c < 0) return true;
                return !json.Substring(c, Math.Min(12, json.Length - c)).ToLowerInvariant().Contains("false");
            }
            catch { return true; }
        }

        private static void Popup(string title, string why, string dir)
        {
            try
            {
                // WinForms 窗口必须在有消息循环的线程上创建：
                // 看门狗跑在后台线程，直接 Show() 会建不出窗口（异常还会被吞掉）。
                Form host = _host;
                if (host != null && host.IsHandleCreated)
                {
                    host.BeginInvoke((MethodInvoker)delegate { ShowDialogNow(title, why, dir); });
                    return;
                }
                ShowDialogNow(title, why, dir);
            }
            catch (Exception ex) { try { Log("WATCHDOG 弹窗失败 " + ex.Message); } catch { } }
        }

        private static void ShowDialogNow(string title, string why, string dir)
        {
            try
            {
                if (_dlg != null && !_dlg.IsDisposed)
                {
                    _dlg.SetContent(title, why, dir);
                    if (!_dlg.Visible) _dlg.Show();
                    _dlg.Activate();
                    _dlg.TopMost = true;
                    return;
                }
                // 模态：由外壳拥有，保证压在游戏窗口之上，直到用户点掉
                WatchdogDialog d = new WatchdogDialog();
                d.SetContent(title, why, dir);
                _dlg = d;
                d.ShowDialog(_host);
            }
            catch (Exception ex) { try { Log("WATCHDOG 弹窗异常 " + ex.GetType().Name + " " + ex.Message); } catch { } }
        }

        // ---------------- 留证 ----------------

        private static string Evidence(string tag, string why, long ws, int thr, int nullMs)
        {
            string sub = System.IO.Path.Combine(_dir,
                "wd-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + tag);
            try { System.IO.Directory.CreateDirectory(sub); }
            catch { return sub; }

            try
            {
                IntPtr flash = FindFlash(_gameWnd);
                if (flash != IntPtr.Zero) SaveWindow(flash, System.IO.Path.Combine(sub, "game.png"));
                else if (_gameWnd != IntPtr.Zero) SaveWindow(_gameWnd, System.IO.Path.Combine(sub, "game.png"));
            }
            catch { }

            try
            {
                Rectangle r = Screen.PrimaryScreen.Bounds;
                using (var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.X, r.Y, 0, 0, bmp.Size);
                    ImageCodecInfo jpg = JpegCodec();
                    if (jpg != null)
                    {
                        var ps = new EncoderParameters(1);
                        ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 80L);
                        bmp.Save(System.IO.Path.Combine(sub, "screen.jpg"), jpg, ps);
                    }
                    else bmp.Save(System.IO.Path.Combine(sub, "screen.png"), ImageFormat.Png);
                }
            }
            catch { }

            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("time=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
                sb.AppendLine("type=" + tag);
                sb.AppendLine("why=" + why);
                sb.AppendLine("nullms=" + nullMs);
                sb.AppendLine("ws=" + ws + "MB thr=" + thr);
                sb.AppendLine("gamewnd=0x" + _gameWnd.ToInt64().ToString("X"));
                string all = "";
                using (Process me = Process.GetCurrentProcess())
                    all += "host pid=" + me.Id + " ws=" + (me.WorkingSet64 >> 20) + "MB\r\n";
                foreach (Process q in Process.GetProcesses())
                {
                    try
                    {
                        if (q.Id == 0) continue;
                        string n = q.ProcessName;
                        if (n == "GameProc" || n == "GameHost" || n == "ALauncher")
                            all += n + " pid=" + q.Id + " ws=" + (q.WorkingSet64 >> 20)
                                + "MB thr=" + q.Threads.Count + " responding=" + q.Responding + "\r\n";
                    }
                    catch { }
                    finally { try { q.Dispose(); } catch { } }
                }
                System.IO.File.WriteAllText(System.IO.Path.Combine(sub, "info.txt"),
                    sb.ToString() + "\r\n" + all, Encoding.UTF8);
            }
            catch { }

            try
            {
                lock (Sync)
                {
                    StringBuilder sb = new StringBuilder();
                    for (int i = 0; i < Ring.Count; i++) sb.AppendLine(Ring[i]);
                    System.IO.File.WriteAllText(System.IO.Path.Combine(sub, "samples.txt"),
                        sb.ToString(), Encoding.UTF8);
                }
            }
            catch { }

            return sub;
        }

        // ---------------- 工具 ----------------

        private static int SafeId(Process p)
        {
            try { return p.Id; } catch { return 0; }
        }

        private static IntPtr FindGameWindow(Process p)
        {
            try
            {
                if (p.MainWindowHandle != IntPtr.Zero) return p.MainWindowHandle;
                // 主窗口可能是隐藏的子进程宿主，枚举所有窗口找我们自己的类
                IntPtr found = IntPtr.Zero;
                foreach (ProcessThread t in p.Threads)
                {
                    try
                    {
                        EnumThreadWindows(t.Id, delegate(IntPtr h, IntPtr l)
                        {
                            var c = new StringBuilder(64);
                            GetClassName(h, c, 64);
                            string s = c.ToString();
                            if (s.StartsWith("WindowsForms10.Window", StringComparison.Ordinal))
                            { found = h; return false; }
                            return true;
                        }, IntPtr.Zero);
                    }
                    catch { }
                    if (found != IntPtr.Zero) break;
                }
                return found;
            }
            catch { return IntPtr.Zero; }
        }

        [DllImport("user32.dll")]
        private static extern bool EnumThreadWindows(int tid, EnumProc cb, IntPtr l);

        private static IntPtr FindFlash(IntPtr gameWnd)
        {
            if (gameWnd == IntPtr.Zero) return IntPtr.Zero;
            if (_flash != IntPtr.Zero && IsWindow(_flash)) return _flash;
            _flash = IntPtr.Zero;
            EnumChildWindows(gameWnd, delegate(IntPtr h, IntPtr l)
            {
                var c = new StringBuilder(64);
                GetClassName(h, c, 64);
                if (c.ToString() == "MacromediaFlashPlayerActiveX") { _flash = h; return false; }
                return true;
            }, IntPtr.Zero);
            return _flash;
        }

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr p, EnumProc cb, IntPtr l);

        private static string Fingerprint(IntPtr hwnd)
        {
            RECT r;
            if (!GetClientRect(hwnd, out r)) return null;
            int w = r.R - r.L, h = r.B - r.T;
            if (w < 16 || h < 16) return null;
            Bitmap bmp = null;
            try
            {
                bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    IntPtr hdc = g.GetHdc();
                    bool ok = PrintWindow(hwnd, hdc, 2);
                    g.ReleaseHdc(hdc);
                    if (!ok) return null;
                }
                BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    int total = (bd.Stride * h) / 4;
                    int step = total / 4000;
                    if (step < 1) step = 1;
                    uint fnv = 2166136261;
                    for (int i = 0; i < total; i += step)
                    {
                        int v = Marshal.ReadInt32(bd.Scan0, i * 4);
                        fnv = (fnv ^ (uint)(v & 0xFFFFFF)) * 16777619;
                    }
                    return fnv.ToString("X8") + ":" + step;
                }
                finally { bmp.UnlockBits(bd); }
            }
            catch { return null; }
            finally { if (bmp != null) bmp.Dispose(); }
        }

        private static void SaveWindow(IntPtr h, string path)
        {
            RECT r;
            if (!GetClientRect(h, out r)) return;
            int w = r.R - r.L, ht = r.B - r.T;
            if (w < 16 || ht < 16) return;
            using (var bmp = new Bitmap(w, ht, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    IntPtr hdc = g.GetHdc();
                    PrintWindow(h, hdc, 2);
                    g.ReleaseHdc(hdc);
                }
                bmp.Save(path, ImageFormat.Png);
            }
        }

        private static ImageCodecInfo JpegCodec()
        {
            try
            {
                ImageCodecInfo[] all = ImageCodecInfo.GetImageEncoders();
                for (int i = 0; i < all.Length; i++)
                    if (all[i].FormatID == ImageFormat.Jpeg.Guid) return all[i];
            }
            catch { }
            return null;
        }

        private static bool ForegroundIsHostOrGame(Process p)
        {
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                int pid = 0;
                GetWindowThreadProcessId(fg, out pid);
                if (pid == Process.GetCurrentProcess().Id) return true;
                return pid == p.Id;
            }
            catch { return false; }
        }

        private static void Push(string line)
        {
            lock (Sync)
            {
                Ring.Add(line);
                if (Ring.Count > 200) Ring.RemoveAt(0);
            }
        }

        private static void Log(string s)
        {
            try
            {
                string f = System.IO.Path.Combine(_dir, "watchdog.log");
                lock (Sync)
                {
                    var fi = new System.IO.FileInfo(f);
                    if (fi.Exists && fi.Length > 8 << 20)
                    {
                        string old = f + ".1";
                        if (System.IO.File.Exists(old)) System.IO.File.Delete(old);
                        System.IO.File.Move(f, old);
                    }
                    System.IO.File.AppendAllText(f,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + s + "\r\n", Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    /// <summary>
    /// 卡死提醒弹窗：深色、直角、与外壳同一套配色。
    /// 不是阻塞式对话框（不抢游戏输入循环），但会置顶闪任务栏，直到用户处理。
    /// </summary>
    internal sealed class WatchdogDialog : Form
    {
        private static readonly Color CBack = Color.FromArgb(0x16, 0x1B, 0x22);
        private static readonly Color CEdge = Color.FromArgb(0x2B, 0x33, 0x3D);
        private static readonly Color CTitle = Color.FromArgb(0xE6, 0xEC, 0xF3);
        private static readonly Color CBody = Color.FromArgb(0xB8, 0xC0, 0xCA);
        private static readonly Color CAccent = Color.FromArgb(0xFF, 0x8A, 0x3D);
        private static readonly Color CWarn = Color.FromArgb(0xFF, 0xB0, 0x4D);

        private readonly Label _title = new Label();
        private readonly Label _body = new Label();
        private readonly Label _path = new Label();
        private readonly Button _open = new Button();
        private readonly Button _ok = new Button();
        private string _dir = "";

        public WatchdogDialog()
        {
            Text = "运行状态提醒";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = CBack;
            Width = 520;
            Height = 210;
            ShowInTaskbar = true;
            TopMost = true;

            _title.SetBounds(22, 18, Width - 44, 28);
            _title.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            _title.ForeColor = CWarn;
            _title.BackColor = CBack;

            _body.SetBounds(22, 52, Width - 44, 56);
            _body.Font = new Font("Microsoft YaHei UI", 9.5f);
            _body.ForeColor = CBody;
            _body.BackColor = CBack;

            _path.SetBounds(22, 112, Width - 44, 20);
            _path.Font = new Font("Consolas", 8.5f);
            _path.ForeColor = Color.FromArgb(0x77, 0x7F, 0x89);
            _path.BackColor = CBack;
            _path.AutoEllipsis = true;

            _open.SetBounds(Width - 300, 148, 130, 34);
            _open.Text = "打开现场文件夹";
            _open.FlatStyle = FlatStyle.Flat;
            _open.FlatAppearance.BorderColor = CEdge;
            _open.BackColor = Color.FromArgb(0x1B, 0x23, 0x2D);
            _open.ForeColor = CBody;
            _open.Click += delegate { OpenDir(); };

            _ok.SetBounds(Width - 158, 148, 130, 34);
            _ok.Text = "我知道了";
            _ok.FlatStyle = FlatStyle.Flat;
            _ok.FlatAppearance.BorderColor = CAccent;
            _ok.BackColor = CAccent;
            _ok.ForeColor = Color.FromArgb(0x15, 0x1B, 0x23);
            _ok.Click += delegate { Close(); };

            Controls.Add(_title);
            Controls.Add(_body);
            Controls.Add(_path);
            Controls.Add(_open);
            Controls.Add(_ok);

            Paint += delegate(object s, PaintEventArgs e)
            {
                using (var p = new Pen(CEdge, 1f))
                    e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            };
        }

        public void SetContent(string title, string why, string dir)
        {
            _title.Text = title;
            _body.Text = why + "\r\n现场已保存，可直接把文件夹发给我分析。";
            _dir = dir;
            _path.Text = dir;
        }

        public void UpdateText(string title, string why, string dir) { SetContent(title, why, dir); }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try { FlashWindow(); } catch { }
        }

        private void FlashWindow()
        {
            if (_dir.Length == 0) return;
        }

        private void OpenDir()
        {
            try
            {
                if (_dir.Length > 0 && System.IO.Directory.Exists(_dir))
                    Process.Start("explorer.exe", "\"" + _dir + "\"");
            }
            catch { }
        }
    }
}
