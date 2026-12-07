using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

/// <summary>
/// 路径取证：把所有网络句柄与 URL 对应起来，并记录 InternetReadFile 的句柄，
/// 从而判断真正读到 SWF 字节的是哪个请求；同时报告是否加载了 winhttp。
/// 只观测，不改数据。
/// </summary>
internal static class UrlTrace
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string name);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
    private static extern IntPtr GetProcAddress(IntPtr module, string procName);

    [DllImport("kernel32.dll")]
    private static extern IntPtr VirtualAlloc(IntPtr addr, UIntPtr size, uint allocType, uint protect);

    [DllImport("kernel32.dll")]
    private static extern bool VirtualProtect(IntPtr addr, UIntPtr size, uint newProtect, out uint oldProtect);

    [DllImport("kernel32.dll")]
    private static extern bool FlushInstructionCache(IntPtr process, IntPtr addr, UIntPtr size);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    private const uint MEM_COMMIT = 0x1000;
    private const uint MEM_RESERVE = 0x2000;
    private const uint PAGE_EXECUTE_READWRITE = 0x40;

    public static readonly List<string> Log = new List<string>();
    public static readonly Dictionary<int, string> HandleUrl = new Dictionary<int, string>();
    private static readonly object _gate = new object();

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr InternetOpenUrlWFn(IntPtr hInternet, IntPtr url, IntPtr headers, uint headersLen, uint flags, IntPtr ctx);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr HttpOpenRequestWFn(IntPtr hConnect, IntPtr verb, IntPtr objName, IntPtr version,
                                               IntPtr referrer, IntPtr acceptTypes, uint flags, IntPtr ctx);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate bool InternetReadFileFn(IntPtr hFile, IntPtr lpBuffer, uint toRead, out uint read);

    private static InternetOpenUrlWFn _origOpenUrl, _hookOpenUrl;
    private static HttpOpenRequestWFn _origOpenReq, _hookOpenReq;
    private static InternetReadFileFn _origRead, _hookRead;

    private static string W(IntPtr p)
    {
        if (p == IntPtr.Zero) return "<null>";
        try { return Marshal.PtrToStringUni(p); } catch { return "<bad>"; }
    }

    private static byte[] BuildJmp(IntPtr from, IntPtr to)
    {
        long rel = to.ToInt64() - (from.ToInt64() + 5);
        if (rel < int.MinValue || rel > int.MaxValue) throw new InvalidOperationException("跳转超范围");
        byte[] b = new byte[5];
        b[0] = 0xE9;
        int r = (int)rel;
        b[1] = (byte)(r & 0xFF); b[2] = (byte)((r >> 8) & 0xFF);
        b[3] = (byte)((r >> 16) & 0xFF); b[4] = (byte)((r >> 24) & 0xFF);
        return b;
    }

    /// <summary>通用 inline hook：返回 trampoline 以便调用原函数</summary>
    private static IntPtr Hook(string export, Delegate handler, out Delegate original, Type delType)
    {
        original = null;
        IntPtr mod = GetModuleHandle("wininet.dll");
        if (mod == IntPtr.Zero) { Log.Add("无 wininet"); return IntPtr.Zero; }
        IntPtr fn = GetProcAddress(mod, export);
        if (fn == IntPtr.Zero) { Log.Add("无导出 " + export); return IntPtr.Zero; }

        byte[] head = new byte[5];
        Marshal.Copy(fn, head, 0, 5);
        if (!(head[0] == 0x8B && head[1] == 0xFF && head[2] == 0x55 && head[3] == 0x8B && head[4] == 0xEC))
        {
            Log.Add(export + " 前导不符: " + BitConverter.ToString(head));
            return IntPtr.Zero;
        }

        IntPtr tramp = VirtualAlloc(IntPtr.Zero, (UIntPtr)64, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
        Marshal.Copy(head, 0, tramp, 5);
        byte[] back = BuildJmp((IntPtr)(tramp.ToInt64() + 5), (IntPtr)(fn.ToInt64() + 5));
        Marshal.Copy(back, 0, (IntPtr)(tramp.ToInt64() + 5), 5);

        IntPtr handlerPtr = Marshal.GetFunctionPointerForDelegate(handler);
        byte[] patch = BuildJmp(fn, handlerPtr);
        uint old;
        if (!VirtualProtect(fn, (UIntPtr)5, PAGE_EXECUTE_READWRITE, out old)) { Log.Add("VirtualProtect 失败 " + export); return IntPtr.Zero; }
        Marshal.Copy(patch, 0, fn, 5);
        VirtualProtect(fn, (UIntPtr)5, old, out old);
        FlushInstructionCache(GetCurrentProcess(), fn, (UIntPtr)5);

        original = Marshal.GetDelegateForFunctionPointer(tramp, delType);
        Log.Add("hook 已装: " + export + " @0x" + fn.ToInt32().ToString("X8"));
        return tramp;
    }

    private static IntPtr OnOpenUrl(IntPtr hInternet, IntPtr url, IntPtr headers, uint headersLen, uint flags, IntPtr ctx)
    {
        IntPtr h = _origOpenUrl(hInternet, url, headers, headersLen, flags, ctx);
        lock (_gate)
        {
            string u = W(url);
            if (HandleUrl.Count < 200) HandleUrl[h.ToInt32()] = u;
            if (Log.Count < 80) Log.Add("[OpenUrl] h=0x" + h.ToInt32().ToString("X8") + " " + u);
        }
        return h;
    }

    private static IntPtr OnOpenReq(IntPtr hConnect, IntPtr verb, IntPtr objName, IntPtr version,
                                    IntPtr referrer, IntPtr acceptTypes, uint flags, IntPtr ctx)
    {
        IntPtr h = _origOpenReq(hConnect, verb, objName, version, referrer, acceptTypes, flags, ctx);
        lock (_gate)
        {
            string o = W(objName);
            if (HandleUrl.Count < 200) HandleUrl[h.ToInt32()] = o;
            if (Log.Count < 80) Log.Add("[OpenRequest] h=0x" + h.ToInt32().ToString("X8") + " " + o);
        }
        return h;
    }

    private static bool OnRead(IntPtr hFile, IntPtr lpBuffer, uint toRead, out uint read)
    {
        bool ok = _origRead(hFile, lpBuffer, toRead, out read);
        lock (_gate)
        {
            if (ok && read >= 3)
            {
                byte b0 = Marshal.ReadByte(lpBuffer, 0), b1 = Marshal.ReadByte(lpBuffer, 1), b2 = Marshal.ReadByte(lpBuffer, 2);
                bool swf = (b0 == (byte)'C' && b1 == (byte)'W' && b2 == (byte)'S')
                        || (b0 == (byte)'F' && b1 == (byte)'W' && b2 == (byte)'S');
                if (swf)
                {
                    string u;
                    HandleUrl.TryGetValue(hFile.ToInt32(), out u);
                    Log.Add("*** SWF 字节来自 h=0x" + hFile.ToInt32().ToString("X8") + " read=" + read +
                            " 对应请求=" + (u == null ? "<未知句柄>" : u));
                }
            }
        }
        return ok;
    }

    public static void Install()
    {
        _hookOpenUrl = new InternetOpenUrlWFn(OnOpenUrl);
        _hookOpenReq = new HttpOpenRequestWFn(OnOpenReq);
        _hookRead = new InternetReadFileFn(OnRead);

        Delegate d;
        Hook("InternetOpenUrlW", _hookOpenUrl, out d, typeof(InternetOpenUrlWFn));
        _origOpenUrl = (InternetOpenUrlWFn)d;
        Hook("HttpOpenRequestW", _hookOpenReq, out d, typeof(HttpOpenRequestWFn));
        _origOpenReq = (HttpOpenRequestWFn)d;
        Hook("InternetReadFile", _hookRead, out d, typeof(InternetReadFileFn));
        _origRead = (InternetReadFileFn)d;
    }
}

