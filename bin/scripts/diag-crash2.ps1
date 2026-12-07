$ErrorActionPreference = 'SilentlyContinue'
$since = (Get-Date).AddHours(-2)

Write-Output "=== Application log: Error/Critical last 2h ==="
$ev = Get-WinEvent -FilterHashtable @{LogName='Application'; StartTime=$since} |
      Where-Object { $_.Level -eq 1 -or $_.Level -eq 2 }
if (-not $ev) {
  Write-Output "(none)"
} else {
  $ev | Select-Object -First 12 | ForEach-Object {
    Write-Output ("--- [" + $_.TimeCreated.ToString("HH:mm:ss") + "] " + $_.ProviderName + "  id=" + $_.Id)
    ($_.Message -split "`r?`n" | Where-Object { $_.Trim() -ne '' } | Select-Object -First 4) |
      ForEach-Object { Write-Output ("      " + $_) }
  }
}

Write-Output ""
Write-Output "=== App Error / WER events ==="
$crashes = Get-WinEvent -FilterHashtable @{LogName='Application'; ProviderName='Application Error','Windows Error Reporting'; StartTime=$since}
if (-not $crashes) {
  Write-Output "(none)"
} else {
  $crashes | Select-Object -First 10 | ForEach-Object {
    Write-Output ("--- [" + $_.TimeCreated.ToString("HH:mm:ss") + "] " + $_.ProviderName)
    ($_.Message -split "`r?`n" | Where-Object { $_.Trim() -ne '' } | Select-Object -First 8) |
      ForEach-Object { Write-Output ("      " + $_) }
  }
}

Write-Output ""
Write-Output "=== Flash.ocx version ==="
$ocx = 'C:\Windows\SysWOW64\Macromed\Flash\Flash.ocx'
if (Test-Path $ocx) {
  $v = (Get-Item $ocx).VersionInfo
  Write-Output ("version " + $v.FileVersion + "  mtime " + (Get-Item $ocx).LastWriteTime)
} else { Write-Output "not found" }

Write-Output ""
Write-Output "=== processes ==="
Get-Process ALauncher, GameHost, GameProc -ErrorAction SilentlyContinue |
  Select-Object Name, Id, Responding,
    @{n='RAM_MB';e={[math]::Round($_.WorkingSet64/1MB,0)}},
    @{n='Threads';e={$_.Threads.Count}},
    @{n='CPU_s';e={[math]::Round($_.TotalProcessorTime.TotalSeconds,1)}} |
  Format-Table -AutoSize | Out-String
