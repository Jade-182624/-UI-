Add-Type -Namespace W -Name U -MemberDefinition @'
public delegate bool EnumProc(IntPtr h, IntPtr l);
[DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
[DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr p, EnumProc cb, IntPtr l);
[DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
[DllImport("user32.dll", CharSet=CharSet.Auto)] public static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
[DllImport("user32.dll", CharSet=CharSet.Auto)] public static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
[DllImport("user32.dll")] public static extern bool IsHungAppWindow(IntPtr h);
[DllImport("user32.dll", SetLastError=true)] public static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr res);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
public struct RECT { public int Left, Top, Right, Bottom; }
'@

$p = Get-Process GameProc -ErrorAction Stop
Write-Output ("GameProc PID=" + $p.Id + "  Threads=" + $p.Threads.Count + "  Handles=" + $p.Handles + "  GDI=" + $p.HandleCount)

Write-Output "---- modules: Flash / IE / easyclock ----"
try {
  $mods = $p.Modules
  Write-Output ("module count = " + $mods.Count)
  $mods | Where-Object { $_.ModuleName -match 'Flash|mshtml|jscript|easyclock|vbscript' } |
    Select-Object ModuleName, @{n='Base';e={'0x'+$_.BaseAddress.ToString('X')}}, @{n='KB';e={[int]($_.ModuleMemorySize/1KB)}} |
    Format-Table -AutoSize | Out-String -Width 200 | Write-Output
} catch { Write-Output ("MODULES ERROR: " + $_.Exception.Message) }

Write-Output "---- top-level windows ----"
$script:rows = New-Object System.Collections.ArrayList
$target = $p.Id
$cb = [W.U+EnumProc]{ param($h, $l)
  $pp = 0
  [void][W.U]::GetWindowThreadProcessId($h, [ref]$pp)
  if ($pp -eq $target) {
    $t = New-Object System.Text.StringBuilder 300
    [void][W.U]::GetWindowText($h, $t, 300)
    $c = New-Object System.Text.StringBuilder 300
    [void][W.U]::GetClassName($h, $c, 300)
    $res = [IntPtr]::Zero
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $ok = [W.U]::SendMessageTimeout($h, 0, [IntPtr]::Zero, [IntPtr]::Zero, 2, 1500, [ref]$res)
    $sw.Stop()
    [void]$script:rows.Add([pscustomobject]@{
      Hwnd = ('0x' + $h.ToInt64().ToString('X'))
      Cls = $c.ToString()
      Title = $t.ToString()
      Vis = [W.U]::IsWindowVisible($h)
      Hung = [W.U]::IsHungAppWindow($h)
      PingMs = $sw.ElapsedMilliseconds
      PingOk = ($ok -ne [IntPtr]::Zero)
      H = $h
    })
  }
  return $true
}
[void][W.U]::EnumWindows($cb, [IntPtr]::Zero)
$script:rows | Select-Object Hwnd, Cls, Title, Vis, Hung, PingMs, PingOk | Format-Table -AutoSize | Out-String -Width 200 | Write-Output

Write-Output "---- foreground ----"
$fg = [W.U]::GetForegroundWindow()
$fpid = 0
[void][W.U]::GetWindowThreadProcessId($fg, [ref]$fpid)
$fname = (Get-Process -Id $fpid -ErrorAction SilentlyContinue).Name
Write-Output ("foreground hwnd=0x" + $fg.ToInt64().ToString('X') + " pid=" + $fpid + " name=" + $fname)

Write-Output "---- screenshot of largest visible GameProc window ----"
$big = $script:rows | Where-Object { $_.Vis } | ForEach-Object {
  $r = New-Object W.U+RECT
  [void][W.U]::GetWindowRect($_.H, [ref]$r)
  [pscustomobject]@{ Row=$_; Rect=$r; Area=[int](($r.Right-$r.Left)*($r.Bottom-$r.Top)) }
} | Sort-Object Area -Descending | Select-Object -First 1

if ($big) {
  $r = $big.Rect
  $w = $r.Right - $r.Left
  $h = $r.Bottom - $r.Top
  Write-Output ("capture rect " + $r.Left + "," + $r.Top + " " + $w + "x" + $h)
  Add-Type -AssemblyName System.Drawing
  $bmp = New-Object System.Drawing.Bitmap $w, $h
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size $w, $h))
  $out = Join-Path $env:TEMP 'gameproc_freeze.png'
  $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
  $g.Dispose(); $bmp.Dispose()
  Write-Output ("saved " + $out)
} else {
  Write-Output "no visible window"
}
