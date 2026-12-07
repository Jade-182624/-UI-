# 方案 C —— 引导器 + 模块投递（正式形态）

> 结论先行：**长度锁不需要破，绕过它即可。** entry.swf 保持等长（245,463），只装一个极小的引导器；
> 真正的功能模块由 GameProc 进程内的本地 HTTP 服务投递，体积不受任何限制。

## 1. 为什么会有长度锁

| 环节 | 事实 |
|---|---|
| 服务器 | `Content-Length: 245463`，改不了 |
| 我们的钩子位置 | `wininet!InternetReadFile`（消费侧），此时响应头已解析、长度已被记进 wininet 的账本 |
| 实测结论 | 只喂 245,319 字节（少 144）→ **wininet 在 `+0x002e8a4f` 崩溃（0xc0000005）**，两次复现 |
| 关键反证 | 日志里 `HttpQueryInfoW(HttpQueryInfoW=Content-Length)` **从未被调用** —— 长度不是由 API 回答的 |
| 另一条反证 | Flash 本身不管长度：补丁的 `declared` 从 267,888 变成 270,868，Flash 照跑 |

**结论：等长是 wininet 的记账规则，不是 Flash 的规则。** 改 API 返回值（方案 A）已被实测否决。

## 2. 现在的链路

```
腾讯 https://res.huoying.qq.com/NarutoBeta11.07Build301/entry.swf
   │  InternetReadFile 被钩，等长替换成 245,463 字节的引导器版
   ▼
entry.swf（1,941 字节引导器 ABC + 补零；还剩 1,054 字节空余）
   │  URLLoader 取 http://127.0.0.1:<port>/potion.swf?v=<时间戳>
   ▼
GameProc.exe 内的 AssistSrv（裸 TcpListener 最小 HTTP/1.1）
   │  读 bin\assist\modules\potion.swf
   ▼
Loader.loadBytes(bytes, new LoaderContext(false, ApplicationDomain.currentDomain))
   │  模块构造 → 挂 BagUtils.model → 画 HUD → 写 SOL
   ▼
C# 轮询 #SharedObjects\<随机>\res.huoying.qq.com\<版本>\entry.swf\easyPotion.sol
```

## 3. 关键实测事实（务必记住）

1. **HTTPS 页面可以取 `http://127.0.0.1`** —— 混合内容没有被拦。这是整条路成立的前提，已在真实游戏域验证。
2. **`crossdomain.xml` 必须有**，Flash 会先请求它。必须给：
   `permitted-cross-domain-policies="all"` + `allow-access-from domain="*" to-ports="*" secure="false"`。
   缺它 → 请求发出去但字节拿不回来。
3. **`loadBytes` 到 `ApplicationDomain.currentDomain` 后，SOL 仍归属 `entry.swf` 的域**。
   所以宿主端的 SOL 解析代码一行都不用改，不会写到 `127.0.0.1` 那个目录下。
4. **用 `TcpListener` 而不是 `HttpListener`**：后者需要 URL ACL / 管理员权限，前者不需要。
5. **端口约定 8787 起、自动递增，最多 12 个**。引导器按同一段逐个尝试（本机拒绝连接是瞬时的，代价可忽略）。
6. **引导器带 `?v=<时间戳>`**，绕开 WinINET 缓存，改完模块按 F5 立即生效。

## 4. 文件与开关

| 路径 | 作用 |
|---|---|
| `bin\assist\entry-patch.swf` | 等长引导器补丁（245,463） |
| `bin\assist\entry-base.head` / `entry-base.txt` | 基线：CWS 头 8 字节 + `总长;declared` |
| `bin\assist\modules\*.swf` | 投递的功能模块（体积无限制） |
| `bin\AssistSrv.cs` | 本地投递服务（自研，纯 socket） |
| `工具\as3\src\easy\Boot.as` | 引导器源码 |
| `工具\as3\src\easy\Potion.as` | 药水模块源码（HUD + 采集） |

**开关**

- `EASY_POTION=0` —— 整个辅助停用（钩子都不装）
- `settings.json` 的 `recordPotionGains` —— 同上
- `EASY_ASSIST_SRV=0` —— 只关投递服务（引导器会静默失败，游戏不受影响）
- 删 `bin\assist\` —— 彻底停用

## 5. 更新模块的操作流程

```
改 工具\as3\src\easy\Potion.as
 → mxmlc 编译出 Potion.swf
 → 拷到 bin\assist\modules\potion.swf
 → 游戏里按 F5
```

**不需要**重新生成 SWF 补丁、不需要数字节、不需要重编 exe。

游戏版本更新导致基线变化时，仍然需要重抓基线并重做引导器补丁（引导器不含业务逻辑，重做成本很低）：
`EASY_POTION_DUMP=1` 抓新基线 → 更新 `entry-base.txt` / `entry-base.head` → 重新注入。

## 6. 历史教训（都是实测踩出来的）

1. `SymbolClass` 里的类名必须与 ABC 里的完全限定名一致（曾写成 `e.P`，模块从未执行）。
2. 多个 `SymbolClass` 会覆盖原有绑定（`0 -> entry` 丢失 → 登录失败），必须合并进原标签。
3. 登录阶段调 `getDefinitionByName` 会让登录请求超时（30001）→ 模块延迟 60 秒再挂背包。
4. 删 `FileAttributes` / `ScriptLimits` → **黑屏**，这两个标签不能碰。
5. `ReadyState=4` **不是**「SWF 被接受」的证据（把 SWF 换成全零垃圾照样是 4）。
6. 剪贴板**不是**可靠的执行判据（Flash 在无用户交互时拒绝 `setClipboard`）。
7. 基线比对不能整块比（服务器按登录态返回不同压缩流，解压内容相同字节不同）→ 只校验 CWS 头 8 字节 + `declared`。
