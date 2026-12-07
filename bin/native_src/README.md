# EasyLauncher Flash clock

该模块独立实现，参考 HYOL 的“只注入 Flash、按进程传递倍率”思路，没有复制其源码或二进制。使用官方 MinHook v1.3.4（完整未改动源码及 BSD 许可在 vendor/minhook）实现 API Hook。

- `clock.c`：仅在被选中的 PPAPI 进程内 Hook QueryPerformanceCounter、GetTickCount、GetTickCount64、timeGetTime。四个接口共享一个以 QPC 为基础的虚拟时间轴；切倍率保留累积时间，多线程读取不得倒退。不会 Hook Sleep，也不更改计时器分辨率、进程优先级或电源计划。
- `control.c`：只接受属于指定启动器父进程的目标 PID，加载 DLL，通过独立命名管道发送 status/rate。解析返回的 PID、owner、ready、rate、hooks、hits。只支持 x64。
- `common.h`：父进程和管道命名。管道名含 owner PID 与目标 PID，不再使用固定名称的共享内存；本地管道 DACL 只授予当前用户和 SYSTEM，控制端验证服务进程 PID。
- `probe.c`：独立测试目标，读取四类时钟、以未 Hook 的 QueryUnbiasedInterruptTime 对照 Sleep 等待，并并发检查计时是否倒退。

JS 接入位于 src/main/speed.js，只选择 app.getAppMetrics 中 PPAPI/Pepper Plugin，不注入 Renderer、GPU、网络服务或启动器主进程。偏好设置第一行 speedMode 可选择 global（统一控制，默认）或 tab（标签独立控制）。统一模式对所有 Flash 进程分别写相同倍率；独立模式只修改发送窗口当前标签，倍率菜单与空格快捷键共用同一路径。每个标签保留自己的本次会话倍率，新标签默认 1x。切换模式先还原全部进程与标签为 1x，模式会持久化，倍率不跨重启保存。

独立模式不按进程启动时间猜配：通过已有的 Flash SetVariable 接口向标签发送随机标记（包括 iframe），identify 命令只在本启动器直接子进程的驻留私有内存页中匹配这段精确标记，返回是否匹配，不导出内存内容。扫描最多 512 MiB / 2 秒，确认后按 PID 缓存，不在每次变速或轮询时重复扫描；刷新或进程重建后重新确认。找不到或找到多个进程时拒绝更改。若多个标签共用同一 Flash 进程而要求不同倍率，也会拒绝，不会悄悄修改其他标签。没有网页画面识别、模拟点击或凭创建顺序匹配。

首次 1x 不注入。使用过加速再返回 1x 时，保留 Hook 和累计虚拟时间偏移，以正常速度继续运行；不是卸载 DLL。直接卸载会让时钟跳回真实时间，存在破坏游戏计时的风险。主进程意外退出时，DLL 的管道线程检测 owner 句柄并恢复 1x；正常退出的 Flash 进程由系统回收全部资源。

构建：`npm run build:native`。编译器为 MinGW-w64 x64 GCC，可通过 EASYLAUNCHER_CC 指定。输出资源目录为 resources/native；打包仅包含新组件和许可。源码库继续忽略生成的 EXE/DLL。

测试：`npm run test:native-speed`、`npm run test:flash`、`npm run test:flash -- --flash32`。测试结果位于 .cache/verification；不访问游戏账号或在线游戏。计时验证通过不代表实际战斗帧率或服务端行为可以获得同倍率提升。
