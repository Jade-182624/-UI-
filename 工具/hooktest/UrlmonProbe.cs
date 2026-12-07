using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

/// <summary>
/// urlmon 层观测：hook Flash.ocx 静态导入的 4 个 urlmon 函数，只记录参数与返回，不做任何数据改写。
/// 目的：确定 Flash 取 SWF 字节流的真实路径（InternetReadFile 已被证明不是）。
/// </summary>
internal static class UrlmonProbe
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string name);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string procName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualProtect(IntPtr addr, UIntPtr size, uint newProtect, out uint oldProtect);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    private const uint PAGE_READWRITE = 0x04;

    public static readonly List<string> Log = new List<string>();
    private static bool _dumped;
    private static readonly object _gate = new object();

    // —— 各函数原始地址 ——
    private static CreateURLMonikerFn _origCreate;
    private static RegisterBindStatusCallbackFn _origRegister;
    private static HlinkSimpleFn _origHlink;
    private static CopyStgMediumFn _origCopy;

    // —— 委托类型必须与真实签名逐一对齐，否则 stdcall 栈不平衡会直接崩 ——
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateURLMonikerFn(IntPtr pmkContext, IntPtr szURL, out IntPtr ppmk);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int RegisterBindStatusCallbackFn(IntPtr pBC, IntPtr pBSCb, out IntPtr ppBSCbPrev, uint dwReserved);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int HlinkSimpleFn(IntPtr pmkToLeft, IntPtr pszLocation, IntPtr pszTargetFrameName,
                                       IntPtr pBC, IntPtr pIBSC, IntPtr pISP, uint grfHLNF, IntPtr dwReserved);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CopyStgMediumFn(IntPtr pcstgmedSrc, IntPtr pstgmedDest);

    private static string W(IntPtr p)
    {
        if (p == IntPtr.Zero) return "<null>";
        try { return Marshal.PtrToStringUni(p); } catch { return "<bad>"; }
    }

    /// <summary>在指定模块的导入表里替换某个函数的 IAT 条目</summary>
    private static bool HookIat(string moduleName, string dllName, string funcName, IntPtr newFn, out IntPtr origFn, out IntPtr slot)
    {
        origFn = IntPtr.Zero;
        slot = IntPtr.Zero;
        IntPtr baseAddr = GetModuleHandle(moduleName);
        if (baseAddr == IntPtr.Zero) { Log.Add("找不到模块 " + moduleName); return false; }

        int e_lfanew = Marshal.ReadInt32(baseAddr, 0x3C);
        IntPtr nt = (IntPtr)(baseAddr.ToInt64() + e_lfanew);
        IntPtr fileHdr = (IntPtr)(nt.ToInt64() + 4);
        short optSize = Marshal.ReadInt16(fileHdr, 16);
        IntPtr opt = (IntPtr)(fileHdr.ToInt64() + 20);
        short magic = Marshal.ReadInt16(opt);
        int ddOff = (magic == 0x20B) ? 112 : 96;
        IntPtr dd = (IntPtr)(opt.ToInt64() + ddOff);
        int impRva = Marshal.ReadInt32(dd, 8);   // DataDirectory[1] = Import Table
        if (!_dumped)
            Log.Add("诊断: " + moduleName + " impRva=0x" + impRva.ToString("X") + " size=0x" + Marshal.ReadInt32((IntPtr)(dd.ToInt64() + 12)).ToString("X"));
        if (impRva == 0) { Log.Add(moduleName + " 无导入表"); return false; }

        IntPtr desc = (IntPtr)(baseAddr.ToInt64() + impRva);

        // 诊断：把该模块的导入 DLL 全部列一遍（只做一次）
        if (moduleName == "Flash.ocx" && !_dumped)
        {
            _dumped = true;
            Log.Add("Flash.ocx base=0x" + baseAddr.ToInt32().ToString("X8") + " 导入 DLL 列表:");
            for (int z = 0; z < 128; z++)
            {
                IntPtr dz = (IntPtr)(desc.ToInt64() + z * 20);
                int nRva = Marshal.ReadInt32(dz, 12);
                int fT = Marshal.ReadInt32(dz, 16);
                if (nRva == 0 && fT == 0) break;
                try
                {
                    IntPtr npz = (IntPtr)(baseAddr.ToInt64() + nRva);
                    StringBuilder sbz = new StringBuilder();
                    for (int k = 0; k < 64; k++) { byte b = Marshal.ReadByte(npz, k); if (b == 0) break; sbz.Append((char)b); }
                    Log.Add("    [" + z + "] " + sbz.ToString());
                }
                catch { Log.Add("    [" + z + "] <读取失败>"); }
            }
        }
        for (int i = 0; i < 512; i++)
        {
            IntPtr d = (IntPtr)(desc.ToInt64() + i * 20);
            int oft = Marshal.ReadInt32(d, 0);
            int nameRva = Marshal.ReadInt32(d, 12);
            int ft = Marshal.ReadInt32(d, 16);
            if (nameRva == 0 && ft == 0) break;
            string dll = "";
            try
            {
                IntPtr np = (IntPtr)(baseAddr.ToInt64() + nameRva);
                StringBuilder sb = new StringBuilder();
                for (int k = 0; k < 64; k++) { byte b = Marshal.ReadByte(np, k); if (b == 0) break; sb.Append((char)b); }
                dll = sb.ToString();
            }
            catch { continue; }
            if (!dll.Equals(dllName, StringComparison.OrdinalIgnoreCase)) continue;

            int thunk = oft != 0 ? oft : ft;
            for (int k = 0; ; k++)
            {
                IntPtr tp = (IntPtr)(baseAddr.ToInt64() + thunk + k * 4);
                int val = Marshal.ReadInt32(tp);
                if (val == 0) break;
                if ((val & 0x80000000) != 0) continue;
                IntPtr namePtr = (IntPtr)(baseAddr.ToInt64() + val + 2);
                StringBuilder fn = new StringBuilder();
                try { for (int m = 0; m < 96; m++) { byte b = Marshal.ReadByte(namePtr, m); if (b == 0) break; fn.Append((char)b); } }
                catch { continue; }
                if (fn.ToString() != funcName) continue;

                slot = (IntPtr)(baseAddr.ToInt64() + ft + k * 4);
                origFn = Marshal.ReadIntPtr(slot);
                uint old;
                if (!VirtualProtect(slot, (UIntPtr)4, PAGE_READWRITE, out old)) { Log.Add("改写 IAT 保护失败: " + funcName); return false; }
                Marshal.WriteIntPtr(slot, newFn);
                VirtualProtect(slot, (UIntPtr)4, old, out old);
                Log.Add("IAT 已接管: " + moduleName + "!" + dllName + ":" + funcName +
                        " slot@0x" + slot.ToInt32().ToString("X8") + " orig@0x" + origFn.ToInt32().ToString("X8"));
                return true;
            }
        }
        Log.Add("未在 " + moduleName + " 的导入表找到 " + dllName + ":" + funcName);
        return false;
    }

    private static int OnCreateURLMoniker(IntPtr ctx, IntPtr url, out IntPtr ppmk)
    {
        string u = W(url);
        lock (_gate) { Log.Add("[CreateURLMoniker] url=" + u); }
        return _origCreate(ctx, url, out ppmk);
    }

    private static int OnRegisterBindStatusCallback(IntPtr pBC, IntPtr pBSCb, out IntPtr prev, uint reserved)
    {
        lock (_gate) { Log.Add("[RegisterBindStatusCallback] pBC=0x" + pBC.ToInt32().ToString("X8") + " pBSCb=0x" + pBSCb.ToInt32().ToString("X8")); }
        return _origRegister(pBC, pBSCb, out prev, reserved);
    }

    private static int OnHlink(IntPtr pmkToLeft, IntPtr pszLocation, IntPtr pszTargetFrameName,
                               IntPtr pBC, IntPtr pIBSC, IntPtr pISP, uint grfHLNF, IntPtr dwReserved)
    {
        lock (_gate) { Log.Add("[HlinkSimpleNavigateToMoniker] loc=" + W(pszLocation) + " frame=" + W(pszTargetFrameName)); }
        return _origHlink(pmkToLeft, pszLocation, pszTargetFrameName, pBC, pIBSC, pISP, grfHLNF, dwReserved);
    }

    private static int OnCopyStgMedium(IntPtr src, IntPtr dest)
    {
        lock (_gate) { Log.Add("[CopyStgMedium] called"); }
        return _origCopy(src, dest);
    }

    public static bool Install()
    {
        bool any = false;
        IntPtr fn, slot;

        if (HookIat("Flash.ocx", "urlmon.dll", "CreateURLMoniker", Marshal.GetFunctionPointerForDelegate(new CreateURLMonikerFn(OnCreateURLMoniker)), out fn, out slot))
        { _origCreate = (CreateURLMonikerFn)Marshal.GetDelegateForFunctionPointer(fn, typeof(CreateURLMonikerFn)); any = true; }

        if (HookIat("Flash.ocx", "urlmon.dll", "RegisterBindStatusCallback", Marshal.GetFunctionPointerForDelegate(new RegisterBindStatusCallbackFn(OnRegisterBindStatusCallback)), out fn, out slot))
        { _origRegister = (RegisterBindStatusCallbackFn)Marshal.GetDelegateForFunctionPointer(fn, typeof(RegisterBindStatusCallbackFn)); any = true; }

        if (HookIat("Flash.ocx", "urlmon.dll", "HlinkSimpleNavigateToMoniker", Marshal.GetFunctionPointerForDelegate(new HlinkSimpleFn(OnHlink)), out fn, out slot))
        { _origHlink = (HlinkSimpleFn)Marshal.GetDelegateForFunctionPointer(fn, typeof(HlinkSimpleFn)); any = true; }

        if (HookIat("Flash.ocx", "urlmon.dll", "CopyStgMedium", Marshal.GetFunctionPointerForDelegate(new CopyStgMediumFn(OnCopyStgMedium)), out fn, out slot))
        { _origCopy = (CopyStgMediumFn)Marshal.GetDelegateForFunctionPointer(fn, typeof(CopyStgMediumFn)); any = true; }

        return any;
    }
}

