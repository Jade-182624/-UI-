Add-Type -Namespace W -Name S -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
public struct RECT { public int Left, Top, Right, Bottom; }
'@
Add-Type -AssemblyName System.Drawing

$hostH = [IntPtr]0x445650
$prev = [W.S]::GetForegroundWindow()

[void][W.S]::ShowWindow($hostH, 9)   # SW_RESTORE
[void][W.S]::BringWindowToTop($hostH)
[void][W.S]::SetForegroundWindow($hostH)
Start-Sleep -Milliseconds 600

$r = New-Object W.S+RECT
[void][W.S]::GetWindowRect($hostH, [ref]$r)
$w = $r.Right - $r.Left
$h = $r.Bottom - $r.Top
Write-Output ("rect " + $r.Left + "," + $r.Top + " " + $w + "x" + $h)

function Cap($p) {
  $bmp = New-Object System.Drawing.Bitmap $w, $h
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size $w, $h))
  $g.Dispose()
  $bmp.Save($p, [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
}
$p1 = Join-Path $env:TEMP 'live_a.png'
$p2 = Join-Path $env:TEMP 'live_b.png'
Cap $p1
Start-Sleep -Milliseconds 1600
Cap $p2

# 粗粒度像素差：每 8 像素采样
$a = [System.Drawing.Bitmap]::FromFile($p1)
$b = [System.Drawing.Bitmap]::FromFile($p2)
$diff = 0; $n = 0; $maxd = 0
for ($y = 0; $y -lt $h; $y += 8) {
  for ($x = 0; $x -lt $w; $x += 8) {
    $ca = $a.GetPixel($x, $y); $cb = $b.GetPixel($x, $y)
    $d = [math]::Abs($ca.R - $cb.R) + [math]::Abs($ca.G - $cb.G) + [math]::Abs($ca.B - $cb.B)
    if ($d -gt 6) { $diff++ }
    if ($d -gt $maxd) { $maxd = $d }
    $n++
  }
}
$a.Dispose(); $b.Dispose()
Write-Output ("sampled=$n changed=$diff (" + [math]::Round(100.0*$diff/$n,2) + "%)  maxDelta=$maxd")
$h1 = (Get-FileHash $p1 -Algorithm SHA256).Hash
$h2 = (Get-FileHash $p2 -Algorithm SHA256).Hash
Write-Output ("identical=" + ($h1 -eq $h2) + "  a=" + $p1 + "  b=" + $p2)

if ($prev -ne [IntPtr]::Zero) { [void][W.S]::SetForegroundWindow($prev) }
Write-Output "done"
