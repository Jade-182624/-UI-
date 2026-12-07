$since = (Get-Date).AddMinutes(-30)
Write-Output "=== Application 日志里最近的错误/关键事件（近 30 分钟）==="
try {
  Get-WinEvent -FilterHashtable @{LogName='Application'; StartTime=$since; Level=1,2} -ErrorAction Stop |
    Select-Object -First 10 |
    ForEach-Object {
      $msg = ($_.Message -split "`r?`n") | Where-Object { $_ -ne '' } | Select-Object -First 3
      Write-Output ("[" + $_.TimeCreated.ToString("HH:mm:ss") + "] " + $_.ProviderName + " id=" + $_.Id)
      $msg | ForEach-Object { Write-Output ("    " + $_) }
    }
} catch {
  Write-Output ("读取失败: " + $_.Exception.Message)
}

Write-Output ""
Write-Output "=== 进程状态 ==="
Get-Process ALauncher, GameHost, GameProc -ErrorAction SilentlyContinue |
  Select-Object Name, Id, @{n='RAM(MB)';e={[math]::Round($_.WorkingSet64/1MB,1)}}, Responding |
  Format-Table -AutoSize | Out-String

Write-Output "=== ALauncher 窗口 ==="
Get-Process ALauncher -ErrorAction SilentlyContinue | ForEach-Object {
  Write-Output ("pid=" + $_.Id + " hwnd=" + $_.MainWindowHandle + " title='" + $_.MainWindowTitle + "'")
}