internal sealed class AxFlash5 : AxHost
{
    public AxFlash5() : base("D27CDB6E-AE6D-11cf-96B8-444553540000") { }
    public object Ocx { get { return GetOcx(); } }
}

internal static class UrlmonTest
{
    [STAThread]
    private static void Main(string[] args)
    {
        Form f = new Form();
        f.Width = 900; f.Height = 620;
        AxFlash5 ax = new AxFlash5();
        ax.Dock = DockStyle.Fill;
        f.Controls.Add(ax);
        f.Show();
        Application.DoEvents();

        // 先让 Flash.ocx 加载出来，再改它的 IAT
        System.Threading.Thread.Sleep(300);
        bool ok = UrlmonProbe.Install();
        Console.WriteLine("接管结果: " + ok);
        foreach (string s in UrlmonProbe.Log) Console.WriteLine("  " + s);

        if (args.Length > 0)
        {
            object ocx = ax.Ocx;
            ocx.GetType().InvokeMember("Movie", System.Reflection.BindingFlags.SetProperty, null, ocx, new object[] { args[0] });
            Console.WriteLine("Movie = " + args[0]);
        }

        int ms = args.Length > 1 ? int.Parse(args[1]) : 9000;
        DateTime end = DateTime.Now.AddMilliseconds(ms);
        while (DateTime.Now < end) { Application.DoEvents(); System.Threading.Thread.Sleep(60); }

        Console.WriteLine("\n=== urlmon 调用记录 ===");
        foreach (string s in UrlmonProbe.Log) Console.WriteLine("  " + s);

        f.Hide();
        Application.DoEvents();
    }
}
