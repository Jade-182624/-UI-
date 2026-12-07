Add-Type -Namespace W -Name P -MemberDefinition @'
[DllImport("user32.dll", SetLastError=true)] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
public struct RECT { public int Left, Top, Right, Bottom; }
'@
Add-Type -AssemblyName System.Drawing

function Grab($hwnd, $name) {
  $r = New-Object W.P+RECT
  [void][W.P]::GetWindowRect($hwnd, [ref]$r)
  $w = $r.Right - $r.Left
  $h = $r.Bottom - $r.Top
  $bmp = New-Object System.Drawing.Bitmap $w, $h
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $hdc = $g.GetHdc()
  [void][W.P]::PrintWindow($hwnd, $hdc, 2)
  $g.ReleaseHdc($hdc)
  $g.Dispose()
  $out = Join-Path $env:TEMP ("fr_" + $name + ".png")
  $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  return $out
}

$hostH = [IntPtr]0x445650
$flashH = [IntPtr]0x8607E2

$gp = Get-Process GameProc
$c1 = $gp.TotalProcessorTime.TotalMilliseconds
$a1 = Grab $hostH 'a1'
$b1 = Grab $flashH 'b1'
Start-Sleep -Milliseconds 3000
$a2 = Grab $hostH 'a2'
$b2 = Grab $flashH 'b2'
$gp.Refresh()
$c2 = $gp.TotalProcessorTime.TotalMilliseconds
Write-Output ("CPU delta over ~3s = " + ($c2-$c1) + " ms  => " + [math]::Round(($c2-$c1)/3000*100,1) + "% of one core")
Write-Output ("VM = " + [int]($gp.VirtualMemorySize64/1MB) + " MB   WS = " + [int]($gp.WorkingSet64/1MB) + " MB")

foreach ($pair in @(@('host',$a1,$a2), @('flash',$b1,$b2))) {
  $h1 = (Get-FileHash $pair[1] -Algorithm SHA256).Hash
  $h2 = (Get-FileHash $pair[2] -Algorithm SHA256).Hash
  $same = ($h1 -eq $h2)
  Write-Output ($pair[0] + ": frame1=" + $h1.Substring(0,12) + " frame2=" + $h2.Substring(0,12) + " identical=" + $same)
}