internal sealed class AxFlash6 : AxHost
{
    public AxFlash6() : base("D27CDB6E-AE6D-11cf-96B8-444553540000") { }
    public object Ocx { get { return GetOcx(); } }
}

internal static class TraceTest
{
    [STAThread]
    private static void Main(string[] args)
    {
        Form f = new Form();
        f.Width = 900; f.Height = 620;
        AxFlash6 ax = new AxFlash6();
        ax.Dock = DockStyle.Fill;
        f.Controls.Add(ax);
        f.Show();
        Application.DoEvents();

        // 若给了 orig/patched，则同时开启替换
        if (args.Length >= 3)
        {
            byte[] o = System.IO.File.ReadAllBytes(args[1]);
            byte[] pt = System.IO.File.ReadAllBytes(args[2]);
            int decl = BitConverter.ToInt32(o, 4);
            byte[] hd = new byte[Math.Min(2048, o.Length)];
            Array.Copy(o, hd, hd.Length);
            WininetHook.Arm(hd, o.Length, decl, pt);
            Console.WriteLine("替换已装填: " + pt.Length + " 字节");
            WininetHook.InstallForTest();
        }
        UrlTrace.Install();
        foreach (string s in UrlTrace.Log) Console.WriteLine("  " + s);

        if (args.Length > 0)
        {
            object ocx = ax.Ocx;
            ocx.GetType().InvokeMember("Movie", System.Reflection.BindingFlags.SetProperty, null, ocx, new object[] { args[0] });
            Console.WriteLine("Movie = " + args[0]);
        }

        int ms = args.Length > 1 ? int.Parse(args[1]) : 9000;
        DateTime end = DateTime.Now.AddMilliseconds(ms);
        while (DateTime.Now < end) { Application.DoEvents(); System.Threading.Thread.Sleep(60); }

        Console.WriteLine("\n=== 网络相关模块 ===");
        foreach (ProcessModule m in Process.GetCurrentProcess().Modules)
        {
            string n = m.ModuleName.ToLower();
            if (n.Contains("wininet") || n.Contains("winhttp") || n.Contains("urlmon") || n.Contains("ws2") || n.Contains("flash"))
                Console.WriteLine("  " + m.ModuleName + " base=0x" + m.BaseAddress.ToInt32().ToString("X8"));
        }

        Console.WriteLine("\n=== 句柄 -> URL ===");
        foreach (KeyValuePair<int, string> kv in UrlTrace.HandleUrl)
            Console.WriteLine("  0x" + kv.Key.ToString("X8") + "  " + kv.Value);

        Console.WriteLine("\n=== 记录 ===");
        foreach (string s in UrlTrace.Log) Console.WriteLine("  " + s);

        f.Hide();
        Application.DoEvents();
    }
}
