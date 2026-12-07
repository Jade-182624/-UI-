Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;using System.Runtime.InteropServices;
public class SG2 {
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out RECT r);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L,T,R,B; }
}
"@
$p = Get-Process GameHost_dev -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $p) { Write-Output "window not found"; exit 1 }
$h = $p.MainWindowHandle
[SG2]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Milliseconds 900
$r=New-Object SG2+RECT; [SG2]::GetWindowRect($h,[ref]$r)
Write-Output ("rect {0},{1} {2}x{3}" -f $r.L,$r.T,($r.R-$r.L),($r.B-$r.T))
$w=$r.R-$r.L; $ht=$r.B-$r.T
$bmp=New-Object System.Drawing.Bitmap($w,$ht)
$g=[System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($r.L,$r.T,0,0,(New-Object System.Drawing.Size($w,$ht)))
$g.Dispose(); $bmp.Save('C:\Windows\Temp\gh_dev.png',[System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
Write-Output "saved"
