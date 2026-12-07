$ErrorActionPreference = 'Stop'
$dir = 'C:\Windows\SysWOW64\Macromed\Flash'
$cfg = Join-Path $dir 'mms.cfg'
$log = Join-Path $env:TEMP 'flash-mms.log'

function W($s) { Add-Content -Path $log -Value ((Get-Date).ToString('HH:mm:ss') + ' ' + $s) }

try {
    if (Test-Path $cfg) {
        $bak = Join-Path $dir ('mms.cfg.bak-' + (Get-Date).ToString('yyyyMMdd-HHmmss'))
        Copy-Item $cfg $bak -Force
        W ("backup -> " + $bak)
    } else {
        W "no existing mms.cfg"
    }

    $lines = @(
        'DisableHardwareAcceleration=1'
    )
    Set-Content -Path $cfg -Value $lines -Encoding ASCII
    W ("written: " + $cfg)
    W ("content: " + ((Get-Content $cfg) -join ' | '))
} catch {
    W ("FAILED: " + $_.Exception.Message)
}
