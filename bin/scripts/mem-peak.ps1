$ErrorActionPreference = 'Stop'

# 用 GetProcessMemoryInfo 读进程历史峰值（Windows 自己记的，不是估算）
$sig = @'
using System;
using System.Runtime.InteropServices;

public static class MemInfo
{
    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESS_MEMORY_COUNTERS
    {
        public uint cb;
        public uint PageFaultCount;
        public UIntPtr PeakWorkingSetSize;
        public UIntPtr WorkingSetSize;
        public UIntPtr QuotaPeakPagedPoolUsage;
        public UIntPtr QuotaPagedPoolUsage;
        public UIntPtr QuotaPeakNonPagedPoolUsage;
        public UIntPtr QuotaNonPagedPoolUsage;
        public UIntPtr PagefileUsage;
        public UIntPtr PeakPagefileUsage;
    }

    [DllImport("psapi.dll", SetLastError = true)]
    public static extern bool GetProcessMemoryInfo(IntPtr hProcess, out PROCESS_MEMORY_COUNTERS counters, uint size);

    public static PROCESS_MEMORY_COUNTERS Query(IntPtr h)
    {
        PROCESS_MEMORY_COUNTERS c;
        c.cb = (uint)Marshal.SizeOf(typeof(PROCESS_MEMORY_COUNTERS));
        if (!GetProcessMemoryInfo(h, out c, c.cb)) throw new Exception("GetProcessMemoryInfo failed: " + Marshal.GetLastWin32Error());
        return c;
    }
}
'@

Add-Type -TypeDefinition $sig -Language CSharp | Out-Null

foreach ($p in (Get-Process GameProc -ErrorAction SilentlyContinue)) {
    $c = [MemInfo]::Query($p.Handle)
    $peakWs = [uint64]$c.PeakWorkingSetSize.ToUInt64() / 1MB
    $curWs  = [uint64]$c.WorkingSetSize.ToUInt64() / 1MB
    $peakPf = [uint64]$c.PeakPagefileUsage.ToUInt64() / 1MB
    $curPf  = [uint64]$c.PagefileUsage.ToUInt64() / 1MB

    Write-Output ("pid=" + $p.Id + "  启动=" + $p.StartTime.ToString('HH:mm:ss'))
    Write-Output ("  物理内存  当前 {0,7:N0} MB   峰值 {1,7:N0} MB   ({2:N2} GB)" -f $curWs, $peakWs, ($peakWs/1024))
    Write-Output ("  提交内存  当前 {0,7:N0} MB   峰值 {1,7:N0} MB   ({2:N2} GB)" -f $curPf, $peakPf, ($peakPf/1024))
    Write-Output ("  虚拟地址  当前 {0,7:N0} MB" -f ($p.VirtualMemorySize64/1MB))
}
