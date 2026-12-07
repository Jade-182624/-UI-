$ErrorActionPreference='Stop'
$c='C:\Windows\SysWOW64\Macromed\Flash\mms.cfg'
$log=Join-Path $env:TEMP 'del-mms.log'
try {
  if (Test-Path $c) { Remove-Item $c -Force; Add-Content $log "deleted $c" } else { Add-Content $log "not present" }
} catch { Add-Content $log ("FAIL " + $_.Exception.Message) }
