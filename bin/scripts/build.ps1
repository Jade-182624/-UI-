# 一键重新编译全部产物，并自动补上 4GB 地址空间标志
# 用法： powershell -ExecutionPolicy Bypass -File scripts\build.ps1
#
# 重要：GameProc/GameHost 编译后必须跑 enable-laa.py，
# 否则 32 位进程又被限制在 2GB，多人战斗会卡死（详见 文档\崩溃排查记录.md）

$ErrorActionPreference = 'Stop'
$bin = Split-Path -Parent $PSScriptRoot
Set-Location $bin

$csc = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "找不到 csc.exe: $csc" }

function Build($desc, $out, $platform, [string[]]$refs, [string[]]$sources, [switch]$Unsafe) {
    $args = @('-nologo', "-target:winexe", "-platform:$platform", '-codepage:65001', "-out:$out")
    if ($Unsafe) { $args += '-unsafe' }
    foreach ($r in $refs) { $args += "-r:$r" }
    $args += $sources

    Write-Host ""
    Write-Host "=== $desc -> $out ===" -ForegroundColor Cyan
    & $csc @args 2>&1 | Where-Object { $_ -notmatch 'warning (CS1998|CS4014|CS0169|CS0414)' } | ForEach-Object { Write-Host "  $_" }
    if ($LASTEXITCODE -ne 0) { throw "$desc 编译失败" }
}

$winforms = @('System.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll')

Build '登录器' 'ALauncher.exe' 'x64' `
    @('System.dll', 'System.Core.dll', 'System.Management.dll', 'System.Drawing.dll',
      'System.Windows.Forms.dll', 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll') `
    @('Main.cs', 'LoginDialog.cs', 'Accounts.cs')

Build '游戏外壳' 'GameHost.exe' 'x86' $winforms @('GameHost.cs', 'Watchdog.cs', 'LayoutState.cs') -Unsafe
Build '游戏进程' 'GameProc.exe' 'x86' $winforms @('GameProc.cs', 'AssistSrv.cs', 'FreezeMon.cs') -Unsafe

Write-Host ""
Write-Host "=== 补 4GB 地址空间标志 ===" -ForegroundColor Cyan
& python (Join-Path $PSScriptRoot 'enable-laa.py') GameProc.exe GameHost.exe
if ($LASTEXITCODE -ne 0) { throw 'enable-laa.py 失败' }

Write-Host ""
Write-Host "=== 产物 ===" -ForegroundColor Green
Get-ChildItem ALauncher.exe, GameHost.exe, GameProc.exe, easyclock32.dll |
    Select-Object Name, @{n='大小KB';e={[math]::Round($_.Length/1KB,0)}}, LastWriteTime |
    Format-Table -AutoSize | Out-String | Write-Host
