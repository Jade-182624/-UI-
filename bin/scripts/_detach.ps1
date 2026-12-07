Add-Type -Namespace W -Name D -MemberDefinition @'
[DllImport("user32.dll", SetLastError=true)] public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
[DllImport("user32.dll", SetLastError=true)] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
public struct RECT { public int Left, Top, Right, Bottom; }
'@
Add-Type -AssemblyName System.Drawing

function CpuDelta($p, $sec) {
  $a = $p.TotalProcessorTime.TotalMilliseconds
  Start-Sleep -Seconds $sec
  $p.Refresh()
  return [math]::Round(($p.TotalProcessorTime.TotalMilliseconds - $a) / ($sec * 1000) * 100, 1)
}

$hostP = Get-Process GameHost
$procP = Get-Process GameProc
$hostTid = 19148
$procTid = 1840

Write-Output ("BEFORE: GameHost={0}%  GameProc={1}%" -f (CpuDelta $hostP 3), (CpuDelta $procP 3))

$ok = [W.D]::AttachThreadInput([uint32]$hostTid, [uint32]$procTid, $false)
$err = [System.Runtime.InteropServices.Marshal]::GetLastWin32Error()
Write-Output ("DetachThreadInput(host={0}, proc={1}) -> {2}  (err={3})" -f $hostTid, $procTid, $ok, $err)

Start-Sleep -Milliseconds 500
Write-Output ("AFTER : GameHost={0}%  GameProc={1}%" -f (CpuDelta $hostP 3), (CpuDelta $procP 3))

# check if frame still frozen
function GrabFrame($hwnd, $name) {
  $r = New-Object W.D+RECT
  [void][W.D]::GetWindowRect($hwnd, [ref]$r)
  $w = $r.Right - $r.Left; $h = $r.Bottom - $r.Top
  $bmp = New-Object System.Drawing.Bitmap $w, $h
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $hdc = $g.GetHdc()
  [void][W.D]::PrintWindow($hwnd, $hdc, 2)
  $g.ReleaseHdc($hdc); $g.Dispose()
  $out = Join-Path $env:TEMP ("dt_" + $name + ".png")
  $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
  return (Get-FileHash $out -Algorithm SHA256).Hash
}
$h1 = GrabFrame ([IntPtr]0x445650) 'a'
Start-Sleep -Milliseconds 2500
$h2 = GrabFrame ([IntPtr]0x445650) 'b'
Write-Output ("frame identical = {0}   (true = 仍然冻住)" -f ($h1 -eq $h2))
