# 火影忍者 Online 启动器 —— 工程备注

## 测试约定（用户指定）

**所有需要进大区的验证，统一用：**
- 账号：`3368486977`
- 区服：**公测633 光·雁木**（zone_id = `8633`）
（不再随机挑区，避免跨区数据不一致导致误判）

> 历史：2025-12-07 前用的是 `1574931688` + 公测581（zone_id 8581），已按用户要求改到上面这组。

## 辅助功能接入路线（已定）

照搬 EasyLauncher 1.3.0：拦截 `entry.swf` → 追加自定义 ABC → 驱动 AS3 模块。

### 已确认的事实

| 项 | 值 |
|---|---|
| 当前客户端版本 | `NarutoBeta11.41Build315` |
| 版本号来源 | `https://game.huoying.qq.com/fcgi-bin/query_svr_info.fcgi?svr_id=<zone>` → `[host, port, base, "version.js"]` |
| 版本文件 | `https://game.huoying.qq.com/version.js` → `var version = "NarutoBeta11.41Build315"` |
| entry.swf | `https://res.huoying.qq.com/<version>/entry.swf?zone_id=…`（无需登录即可下载，实测 245,463 字节） |
| 跨域策略 | `game.huoying.qq.com/crossdomain.xml` 仅允许 `*.qq.com` → **不能**用本地 SWF/自定义协议，必须保证 URL 仍是 `https://res.huoying.qq.com/...` |
| 注入工具 | `SwfPatch.exe`（本目录）：CWS 解压 → 追加 DoABC → 修 FileLength → 输出 FWS。实测 tags 88→89、DoABC 1→2 |

### 下一步（M2）

1. **拦截层**：在 GameProc 进程内注册 urlmon 级 https 协议处理器（`IInternetSession::RegisterNameSpace`），
   其它请求透明转发，仅对 `*/entry.swf` 返回打补丁的字节。这样 URL/origin 不变，跨域策略不会拦。
2. **试点功能**：`visibility.abc`（屏蔽其他玩家），效果肉眼可验证。
3. **自动日常**：编排器 + 各活动模块（双排位/押镖/通缉/强者降临/位战/生存/达摩/拼图…），逐个接入逐个验证。

### 已知风险

- EasyLauncher 的 `.abc` 按 Build303 编译，Build315 上可能抛 `VerifyError`，需实测。
- 若需自行编译 AS3，需要 asc/mxmlc 工具链与游戏类接口，尚未评估。

## 探针结论（重要）

在 GameProc 同款环境里试过 **urlmon 进程内 https 协议处理器**（`IInternetSession::RegisterNameSpace(..., "https")`）：

```
RegisterNameSpace hr=0x00000000   ← 注册成功
navigate https://...              ← WebBrowser 正常打开
（但工厂 CreateInstance / Protocol.Start 一次都没被调用）
```

→ **IE 模式下的 WebBrowser/Flash 请求不走我们注册的 https 处理器**，这条路在现有 IE 内核架构下走不通。

### 因此在当前架构下只剩两条可行路线

| 方案 | 做法 | 代价 |
|---|---|---|
| A. MITM 代理 | 本地代理 + 自签根证书装进「当前用户→受信任的根证书颁发机构」，解密 https 后改写 entry.swf | 改动系统证书（可一键卸载）；全局代理或仅代理游戏进程；有维护成本 |
| B. 换 Electron + PPAPI Flash 外壳 | 与 EasyLauncher 同构，`session.webRequest` 直接拦截，无需改证书 | 要重写外壳（放弃现有 IE 内嵌方案）；Electron 11 + Flash 33 与游戏的兼容性需实测 |

外部增强（不改游戏代码）不在此列，随时可作为退路。

## 已知坑（务必先看）

1. **编译后必须补 4GB 地址空间标志**，否则 32 位进程只有 2GB，多人战斗会卡死。
   用 `bin\scriptsuild.ps1` 编译会自动补；手工编译后要跑
   `python bin\scripts\enable-laa.py GameProc.exe GameHost.exe`。
2. **不要碰 `FEATURE_GPU_RENDERING`**。游戏页面是 `wmode=direct`，把它设成 0 会让整个画面
   变成不刷新的白屏（实测踩过）。
3. **Flash 硬件加速必须是关的**（`C:\Windows\SysWOW64\Macromed\Flash\mms.cfg` 里
   `DisableHardwareAcceleration=1`），否则播放奥义时 Flash 会崩成白页。
