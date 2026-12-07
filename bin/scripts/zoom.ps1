Add-Type -AssemblyName System.Drawing
$src = [System.Drawing.Bitmap]::FromFile('C:\Users\admin\AppData\Roaming\CherryStudio\Data\Files\01a245e3-dc42-70cc-9cd9-dce35926e3b1.png')
Write-Output ("orig {0}x{1}" -f $src.Width, $src.Height)
$w = $src.Width * 3
$h = $src.Height * 3
$dst = New-Object System.Drawing.Bitmap($w, $h)
$g = [System.Drawing.Graphics]::FromImage($dst)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
$g.DrawImage($src, 0, 0, $w, $h)
$g.Dispose()
$dst.Save('C:\Windows\Temp\tab_zoom.png', [System.Drawing.Imaging.ImageFormat]::Png)
$dst.Dispose()
$src.Dispose()
Write-Output "saved"

# 顺便采样几条线
$s = [System.Drawing.Bitmap]::FromFile('C:\Users\admin\AppData\Roaming\CherryStudio\Data\Files\01a245e3-dc42-70cc-9cd9-dce35926e3b1.png')
Write-Output ("row5  x=0:" + $s.GetPixel(0,5).Name + " x=120:" + $s.GetPixel(120,5).Name + " x=200:" + $s.GetPixel(200,5).Name + " x=400:" + $s.GetPixel(400,5).Name)
Write-Output ("row60 x=0:" + $s.GetPixel(0,60).Name + " x=200:" + $s.GetPixel(200,60).Name + " x=400:" + $s.GetPixel(400,60).Name)
Write-Output ("row80 x=0:" + $s.GetPixel(0,80).Name + " x=200:" + $s.GetPixel(200,80).Name + " x=400:" + $s.GetPixel(400,80).Name)
$s.Dispose()
