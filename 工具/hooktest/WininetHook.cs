using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

/// <summary>
/// 自研 x86 inline hook（仅针对标准热补丁前导 8B FF 55 8B EC）。
/// 原理：目标函数开头固定 5 字节是 mov edi,edi / push ebp / mov ebp,esp，
/// 不含相对寻址与跳转，可原样复制到 trampoline，再在尾部跳回原函数 +5。
/// 本文件先用于验证：能否拦到 entry.swf 的字节流（只记录，不改数据）。
/// </summary>
internal static class WininetHook
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string name);

    [DllImport("wininet.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern bool DeleteUrlCacheEntry(string lpszUrlName);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string procName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAlloc(IntPtr addr, UIntPtr size, uint allocType, uint protect);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualProtect(IntPtr addr, UIntPtr size, uint newProtect, out uint oldProtect);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFree(IntPtr addr, UIntPtr size, uint freeType);

    [DllImport("kernel32.dll")]
    private static extern bool FlushInstructionCache(IntPtr process, IntPtr addr, UIntPtr size);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    private const uint MEM_COMMIT = 0x1000;
    private const uint MEM_RESERVE = 0x2000;
    private const uint MEM_RELEASE = 0x8000;
    private const uint PAGE_EXECUTE_READWRITE = 0x40;
    private const uint PAGE_READWRITE = 0x04;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    internal delegate bool InternetReadFileFn(IntPtr hFile, IntPtr lpBuffer, uint dwNumberOfBytesToRead, out uint lpdwNumberOfBytesRead);

    private static IntPtr _target;
    private static IntPtr _trampoline;
    private static InternetReadFileFn _hookDelegate;
    private static InternetReadFileFn _original;
    private static bool _installed;

    public static int CallCount;
    public static int SwfHits;
    public static int ReplacedCalls;
    public static readonly List<string> Log = new List<string>();
    // wininet 会在 Flash 的工作线程上回调，共享状态必须串行访问
    private static readonly object _gate = new object();

    // —— 替换模式所需状态 ——
    private sealed class StreamState { public int Pos; }
    public static int DeliveredBytes;
    public static byte[] Delivered;
    private static readonly Dictionary<IntPtr, StreamState> _states = new Dictionary<IntPtr, StreamState>();
    private static byte[] _baselineHead;   // 原始 entry.swf 前 N 字节，用于版本比对
    private static byte[] _patch;          // 注入版完整字节，必须与原始等长
    private static int _baselineTotal;     // 原始 entry.swf 总长度
    private static int _baselineDeclared;  // 原始 entry.swf 头里声明的解压长度

    public static void Arm(byte[] baselineHead, int baselineTotal, int baselineDeclared, byte[] patch)
    {
        _baselineHead = baselineHead;
        _baselineTotal = baselineTotal;
        _baselineDeclared = baselineDeclared;
        _patch = patch;
        Log.Add("已装填: 基线头 " + baselineHead.Length + " 字节, 原始总长 " + baselineTotal +
                ", 声明 " + baselineDeclared + ", 补丁 " + patch.Length + " 字节");
        if (patch.Length != baselineTotal)
            Log.Add("警告: 补丁长度与原始不一致，替换会被拒绝");
    }

    private static bool IsSwfHead(IntPtr buf)
    {
        byte b0 = Marshal.ReadByte(buf, 0), b1 = Marshal.ReadByte(buf, 1), b2 = Marshal.ReadByte(buf, 2);
        return (b0 == (byte)'C' && b1 == (byte)'W' && b2 == (byte)'S')
            || (b0 == (byte)'F' && b1 == (byte)'W' && b2 == (byte)'S')
            || (b0 == (byte)'Z' && b1 == (byte)'W' && b2 == (byte)'S');
    }

    /// <summary>首块与预存基线逐字节比对，确认服务器这份 SWF 就是我们打过补丁的那一版</summary>
    private static bool MatchBaseline(IntPtr buf, int len)
    {
        if (_baselineHead == null || _baselineHead.Length == 0) return false;
        int n = Math.Min(len, _baselineHead.Length);
        if (n < 16) return false;
        byte[] cur = new byte[n];
        Marshal.Copy(buf, cur, 0, n);
        for (int i = 0; i < n; i++)
            if (cur[i] != _baselineHead[i]) return false;
        return true;
    }

    /// <summary>把注入版 [pos..) 的内容填进调用方缓冲区，保持原函数报告的字节数不变</summary>
    private static void FillFromPatch(IntPtr buf, int count, ref int pos)
    {
        int remain = _patch.Length - pos;
        int copy = Math.Min(count, remain > 0 ? remain : 0);
        if (copy > 0) Marshal.Copy(_patch, pos, buf, copy);
        try
        {
            if (Delivered == null || Delivered.Length != _patch.Length) Delivered = new byte[_patch.Length];
            if (copy > 0) Array.Copy(_patch, pos, Delivered, pos, copy);
        }
        catch { }
        // 兜底：若补丁比原始短，剩余部分清零，避免把上一块的旧数据交给 Flash
        for (int i = copy; i < count; i++) Marshal.WriteByte(buf, i, 0);
        pos += copy;
        DeliveredBytes += copy;
        ReplacedCalls++;
    }

    /// <summary>构造 5 字节 E9 相对跳转</summary>
    private static byte[] BuildJmp(IntPtr from, IntPtr to)
    {
        long rel = to.ToInt64() - (from.ToInt64() + 5);
        if (rel < int.MinValue || rel > int.MaxValue)
            throw new InvalidOperationException("跳转距离超出 ±2GB");
        byte[] b = new byte[5];
        b[0] = 0xE9;
        int r = (int)rel;
        b[1] = (byte)(r & 0xFF);
        b[2] = (byte)((r >> 8) & 0xFF);
        b[3] = (byte)((r >> 16) & 0xFF);
        b[4] = (byte)((r >> 24) & 0xFF);
        return b;
    }

    /// <summary>把函数开头 5 字节替换为跳到 handler 的 E9</summary>
    public static bool Install(string moduleName, string exportName, InternetReadFileFn handler)
    {
        if (_installed) return true;
        IntPtr mod = GetModuleHandle(moduleName);
        if (mod == IntPtr.Zero) { Log.Add("找不到模块 " + moduleName); return false; }
        IntPtr fn = GetProcAddress(mod, exportName);
        if (fn == IntPtr.Zero) { Log.Add("找不到导出 " + exportName); return false; }

        byte[] head = new byte[5];
        Marshal.Copy(fn, head, 0, 5);
        // 只接受标准热补丁前导，其它情况直接放弃（宁可不生效，也不写坏别人的代码）
        if (!(head[0] == 0x8B && head[1] == 0xFF && head[2] == 0x55 && head[3] == 0x8B && head[4] == 0xEC))
        {
            Log.Add("前导不是 8B FF 55 8B EC，实际 " + BitConverter.ToString(head) + "，放弃 hook");
            return false;
        }

        IntPtr tramp = VirtualAlloc(IntPtr.Zero, (UIntPtr)64, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
        if (tramp == IntPtr.Zero) { Log.Add("VirtualAlloc 失败"); return false; }

        Marshal.Copy(head, 0, tramp, 5);
        byte[] back = BuildJmp((IntPtr)(tramp.ToInt64() + 5), (IntPtr)(fn.ToInt64() + 5));
        Marshal.Copy(back, 0, (IntPtr)(tramp.ToInt64() + 5), 5);

        _hookDelegate = handler;
        IntPtr handlerPtr = Marshal.GetFunctionPointerForDelegate(_hookDelegate);
        byte[] patch = BuildJmp(fn, handlerPtr);

        uint oldProtect;
        if (!VirtualProtect(fn, (UIntPtr)5, PAGE_EXECUTE_READWRITE, out oldProtect))
        {
            Log.Add("VirtualProtect 失败");
            VirtualFree(tramp, UIntPtr.Zero, MEM_RELEASE);
            return false;
        }
        Marshal.Copy(patch, 0, fn, 5);
        VirtualProtect(fn, (UIntPtr)5, oldProtect, out oldProtect);
        FlushInstructionCache(GetCurrentProcess(), fn, (UIntPtr)5);

        _target = fn;
        _trampoline = tramp;
        _original = (InternetReadFileFn)Marshal.GetDelegateForFunctionPointer(tramp, typeof(InternetReadFileFn));
        _installed = true;
        Log.Add("hook 已安装: " + exportName + " @0x" + fn.ToInt32().ToString("X8") + "  trampoline@0x" + tramp.ToInt32().ToString("X8"));
        return true;
    }

    public static void Uninstall()
    {
        if (!_installed) return;
        byte[] orig = new byte[5];
        Marshal.Copy(_trampoline, orig, 0, 5);
        uint oldProtect;
        VirtualProtect(_target, (UIntPtr)5, PAGE_EXECUTE_READWRITE, out oldProtect);
        Marshal.Copy(orig, 0, _target, 5);
        VirtualProtect(_target, (UIntPtr)5, oldProtect, out oldProtect);
        FlushInstructionCache(GetCurrentProcess(), _target, (UIntPtr)5);
        VirtualFree(_trampoline, UIntPtr.Zero, MEM_RELEASE);
        _installed = false;
    }

    /// <summary>实际被跳转到的处理函数：先调原函数，再观察数据</summary>
    private static bool OnInternetReadFile(IntPtr hFile, IntPtr lpBuffer, uint toRead, out uint read)
    {
        bool ok = _original(hFile, lpBuffer, toRead, out read);
        try
        {
            lock (_gate)
            {
            CallCount++;
            if (ok && read > 0)
            {
                StreamState st;
                if (_states.TryGetValue(hFile, out st))
                {
                    int pos = st.Pos;
                    FillFromPatch(lpBuffer, (int)read, ref pos);
                    st.Pos = pos;
                    if (st.Pos >= _patch.Length)
                    {
                        _states.Remove(hFile);
                        Log.Add("替换完成: 共 " + _patch.Length + " 字节");
                    }
                    return true;
                }
                if (_patch != null && read >= 16 && IsSwfHead(lpBuffer) && MatchBaseline(lpBuffer, (int)read))
                {
                    int declared = Marshal.ReadInt32(lpBuffer, 4);
                    if (_patch.Length == _baselineTotal && declared == _baselineDeclared)
                    {
                        SwfHits++;
                        StreamState s2 = new StreamState();
                        int pos = 0;
                        FillFromPatch(lpBuffer, (int)read, ref pos);
                        s2.Pos = pos;
                        if (s2.Pos < _patch.Length) _states[hFile] = s2;
                        Log.Add("命中并开始替换: 首块 " + read + " 字节, 声明 " + declared);
                        return true;
                    }
                    Log.Add("SWF 头匹配但版本不符（声明 " + declared + " vs 基线 " + _baselineDeclared + "），跳过");
                }
            }
            }
            if (ok && read >= 3)
            {
                byte b0 = Marshal.ReadByte(lpBuffer, 0);
                byte b1 = Marshal.ReadByte(lpBuffer, 1);
                byte b2 = Marshal.ReadByte(lpBuffer, 2);
                bool isSwf = (b0 == (byte)'C' && b1 == (byte)'W' && b2 == (byte)'S')
                          || (b0 == (byte)'F' && b1 == (byte)'W' && b2 == (byte)'S')
                          || (b0 == (byte)'Z' && b1 == (byte)'W' && b2 == (byte)'S');
                if (isSwf)
                {
                    if (Log.Count < 60)
                        Log.Add("SWF 头(未替换): read=" + read + " 声明=" + Marshal.ReadInt32(lpBuffer, 4));
                }
                else if (Log.Count < 20)
                {
                    Log.Add("read=" + read + " head=" + BitConverter.ToString(new byte[] { b0, b1, b2 }) +
                            " toRead=" + toRead);
                }
            }
        }
        catch (Exception e) { Log.Add("处理异常: " + e.Message); }
        return ok;
    }

    public static bool InstallForTest()
    {
        return Install("wininet.dll", "InternetReadFile", new InternetReadFileFn(OnInternetReadFile));
    }
}

internal sealed class AxFlash4 : AxHost
{
    public AxFlash4() : base("D27CDB6E-AE6D-11cf-96B8-444553540000") { }
    public object Ocx { get { return GetOcx(); } }
}

internal static class HookTest
{
    [STAThread]
    private static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
        {
            try
            {
                Console.WriteLine("[崩溃] " + e.ExceptionObject);
                if (e.ExceptionObject is Exception)
                {
                    Exception ex = (Exception)e.ExceptionObject;
                    Console.WriteLine("类型: " + ex.GetType().FullName);
                    Console.WriteLine("堆栈: " + ex.StackTrace);
                }
            }
            catch { }
        };
        Application.EnableVisualStyles();
        Form f = new Form();
        f.Width = 900; f.Height = 620;
        AxFlash4 ax = new AxFlash4();
        ax.Dock = DockStyle.Fill;
        f.Controls.Add(ax);
        f.Show();
        Application.DoEvents();

        // 第三个参数起：<原始样本swf> <注入版swf>，给了就进入替换模式
        if (args.Length >= 3)
        {
            byte[] orig = System.IO.File.ReadAllBytes(args[2]);
            byte[] patched = System.IO.File.ReadAllBytes(args[3]);
            int declared = BitConverter.ToInt32(orig, 4);
            byte[] head = new byte[Math.Min(2048, orig.Length)];
            Array.Copy(orig, head, head.Length);
            WininetHook.Arm(head, orig.Length, declared, patched);
        }

        bool ok = WininetHook.InstallForTest();
        bool ok2 = WininetHookEx.Install();
        Console.WriteLine("ExW 安装结果: " + ok2);
        foreach (string s in WininetHookEx.Log) Console.WriteLine("  " + s);
        Console.WriteLine("安装结果: " + ok);
        foreach (string s in WininetHook.Log) Console.WriteLine("  " + s);

        if (args.Length > 0)
        {
            object ocx = ax.Ocx;
            try
            {
                bool del = WininetHook.DeleteUrlCacheEntry(args[0]);
                Console.WriteLine("DeleteUrlCacheEntry = " + del);
            }
            catch (Exception de) { Console.WriteLine("清缓存失败: " + de.Message); }
            ocx.GetType().InvokeMember("Movie", System.Reflection.BindingFlags.SetProperty, null, ocx, new object[] { args[0] });
            Console.WriteLine("设置 Movie = " + args[0]);
        }

        int ms = args.Length > 1 ? int.Parse(args[1]) : 9000;
        DateTime end = DateTime.Now.AddMilliseconds(ms);
        while (DateTime.Now < end) { Application.DoEvents(); System.Threading.Thread.Sleep(60); }

        try
        {
            object ocx2 = ax.Ocx;
            Type t2 = ocx2.GetType();
            object rs = t2.InvokeMember("ReadyState", System.Reflection.BindingFlags.GetProperty, null, ocx2, null);
            Console.WriteLine("ReadyState = " + rs);
            try { Console.WriteLine("TotalFrames = " + t2.InvokeMember("TotalFrames", System.Reflection.BindingFlags.GetProperty, null, ocx2, null)); } catch { }
        }
        catch (Exception e) { Console.WriteLine("read ReadyState failed: " + e.Message); }
        Console.WriteLine("DeliveredBytes = " + WininetHook.DeliveredBytes);
        try { if (WininetHook.Delivered != null) { System.IO.File.WriteAllBytes(System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.Desktop), @"实验\归档\样本\delivered.bin"), WininetHook.Delivered); Console.WriteLine("dump written"); } } catch (Exception de) { Console.WriteLine("dump failed: " + de.Message); }
        Console.WriteLine("ReplacedCalls = " + WininetHook.ReplacedCalls);
        Console.WriteLine("\nInternetReadFile 调用次数: " + WininetHook.CallCount + "  SWF 命中: " + WininetHook.SwfHits);
        Console.WriteLine("--- 观察日志 ---");
        foreach (string s in WininetHook.Log) Console.WriteLine("  " + s);

        WininetHook.Uninstall();
        f.Hide();
        Application.DoEvents();
    }
}

