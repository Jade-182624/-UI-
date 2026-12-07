Add-Type -Namespace W -Name U -MemberDefinition @'
public delegate bool EnumProc(IntPtr h, IntPtr l);
[DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr p, EnumProc cb, IntPtr l);
[DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
[DllImport("user32.dll", CharSet=CharSet.Auto)] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
[DllImport("user32.dll", CharSet=CharSet.Auto)] public static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
[DllImport("user32.dll")] public static extern bool IsHungAppWindow(IntPtr h);
[DllImport("user32.dll", SetLastError=true)] public static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr res);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
public struct RECT { public int Left, Top, Right, Bottom; }
'@

$gp = Get-Process GameProc -ErrorAction Stop
$gh = Get-Process GameHost -ErrorAction Stop
Write-Output ("GameProc pid=" + $gp.Id + "  GameHost pid=" + $gh.Id)

Write-Output "---- GameProc modules (all) ----"
try { $gp.Modules | ForEach-Object { Write-Output ("  " + $_.ModuleName + "  0x" + $_.BaseAddress.ToInt64().ToString('X')) } }
catch { Write-Output ("ERR " + $_.Exception.Message) }

Write-Output "---- 全系统 Flash32 模块归属 ----"
$flash = @()
foreach ($proc in Get-Process) {
  try {
    $m = $proc.Modules | Where-Object { $_.ModuleName -like 'Flash*' }
    if ($m) { $flash += ($proc.Name + "(" + $proc.Id + ") -> " + ($m.ModuleName -join ',')) }
  } catch {}
}
if ($flash.Count -eq 0) { Write-Output "  没有任何进程加载 Flash 模块" } else { $flash | ForEach-Object { Write-Output ("  " + $_) } }

Write-Output "---- 游戏窗口树（GameHost 的子窗口，含跨进程）----"
$script:rows = New-Object System.Collections.ArrayList
$ghHwnd = $gh.MainWindowHandle
Write-Output ("GameHost MainWindowHandle=0x" + $ghHwnd.ToInt64().ToString('X'))
$target = $gp.Id
$cb = [W.U+EnumProc]{ param($h, $l)
  $pp = 0
  [void][W.U]::GetWindowThreadProcessId($h, [ref]$pp)
  $t = New-Object System.Text.StringBuilder 300
  [void][W.U]::GetWindowText($h, $t, 300)
  $c = New-Object System.Text.StringBuilder 300
  [void][W.U]::GetClassName($h, $c, 300)
  $res = [IntPtr]::Zero
  $sw = [Diagnostics.Stopwatch]::StartNew()
  $ok = [W.U]::SendMessageTimeout($h, 0, [IntPtr]::Zero, [IntPtr]::Zero, 2, 1500, [ref]$res)
  $sw.Stop()
  $r = New-Object W.U+RECT
  [void][W.U]::GetWindowRect($h, [ref]$r)
  [void]$script:rows.Add([pscustomobject]@{
    Hwnd = ('0x' + $h.ToInt64().ToString('X'))
    Pid = $pp
    Proc = $(if ($pp -eq $target) { 'GameProc' } elseif ($pp -eq $gh.Id) { 'GameHost' } else { 'other' })
    Cls = $c.ToString()
    Title = $t.ToString()
    Vis = [W.U]::IsWindowVisible($h)
    Hung = [W.U]::IsHungAppWindow($h)
    PingMs = $sw.ElapsedMilliseconds
    PingOk = ($ok -ne [IntPtr]::Zero)
    Rect = ("" + $r.Left + "," + $r.Top + " " + ($r.Right - $r.Left) + "x" + ($r.Bottom - $r.Top))
  })
  return $true
}
[void][W.U]::EnumChildWindows($ghHwnd, $cb, [IntPtr]::Zero)
$script:rows | Format-Table -AutoSize | Out-String -Width 250 | Write-Output

Write-Output "---- 抓两张画面（间隔 2.5 秒）比对是否真的不动 ----"
Add-Type -AssemblyName System.Drawing
$r = New-Object W.U+RECT
[void][W.U]::GetWindowRect($ghHwnd, [ref]$r)
$w = $r.Right - $r.Left
$h = $r.Bottom - $r.Top
Write-Output ("GameHost rect " + $r.Left + "," + $r.Top + " " + $w + "x" + $h)
function Shot($path) {
  $bmp = New-Object System.Drawing.Bitmap $w, $h
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size $w, $h))
  $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
  $g.Dispose(); $bmp.Dispose()
}
$p1 = Join-Path $env:TEMP 'freeze_a.png'
$p2 = Join-Path $env:TEMP 'freeze_b.png'
Shot $p1
Start-Sleep -Milliseconds 2500
Shot $p2
$h1 = (Get-FileHash $p1 -Algorithm SHA256).Hash
$h2 = (Get-FileHash $p2 -Algorithm SHA256).Hash
Write-Output ("snapshot1 " + $p1 + "  " + $h1.Substring(0,16))
Write-Output ("snapshot2 " + $p2 + "  " + $h2.Substring(0,16))
if ($h1 -eq $h2) { Write-Output "==> 两帧完全一致：画面确实冻住了" } else { Write-Output "==> 两帧不同：画面仍在刷新" }
