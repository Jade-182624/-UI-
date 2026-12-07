# 编译 AS3 模块（产物 P_new.swf，ABC 由 swftool 提取后注入）
$ErrorActionPreference = 'Stop'
$java = 'C:\GJ\Pycharm\PyCharm 2026.1.2\jbr\bin\java.exe'
$sdk  = 'C:\Users\admin\Desktop\实验\工具\flex-sdk'
$as3  = 'C:\Users\admin\Desktop\实验\工具\as3'
Set-Location $as3
if (Test-Path 'P_new.swf') { Remove-Item 'P_new.swf' }
& $java '-jar' "$sdk\lib\mxmlc.jar" "+flexlib=$sdk\frameworks" '-target-player=32.0' `
    '-compiler.debug=false' '-static-link-runtime-shared-libraries=true' `
    '-source-path=src' '-output=P_new.swf' 'src\e\P.as' 2>&1 | Select-Object -Last 4
if (-not (Test-Path 'P_new.swf')) { throw '编译失败：没有产物' }
