using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace GameProcNs
{
    internal static class W
    {
        public const int WM_APP = 0x8000;
        public const int WM_TABREADY = WM_APP + 1;   // 子 -> 外壳：我的窗口好了
        public const int WM_RELOAD = WM_APP + 2;     // 外壳 -> 子：重新连接
        public const int WM_FOCUS = WM_APP + 3;      // 外壳 -> 子：把键盘焦点接回去
        public const int WM_CLOSETAB = WM_APP + 5;   // 子 -> 外壳：请把这个标签关掉
        public const int WM_SPEED = WM_APP + 4;      // 外壳 -> 子：设置变速倍率（x1000）

        public const int GWL_STYLE = -16;
        public const int GWL_EXSTYLE = -20;
        public const int WS_CHILD = 0x40000000;
        public const int WS_POPUP = unchecked((int)0x80000000);
        public const int WS_CAPTION = 0x00C00000;
        public const int WS_THICKFRAME = 0x00040000;
        public const int WS_BORDER = 0x00800000;
        public const int WS_EX_TOOLWINDOW = 0x00000080;

        public const uint SWP_NOZORDER = 0x0004;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_FRAMECHANGED = 0x0020;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        public static extern bool GetClientRect(IntPtr hWnd, out RECT r);

        [DllImport("user32.dll")]
        public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern IntPtr GetAncestor(IntPtr hWnd, int flags);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr pid);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        public static extern bool AttachThreadInput(uint attach, uint attachTo, bool fAttach);

        [DllImport("user32.dll")]
        public static extern IntPtr SetFocus(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr GetFocus();

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder s, int max);

        [DllImport("user32.dll")]
        public static extern int GetWindowLongPtr(IntPtr hWnd, int nIndex);

        public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("wininet.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool InternetSetCookie(string url, string name, string data);

        [DllImport("user32.dll")]
        public static extern short GetKeyState(int vk);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int L, T, R, B; }
    }

    /// <summary>能接收外壳指令的窗口（WM_RELOAD）</summary>
    /// <summary>
    /// 让 WebBrowser 控件跑在现代引擎上。
    ///
    /// 两件事，都是写 HKCU 的 FeatureControl（用户级、按 exe 名生效，不影响系统其它程序）：
    ///   1. FEATURE_BROWSER_EMULATION → 11001：IE11 标准模式。
    ///      不设的话控件默认落在 IE7 模式（7000），页面脚本和布局都按老引擎跑，很拖速度。
    ///      （注意：之前一直只给 GameHost.exe 设过，而控件其实跑在 GameProc.exe 里，等于没设。）
    ///   2. FEATURE_GPU_RENDERING → 1：允许控件用显卡渲染。
    ///      喜欢兼容模式的用户可以把它设成 0（软件渲染）。
    /// 特性是控件初始化时读取的，所以必须在 new WebBrowser() 之前写好。
    /// </summary>
    internal static class EmbedSetup
    {
        private const string EmulationKey = @"Software\Microsoft\Internet Explorer\Main\FeatureControl\FEATURE_BROWSER_EMULATION";
        private const string GpuKey = @"Software\Microsoft\Internet Explorer\Main\FeatureControl\FEATURE_GPU_RENDERING";
        private const int IE11Standard = 11001;
        private const int IE7Standard = 7000;

        private static string ExeName
        {
            get { return System.IO.Path.GetFileName(Application.ExecutablePath); }
        }

        public static void Apply()
        {
            // 每次启动都确保文档模式是 IE7（7000）。
            //
            // 为什么是 IE7：用户实测 IE7 下游戏完美运行（战斗、奥义、点击都正常）。
            // IE11 虽然程序化点击能生效，但和这款老游戏的 Flash 输入处理有冲突。
            //
            // 为什么要自动写：换机器、重装系统、或注册表被别的程序改动后，
            // 不写就会退回系统默认，用户还得手动设一遍。
            //
            // 可用环境变量 EASY_EMBED_MODE 覆盖：
            //   default / off / none  → 完全不碰注册表（保留手动设置）
            //   ie11                  → 用 IE11（11001），程序化点击更顺，但可能与奥义冲突
            //   gpu                   → 额外开启 GPU 渲染
            string mode = (Environment.GetEnvironmentVariable("EASY_EMBED_MODE") ?? "").Trim().ToLowerInvariant();
            if (mode == "default" || mode == "off" || mode == "none")
            {
                Program.Log("EMBED 使用系统默认设置（未改动注册表，按 EASY_EMBED_MODE 要求）");
                return;
            }

            int docMode = (mode == "ie11") ? IE11Standard : IE7Standard;
            bool forceGpu = mode == "gpu" || mode == "both";
            string exe = ExeName;
            try
            {
                // 显式指定 64 位注册表视图：32 位进程默认视图可能被 WOW64 重定向
                using (var baseKey = Microsoft.Win32.RegistryKey.OpenBaseKey(
                           Microsoft.Win32.RegistryHive.CurrentUser, Microsoft.Win32.RegistryView.Registry64))
                {
                    using (var k = baseKey.CreateSubKey(EmulationKey))
                    {
                        if (k != null)
                        {
                            object cur = k.GetValue(exe);
                            int curVal = (cur is int) ? (int)cur : -1;
                            if (curVal != docMode)
                                k.SetValue(exe, docMode, Microsoft.Win32.RegistryValueKind.DWord);
                        }
                    }

                    // GPU 渲染：只在明确要求时写，否则保持系统默认（不碰）
                    if (forceGpu)
                    {
                        using (var k = baseKey.CreateSubKey(GpuKey))
                            if (k != null) k.SetValue(exe, 1, Microsoft.Win32.RegistryValueKind.DWord);
                    }
                }
                string modeName = (mode == "ie11") ? "ie11"
                                : (mode == "gpu") ? "gpu"
                                : (mode == "both") ? "both"
                                                  : "ie7";
                Program.Log("EMBED 模式=" + modeName
                    + " 文档模式=" + (docMode == IE11Standard ? "IE11(11001)" : "IE7(7000)")
                    + " GPU渲染=" + (forceGpu ? "开启" : "跟随系统"));
            }
            catch (Exception ex) { Program.Log("EMBED 写注册表失败 " + ex.Message); }
        }

        /// <summary>从 settings.json 读一个布尔开关（读不到就当 false）</summary>
        private static bool ReadFlag(string key)
        {
            try
            {
                string path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json");
                if (!System.IO.File.Exists(path)) return false;
                string raw = System.IO.File.ReadAllText(path);
                int i = raw.IndexOf("\"" + key + "\"");
                if (i < 0) return false;
                int colon = raw.IndexOf(':', i);
                if (colon < 0) return false;
                int end = raw.IndexOfAny(new[] { ',', '}', '\r', '\n' }, colon);
                if (end < 0) end = raw.Length;
                return raw.Substring(colon, end - colon).ToLowerInvariant().Contains("true");
            }
            catch { return false; }
        }
    }

    internal sealed class ProcForm : Form
    {
        public bool ReloadRequested;
        public bool FocusRequested;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == W.WM_RELOAD)
            {
                ReloadRequested = true;
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == W.WM_SPEED)
            {
                Speed.Set(m.WParam.ToInt32() / 1000.0);
                Program.Log("SPEED 收到 x" + Speed.Factor.ToString("0.0"));
                m.Result = IntPtr.Zero;
                return;
            }

            if (m.Msg == W.WM_FOCUS)
            {
                FocusRequested = true;
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }
    }

    /// <summary>
    /// 跨进程嵌入后键盘焦点会留在外壳进程，游戏里打字就没反应。
    /// 鼠标一按到这里，就把本进程线程挂到前台线程上抢一次焦点（IE 内部窗口才是真正要焦点的那一层）。
    /// </summary>
    /// <summary>
    /// 变速：直接使用 EasyLauncher 的 native/clock.c（官方 MinHook v1.3.4 + hde32 反汇编器）。
    ///
    /// 为什么不是用它发布的二进制：它压缩包里的 easy-clock.dll / easy-clockctl.exe 全是 x64，
    /// 而我们的 Flash 宿主（IE + ActiveX）只能是 32 位，64 位 DLL 无法 LoadLibrary 进 x86 进程。
    /// 所以拿它的源码，用 zig（MinGW-w64 x86）交叉编译成 easyclock32.dll。
    ///
    /// 它的做法（和 360 一致）：在被选进程内用 MinHook 挂**函数入口**——
    /// QueryPerformanceCounter / GetTickCount / GetTickCount64 / timeGetTime，
    /// 四个接口共享一条以 QPC 为基础的虚拟时间轴，切倍率保留累积时间；
    /// 不 Hook Sleep、不改系统计时器精度、不动进程优先级和电源计划。
    /// </summary>
    internal static class Speed
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string path);
        [DllImport("kernel32.dll")]
        private static extern int GetLastError();

        [DllImport("easyclock32.dll", EntryPoint = "EasyClockStart")]
        private static extern int NativeStart();
        [DllImport("easyclock32.dll", EntryPoint = "EasyClockSetRate")]
        private static extern void NativeSetRate(double rate);
        [DllImport("easyclock32.dll", EntryPoint = "EasyClockGetRate")]
        private static extern double NativeGetRate();
        [DllImport("easyclock32.dll", EntryPoint = "EasyClockHookCount")]
        private static extern int NativeHooks();
        [DllImport("easyclock32.dll", EntryPoint = "EasyClockHits")]
        private static extern long NativeHits();
        [DllImport("easyclock32.dll", EntryPoint = "EasyClockResetHits")]
        private static extern void NativeResetHits();
        [DllImport("easyclock32.dll", EntryPoint = "EasyClockEnabled")]
        private static extern int NativeEnabled();
        [DllImport("easyclock32.dll", EntryPoint = "EasyClockMinimal")]
        private static extern int NativeMinimal();

        private static bool _tried;
        private static bool _ok;
        private static double _rate = 1.0;

        public static bool Ready { get { return _ok; } }
        public static double Factor { get { return _rate; } }

        public static void Install()
        {
            if (_tried) return;
            _tried = true;
            try
            {
                string path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "easyclock32.dll");
                IntPtr lib = LoadLibraryW(path);
                if (lib == IntPtr.Zero)
                {
                    Program.Log("SPEED 加载 easyclock32.dll 失败 err=" + GetLastError());
                    return;
                }
                int rc = NativeStart();
                _ok = (rc == 0);
                // enabled=0 表示钩子已装好但按 1x 策略暂未启用（零开销）。
                Program.Log("SPEED EasyClock 启动 rc=" + rc + " hooks=" + NativeHooks()
                    + " enabled=" + NativeEnabled()
                    + (NativeMinimal() != 0 ? " 模式=极简" : " 模式=全量")
                    + " rate=" + NativeGetRate().ToString("0.00"));
            }
            catch (Exception ex) { Program.Log("SPEED 启动异常 " + ex.Message); }
        }

        /// <summary>诊断用：读取并清零"被缩放的时钟读数"计数</summary>
        public static long TakeHits()
        {
            if (!_ok) return 0;
            long n = NativeHits();
            NativeResetHits();
            return n;
        }

        public static void Set(double rate)
        {
            if (rate < 0.1) rate = 0.1;
            if (rate > 20) rate = 20;
            _rate = rate;
            if (!_ok) return;
            try
            {
                NativeSetRate(rate);
                Program.Log("SPEED 倍率 -> x" + NativeGetRate().ToString("0.00")
                    + (NativeEnabled() != 0 ? "（钩子启用）" : "（钩子未启用，首次用倍速时挂载）"));
            }
            catch (Exception ex) { Program.Log("SPEED 设置异常 " + ex.Message); }
        }
    }

    internal sealed class MouseFocusFilter : IMessageFilter
    {
        private static readonly bool DiagKeys = Environment.GetEnvironmentVariable("KEY_DIAG") == "1";
        private static bool _ctrlDown;

        public bool PreFilterMessage(ref Message m)
        {
            if (DiagKeys && m.Msg == 0x0100)   // WM_KEYDOWN
            {
                Program.Log("KEYDOWN vk=0x" + m.WParam.ToInt32().ToString("X2"));
            }

            // IE 自己把 Ctrl+W 当成"关闭窗口"，会把整个外壳一起关掉。
            // 这里先吃掉，改成"请求外壳关掉我这个标签"。修饰键靠消息流自己记，
            // GetKeyState 在消息过滤器里不可靠。
            if (m.Msg == 0x0100 || m.Msg == 0x0101 || m.Msg == 0x0104 || m.Msg == 0x0105)
            {
                int kvk = m.WParam.ToInt32();
                bool kdown = (m.Msg == 0x0100 || m.Msg == 0x0104);
                if (kvk == 0x11) { _ctrlDown = kdown; return false; }
                // 关标签的快捷键已取消：这里只把 Ctrl+W 吃掉，
                // 既不会关标签，也不会让 IE 把整个窗口关掉。
                if (kdown && kvk == 0x57 && _ctrlDown)
                {
                    return true;
                }
            }

            if (m.Msg == 0x0201 || m.Msg == 0x0204 || m.Msg == 0x0207 || m.Msg == 0x020B)
            {
                Program.GrabFocus();
            }
            return false;
        }
    }

    /// <summary>
    /// 只做计数，不拦任何消息。用来判断游戏窗口还出不出新帧。
    /// </summary>
    internal sealed class WatchFilter : IMessageFilter
    {
        public bool PreFilterMessage(ref Message m)
        {
            if (!Watch.Enabled) return false;
            if (m.Msg == 0x000F) Watch.NotePaint();        // WM_PAINT
            else if (m.Msg == 0x0113) Watch.NoteTimer();   // WM_TIMER
            Watch.NoteAny();
            return false;
        }
    }

    /// <summary>
    /// 只读黑匣子 v2：每 15 秒一行写 watch.log。
    ///
    /// v1 用 WM_PAINT 计数判断“画面有没有出帧”，实测作废：wmode=direct 的 Flash 根本不走 WM_PAINT
    /// （健康状态下也恒为 0），会全程误报停帧。v2 改成直接取画面指纹：
    /// 每 15 秒对 Flash 控件做一次 PrintWindow，稀疏抽 4000 个点算 FNV 指纹，与上一次比对。
    ///   成本约 30ms / 15 秒（0.2%），且只在游戏处于前台时才采 —— 后台时 Flash 自己被限速，
    ///   画面本来就不动，采了必误判。
    /// 判据：连续 3 次指纹完全相同（45 秒画面一个字都没变）→ 判为停帧，dump 一次现场。
    ///
    /// 三条硬约束（都是踩过的坑）：
    ///   1. 绝不按帧率抓屏：本机一次抓屏固定 33ms，20ms 一次的采样会把 UI 线程吃满，游戏直接冻死；
    ///   2. 采样与抓图都在独立线程：UI 线程真卡住时 WinForms 定时器不会走，那就采不到现场；
    ///   3. 不动任何状态：不 nudge、不重载、不发消息，只写文件。
    ///
    /// 关掉：set WATCH=0
    /// </summary>
    internal static class Watch
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct GTI
        {
            public int cbSize;
            public int flags;
            public IntPtr hwndActive;
            public IntPtr hwndFocus;
            public IntPtr hwndCapture;
            public IntPtr hwndMenuOwner;
            public IntPtr hwndMoveSize;
            public IntPtr hwndCaret;
            public int careL;
            public int careT;
            public int careR;
            public int careB;
        }

        [DllImport("user32.dll")]
        private static extern bool GetGUIThreadInfo(int tid, ref GTI g);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr h);
        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr h, out W.RECT r);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, IntPtr l,
            uint flags, uint timeout, out IntPtr res);

        private static readonly object Sync = new object();
        private static readonly object FrameLock = new object();

        private static int _paint;
        private static int _timer;
        private static int _msg;
        private static volatile bool _on;
        private static System.Threading.Timer _tm;
        private static System.Threading.Thread _cap;
        private static Process _self;
        private static Process _host;
        private static int _hostPid;
        private static int _uiTid;
        private static TimeSpan _selfCpu;
        private static TimeSpan _hostCpu;
        private static TimeSpan _uiCpu;
        private static DateTime _last = DateTime.MinValue;
        private static string _file = "";
        private static string _file1 = "";

        // 抓图线程写、采样线程读
        private static string _sigLast = "";
        private static string _frameState = "-";
        private static int _capMs = -1;
        private static bool _capBroken;
        private static IntPtr _flash = IntPtr.Zero;

        private static int _sameCount;
        private static int _stallSec;
        private static bool _stalled;

        public static bool Enabled { get { return _on; } }

        // 供 FreezeMon 独立消费的计数：Watch 自己用 _msg/_timer/_paint，
        // 这里另存一份，避免两个消费者互相把对方的计数清零。
        public static int RawMsg;
        public static int RawTimer;
        public static int RawPaint;

        public static void NotePaint() { _paint++; System.Threading.Interlocked.Increment(ref RawPaint); }
        public static void NoteTimer() { _timer++; System.Threading.Interlocked.Increment(ref RawTimer); }
        public static void NoteAny() { _msg++; System.Threading.Interlocked.Increment(ref RawMsg); }

        public static void Start()
        {
            try
            {
                if (Environment.GetEnvironmentVariable("WATCH") == "0")
                {
                    Program.Log("WATCH 黑匣子关闭（WATCH=0）");
                    return;
                }
                _file = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "watch.log");
                _file1 = _file + ".1";
                _self = Process.GetCurrentProcess();
                _uiTid = (int)W.GetCurrentThreadId();
                if (Program.ParentHandle != IntPtr.Zero)
                {
                    int hp = 0;
                    GetWindowThreadProcessId(Program.ParentHandle, out hp);
                    _hostPid = hp;
                }
                RefreshHost();
                _selfCpu = _self.TotalProcessorTime;
                _on = true;
                _cap = new System.Threading.Thread(CaptureLoop);
                _cap.IsBackground = true;
                _cap.Name = "WatchCapture";
                _cap.Priority = System.Threading.ThreadPriority.BelowNormal;
                _cap.Start();
                _tm = new System.Threading.Timer(Tick, null, 15000, 15000);
                Write("WATCH 启动 pid=" + _self.Id + " zone=" + Program.ZoneId
                    + " v2：每 15 秒一行，画面指纹判活；WATCH=0 可关");
            }
            catch (Exception ex)
            {
                try { Program.Log("WATCH 启动失败 " + ex.Message); } catch { }
            }
        }

        // ---------------- 抓图线程 ----------------
        private static void CaptureLoop()
        {
            System.Threading.Thread.Sleep(8000);   // 等页面把 Flash 挂上来
            while (_on)
            {
                try
                {
                    CaptureOnce();
                }
                catch { }
                System.Threading.Thread.Sleep(15000);
            }
        }

        private static void CaptureOnce()
        {
            if (_capBroken) return;
            IntPtr h = FindFlash();
            if (h == IntPtr.Zero) { lock (FrameLock) { _frameState = "nofla"; } return; }

            // 后台时 Flash 自己会被限速，画面本来就不动，采了必误判
            if (!ForegroundOurs()) { lock (FrameLock) { _frameState = "bg"; } return; }

            // UI 线程要是真卡住了，PrintWindow 会永远等下去 —— 先用带超时的 WM_NULL 探一下
            IntPtr res;
            if (SendMessageTimeout(Program.FormHandle, 0, IntPtr.Zero, IntPtr.Zero, 3, 1500, out res) == IntPtr.Zero)
            {
                lock (FrameLock) { _frameState = "uihang"; }
                return;
            }

            Stopwatch sw = Stopwatch.StartNew();
            string sig = Fingerprint(h);
            sw.Stop();

            lock (FrameLock)
            {
                _capMs = (int)sw.ElapsedMilliseconds;
                if (sig == null) { _frameState = "err"; return; }
                if (_sigLast.Length != 0 && sig == _sigLast) _frameState = "same";
                else _frameState = "chg";
                _sigLast = sig;
            }
        }

        private static string Fingerprint(IntPtr hwnd)
        {
            W.RECT r;
            if (!GetClientRect(hwnd, out r)) return null;
            int w = r.R - r.L;
            int h = r.B - r.T;
            if (w < 16 || h < 16) return null;
            Bitmap bmp = null;
            try
            {
                bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    IntPtr hdc = g.GetHdc();
                    bool ok = PrintWindow(hwnd, hdc, 2);   // PW_RENDERFULLCONTENT
                    g.ReleaseHdc(hdc);
                    if (!ok) { _capBroken = true; return null; }
                }
                System.Drawing.Imaging.BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h),
                    System.Drawing.Imaging.ImageLockMode.ReadOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);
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
            catch { _capBroken = true; return null; }
            finally { if (bmp != null) bmp.Dispose(); }
        }

        private static IntPtr FindFlash()
        {
            if (_flash != IntPtr.Zero && W.IsWindow(_flash)) return _flash;
            _flash = IntPtr.Zero;
            IntPtr f = Program.FormHandle;
            if (f == IntPtr.Zero) return IntPtr.Zero;
            W.EnumChildWindows(f, delegate(IntPtr h, IntPtr l)
            {
                StringBuilder c = new StringBuilder(64);
                W.GetClassName(h, c, 64);
                if (c.ToString() == "MacromediaFlashPlayerActiveX") { _flash = h; return false; }
                return true;
            }, IntPtr.Zero);
            return _flash;
        }

        // ---------------- 采样线程 ----------------
        private static void Tick(object state)
        {
            try
            {
                if (!_on) return;
                DateTime now = DateTime.Now;
                double sec = _last == DateTime.MinValue ? 15.0 : (now - _last).TotalSeconds;
                if (sec < 0.05) sec = 0.05;
                _last = now;

                _self.Refresh();
                TimeSpan sc = _self.TotalProcessorTime;
                double cpu = (sc - _selfCpu).TotalMilliseconds / (sec * 10.0);
                _selfCpu = sc;

                // UI 线程 vs 其它线程的 CPU 拆分：停帧时“引擎线程全闲、只剩 UI 线程在泵消息”是个强特征
                double uiCpu = 0, othCpu = 0;
                try
                {
                    TimeSpan uiNow = TimeSpan.Zero;
                    TimeSpan othNow = TimeSpan.Zero;
                    foreach (ProcessThread pt in _self.Threads)
                    {
                        TimeSpan ptt = pt.TotalProcessorTime;
                        if (pt.Id == _uiTid) uiNow += ptt; else othNow += ptt;
                    }
                    uiCpu = (uiNow - _uiCpu).TotalMilliseconds / (sec * 10.0);
                    othCpu = (uiNow + othNow - _uiCpu - _othCpu).TotalMilliseconds / (sec * 10.0) - uiCpu;
                    _uiCpu = uiNow;
                    _othCpu = uiNow + othNow;
                }
                catch { }

                RefreshHost();
                double hcpu = -1;
                if (_host != null)
                {
                    TimeSpan hc = _host.TotalProcessorTime;
                    hcpu = (hc - _hostCpu).TotalMilliseconds / (sec * 10.0);
                    _hostCpu = hc;
                }

                int p = System.Threading.Interlocked.Exchange(ref _paint, 0);
                int t = System.Threading.Interlocked.Exchange(ref _timer, 0);
                int m = System.Threading.Interlocked.Exchange(ref _msg, 0);

                string fstate;
                int capms;
                lock (FrameLock)
                {
                    fstate = _frameState;
                    capms = _capMs;
                }

                StringBuilder sb = new StringBuilder(360);
                sb.Append("t=").Append(now.ToString("HH:mm:ss"));
                sb.Append(" rate=").Append(Speed.Factor.ToString("0.00"));
                sb.Append(" cpu=").Append(cpu.ToString("0.0")).Append('%');
                sb.Append(" ui=").Append(uiCpu.ToString("0.0")).Append('%');
                sb.Append(" oth=").Append(othCpu < 0 ? "0.0" : othCpu.ToString("0.0")).Append('%');
                sb.Append(" hostcpu=").Append(hcpu < 0 ? "?" : hcpu.ToString("0.0") + "%");
                sb.Append(" vm=").Append((int)(_self.VirtualMemorySize64 / 1048576)).Append("MB");
                sb.Append(" ws=").Append((int)(_self.WorkingSet64 / 1048576)).Append("MB");
                sb.Append(" thr=").Append(_self.Threads.Count);
                if (_host != null)
                {
                    sb.Append(" hostvm=").Append((int)(_host.VirtualMemorySize64 / 1048576)).Append("MB");
                    sb.Append(" hostthr=").Append(_host.Threads.Count);
                }
                sb.Append(" msg=").Append((int)(m / sec)).Append("/s");
                sb.Append(" timer=").Append((t / sec).ToString("0.0")).Append("/s");
                sb.Append(" frame=").Append(fstate);
                sb.Append(" capms=").Append(capms < 0 ? "?" : capms.ToString());
                sb.Append(" fg=").Append(FgText());
                sb.Append(" foc=").Append(FocusText());
                Write(sb.ToString());

                // ---- 停帧判定：只看画面指纹，paint 一律不参与 ----
                if (fstate == "same") _sameCount++;
                else if (fstate == "chg") _sameCount = 0;

                if (!_stalled && _sameCount >= 3)
                {
                    _stalled = true;
                    _stallSec = 0;
                    Write("WATCH STALL begin 连续" + _sameCount + "次采样画面指纹完全相同（约 45 秒没动）");
                    try { Program.Log("WATCH STALL begin 画面停止重绘"); } catch { }
                    Dump("begin");
                }
                else if (_stalled)
                {
                    if (fstate == "chg")
                    {
                        _stalled = false;
                        _sameCount = 0;
                        Write("WATCH STALL end 画面恢复，停帧约" + _stallSec + "秒");
                        try { Program.Log("WATCH STALL end 停帧约" + _stallSec + "秒"); } catch { }
                    }
                    else if (fstate == "same")
                    {
                        _stallSec += 15;
                        if (_stallSec == 30 || _stallSec == 90 || _stallSec == 300)
                        {
                            Dump("stall+" + _stallSec + "s");
                        }
                    }
                }
            }
            catch { }
        }

        private static TimeSpan _othCpu;

        private static void RefreshHost()
        {
            try
            {
                if (_hostPid == 0) { _host = null; return; }
                if (_host == null || _host.Id != _hostPid)
                {
                    _host = Process.GetProcessById(_hostPid);
                    _hostCpu = _host.TotalProcessorTime;
                }
                _host.Refresh();
            }
            catch { _host = null; }
        }

        private static bool ForegroundOurs()
        {
            try
            {
                IntPtr fg = W.GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                int pid = 0;
                GetWindowThreadProcessId(fg, out pid);
                return pid == _self.Id || (_hostPid != 0 && pid == _hostPid);
            }
            catch { return false; }
        }

        private static string FgText()
        {
            try
            {
                IntPtr fg = W.GetForegroundWindow();
                if (fg == IntPtr.Zero) return "none";
                int pid = 0;
                GetWindowThreadProcessId(fg, out pid);
                if (pid == _self.Id) return "self";
                if (_hostPid != 0 && pid == _hostPid) return "host";
                return "other" + pid;
            }
            catch { return "?"; }
        }

        private static string FocusText()
        {
            try
            {
                GTI g = new GTI();
                g.cbSize = Marshal.SizeOf(typeof(GTI));
                if (!GetGUIThreadInfo(_uiTid, ref g)) return "?";
                if (g.hwndFocus == IntPtr.Zero) return "none";
                StringBuilder c = new StringBuilder(64);
                W.GetClassName(g.hwndFocus, c, 64);
                return c.ToString() + "(0x" + g.hwndFocus.ToInt64().ToString("X") + ")";
            }
            catch { return "?"; }
        }

        private static void Dump(string tag)
        {
            try
            {
                Write("WATCH DUMP " + tag + " fg=" + FgText() + " foc=" + FocusText());
                IntPtr f = Program.FormHandle;
                if (f == IntPtr.Zero) { Write("WATCH DUMP 没有窗口句柄"); return; }
                W.EnumChildWindows(f, delegate(IntPtr h, IntPtr l)
                {
                    StringBuilder c = new StringBuilder(64);
                    W.GetClassName(h, c, 64);
                    StringBuilder tx = new StringBuilder(160);
                    GetWindowText(h, tx, 160);
                    Write("WATCH DUMP child 0x" + h.ToInt64().ToString("X")
                        + " " + c.ToString()
                        + " vis=" + W.IsWindowVisible(h)
                        + " en=" + IsWindowEnabled(h)
                        + " title=" + tx.ToString());
                    return true;
                }, IntPtr.Zero);
            }
            catch (Exception ex) { Write("WATCH DUMP 失败 " + ex.Message); }
        }

        private static void Write(string s)
        {
            try
            {
                lock (Sync)
                {
                    System.IO.FileInfo fi = new System.IO.FileInfo(_file);
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                    {
                        if (System.IO.File.Exists(_file1)) System.IO.File.Delete(_file1);
                        System.IO.File.Move(_file, _file1);
                    }
                    System.IO.File.AppendAllText(_file,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + s + "\r\n", Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    /// <summary>
    /// 一个标签 = 一个 GameProc 进程 = 一份独立的 2GB 地址空间 + 独立的 Flash 实例。
    /// 启动后把自己的窗口 SetParent 到外壳给的容器 Panel 里，看起来就像标签页的内容区。
    /// 只加载 main.html，永不显示选区页（选区页那几个按钮在 IE 里是坏的）。
    /// </summary>

    /// <summary>
    /// 体力药水辅助（自研）。分两层，互不依赖：
    ///   交付层：接管 wininet!InternetReadFile，把 entry.swf 的字节流换成打过补丁的版本；
    ///   采集层：轮询 Flash 写出的 easyPotion.sol，把一行状态文本解析后落盘。
    /// 三重关闭（任一即可，关掉后不装钩子、不写日志，游戏行为与原生一致）：
    ///   1) 环境变量 EASY_POTION=0
    ///   2) settings.json 里 recordPotionGains=false
    ///   3) 删除 bin\assist 目录
    /// </summary>
    internal static class Potion
    {
        private const string PatchName = "entry-patch.swf";
        private const string BaseHeadName = "entry-base.head";
        private const string BaseMetaName = "entry-base.txt";
        private const string SolName = "easyPotion.sol";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string procName);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualAlloc(IntPtr addr, UIntPtr size, uint allocType, uint protect);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualProtect(IntPtr addr, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32.dll")]
        private static extern bool FlushInstructionCache(IntPtr process, IntPtr addr, UIntPtr size);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string path);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate bool ReadFileFn(IntPtr hFile, IntPtr lpBuffer, uint toRead, out uint read);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate bool QueryInfoFn(IntPtr hRequest, uint infoLevel, IntPtr buffer,
                                          ref uint bufferLength, IntPtr index);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate bool QueryAvailFn(IntPtr hFile, out uint available, uint flags, IntPtr context);

        [DllImport("wininet.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool InternetQueryOptionW(IntPtr h, uint option, IntPtr buffer, ref uint len);

        private const uint MEM_COMMIT = 0x1000;
        private const uint MEM_RESERVE = 0x2000;
        private const uint PAGE_EXECUTE_READWRITE = 0x40;

        private static byte[] _patch;
        private static byte[] _baseHead;
        private static int _baseTotal;
        private static int _baseDeclared;
        private static IntPtr _target;
        private static IntPtr _trampoline;
        private static ReadFileFn _hookDelegate;
        private static ReadFileFn _original;
        private static readonly object _gate = new object();
        private static readonly Dictionary<IntPtr, int> _states = new Dictionary<IntPtr, int>();
        private static System.Threading.Timer _timer;
        private static string _solPath;
        private static int _lastSeq = -1;
        private static int _reads;
        private static int _swfSeen;
        private static int _diagCount;
        private static byte[] _dump;
        private static int _dumpPos;
        private static int _dumpTotal;
        private static IntPtr _dumpHandle;
        private static bool _dumpMode;
        private static int _warned;

        // —— 长度锁相关 ——
        // lenfree.on 存在时启用：补丁不再补零到基线长度，长度由 HttpQueryInfoW /
        // InternetQueryDataAvailable 回答。删掉该文件即回到等长模式。
        private static bool _lenFree;
        private static QueryInfoFn _queryDelegate;
        private static QueryInfoFn _origQueryInfo;
        private static QueryAvailFn _availDelegate;
        private static QueryAvailFn _origAvail;
        private static int _lenQuerySeen;
        private static int _availSeen;
        private static readonly Dictionary<IntPtr, bool> _entryHandles = new Dictionary<IntPtr, bool>();

        /// <summary>入口：由 Program.Main 在创建 WebBrowser 之前调用</summary>
        public static void Install()
        {
            try
            {
                if (Environment.GetEnvironmentVariable("EASY_POTION") == "0")
                {
                    Program.Log("POTION 未启用：EASY_POTION=0");
                    return;
                }
                if (!ReadSwitch("recordPotionGains"))
                {
                    Program.Log("POTION 未启用：settings.json 里 recordPotionGains 不是 true");
                    return;
                }
                string dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assist");
                if (!System.IO.Directory.Exists(dir))
                {
                    Program.Log("POTION 未启用：缺少 assist 目录");
                    return;
                }
                _lenFree = System.IO.File.Exists(System.IO.Path.Combine(dir, "lenfree.on"));
                if (_lenFree) Program.Log("POTION 长度锁开关：已打开（lenfree.on 存在）");
                if (!LoadData(dir)) return;
                if (!InstallHook()) return;
                // 模块投递服务：引导器从本地 HTTP 取功能模块，长度不再受 Content-Length 约束
                AssistSrv.Start(dir);
                _timer = new System.Threading.Timer(Tick, null, 3000, 2000);
                Program.Log("POTION 已启用：补丁 " + _patch.Length + " 字节，基线 " + _baseTotal + "/" + _baseDeclared);
            }
            catch (Exception ex)
            {
                Program.Log("POTION 启用失败 " + ex.Message);
            }
        }

        private static bool ReadSwitch(string key)
        {
            try
            {
                string path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json");
                if (!System.IO.File.Exists(path)) return false;
                string raw = System.IO.File.ReadAllText(path);
                int i = raw.IndexOf("\"" + key + "\"");
                if (i < 0) return false;
                int colon = raw.IndexOf(':', i);
                if (colon < 0) return false;
                int end = raw.IndexOfAny(new[] { ',', '}', '\r', '\n' }, colon);
                if (end < 0) end = raw.Length;
                return raw.Substring(colon, end - colon).ToLowerInvariant().Contains("true");
            }
            catch { return false; }
        }

        private static bool LoadData(string dir)
        {
            try
            {
                string p = System.IO.Path.Combine(dir, PatchName);
                string h = System.IO.Path.Combine(dir, BaseHeadName);
                string m = System.IO.Path.Combine(dir, BaseMetaName);
                if (!System.IO.File.Exists(p) || !System.IO.File.Exists(h) || !System.IO.File.Exists(m))
                {
                    Program.Log("POTION 未启用：assist 文件不全");
                    return false;
                }
                _patch = System.IO.File.ReadAllBytes(p);
                _baseHead = System.IO.File.ReadAllBytes(h);
                string meta = System.IO.File.ReadAllText(m).Trim();
                string[] parts = meta.Split(';');
                if (parts.Length < 2) { Program.Log("POTION 未启用：基线格式错误"); return false; }
                int.TryParse(parts[0], out _baseTotal);
                int.TryParse(parts[1], out _baseDeclared);
                if (_baseTotal <= 0 || _baseDeclared <= 0 || (!_lenFree && _patch.Length != _baseTotal))
                {
                    Program.Log("POTION 未启用：补丁与基线长度不符");
                    return false;
                }
                _dumpMode = Environment.GetEnvironmentVariable("EASY_POTION_DUMP") == "1";
                if (_dumpMode) Program.Log("POTION 处于只抓取模式（不替换）");
                return true;
            }
            catch (Exception ex)
            {
                Program.Log("POTION 读取数据失败 " + ex.Message);
                return false;
            }
        }

        /// <summary>把 wininet!InternetReadFile 开头 5 字节改成跳转；只接受标准热补丁前导</summary>
        private static bool InstallHook()
        {
            // WebBrowser 尚未创建时 wininet 还没被加载，先主动加载再接管
            IntPtr mod = GetModuleHandle("wininet.dll");
            if (mod == IntPtr.Zero) LoadLibraryW("wininet.dll");
            mod = GetModuleHandle("wininet.dll");
            if (mod == IntPtr.Zero) { Program.Log("POTION 未启用：wininet 无法加载"); return false; }
            IntPtr fn = GetProcAddress(mod, "InternetReadFile");
            if (fn == IntPtr.Zero) { Program.Log("POTION 未启用：找不到 InternetReadFile"); return false; }

            _hookDelegate = new ReadFileFn(OnRead);
            if (!PatchEntry("InternetReadFile", Marshal.GetFunctionPointerForDelegate(_hookDelegate), out _trampoline))
            {
                Program.Log("POTION 未启用：InternetReadFile 接管失败");
                return false;
            }
            _original = (ReadFileFn)Marshal.GetDelegateForFunctionPointer(_trampoline, typeof(ReadFileFn));
            _target = fn;

            if (_lenFree) InstallLengthHooks();
            return true;
        }

        /// <summary>长度锁：再接管两个"长度归谁回答"的 API；任一失败只告警，不影响内容替换</summary>
        private static void InstallLengthHooks()
        {
            _queryDelegate = new QueryInfoFn(OnQueryInfo);
            IntPtr tq;
            if (PatchEntry("HttpQueryInfoW", Marshal.GetFunctionPointerForDelegate(_queryDelegate), out tq))
                _origQueryInfo = (QueryInfoFn)Marshal.GetDelegateForFunctionPointer(tq, typeof(QueryInfoFn));
            else
                Program.Log("POTION 长度锁：HttpQueryInfoW 接管失败，长度不会被改写");

            _availDelegate = new QueryAvailFn(OnQueryAvail);
            IntPtr ta;
            if (PatchEntry("InternetQueryDataAvailable", Marshal.GetFunctionPointerForDelegate(_availDelegate), out ta))
                _origAvail = (QueryAvailFn)Marshal.GetDelegateForFunctionPointer(ta, typeof(QueryAvailFn));
            else
                Program.Log("POTION 长度锁：InternetQueryDataAvailable 接管失败");

            Program.Log("POTION 长度锁：补丁 " + _patch.Length + " 字节，基线 " + _baseTotal +
                        "（差 " + (_patch.Length - _baseTotal).ToString() + "）");
        }

        /// <summary>通用热补丁：复制 5 字节到跳板，再在入口写 JMP，返回跳板地址</summary>
        private static bool PatchEntry(string procName, IntPtr hookFn, out IntPtr trampoline)
        {
            trampoline = IntPtr.Zero;
            IntPtr mod = GetModuleHandle("wininet.dll");
            if (mod == IntPtr.Zero) return false;
            IntPtr fn = GetProcAddress(mod, procName);
            if (fn == IntPtr.Zero) { Program.Log("POTION 钩子跳过 " + procName + "：找不到导出"); return false; }

            byte[] head = new byte[5];
            Marshal.Copy(fn, head, 0, 5);
            if (head[0] != 0x8B || head[1] != 0xFF || head[2] != 0x55 || head[3] != 0x8B || head[4] != 0xEC)
            {
                Program.Log("POTION 钩子跳过 " + procName + "：前导不是标准热补丁形式 " + BitConverter.ToString(head));
                return false;
            }

            IntPtr tramp = VirtualAlloc(IntPtr.Zero, (UIntPtr)64, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
            if (tramp == IntPtr.Zero) { Program.Log("POTION 钩子 " + procName + "：VirtualAlloc 失败"); return false; }
            Marshal.Copy(head, 0, tramp, 5);
            byte[] back = Jmp((IntPtr)(tramp.ToInt64() + 5), (IntPtr)(fn.ToInt64() + 5));
            Marshal.Copy(back, 0, (IntPtr)(tramp.ToInt64() + 5), 5);

            byte[] patch = Jmp(fn, hookFn);
            uint old;
            if (!VirtualProtect(fn, (UIntPtr)5, PAGE_EXECUTE_READWRITE, out old))
            {
                Program.Log("POTION 钩子 " + procName + "：VirtualProtect 失败");
                return false;
            }
            Marshal.Copy(patch, 0, fn, 5);
            uint tmp;
            VirtualProtect(fn, (UIntPtr)5, old, out tmp);
            FlushInstructionCache(GetCurrentProcess(), fn, (UIntPtr)5);
            trampoline = tramp;
            return true;
        }

        private static byte[] Jmp(IntPtr from, IntPtr to)
        {
            long rel = to.ToInt64() - (from.ToInt64() + 5);
            if (rel < int.MinValue || rel > int.MaxValue) throw new InvalidOperationException("跳转距离超出 ±2GB");
            byte[] b = new byte[5];
            b[0] = 0xE9;
            int r = (int)rel;
            b[1] = (byte)(r & 0xFF);
            b[2] = (byte)((r >> 8) & 0xFF);
            b[3] = (byte)((r >> 16) & 0xFF);
            b[4] = (byte)((r >> 24) & 0xFF);
            return b;
        }

        /// <summary>钩子主体：先让原函数把真实数据读进来（保持 wininet 内部状态），再按偏移换成补丁内容</summary>
        private static bool OnRead(IntPtr hFile, IntPtr lpBuffer, uint toRead, out uint read)
        {
            bool ok = _original(hFile, lpBuffer, toRead, out read);
            try
            {
                lock (_gate)
                {
                    if (hFile == _dumpHandle)
                    {
                        if (read > 0) DumpChunk(lpBuffer, (int)read);
                        return true;
                    }
                    int pos;
                    bool have = _states.TryGetValue(hFile, out pos);
                    // 长度锁模式：已命中的句柄一律由补丁供数，补完就返回 0 字节（EOF），
                    // 不再把服务器剩余字节放过去。
                    if (_lenFree && have)
                    {
                        int remain = _patch.Length - pos;
                        if (remain < 0) remain = 0;
                        int copy = remain < (int)toRead ? remain : (int)toRead;
                        if (copy > 0) Marshal.Copy(_patch, pos, lpBuffer, copy);
                        read = (uint)copy;
                        _states[hFile] = pos + copy;
                        return true;
                    }
                    if (!ok || read == 0) return ok;
                    if (have)
                    {
                        int p = Fill(lpBuffer, (int)read, pos);
                        if (p >= _patch.Length) _states.Remove(hFile);
                        else _states[hFile] = p;
                        return true;
                    }
                    if (read < 16) return ok;
                    byte c0 = Marshal.ReadByte(lpBuffer, 0);
                    byte c1 = Marshal.ReadByte(lpBuffer, 1);
                    byte c2 = Marshal.ReadByte(lpBuffer, 2);
                    bool isSwf = (c0 == (byte)'C' && c1 == (byte)'W' && c2 == (byte)'S')
                              || (c0 == (byte)'F' && c1 == (byte)'W' && c2 == (byte)'S');
                    if (!isSwf)
                    {
                        _reads++;
                        if (_reads % 100 == 0) Program.Log("POTION 读取计数 " + _reads + "（尚未见到 SWF 头）");
                        return ok;
                    }
                    _swfSeen++;
                    int declared = Marshal.ReadInt32(lpBuffer, 4);
                    bool baseOk = MatchBase(lpBuffer, (int)read);
                    Program.Log("POTION 见到 SWF 头 #" + _swfSeen + " read=" + read +
                                " declared=" + declared + " 期望=" + _baseDeclared +
                                " 基线匹配=" + baseOk + " 累计读取=" + _reads);
                    if (_dumpMode)
                    {
                        if (declared < 200000 || declared > 64 * 1024 * 1024)
                        {
                            Program.Log("POTION 抓取：declared 异常 " + declared + "，跳过");
                            return ok;
                        }
                        _dumpTotal = declared;
                        _dump = new byte[declared];
                        _dumpPos = 0;
                        _dumpHandle = hFile;
                        Program.Log("POTION 抓取：开始收集 " + declared + " 字节");
                        DumpChunk(lpBuffer, (int)read);
                        return ok;
                    }

                    if (!baseOk || declared != _baseDeclared)
                    {
                        if (_warned < 3)
                        {
                            _warned++;
                            Program.Log("POTION 基线不匹配：服务器 entry.swf=" + declared
                                        + " 字节，本地基线=" + _baseDeclared + "，辅助已跳过"
                                        + "（游戏更新后需重新生成补丁；设 EASY_POTION_DUMP=1 可抓取新基线）");
                        }
                        return ok;
                    }

                    int p0;
                    if (_lenFree)
                    {
                        int remain = _patch.Length;
                        int copy = remain < (int)read ? remain : (int)read;
                        Marshal.Copy(_patch, 0, lpBuffer, copy);
                        read = (uint)copy;
                        p0 = copy;
                        _states[hFile] = p0;
                        Program.Log("POTION 命中 entry.swf（长度锁已解除）：补丁 " + _patch.Length +
                                    " 字节，服务器原始 " + _baseTotal + " 字节");
                        return true;
                    }
                    p0 = Fill(lpBuffer, (int)read, 0);
                    if (p0 < _patch.Length) _states[hFile] = p0;
                    Program.Log("POTION 命中 entry.swf，开始替换（首块 " + read + " 字节）");
                    return true;
                }
            }
            catch (Exception ex)
            {
                Program.Log("POTION 替换异常 " + ex.Message);
                return ok;
            }
        }

        /// <summary>把服务器返回的 entry.swf 原始字节整段攒到内存，读满后落盘供重新生成补丁</summary>
        private static void DumpChunk(IntPtr buf, int count)
        {
            try
            {
                int cp = Math.Min(count, _dumpTotal - _dumpPos);
                if (cp > 0) Marshal.Copy(buf, _dump, _dumpPos, cp);
                _dumpPos += cp;
                if (_dumpPos < _dumpTotal) return;
                _dumpHandle = IntPtr.Zero;
                string dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assist");
                string outFile = System.IO.Path.Combine(dir, "entry-dump-" + _dumpTotal + ".swf");
                System.IO.File.WriteAllBytes(outFile, _dump);
                Program.Log("POTION 已抓取真实 SWF " + _dump.Length + " 字节 -> " + outFile);
            }
            catch (Exception ex) { Program.Log("POTION 抓取失败 " + ex.Message); }
            _dump = null;
        }

        /// <summary>首块与预存基线逐字节比对，确认服务器这份 SWF 就是我们打过补丁的那一版</summary>
        /// <summary>
        /// 识别目标 SWF：只校验 CWS 头 8 字节（签名/版本/声明长度）与 declared。
        /// 不做整块内容比对 —— 服务器会按登录态返回不同压缩流，解压内容相同但字节不同，
        /// 用整块比对会把本该命中��请求全部否掉。
        /// </summary>
        private static bool MatchBase(IntPtr buf, int len)
        {
            if (len < 8 || _baseHead == null || _baseHead.Length < 8) return false;
            byte[] cur = new byte[8];
            Marshal.Copy(buf, cur, 0, 8);
            for (int i = 0; i < 8; i++)
                if (cur[i] != _baseHead[i]) return false;
            return true;
        }

        private static int Fill(IntPtr buf, int count, int pos)
        {
            int remain = _patch.Length - pos;
            int copy = Math.Min(count, remain > 0 ? remain : 0);
            if (copy > 0) Marshal.Copy(_patch, pos, buf, copy);
            for (int i = copy; i < count; i++) Marshal.WriteByte(buf, i, 0);
            return pos + copy;
        }

        // —— 长度锁：接管"长度归谁回答" ——

        /// <summary>判断请求句柄是不是 entry.swf；结果缓存，避免每次查询都问 URL</summary>
        private static bool IsEntry(IntPtr h)
        {
            bool known;
            lock (_gate)
            {
                if (_entryHandles.TryGetValue(h, out known)) return known;
            }
            bool hit = false;
            try
            {
                IntPtr buf = Marshal.AllocHGlobal(4096);
                try
                {
                    uint len = 4096;
                    if (InternetQueryOptionW(h, 34, buf, ref len))   // INTERNET_OPTION_URL
                    {
                        string url = Marshal.PtrToStringUni(buf);
                        if (url != null) hit = url.ToLowerInvariant().Contains("/entry.swf");
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            catch { }
            lock (_gate) { _entryHandles[h] = hit; }
            return hit;
        }

        /// <summary>HttpQueryInfoW：把 entry.swf 的 Content-Length 改成补丁真实长度</summary>
        private static bool OnQueryInfo(IntPtr h, uint infoLevel, IntPtr buf, ref uint len, IntPtr index)
        {
            if (_origQueryInfo == null) return false;
            bool ok = _origQueryInfo(h, infoLevel, buf, ref len, index);
            try
            {
                if (!ok || buf == IntPtr.Zero) return ok;
                if ((infoLevel & 0xFFFF) != 19) return ok;          // HTTP_QUERY_CONTENT_LENGTH
                if (_patch.Length == _baseTotal) return ok;
                if (!IsEntry(h)) return ok;
                if ((infoLevel & 0x20000000) == 0)                  // 非数字形式：先只记录
                {
                    if (_lenQuerySeen < 10)
                    {
                        _lenQuerySeen++;
                        Program.Log("POTION 长度查询（字符串形式，未改写）：" + Marshal.PtrToStringUni(buf));
                    }
                    return ok;
                }
                int old = Marshal.ReadInt32(buf, 0);
                if (old != _baseTotal) return ok;
                Marshal.WriteInt32(buf, 0, _patch.Length);
                if (_lenQuerySeen < 10)
                {
                    _lenQuerySeen++;
                    Program.Log("POTION 长度接管：Content-Length " + old + " -> " + _patch.Length);
                }
                return ok;
            }
            catch { return ok; }
        }

        /// <summary>InternetQueryDataAvailable：告诉调用方还剩下补丁的多少字节</summary>
        private static bool OnQueryAvail(IntPtr h, out uint available, uint flags, IntPtr context)
        {
            available = 0;
            bool ok = false;
            if (_origAvail != null) ok = _origAvail(h, out available, flags, context);
            try
            {
                int pos;
                lock (_gate)
                {
                    if (!_states.TryGetValue(h, out pos)) return ok;
                    int remain = _patch.Length - pos;
                    if (remain < 0) remain = 0;
                    available = (uint)remain;
                }
                if (_availSeen < 10)
                {
                    _availSeen++;
                    Program.Log("POTION 可用量接管：剩余 " + available + " 字节");
                }
                return true;
            }
            catch { return ok; }
        }

        // —— 采集层 ——

        private static void Tick(object state)
        {
            try
            {
                if (_solPath == null || !System.IO.File.Exists(_solPath))
                    _solPath = FindSol();
                if (_solPath == null) return;

                byte[] bytes;
                using (var fs = new System.IO.FileStream(_solPath, System.IO.FileMode.Open,
                           System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite))
                {
                    bytes = new byte[fs.Length];
                    fs.Read(bytes, 0, bytes.Length);
                }
                string text = Encoding.GetEncoding(28591).GetString(bytes);
                // 锚点顺序很重要：模块现在写的是 st:attached|bg:0|...，
                // 而 "s:" 会先命中 ms:78515，取错整行（历史坑，别改回去）
                int at = text.IndexOf("st:", StringComparison.Ordinal);
                if (at < 0) at = text.IndexOf("STATE:", StringComparison.Ordinal);
                if (at < 0) at = text.IndexOf("s:", StringComparison.Ordinal);
                if (at < 0) return;
                string line = text.Substring(at);
                int nul = line.IndexOf('\0');
                if (nul >= 0) line = line.Substring(0, nul);

                // 同理：先取 st，再退回 s；否则会被 ms: 里的 "s:" 抢走
                string st = Field(line, "st");
                if (st.Length == 0) st = Field(line, "s");
                if (st.Length == 0) st = Field(line, "STATE");

                // 供外壳侧栏显示：体力药水可恢复总量（每 2 秒刷一次，值没变就不写盘）
                WriteStatus(line, st);
                if (st != "a" && st != "attached") return;
                string qq = Program.Uin;
                if (string.IsNullOrEmpty(qq)) return;

                int seq;
                int.TryParse(Field(line, "q"), out seq);
                if (seq == 0) int.TryParse(Field(line, "sq"), out seq);
                if (seq == 0) int.TryParse(Field(line, "SEQ"), out seq);
                if (seq <= _lastSeq) return;

                string gains = Field(line, "g");
                if (gains.Length == 0) gains = Field(line, "gn");
                if (gains.Length == 0) gains = Field(line, "GAIN");
                if (_lastSeq >= 0 && gains.Length > 0) AppendLog(qq, gains);
                _lastSeq = seq;
            }
            catch (Exception ex)
            {
                Program.Log("POTION 采集异常 " + ex.Message);
            }
        }

        /// <summary>当前使用的 SOL 文件路径（模块每秒写它，监视器据此判断心跳）</summary>
        public static string CurrentSolPath
        {
            get
            {
                try { if (_solPath == null || !System.IO.File.Exists(_solPath)) _solPath = FindSol(); }
                catch { }
                return _solPath;
            }
        }

        private static string FindSol()
        {
            try
            {
                string root = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    @"Macromedia\Flash Player\#SharedObjects");
                if (!System.IO.Directory.Exists(root)) return null;
                foreach (string host in System.IO.Directory.GetDirectories(root))
                {
                    string dom = System.IO.Path.Combine(host, "res.huoying.qq.com");
                    if (!System.IO.Directory.Exists(dom)) continue;
                    foreach (string ver in System.IO.Directory.GetDirectories(dom))
                    {
                        string swf = System.IO.Path.Combine(ver, "entry.swf");
                        if (!System.IO.Directory.Exists(swf)) continue;
                        string f = System.IO.Path.Combine(swf, SolName);
                        if (System.IO.File.Exists(f)) return f;
                    }
                }
            }
            catch { }
            return null;
        }

        private static string Field(string line, string key)
        {
            int i = line.IndexOf(key + ":", StringComparison.Ordinal);
            if (i < 0) return "";
            i += key.Length + 1;
            int e = line.IndexOf('|', i);
            if (e < 0) e = line.Length;
            return line.Substring(i, e - i).Trim();
        }

        private static string PotionName(int id)
        {
            if (id == 10200008) return "体力药水（大）";
            if (id == 10200009) return "体力药水";
            if (id == 10200010) return "体力药水（小）";
            return "药水" + id;
        }

        /// <summary>
        /// 把药水数值写成一行状态给外壳读：side bar 只显示，不再自己解析 SOL。
        /// 格式：tt=9060 b=0 m=161 c=101 st=attached
        /// </summary>
        private static void WriteStatus(string line, string st)
        {
            try
            {
                int tt = ToInt(Field(line, "tt"));
                int b = ToInt(Field(line, "bg"));
                int m = ToInt(Field(line, "md"));
                int c = ToInt(Field(line, "sm"));
                string body = "tt=" + tt + " b=" + b + " m=" + m + " c=" + c
                            + " st=" + (st.Length == 0 ? "?" : st);
                if (body == _lastStatus) return;
                _lastStatus = body;

                string dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assist");
                if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "potion.status"), body);
            }
            catch { }
        }

        private static string _lastStatus = "";

        private static int ToInt(string s)
        {
            int v;
            return int.TryParse(s, out v) ? v : 0;
        }

        private static void AppendLog(string qq, string gains)
        {
            try
            {
                string dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "体力药水日志");
                System.IO.Directory.CreateDirectory(dir);
                string file = System.IO.Path.Combine(dir, qq + "-" + Program.ZoneId + "区.log");
                string stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                StringBuilder sb = new StringBuilder();
                string[] rows = gains.Split(',');
                foreach (string row in rows)
                {
                    string[] kv = row.Split(':');
                    if (kv.Length != 2) continue;
                    int id, n;
                    if (!int.TryParse(kv[0], out id)) continue;
                    if (!int.TryParse(kv[1], out n) || n <= 0) continue;
                    sb.Append(stamp).Append('\t').Append(PotionName(id)).Append("\t+").Append(n).Append('\n');
                }
                if (sb.Length == 0) return;
                System.IO.File.AppendAllText(file, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Program.Log("POTION 写日志失败 " + ex.Message);
            }
        }
    }

    internal static class Program
    {
        private static readonly Dictionary<string, string> Args =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static ProcForm _form;
        private static WebBrowser _wb;
        private static Timer _wd;

        private static IntPtr _parent = IntPtr.Zero;
        private static IntPtr _notify = IntPtr.Zero;

        private static int _token;
        private static string _zone = "";
        private static string _uin = "";
        private static string _url = "";
        private static string _ck = "";

        private static int _ticks;
        private static int _retries;
        private static bool _loaded;

        [STAThread]
        private static void Main(string[] args)
        {
            Parse(args);

            _zone = Get("zone");
            _uin = Get("uin");
            _ck = Get("ck");
            _url = Get("url");
            if (string.IsNullOrEmpty(_url))
                _url = "https://game.huoying.qq.com/main.html?zone_id=" + _zone
                     + "&sServerID=" + _zone + "&iUseQQConnect=1&sFrom=website";

            int pa = 0, no = 0, tk = 0;
            int.TryParse(Get("parent"), out pa);
            int.TryParse(Get("notify"), out no);
            int.TryParse(Get("token"), out tk);
            _parent = new IntPtr(pa);
            _notify = new IntPtr(no);
            _token = tk;

            Log("START zone=" + _zone + " uin=" + _uin + " parent=" + pa + " token=" + tk);

            EmbedSetup.Apply();   // 必须在 new WebBrowser() 之前：特性是控件初始化时读取的

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            _form = new ProcForm();
            _form.FormBorderStyle = FormBorderStyle.None;
            _form.ShowInTaskbar = false;
            _form.BackColor = Color.Black;
            _form.Text = "GameProc " + _zone + " " + _uin;
            _form.Size = new Size(800, 600);

            Application.AddMessageFilter(new MouseFocusFilter());
            Application.AddMessageFilter(new WatchFilter());   // 黑匣子：只计数，不拦消息
            Watch.Start();
            FreezeMon.Start();
            Speed.Install();
            Potion.Install();   // 体力药水辅助：交付层+采集层，可用 EASY_POTION=0 一键关闭

            _wb = new WebBrowser();
            _wb.Dock = DockStyle.Fill;
            _wb.ScriptErrorsSuppressed = true;
            _wb.IsWebBrowserContextMenuEnabled = false;
            _wb.AllowWebBrowserDrop = false;
            _wb.WebBrowserShortcutsEnabled = true;
            _wb.ScrollBarsEnabled = false;
            _form.Controls.Add(_wb);

            _wb.Navigated += delegate(object s, WebBrowserNavigatedEventArgs e) { Log("NAV " + e.Url); };
            _wb.DocumentCompleted += delegate(object s, WebBrowserDocumentCompletedEventArgs e)
            {
                OnDone(e.Url == null ? "" : e.Url.ToString());
                LogDocumentMode();
            };

            _wd = new Timer();
            _wd.Interval = 1000;
            _wd.Tick += delegate { OnTick(); };

            if (Environment.GetEnvironmentVariable("SPEED_DIAG") == "1")
            {
                var diag = new System.Threading.Timer(delegate
                {
                    try
                    {
                        long n = Speed.TakeHits();
                        Log("SPEED 心跳 x" + Speed.Factor.ToString("0.00")
                            + " 时钟读数 " + (n / 2) + " 次/秒");
                    }
                    catch { }
                }, null, 3000, 2000);
            }

            // 先把窗口建出来（此时还没显示），塞进外壳的容器里，再显示
            IntPtr h = _form.Handle;
            if (_parent != IntPtr.Zero) Embed(h);

            _form.Visible = true;

            if (_notify != IntPtr.Zero) W.PostMessage(_notify, W.WM_TABREADY, h, (IntPtr)_token);

            WriteCookies();
            _wb.Navigate(_url);
            _wd.Start();

            Application.Run(_form);
        }

        private static bool _modeLogged;

        // 给黑匣子用的只读访问（Watch 不持有任何窗口/配置，只借这两个句柄看状态）
        internal static IntPtr FormHandle { get { return _form == null ? IntPtr.Zero : _form.Handle; } }
        internal static IntPtr ParentHandle { get { return _parent; } }
        internal static string ZoneId { get { return _zone; } }
        internal static string Uin { get { return _uin; } }

        /// <summary>把控件实际生效的文档模式记一笔（验证 IE11 模式是否真的启用）</summary>
        private static void LogDocumentMode()
        {
            if (_modeLogged) return;
            _modeLogged = true;
            try
            {
                object r = _wb.Document.InvokeScript("eval",
                    new object[] { "String(document.documentMode||'?')+'/'+(window.devicePixelRatio||1)" });
                Log("EMBED 实际文档模式=" + (r == null ? "?" : r.ToString()));
            }
            catch (Exception ex) { Log("EMBED 读文档模式失败 " + ex.Message); }
        }

        /// <summary>把自己伪装成外壳里的一个子窗口</summary>
        private static void Embed(IntPtr h)
        {
            W.RECT r;
            W.GetClientRect(_parent, out r);
            IntPtr old = W.SetParent(h, _parent);
            int st = W.GetWindowLong(h, W.GWL_STYLE);
            st = (st | W.WS_CHILD) & ~W.WS_POPUP & ~W.WS_CAPTION & ~W.WS_THICKFRAME & ~W.WS_BORDER;
            W.SetWindowLong(h, W.GWL_STYLE, st);

            // 子窗口虽然已经是 WS_CHILD，Win10/11 的 Alt+Tab 连上有标题的子窗口也列，
            // 加上 WS_EX_TOOLWINDOW 才能把它们从任务切换器和任务栏里彻底隐掉
            int ex = W.GetWindowLong(h, W.GWL_EXSTYLE);
            W.SetWindowLong(h, W.GWL_EXSTYLE, ex | W.WS_EX_TOOLWINDOW);
            W.SetWindowPos(h, IntPtr.Zero, 0, 0,
                Math.Max(1, r.R - r.L), Math.Max(1, r.B - r.T),
                W.SWP_NOZORDER | W.SWP_FRAMECHANGED);
            Log("EMBED old_parent=" + old.ToInt32() + " client=" + (r.R - r.L) + "x" + (r.B - r.T));
        }

        /// <summary>抢回键盘焦点到本进程的 IE 窗口</summary>
        public static void GrabFocus()
        {
            try
            {
                if (_form == null || _parent == IntPtr.Zero) return;
                IntPtr fg = W.GetForegroundWindow();
                IntPtr top = W.GetAncestor(_parent, 2);   // GA_ROOT
                if (fg != top)
                {
                    // 外壳不在前台就不抢，避免把别的程序的焦点偷走
                    if (W.GetAncestor(fg, 2) != top) return;
                }
                IntPtr target = FindIe();
                if (target == IntPtr.Zero) target = _form.Handle;
                uint fgTid = W.GetWindowThreadProcessId(fg, IntPtr.Zero);
                uint myTid = W.GetCurrentThreadId();
                bool attached = false;
                if (fgTid != 0 && fgTid != myTid) attached = W.AttachThreadInput(fgTid, myTid, true);
                IntPtr ret = W.SetFocus(target);
                IntPtr now = W.GetFocus();
                bool vis = W.IsWindowVisible(target);

                // 关键：不能 detach！
                // AttachThreadInput 之后 SetFocus 才生效，但一旦 detach，
                // 焦点会按"前台窗口属于哪个队列"重新计算，又被抢回外壳进程 ——
                // 结果就是游戏进程永远拿不到真实键盘，ESC 之类全部失灵。
                // 保持 attached 还有个好处：两个线程共享输入状态，
                // Flash 用 GetKeyState / GetAsyncKeyState 也能读到真实的按键。
                Log("GRAB target=" + target.ToInt32() + " fg=" + fg.ToInt32() + " myTid=" + myTid + " fgTid=" + fgTid
                    + " attached=" + attached + " vis=" + vis + " ret=" + ret.ToInt32() + " now=" + now.ToInt32());
            }
            catch { }
        }

        private static IntPtr FindIe()
        {
            if (_ie != IntPtr.Zero && W.IsWindow(_ie)) return _ie;
            _ie = IntPtr.Zero;
            try
            {
                W.EnumChildWindows(_form.Handle, delegate(IntPtr h, IntPtr l)
                {
                    var sb = new StringBuilder(64);
                    W.GetClassName(h, sb, 64);
                    if (sb.ToString() == "Internet Explorer_Server") { _ie = h; return false; }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return _ie;
        }

        private static IntPtr _ie = IntPtr.Zero;

        private static void OnDone(string url)
        {
            Log("DONE " + url + " state=" + _wb.ReadyState);
            if (url.IndexOf("ieframe.dll", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (_retries < 3)
                {
                    _retries++;
                    Log("ERRPAGE retry=" + _retries);
                    WriteCookies();
                    _wb.Navigate(_url);
                }
                return;
            }
            if (_loaded) return;
            if (url.IndexOf("main.html", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                _loaded = true;
                if (_wd != null) _wd.Stop();
                Log("GAME LOADED " + _zone);
            }
        }


        private static bool _diag = Environment.GetEnvironmentVariable("SPEED_DIAG") == "1";

        private static void OnTick()
        {
            // 外壳没了就自己退出，不留在后台白吃内存
            if (_parent != IntPtr.Zero && !W.IsWindow(_parent))
            {
                Log("PARENT GONE, exit");
                Application.Exit();
                return;
            }
            if (_form != null && _form.FocusRequested)
            {
                _form.FocusRequested = false;
                GrabFocus();
            }
            if (_form != null && _form.ReloadRequested)
            {
                _form.ReloadRequested = false;
                Reload();
                return;
            }
            if (_loaded) return;
            _ticks++;
            if (_ticks < 20) return;
            _ticks = 0;
            Log("WATCHDOG force navigate");
            WriteCookies();
            _wb.Navigate(_url);
        }

        private static void Reload()
        {
            Log("RELOAD " + _zone);
            _loaded = false;
            _ticks = 0;
            _retries = 0;
            WriteCookies();
            _wb.Navigate(_url);
            if (_wd != null) _wd.Start();
        }

        /// <summary>本进程自己再写一遍 cookie，尽量缩小和其他标签抢全局 cookie 的时间窗</summary>
        private static void WriteCookies()
        {
            const string EXP = "; path=/; expires=Thu, 31 Dec 2099 23:59:59 GMT";
            try
            {
                if (!string.IsNullOrEmpty(_ck))
                {
                    byte[] raw = Convert.FromBase64String(_ck);
                    string all = Encoding.UTF8.GetString(raw);
                    foreach (string line in all.Split('\n'))
                    {
                        if (line.Length == 0) continue;
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = line.Substring(0, eq);
                        string v = line.Substring(eq + 1);
                        if (v.Length == 0) continue;
                        W.InternetSetCookie("https://game.huoying.qq.com/", null, k + "=" + v + EXP);
                    }
                }
                if (!string.IsNullOrEmpty(_uin))
                {
                    W.InternetSetCookie("https://game.huoying.qq.com/", null, "uin=" + _uin + EXP);
                    W.InternetSetCookie("https://game.huoying.qq.com/", null, "fake_id=" + _uin + EXP);
                }
                W.InternetSetCookie("https://game.huoying.qq.com/", null, "skey=@cWv1f4n5gvvss" + EXP);
                W.InternetSetCookie("https://game.huoying.qq.com/", null, "p_skey=@cWv1f4n5gvvss" + EXP);
            }
            catch (Exception ex) { Log("COOKIE FAIL " + ex.Message); }
        }

        private static void Parse(string[] args)
        {
            foreach (string a in args)
            {
                if (!a.StartsWith("--")) continue;
                int eq = a.IndexOf('=');
                if (eq < 0) Args[a.Substring(2)] = "";
                else Args[a.Substring(2, eq - 2)] = a.Substring(eq + 1);
            }
        }

        private static string Get(string key)
        {
            string v;
            return Args.TryGetValue(key, out v) ? v : "";
        }

        internal static IntPtr Notify { get { return _notify; } }
        internal static int Token { get { return _token; } }

        internal static void Log(string s)
        {
            try
            {
                string f = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gameproc.log");
                System.IO.File.AppendAllText(f,
                    DateTime.Now.ToString("HH:mm:ss.fff ") + "[" + System.Diagnostics.Process.GetCurrentProcess().Id + "] "
                    + s + "\r\n", Encoding.UTF8);
            }
            catch { }
        }
    }
}
