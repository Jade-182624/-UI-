using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

/// <summary>
/// IAT 探测：在 Flash 加载远程 SWF 的同时，枚举本进程所有模块的
/// 普通导入表与延迟导入表，查找网络读取函数，判断 IAT hook 是否可行。
/// 只读内存，不修改任何东西。
/// </summary>
internal static class IatProbe
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string name);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORY_BASIC_INFORMATION
    {
        public IntPtr BaseAddress;
        public IntPtr AllocationBase;
        public uint AllocationProtect;
        public IntPtr RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr VirtualQuery(IntPtr addr, out MEMORY_BASIC_INFORMATION mbi, IntPtr len);

    /// <summary>判断 [addr, addr+len) 是否可读，避免探测时触发访问冲突</summary>
    private static bool Readable(IntPtr addr, int len)
    {
        long start = addr.ToInt64();
        long end = start + len;
        long cur = start;
        while (cur < end)
        {
            MEMORY_BASIC_INFORMATION mbi;
            if (VirtualQuery((IntPtr)cur, out mbi, (IntPtr)Marshal.SizeOf(typeof(MEMORY_BASIC_INFORMATION))) == IntPtr.Zero)
                return false;
            // 0x04 = MEM_COMMIT；可读保护位：0x02 读、0x04 读写、0x20 执行读、0x40 执行读写、0x80 写拷贝
            if (mbi.State != 0x1000) return false;
            uint p = mbi.Protect & 0xFF;
            bool readable = (p == 0x02 || p == 0x04 || p == 0x08 || p == 0x20 || p == 0x40 || p == 0x80);
            if (!readable) return false;
            long regionEnd = mbi.BaseAddress.ToInt64() + mbi.RegionSize.ToInt64();
            if (regionEnd <= cur) return false;
            cur = regionEnd;
        }
        return true;
    }

    private const string FlashClsid = "D27CDB6E-AE6D-11cf-96B8-444553540000";

    private static readonly string[] Targets = new string[]
    {
        "InternetReadFile", "InternetReadFileExW", "InternetReadFileExA",
        "InternetOpenUrlW", "InternetOpenUrlA", "HttpOpenRequestW", "HttpOpenRequestA",
        "HttpSendRequestW", "HttpSendRequestA", "InternetQueryDataAvailable",
        "HttpQueryInfoW", "HttpQueryInfoA", "InternetCloseHandle"
    };

    private sealed class AxFlash3 : AxHost
    {
        public AxFlash3() : base(FlashClsid) { }
        public object Ocx { get { return GetOcx(); } }
    }

    private static int RdI32(IntPtr p)
    {
        if (!Readable(p, 4)) throw new InvalidOperationException("bad-read");
        return Marshal.ReadInt32(p);
    }

    private static short RdI16(IntPtr p)
    {
        if (!Readable(p, 2)) throw new InvalidOperationException("bad-read");
        return Marshal.ReadInt16(p);
    }

    private static string ReadAscii(IntPtr p, int max)
    {
        if (p == IntPtr.Zero) return "";
        if (!Readable(p, 1)) return "";
        List<byte> buf = new List<byte>();
        for (int i = 0; i < max; i++)
        {
            byte b = Marshal.ReadByte(p, i);
            if (b == 0) break;
            buf.Add(b);
        }
        return Encoding.ASCII.GetString(buf.ToArray());
    }

    private static void Report(string kind, string module, string func, IntPtr iatSlot, IntPtr current)
    {
        Console.WriteLine("  [" + kind + "] " + module.PadRight(18) + " " + func.PadRight(24) +
                          " IAT@0x" + iatSlot.ToInt32().ToString("X8") +
                          " -> 0x" + current.ToInt32().ToString("X8"));
    }

    private static void ScanModule(ProcessModule m)
    {
        IntPtr baseAddr = m.BaseAddress;
        try
        {
            // DOS -> NT
            if (RdI16(baseAddr) != 0x5A4D) return;
            int e_lfanew = RdI32((IntPtr)(baseAddr.ToInt64() + 0x3C));
            IntPtr nt = (IntPtr)(baseAddr.ToInt64() + e_lfanew);
            if (RdI32(nt) != 0x00004550) return;
            IntPtr fileHdr = (IntPtr)(nt.ToInt64() + 4);
            short optSize = RdI16((IntPtr)(fileHdr.ToInt64() + 16));
            IntPtr opt = (IntPtr)(fileHdr.ToInt64() + 20);
            short magic = RdI16(opt);
            bool is64 = magic == 0x20B;
            int ddOff = is64 ? 112 : 96;
            IntPtr dd = (IntPtr)(opt.ToInt64() + ddOff);

            // 普通导入
            int impRva = RdI32((IntPtr)(dd.ToInt64() + 0 * 8));
            if (impRva != 0)
            {
                IntPtr desc = (IntPtr)(baseAddr.ToInt64() + impRva);
                for (int i = 0; i < 512; i++)
                {
                    IntPtr d = (IntPtr)(desc.ToInt64() + i * 20);
                    int oft = RdI32(d);
                    int nameRva = RdI32((IntPtr)(d.ToInt64() + 12));
                    int ft = RdI32((IntPtr)(d.ToInt64() + 16));
                    if (nameRva == 0 && ft == 0) break;
                    string dll = ReadAscii((IntPtr)(baseAddr.ToInt64() + nameRva), 128);
                    if (!dll.ToLower().Contains("wininet")) continue;
                    int thunk = oft != 0 ? oft : ft;
                    for (int k = 0; ; k++)
                    {
                        IntPtr tp = (IntPtr)(baseAddr.ToInt64() + thunk + k * 4);
                        int val = RdI32(tp);
                        if (val == 0) break;
                        if ((val & 0x80000000) != 0) continue;
                        string fn = ReadAscii((IntPtr)(baseAddr.ToInt64() + val + 2), 128);
                        foreach (string t in Targets)
                        {
                            if (fn == t)
                            {
                                IntPtr slot = (IntPtr)(baseAddr.ToInt64() + ft + k * 4);
                                if (!Readable(slot, 4)) continue;
                                Report("IAT", m.ModuleName, fn, slot, Marshal.ReadIntPtr(slot));
                            }
                        }
                    }
                }
            }

            // 延迟导入（DataDirectory[13]）
            int dlyRva = RdI32((IntPtr)(dd.ToInt64() + 13 * 8));
            if (dlyRva != 0)
            {
                IntPtr desc = (IntPtr)(baseAddr.ToInt64() + dlyRva);
                for (int i = 0; i < 256; i++)
                {
                    IntPtr d = (IntPtr)(desc.ToInt64() + i * 32);
                    int attrs = RdI32(d);
                    int nRva = RdI32((IntPtr)(d.ToInt64() + 4));
                    if (attrs == 0 && nRva == 0) break;
                    int nameRva = nRva;
                    int iatRva = RdI32((IntPtr)(d.ToInt64() + 12));
                    string dll = ReadAscii((IntPtr)(baseAddr.ToInt64() + nameRva), 128);
                    if (!dll.ToLower().Contains("wininet")) continue;
                    Console.WriteLine("  [DELAY] " + m.ModuleName + " 依赖 " + dll + " (IAT RVA=0x" + iatRva.ToString("X") + ")");
                    if (iatRva == 0) continue;
                    for (int k = 0; k < 256; k++)
                    {
                        IntPtr slot = (IntPtr)(baseAddr.ToInt64() + iatRva + k * 4);
                        if (!Readable(slot, 4)) continue;
                        IntPtr cur = Marshal.ReadIntPtr(slot);
                        if (cur == IntPtr.Zero) continue;
                        Report("DELAY", m.ModuleName, "slot#" + k, slot, cur);
                    }
                }
            }
        }
        catch (Exception) { }
    }

    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Form f = new Form();
        f.Width = 900; f.Height = 620;
        AxFlash3 ax = new AxFlash3();
        ax.Dock = DockStyle.Fill;
        f.Controls.Add(ax);
        f.Show();
        Application.DoEvents();

        if (args.Length > 0)
        {
            object ocx = ax.Ocx;
            Type t = ocx.GetType();
            t.InvokeMember("Movie", System.Reflection.BindingFlags.SetProperty, null, ocx, new object[] { args[0] });
            Console.WriteLine("已设置 Movie = " + args[0]);
        }

        // 等待网络加载，让 wininet 真正被调用
        DateTime end = DateTime.Now.AddMilliseconds(args.Length > 1 ? int.Parse(args[1]) : 9000);
        while (DateTime.Now < end) { Application.DoEvents(); System.Threading.Thread.Sleep(80); }

        Console.WriteLine("\n=== 加载的模块 ===");
        ProcessModuleCollection mods = Process.GetCurrentProcess().Modules;
        foreach (ProcessModule m in mods)
        {
            if (m.ModuleName.ToLower().Contains("wininet") || m.ModuleName.ToLower().Contains("urlmon") ||
                m.ModuleName.ToLower().Contains("flash") || m.ModuleName.ToLower().Contains("ieui"))
                Console.WriteLine("  " + m.ModuleName.PadRight(20) + " base=0x" + m.BaseAddress.ToInt32().ToString("X8") +
                                  " size=0x" + m.ModuleMemorySize.ToString("X"));
        }

        Console.WriteLine("\n=== wininet 相关导入项 ===");
        int hits = 0;
        foreach (ProcessModule m in mods)
        {
            if (!m.ModuleName.ToLower().Contains("wininet")) ScanModule(m);
        }
        Console.WriteLine("(以上为所有模块中指向 wininet 的导入项)");
        Console.WriteLine("\n模块总数: " + mods.Count);

        f.Hide();
        Application.DoEvents();
    }
}
