Add-Type -Namespace W -Name P -MemberDefinition @'
[DllImport("user32.dll", SetLastError=true)] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
public struct RECT { public int Left, Top, Right, Bottom; }
'@
Add-Type -AssemblyName System.Drawing

function Grab($hwnd, $name) {
  if (-not [W.P]::IsWindow($hwnd)) { Write-Output ("$name : window gone"); return }
  $r = New-Object W.P+RECT
  [void][W.P]::GetWindowRect($hwnd, [ref]$r)
  $w = $r.Right - $r.Left
  $h = $r.Bottom - $r.Top
  if ($w -le 0 -or $h -le 0) { Write-Output ("$name : empty rect " + $w + "x" + $h); return }
  $bmp = New-Object System.Drawing.Bitmap $w, $h
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $hdc = $g.GetHdc()
  $ok = [W.P]::PrintWindow($hwnd, $hdc, 2)
  $g.ReleaseHdc($hdc)
  $g.Dispose()
  $out = Join-Path $env:TEMP ("pw_" + $name + ".png")
  $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  Write-Output ("$name : ok=" + $ok + " size=" + $w + "x" + $h + " -> " + $out)
}

Grab ([IntPtr]0x445650) 'host'
Grab ([IntPtr]0xC2041C) 'procform'
Grab ([IntPtr]0xC5724) 'ie'
Grab ([IntPtr]0x8607E2) 'flash'
