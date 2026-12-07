Add-Type -Namespace W -Name N -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
public struct RECT { public int Left, Top, Right, Bottom; }
'@
Add-Type -AssemblyName System.Drawing

$hostH = [IntPtr]0x445650
function Snap($tag) {
  $r = New-Object W.N+RECT
  [void][W.N]::GetWindowRect($hostH, [ref]$r)
  $w = $r.Right - $r.Left; $h = $r.Bottom - $r.Top
  if ($w -le 0 -or $h -le 0) { return "empty" }
  $bmp = New-Object System.Drawing.Bitmap $w, $h
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $hdc = $g.GetHdc()
  [void][W.N]::PrintWindow($hostH, $hdc, 2)
  $g.ReleaseHdc($hdc); $g.Dispose()
  $out = Join-Path $env:TEMP ("nudge_" + $tag + ".png")
  $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
  return (Get-FileHash $out -Algorithm SHA256).Hash
}

$h0 = Snap 'before'
Start-Sleep -Milliseconds 1500
$h1 = Snap 'before2'
Write-Output ("BEFORE: two frames identical = " + ($h0 -eq $h1) + "   (true = frozen)")

Write-Output "--- minimize then restore ---"
$prev = [W.N]::GetForegroundWindow()
[void][W.N]::ShowWindow($hostH, 6)   # SW_MINIMIZE
Start-Sleep -Milliseconds 900
[void][W.N]::ShowWindow($hostH, 9)   # SW_RESTORE
[void][W.N]::BringWindowToTop($hostH)
[void][W.N]::SetForegroundWindow($hostH)
Start-Sleep -Milliseconds 1200

$h2 = Snap 'after'
Start-Sleep -Milliseconds 1500
$h3 = Snap 'after2'
Write-Output ("AFTER : two frames identical = " + ($h2 -eq $h3) + "   (false = resumed)")
Write-Output ("AFTER : differs from BEFORE       = " + ($h2 -ne $h1))
$p = Get-Process GameProc
$c = $p.TotalProcessorTime.TotalMilliseconds
Start-Sleep -Seconds 3
$p.Refresh()
Write-Output ("GameProc CPU now = " + [math]::Round(($p.TotalProcessorTime.TotalMilliseconds-$c)/3000*100,1) + "% of one core")
if ($prev -ne [IntPtr]::Zero) { [void][W.N]::SetForegroundWindow($prev) }
Write-Output "done"