4. **登录器是 x64**（WebView2 Runtime 是 x64，位数必须匹配）；GameHost/GameProc 必须 x86
   （ActiveX Flash 只有 32 位）。

详细排查过程见 `文档\崩溃排查记录.md`。

## 游戏内性能浮层（左上角）

`GameProc` 里 `PerfOverlay`：显示帧率 + 内存进度条（虚拟地址空间 / 4GB）。

**三个必须记住的实现要点**（都踩过）：

1. **必须是顶层窗口，不能是子控件**。游戏是 `wmode=direct`，Flash 直接往屏幕上刷，
   会盖住同一父窗口下的所有兄弟控件 —— 子控件叠上去根本看不见。
2. **不能用 `FindForm()` 找游戏窗口**。浮层自己也是 Form，`FindForm()` 返回它自己，
   结果一直在采样自己那块像素，帧率永远 0。要用保存的 `_owner` 引用。
3. **不能 `BringToFront()`**。那会让浮层浮到所有程序之上，切到别的应用时还飘在最前面。
   正确做法：`SetWindowPos(浮层, 游戏根窗口, ...)` 插到游戏窗口正上方，
   并且只在游戏处于前台时显示（`RootIsForeground()`）。

显示内容：**内存进度条（虚拟地址空间 / 4GB）+ CPU 占用 + 物理内存**。

### 关于帧率：试过，不可行，别再试

Flash 没有 `WM_PAINT` 可数，也拿不到 AS3 的 `Stage.frameRate`。本想用"屏幕采样"近似：
每 20ms 抓一小块画面算哈希，变了算一帧。

**实测这台机器上一次抓屏固定耗时 33ms**（而且和面积无关：8×8 也 32ms，
等于在等 DWM 合成回读）。20ms 一次的采样直接把 UI 线程吃满，
表现是 **游戏画面完全冻死、只有 UI 线程 40% CPU 空转、内存才 1GB 远没到上限**。
所以这条路彻底放弃，改成 CPU 占用（读进程计数器，零干扰）。

### 排查用开关

`set EASY_PERF_OFF=1` 可完全关掉浮层。

## 点击失效的真正原因（2025-12-07 定位）

**现象**：游戏画面正常（地图里其他玩家在动、UI 在动画），但鼠标点任何东西都不响应；
滚轮能用（能滚公告正文）。ESC 也无效。

**根因**：控件跑在 **IE7 文档模式**（`document.documentMode=7`）。
老引擎下游戏输入处理失效 —— 画面照常渲染，但点击/按键不生效。

**修复**：给 `GameProc.exe` 设 IE11 文档模式
（`HKCU\...\FEATURE_BROWSER_EMULATION\GameProc.exe = 11001`），
已在 `GameProc.EmbedSetup` 里做成**默认行为**，每次启动自动写入。
想退回旧行为：`set EASY_EMBED_MODE=default`。

**验证（同一坐标、可重复）**：
```
IE7  模式：点公告关闭按钮，扫了 30 个点位 → 全部无反应
IE11 模式：同一坐标一次点中 → 画面变化 43.94，公告关闭
            重启后复测 → 43.54，仍然一次点中
```

**排查过程中排除掉的**（都不是原因）：
性能浮层、4GB 地址空间标志、Flash 关闭硬件加速、鼠标焦点过滤器。

> 注意：IE11 模式下**奥义崩溃需要重新验证**。之前那次 IE11 崩溃发生在
> `mms.cfg`（关 Flash 硬件加速）之前，两者叠加后的表现还没测过。

## 版本存档

| 版本 | 位置 | 说明 |
|---|---|---|
| **v0.001** | 开发目录：`归档\版本\v0.001\`（已设只读）<br>独立存档：`桌面\火影启动器-版本存档\v0.001-20261207.zip` | 2025-12-07 里程碑。含全套源码 / 二进制 / 脚本 / 系统配置快照 / 校验清单 + `还原.ps1` 一键回退。**已封存，后续开发不再触碰。** |

**还原方法**：

```powershell
cd 实验\归档\版本\v0.001
powershell -ExecutionPolicy Bypass -File 还原.ps1
```

会先把当前 `bin` 备份成 `bin.bak-时间戳`，再覆盖回去，不会丢东西。

**封存状态**：

- 开发目录内的副本全部只读（56 个文件），误改会被拒绝
- 独立存档在开发树之外（桌面根目录），后续开发不会触及
- `归档\版本\v0.001\校验清单.md` 记录了全部 56 个文件的 md5
- zip 已做 CRC + 逐文件 md5 验证，与源目录完全一致
