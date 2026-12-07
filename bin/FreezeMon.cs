using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace GameProcNs
{
    /// <summary>
    /// 冻结监视器（自研）：解决「游戏窗口不定时卡死、事后无法复盘」。
    ///
    /// 与旧的 Watch 黑匣子的区别：
    ///   · 1 秒采样一次（旧版 15 秒，短时卡顿会漏掉）
    ///   · 后台不跳过：仍记指纹，只把「是否前台」记下来，事后可区分后台限速与真卡死
    ///   · 一次卡死会落一整套现场：游戏截图 + 整屏截图 + 线程快照 + 子窗口树 + 最近 300 条采样
    ///   · 日志用 JSONL（bin\freeze\monitor.log），方便直接丢给脚本做统计
    ///
    /// 判定四类异常（任一触发即留证）：
    ///   FROZEN-VISUAL 画面指纹连续不变、但消息泵还活着（旧的「战斗后静止」就是这类）
    ///   UI-HANG       窗口不再应答（IsHungAppWindow 或 WM_NULL 超时）
    ///   PUMP-STALL    Flash 定时器与消息速率同时归零（引擎停了）
    ///   MODULE-STALE  辅助模块心跳超过 15 秒没更新（游戏内脚本停了）
    ///
    /// 开关：环境变量 FREEZE_LOG=0 关闭；删除 bin\freeze 目录即彻底清空。
    /// </summary>
    internal static class FreezeMon
    {
        // ---- 采样参数 ----
        private const int PeriodMs = 1000;          // 采样周期
        private const int RingSize = 300;           // 内存里保留最近 300 条
        private const int LogMaxBytes = 8 << 20;    // 单个日志 8MB 后轮转
        private const int FrozenNeed = 8;           // 连续 8 次指纹相同（约 8 秒）判 FROZEN
        private const int PumpNeed = 5;             // 消息/定时器归零连续 5 秒判 PUMP-STALL
        private const int DumpThrottleSec = 60;     // 同类留证最多每 60 秒一次

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int L, T, R, B; }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool IsHungAppWindow(IntPtr h);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l,
            uint flags, uint timeout, out IntPtr res);
        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr p, EnumProc cb, IntPtr l);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")]
        private static extern uint GetGuiResources(IntPtr hProcess, uint flags);

        private delegate bool EnumProc(IntPtr h, IntPtr l);

        private static readonly object Sync = new object();
        private static readonly object FrameLock = new object();
        private static readonly string[] Ring = new string[RingSize];
        private static int _ringAt;

        private static volatile bool _on;
        private static System.Threading.Thread _th;
        private static Process _self;
        private static int _hostPid;
        private static IntPtr _flash;
        private static string _dir = "";
        private static string _log = "";

        private static TimeSpan _cpuPrev;
        private static TimeSpan _uiPrev;
        private static TimeSpan _allPrev;
        private static DateTime _tPrev = DateTime.MinValue;
        private static int _uiTid;

        private static string _fpPrev = "";
        private static int _same;
        private static int _pumpZero;
        private static int _hangStreak;
        private static DateTime _startAt;
        private static int _seq;
        private static long _totalSamples;

        private static readonly DateTime[] _lastDump = new DateTime[8];
        private static string _lastSol = "";
        private static DateTime _lastSolChange = DateTime.Now;

        public static string LogPath { get { return _log; } }

        public static void Start()
        {
            try
            {
                if (Environment.GetEnvironmentVariable("FREEZE_LOG") == "0")
                {
                    Program.Log("FREEZE 监视器关闭（FREEZE_LOG=0）");
                    return;
                }
                _dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "freeze");
                System.IO.Directory.CreateDirectory(_dir);
                _log = System.IO.Path.Combine(_dir, "monitor.log");

                _self = Process.GetCurrentProcess();
                _uiTid = (int)W.GetCurrentThreadId();
                if (Program.ParentHandle != IntPtr.Zero)
                {
                    int hp = 0;
                    GetWindowThreadProcessId(Program.ParentHandle, out hp);
                    _hostPid = hp;
                }
                _cpuPrev = _self.TotalProcessorTime;
                _tPrev = DateTime.Now;
                _startAt = DateTime.Now;

                _on = true;
                _th = new System.Threading.Thread(Loop);
                _th.IsBackground = true;
                _th.Name = "FreezeMon";
                _th.Priority = System.Threading.ThreadPriority.BelowNormal;
                _th.Start();

                Event("START", "监视启动 pid=" + _self.Id + " zone=" + Program.ZoneId
                    + " 周期=" + PeriodMs + "ms 日志=" + _log);
            }
            catch (Exception ex)
            {
                try { Program.Log("FREEZE 启动失败 " + ex.Message); } catch { }
            }
        }

        // ---------------- 采样循环 ----------------

        private static void Loop()
        {
            System.Threading.Thread.Sleep(6000);   // 等 Flash 挂上来
            while (_on)
            {
                try { Sample(); }
                catch (Exception ex) { try { Event("ERR", ex.Message); } catch { } }
                System.Threading.Thread.Sleep(PeriodMs);
            }
        }

        private static void Sample()
        {
            DateTime now = DateTime.Now;
            double dt = _tPrev == DateTime.MinValue ? 1.0 : (now - _tPrev).TotalSeconds;
            if (dt < 0.05) dt = 0.05;
            _tPrev = now;
            _seq++;

            // 时间缺口自检：监视线程自己按 1 秒循环，若这次醒来发现墙上时间跳了很远，
            // 说明整个进程（含本线程）被冻住了 —— 这正是"卡死"最硬的一条证据。
            // 进程内的监视器看不到冻结发生的瞬间，但醒来后能把时长补记下来。
            if (dt > 2.5 && _seq > 2)
            {
                Event("PROC-FROZEN", "整体冻结约 " + dt.ToString("0.0") + " 秒（连监视线程一起停住）");
                try { Program.Log("FREEZE PROC-FROZEN 约 " + dt.ToString("0.0") + " 秒"); } catch { }
                Evidence("PROC-FROZEN");
            }

            _self.Refresh();

            // ---- CPU 拆分：UI 线程 vs 其它线程 ----
            TimeSpan cpuNow = _self.TotalProcessorTime;
            double cpu = (cpuNow - _cpuPrev).TotalMilliseconds / (dt * 10.0);
            _cpuPrev = cpuNow;

            double uiCpu = 0, othCpu = 0;
            try
            {
                TimeSpan ui = TimeSpan.Zero, all = TimeSpan.Zero;
                foreach (ProcessThread pt in _self.Threads)
                {
                    TimeSpan t = pt.TotalProcessorTime;
                    all += t;
                    if (pt.Id == _uiTid) ui += t;
                }
                uiCpu = (ui - _uiPrev).TotalMilliseconds / (dt * 10.0);
                othCpu = (all - _allPrev).TotalMilliseconds / (dt * 10.0) - uiCpu;
                _uiPrev = ui;
                _allPrev = all;
            }
            catch { }

            // ---- 消息泵计数（由 UI 线程侧的过滤器累加）----
            int msg = System.Threading.Interlocked.Exchange(ref Watch.RawMsg, 0);
            int timer = System.Threading.Interlocked.Exchange(ref Watch.RawTimer, 0);
            int paint = System.Threading.Interlocked.Exchange(ref Watch.RawPaint, 0);
            double msgRate = msg / dt;
            double timerRate = timer / dt;

            // ---- 画面指纹 ----
            string fp = "";
            int capMs = -1;
            string capState = "";
            IntPtr flash = FindFlash();
            if (flash == IntPtr.Zero) capState = "noflash";
            else
            {
                Stopwatch sw = Stopwatch.StartNew();
                fp = Fingerprint(flash);
                sw.Stop();
                capMs = (int)sw.ElapsedMilliseconds;
                if (fp == null) { fp = ""; capState = "err"; }
            }

            // ---- 应答性 ----
            bool hung = false;
            int nullMs = -1;
            try
            {
                IntPtr f = Program.FormHandle;
                if (f != IntPtr.Zero)
                {
                    hung = IsHungAppWindow(f);
                    IntPtr res;
                    Stopwatch sw = Stopwatch.StartNew();
                    IntPtr ok = SendMessageTimeout(f, 0, IntPtr.Zero, IntPtr.Zero, 2, 800, out res);
                    sw.Stop();
                    nullMs = (int)sw.ElapsedMilliseconds;
                    if (ok == IntPtr.Zero) { hung = true; nullMs = Math.Max(nullMs, 800); }
                }
            }
            catch { }

            // ---- 模块心跳（辅助模块每秒写 SOL，用文件时间戳判断）----
            double solAge = -1;
            try
            {
                string p = Potion.CurrentSolPath;
                if (p != null && System.IO.File.Exists(p))
                {
                    if (p != _lastSol) { _lastSol = p; _lastSolChange = now; }
                    solAge = (now - System.IO.File.GetLastWriteTime(p)).TotalSeconds;
                    if (solAge < 0) solAge = 0;
                }
            }
            catch { }

            // ---- 指纹状态 ----
            int same;
            lock (FrameLock)
            {
                if (fp.Length == 0) { same = _same; capState = capState.Length == 0 ? "empty" : capState; }
                else if (fp == _fpPrev) { _same++; same = _same; capState = "same"; }
                else { _same = 0; same = 0; capState = "chg"; _fpPrev = fp; }
                if (fp.Length != 0) _fpPrev = fp;
            }

            string fg = FgText();
            bool fgOurs = fg == "self" || fg == "host";
            bool icon = false;
            try { icon = IsIconic(Program.FormHandle); } catch { }

            uint gdi = 0, usr = 0;
            try
            {
                gdi = GetGuiResources(_self.Handle, 0);
                usr = GetGuiResources(_self.Handle, 1);
            }
            catch { }

            string line = "{\"ts\":\"" + now.ToString("yyyy-MM-ddTHH:mm:ss.fff") + "\""
                + ",\"n\":" + _seq
                + ",\"cpu\":" + F(cpu) + ",\"ui\":" + F(uiCpu) + ",\"oth\":" + F(othCpu)
                + ",\"vm\":" + (_self.VirtualMemorySize64 >> 20)
                + ",\"ws\":" + (_self.WorkingSet64 >> 20)
                + ",\"priv\":" + (_self.PrivateMemorySize64 >> 20)
                + ",\"thr\":" + _self.Threads.Count
                + ",\"gdi\":" + gdi + ",\"usr\":" + usr
                + ",\"msg\":" + F(msgRate) + ",\"timer\":" + F(timerRate) + ",\"paint\":" + paint
                + ",\"cap\":" + capMs + ",\"fp\":" + (capState == "chg" || capState == "same" ? "\"" + fp + "\"" : "null")
                + ",\"fps\":\"" + capState + "\",\"same\":" + same
                + ",\"hung\":" + (hung ? "true" : "false") + ",\"nullms\":" + nullMs
                + ",\"fg\":\"" + fg + "\",\"icon\":" + (icon ? "true" : "false")
                + ",\"speed\":" + F(Speed.Factor) + ",\"sol\":" + F(solAge)
                + ",\"mem\":" + (GC.GetTotalMemory(false) >> 20)
                + "}";

            Push(line);
            Append(line);

            // ---- 手动打点：把 binreeze\mark.txt 建出来即可（不需要热键）----
            try
            {
                string mark = System.IO.Path.Combine(_dir, "mark.txt");
                if (System.IO.File.Exists(mark))
                {
                    string note = "";
                    try { note = System.IO.File.ReadAllText(mark).Trim(); } catch { }
                    try { System.IO.File.Delete(mark); } catch { }
                    Event("MARK", "手动打点" + (note.Length > 0 ? "：" + note : ""));
                    Evidence("MARK");
                }
            }
            catch { }

            // ---- 判定 ----
            // 启动宽限期：页面导航期间 UI 线程本来就会被占住，此时判"无响应"是误报
            bool grace = (DateTime.Now - _startAt).TotalSeconds < 25;

            if (hung) _hangStreak++;
            else _hangStreak = 0;

            if (!grace && _hangStreak >= 2)
                Hit(1, "UI-HANG", "窗口连续 " + _hangStreak + " 秒不响应 nullms=" + nullMs + " fg=" + fg);

            if (!grace && fgOurs && !icon && same >= FrozenNeed && timerRate > 5)
                Hit(2, "FROZEN-VISUAL", "画面静止 " + same + " 秒，但消息泵仍在跑 timer=" + F(timerRate) + "/s");

            if (!grace && timerRate <= 0.2 && msgRate < 5 && !icon)
            {
                _pumpZero++;
                if (_pumpZero == PumpNeed) Hit(3, "PUMP-STALL", "消息与定时器同时归零 " + PumpNeed + " 秒");
            }
            else _pumpZero = 0;

            if (!grace && solAge > 15 && solAge < 600)
                Hit(4, "MODULE-STALE", "辅助模块心跳断了 sol=" + F(solAge) + "s");
        }

        /// <summary>命中异常：写事件、留一套现场（同类有节流）</summary>
        private static void Hit(int kind, string tag, string why)
        {
            bool dump = false;
            lock (Sync)
            {
                DateTime last = _lastDump[kind];
                if (last == DateTime.MinValue || (DateTime.Now - last).TotalSeconds >= DumpThrottleSec)
                {
                    _lastDump[kind] = DateTime.Now;
                    dump = true;
                }
            }
            Event(tag, why + (dump ? " → 留证" : "（留证节流中）"));
            try { Program.Log("FREEZE " + tag + " " + why); } catch { }
            if (dump) Evidence(tag);
        }

        // ---------------- 留证 ----------------

        private static void Evidence(string tag)
        {
            string sub = System.IO.Path.Combine(_dir,
                "ev-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + tag);
            try { System.IO.Directory.CreateDirectory(sub); }
            catch { return; }

            // 1) 游戏画面
            try
            {
                IntPtr f = FindFlash();
                if (f != IntPtr.Zero) SaveWindow(f, System.IO.Path.Combine(sub, "game.png"));
            }
            catch { }

            // 2) 整屏（看不出是不是被别的窗口挡住时很有用）
            try
            {
                Rectangle r = Screen.PrimaryScreen.Bounds;
                using (var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                        g.CopyFromScreen(r.X, r.Y, 0, 0, bmp.Size);
                    // JPEG：整屏 PNG 有 5MB，留证多了会占满盘
                    ImageCodecInfo jpg = JpegCodec();
                    if (jpg != null)
                    {
                        var ps = new System.Drawing.Imaging.EncoderParameters(1);
                        ps.Param[0] = new System.Drawing.Imaging.EncoderParameter(
                            System.Drawing.Imaging.Encoder.Quality, 80L);
                        bmp.Save(System.IO.Path.Combine(sub, "screen.jpg"), jpg, ps);
                    }
                    else bmp.Save(System.IO.Path.Combine(sub, "screen.png"), ImageFormat.Png);
                }
            }
            catch { }

            // 3) 线程快照
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("pid=" + _self.Id + " threads=" + _self.Threads.Count
                    + " vm=" + (_self.VirtualMemorySize64 >> 20) + "MB"
                    + " ws=" + (_self.WorkingSet64 >> 20) + "MB");
                foreach (ProcessThread pt in _self.Threads)
                {
                    string st = "?";
                    try { st = pt.ThreadState.ToString(); } catch { }
                    string wt = "?";
                    try { wt = pt.WaitReason.ToString(); } catch { }
                    sb.AppendLine("tid=" + pt.Id
                        + " state=" + st + " wait=" + wt
                        + " cpu=" + pt.TotalProcessorTime.TotalMilliseconds.ToString("0")
                        + "ms pri=" + pt.CurrentPriority
                        + " start=" + SafeStart(pt));
                }
                System.IO.File.WriteAllText(System.IO.Path.Combine(sub, "threads.txt"), sb.ToString(), Encoding.UTF8);
            }
            catch { }

            // 4) 子窗口树
            try
            {
                StringBuilder sb = new StringBuilder();
                IntPtr f = Program.FormHandle;
                sb.AppendLine("form=0x" + f.ToInt64().ToString("X") + " fg=" + FgText());
                if (f != IntPtr.Zero)
                {
                    EnumChildWindows(f, delegate(IntPtr h, IntPtr l)
                    {
                        var c = new StringBuilder(64);
                        GetClassName(h, c, 64);
                        var tx = new StringBuilder(128);
                        GetWindowText(h, tx, 128);
                        RECT r;
                        GetWindowRect(h, out r);
                        sb.AppendLine("0x" + h.ToInt64().ToString("X")
                            + " " + c.ToString()
                            + " vis=" + IsWindowVisible(h)
                            + " rect=" + r.L + "," + r.T + "," + (r.R - r.L) + "x" + (r.B - r.T)
                            + " title=" + tx.ToString());
                        return true;
                    }, IntPtr.Zero);
                }
                System.IO.File.WriteAllText(System.IO.Path.Combine(sub, "windows.txt"), sb.ToString(), Encoding.UTF8);
            }
            catch { }

            // 5) 最近采样（含触发前后）
            try
            {
                StringBuilder sb = new StringBuilder();
                lock (Sync)
                {
                    for (int i = 0; i < RingSize; i++)
                    {
                        int k = (_ringAt + i) % RingSize;
                        if (Ring[k] != null) sb.AppendLine(Ring[k]);
                    }
                }
                System.IO.File.WriteAllText(System.IO.Path.Combine(sub, "samples.jsonl"), sb.ToString(), Encoding.UTF8);
            }
            catch { }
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

        private static string SafeStart(ProcessThread pt)
        {
            try { return pt.StartTime.ToString("HH:mm:ss"); }
            catch { return "?"; }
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

        // ---------------- 指纹 ----------------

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

        private static IntPtr FindFlash()
        {
            try { if (_flash != IntPtr.Zero && W.IsWindow(_flash)) return _flash; }
            catch { }
            _flash = IntPtr.Zero;
            IntPtr f = Program.FormHandle;
            if (f == IntPtr.Zero) return IntPtr.Zero;
            EnumChildWindows(f, delegate(IntPtr h, IntPtr l)
            {
                var c = new StringBuilder(64);
                GetClassName(h, c, 64);
                if (c.ToString() == "MacromediaFlashPlayerActiveX") { _flash = h; return false; }
                return true;
            }, IntPtr.Zero);
            return _flash;
        }

        private static string FgText()
        {
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return "none";
                int pid = 0;
                GetWindowThreadProcessId(fg, out pid);
                if (pid == _self.Id) return "self";
                if (_hostPid != 0 && pid == _hostPid) return "host";
                return "other";
            }
            catch { return "?"; }
        }

        // ---------------- 输出 ----------------

        private static string F(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return "null";
            return v.ToString("0.0");
        }

        private static void Push(string line)
        {
            lock (Sync)
            {
                Ring[_ringAt] = line;
                _ringAt = (_ringAt + 1) % RingSize;
                _totalSamples++;
            }
        }

        private static void Event(string tag, string text)
        {
            string line = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] " + tag + " " + text;
            Append(line);
            lock (Sync)
            {
                Ring[_ringAt] = "{\"event\":\"" + tag.Replace("\"", "'") + "\",\"ts\":\""
                    + DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fff") + "\"}";
                _ringAt = (_ringAt + 1) % RingSize;
            }
        }

        private static void Append(string line)
        {
            try
            {
                lock (Sync)
                {
                    var fi = new System.IO.FileInfo(_log);
                    if (fi.Exists && fi.Length > LogMaxBytes)
                    {
                        string old = _log + ".1";
                        if (System.IO.File.Exists(old)) System.IO.File.Delete(old);
                        System.IO.File.Move(_log, old);
                    }
                    System.IO.File.AppendAllText(_log, line + "\r\n", Encoding.UTF8);
                }
            }
            catch { }
        }
    }
}