/// <summary>
/// 第二个观测钩子：InternetReadFileExW（异步读）。
/// 只记录调用参数与返回后的字节数，用于判定 Flash 真正消费的是哪条路径。
/// </summary>
internal static class WininetHookEx
{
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

    private const uint MEM_COMMIT = 0x1000;
    private const uint MEM_RESERVE = 0x2000;
    private const uint PAGE_EXECUTE_READWRITE = 0x40;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    internal delegate bool InternetReadFileExWFn(IntPtr hFile, IntPtr lpBuffers, uint dwFlags, IntPtr dwContext);

    private static IntPtr _trampoline;
    private static InternetReadFileExWFn _original;
    private static InternetReadFileExWFn _hookDelegate;
    public static int CallCount;
    public static readonly List<string> Log = new List<string>();
    private static readonly object _gate = new object();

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

    /// <summary>INTERNET_BUFFERS 在 x86 下的字段偏移</summary>
    private const int OFF_STRUCTSIZE = 0;
    private const int OFF_LPVBUFFER = 20;
    private const int OFF_DWBUFLEN = 24;
    private const int OFF_DWBUFTOTAL = 28;
    private const int OFF_OFFSETLOW = 32;

    public static bool Install()
    {
        IntPtr mod = GetModuleHandle("wininet.dll");
        if (mod == IntPtr.Zero) { Log.Add("找不到 wininet"); return false; }
        IntPtr fn = GetProcAddress(mod, "InternetReadFileExW");
        if (fn == IntPtr.Zero) { Log.Add("找不到 InternetReadFileExW"); return false; }

        byte[] head = new byte[5];
        Marshal.Copy(fn, head, 0, 5);
        if (!(head[0] == 0x8B && head[1] == 0xFF && head[2] == 0x55 && head[3] == 0x8B && head[4] == 0xEC))
        {
            Log.Add("前导不符: " + BitConverter.ToString(head));
            return false;
        }

        IntPtr tramp = VirtualAlloc(IntPtr.Zero, (UIntPtr)64, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
        if (tramp == IntPtr.Zero) { Log.Add("VirtualAlloc 失败"); return false; }
        Marshal.Copy(head, 0, tramp, 5);
        byte[] back = BuildJmp((IntPtr)(tramp.ToInt64() + 5), (IntPtr)(fn.ToInt64() + 5));
        Marshal.Copy(back, 0, (IntPtr)(tramp.ToInt64() + 5), 5);

        _hookDelegate = new InternetReadFileExWFn(OnRead);
        IntPtr handler = Marshal.GetFunctionPointerForDelegate(_hookDelegate);
        byte[] patch = BuildJmp(fn, handler);

        uint old;
        if (!VirtualProtect(fn, (UIntPtr)5, PAGE_EXECUTE_READWRITE, out old)) { Log.Add("VirtualProtect 失败"); return false; }
        Marshal.Copy(patch, 0, fn, 5);
        VirtualProtect(fn, (UIntPtr)5, old, out old);
        FlushInstructionCache(GetCurrentProcess(), fn, (UIntPtr)5);

        _trampoline = tramp;
        _original = (InternetReadFileExWFn)Marshal.GetDelegateForFunctionPointer(tramp, typeof(InternetReadFileExWFn));
        Log.Add("hook 已安装: InternetReadFileExW @0x" + fn.ToInt32().ToString("X8") + " tramp@0x" + tramp.ToInt32().ToString("X8"));
        return true;
    }

    private static bool OnRead(IntPtr hFile, IntPtr lpBuffers, uint dwFlags, IntPtr dwContext)
    {
        int before = 0, bufPtr = 0, total = 0, offLow = 0, structSize = 0;
        try
        {
            if (lpBuffers != IntPtr.Zero)
            {
                structSize = Marshal.ReadInt32(lpBuffers, OFF_STRUCTSIZE);
                bufPtr = Marshal.ReadInt32(lpBuffers, OFF_LPVBUFFER);
                before = Marshal.ReadInt32(lpBuffers, OFF_DWBUFLEN);
                total = Marshal.ReadInt32(lpBuffers, OFF_DWBUFTOTAL);
                offLow = Marshal.ReadInt32(lpBuffers, OFF_OFFSETLOW);
            }
        }
        catch { }

        bool ok = _original(hFile, lpBuffers, dwFlags, dwContext);

        try
        {
            lock (_gate)
            {
                CallCount++;
                int after = 0;
                if (lpBuffers != IntPtr.Zero) { try { after = Marshal.ReadInt32(lpBuffers, OFF_DWBUFLEN); } catch { } }
                string head = "";
                if (ok && bufPtr != 0 && after >= 3)
                {
                    try
                    {
                        head = Marshal.ReadByte((IntPtr)bufPtr, 0).ToString("X2") + " " +
                               Marshal.ReadByte((IntPtr)bufPtr, 1).ToString("X2") + " " +
                               Marshal.ReadByte((IntPtr)bufPtr, 2).ToString("X2");
                    }
                    catch { }
                }
                if (CallCount <= 12 || (head.StartsWith("43 ") ) || (head.StartsWith("46 ")) )
                    Log.Add("ExW #" + CallCount + " flags=0x" + dwFlags.ToString("X") + " struct=" + structSize +
                            " req=" + before + " got=" + after + " total=" + total + " off=" + offLow +
                            " ok=" + ok + " head=" + head);
            }
        }
        catch { }
        return ok;
    }
}
