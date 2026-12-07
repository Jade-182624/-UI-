Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;using System.Runtime.InteropServices;
public class SG {
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out RECT r);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h,IntPtr a,int x,int y,int cx,int cy,uint f);
 [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
}
"@
$p = Get-Process GameHost -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $p) { Write-Output "window not found"; exit 1 }
$h = $p.MainWindowHandle
[SG]::SetWindowPos($h,[IntPtr]::Zero,600,80,1400,900,0x0040) | Out-Null
[SG]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Milliseconds 1500
$r=New-Object SG+RECT; [SG]::GetWindowRect($h,[ref]$r)
Write-Output ("rect {0},{1} {2}x{3}" -f $r.L,$r.T,($r.R-$r.L),($r.B-$r.T))
$w=$r.R-$r.L; $ht=$r.B-$r.T
$bmp=New-Object System.Drawing.Bitmap($w,$ht)
$g=[System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($r.L,$r.T,0,0,(New-Object System.Drawing.Size($w,$ht)))
$g.Dispose(); $bmp.Save('C:\Windows\Temp\gh2.png',[System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
Write-Output "saved"
