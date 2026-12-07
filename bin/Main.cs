using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ALauncher
{
    /// <summary>
    /// 登录器：登录、选区、账号全在 Chromium 里做。
    /// 选好区服后把会话桥接到系统 WinINET，再拉起 IE 游戏窗口当画布。
    /// </summary>
    /// <summary>
    /// 无边框窗体：标题栏交给我们自己的 HTML 顶部那行（logo + 账号 + 窗口按钮），
    /// 所以要自己处理边缘缩放（WM_NCHITTEST）。
    /// </summary>
    internal class ShellForm : Form
    {
        public const int WM_NCHITTEST = 0x84;
        public const int WM_NCLBUTTONDOWN = 0xA1;
        public const int HTCAPTION = 2;

        private const int Border = 7;   // 可拖拽缩放的边缘厚度

        public ShellForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            // 无边框窗体最大化时会盖住任务栏，必须限定到工作区（切屏后在 ToggleMax 里重算）
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool ReleaseCapture();
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        /// <summary>把鼠标交给系统标题栏，进入系统拖窗循环</summary>
        public void BeginDrag()
        {
            ReleaseCapture();
            SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST && WindowState == FormWindowState.Normal)
            {
                base.WndProc(ref m);
                int lp = m.LParam.ToInt32();
                Point sp = new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF));
                Point p = PointToClient(sp);
                bool left = p.X <= Border, right = p.X >= ClientSize.Width - Border;
                bool top = p.Y <= Border, bottom = p.Y >= ClientSize.Height - Border;

                if (top && left) { m.Result = (IntPtr)13; return; }        // HTTOPLEFT
                if (top && right) { m.Result = (IntPtr)14; return; }       // HTTOPRIGHT
                if (bottom && left) { m.Result = (IntPtr)16; return; }     // HTBOTTOMLEFT
                if (bottom && right) { m.Result = (IntPtr)17; return; }    // HTBOTTOMRIGHT
                if (left) { m.Result = (IntPtr)10; return; }               // HTLEFT
                if (right) { m.Result = (IntPtr)11; return; }              // HTRIGHT
                if (top) { m.Result = (IntPtr)12; return; }                // HTTOP
                if (bottom) { m.Result = (IntPtr)15; return; }             // HTBOTTOM
                return;
            }
            base.WndProc(ref m);
        }

        public void ToggleMax()
        {
            if (WindowState == FormWindowState.Maximized) { WindowState = FormWindowState.Normal; return; }
            // 按窗口当前所在那块屏的工作区来最大化，别盖住任务栏
            MaximizedBounds = Screen.FromControl(this).WorkingArea;
            WindowState = FormWindowState.Maximized;
        }
    }

    internal static class Program
    {
        private const string GameBase = "https://game.huoying.qq.com";
        private const string SelectUrl = "https://huoying.qq.com/server/website/";
        private const string LoginUrl = "https://huoying.qq.com/";
        private const string LoginCgi = "https://web.huoying.qq.com/login";

        private static string _dir;
        private static Form _form;
        private static WebView2 _view;
        private static AccountStore _store;
        private static Account _acct;
        private static CoreWebView2Environment _env;
        private static int _gen;
        private static readonly Dictionary<string, CoreWebView2Environment> _envs =
            new Dictionary<string, CoreWebView2Environment>();
        private static string _zonesJson = "";
        private static string _uin = "";
        private static Dictionary<string, string> _lastCookies = new Dictionary<string, string>();
        private static bool _busy;

        [DllImport("wininet.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool InternetSetCookie(string url, string name, string data);

        private delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumProc cb, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr w, IntPtr l);

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        /// <summary>
        /// 只把**窗口边框**的颜色改成深色（标题栏保持系统浅色）。
        /// 系统默认画的是浅色细边，会在深色界面左右/下面留一道白线，
        /// 换成和顶部那行（logo + 账号）一样的深色后，边框就和内容连成一片了。
        /// 34 = DWMWA_BORDER_COLOR（Win11），颜色格式 0x00BBGGRR。
        /// </summary>
        private static void UseDarkFrame(Form f)
        {
            try
            {
                // #151B23 -> COLORREF = 0x00231B15
                int color = 0x00231B15;
                DwmSetWindowAttribute(f.Handle, 34, ref color, 4);
                int round = 2;   // DWMWCP_ROUND，无边框后要自己要求圆角
                DwmSetWindowAttribute(f.Handle, 33, ref round, 4);
            }
            catch { }
        }


        [STAThread]
        private static void Main()
        {
            _dir = AppDomain.CurrentDomain.BaseDirectory;
            _store = new AccountStore(_dir);
            CleanOrphanProfiles();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            _form = new ShellForm
            {
                Text = "火影忍者 Online",
                Size = new Size(1280, 720),        // 默认窗口大小 1280 × 720
                StartPosition = FormStartPosition.CenterScreen,
                BackColor = Color.FromArgb(0x0D, 0x11, 0x17),
                MinimumSize = new Size(900, 600)
            };
            _form.HandleCreated += (s, e) => UseDarkFrame(_form);
            _form.Shown += async (s, e) => await SwitchTo(_store.Current);
            Application.Run(_form);
        }

        private static async void OnInit(object sender, CoreWebView2InitializationCompletedEventArgs e)
        {
            if (!e.IsSuccess)
            {
                MessageBox.Show("Chromium 内核初始化失败：" +
                    (e.InitializationException == null ? "未知" : e.InitializationException.Message));
                return;
            }
            CoreWebView2 c = _view.CoreWebView2;
            c.Settings.AreDevToolsEnabled = false;
            c.Settings.AreDefaultContextMenusEnabled = false;
            c.Settings.IsStatusBarEnabled = false;

            // 页面里 window.open 不要再弹独立窗口，直接在本窗口导航，
            // 否则会多出一个“选区—火影忍者官网”窗口没人管。
            c.NewWindowRequested += (s2, e2) =>
            {
                e2.Handled = true;
                try { c.Navigate(e2.Uri); } catch { }
            };

            c.WebMessageReceived += OnMessage;

            // 先看有没有登录态，再决定是显示区服还是"未登录"
            if (await HasLogin())
            {
                SyncMeta();
                await LoadZones();
            }
            else
            {
                ShowUI("", "");
            }
        }

        /// <summary>切换到某个账号：换一个 WebView2 数据目录，cookie 完全不共享</summary>
        private static async Task SwitchTo(string id)
        {
            Account a = _store.Find(id);
            if (a == null) return;

            _store.Current = a.Id;
            _acct = a;
            _uin = a.Uin;
            _zonesJson = "";
            _store.Save();
            Log("SWITCH -> " + a.Id + " (" + a.Nick + ") uin=" + a.Uin);

            Veil(true);
            await RebuildView();
            // 遮罩由 OnInit -> LoadZones 结束时撤（那时才真的没有官网页面了）
        }

        private static Panel _veil;

        /// <summary>盖一层深色，避免切换账号时闪出白屏或官网页面</summary>
        private static void Veil(bool on)
        {
            try
            {
                if (_veil == null)
                {
                    _veil = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(0x0D, 0x11, 0x17) };
                    _form.Controls.Add(_veil);
                }
                _veil.Visible = on;
                if (on) _veil.BringToFront();
            }
            catch { }
        }



        /// <summary>后台删除某个账号的浏览器数据目录（要等 WebView2 进程退出）</summary>
        private static void DeleteProfileDir(string pdir, string id)
        {
            for (int k = 0; k < 40 && Directory.Exists(pdir); k++)
            {
                try { Directory.Delete(pdir, true); }
                catch
                {
                    System.Threading.Thread.Sleep(200);
                    if (k == 20) KillWebViewFor(pdir);
                }
            }
            Log("REMOVE 数据目录 " + (Directory.Exists(pdir) ? "残留(下次启动清)" : "已删除") + " " + id);
        }

        /// <summary>结束正在使用某个 profile 目录的 WebView2 浏览器进程（否则目录删不掉）</summary>
        private static void KillWebViewFor(string profileDir)
        {
            try
            {
                string key = profileDir.ToLower();
                foreach (System.Diagnostics.Process pr in System.Diagnostics.Process.GetProcessesByName("msedgewebview2"))
                {
                    try
                    {
                        string cl = "";
                        using (var searcher = new System.Management.ManagementObjectSearcher(
                                   "SELECT CommandLine FROM Win32_Process WHERE ProcessId=" + pr.Id))
                        {
                            foreach (System.Management.ManagementObject mo in searcher.Get())
                                cl = System.Convert.ToString(mo["CommandLine"]);
                        }
                        if (!string.IsNullOrEmpty(cl) && cl.ToLower().Contains(key)) { pr.Kill(); Log("KILL webview " + pr.Id + " for " + profileDir); }
                    }
                    catch { }
                    finally { try { pr.Dispose(); } catch { } }
                }
            }
            catch { }
        }

        /// <summary>界面真正准备好了：露出视图、撤掉遮罩</summary>
        private static void RevealUI()
        {
            try
            {
                if (_view != null) _view.Visible = true;
                Veil(false);
            }
            catch { }
        }

        private static async Task RebuildView()
        {
            int gen = ++_gen;
            Account a = _acct;
            Veil(true);                       // 先盖上，别让人看到中间过程
            Log("REBUILD start " + a.Id + " gen=" + gen);

            // 拆旧控件。注意：如果是从 WebView2 自己的事件回调里进来，
            // 直接 Dispose 会把浏览器进程搞成"能画不能点"的僵尸状态，
            // 所以这里用 BeginInvoke 先跳出回调栈，再让消息循环跑一轮。
            WebView2 old = _view;
            _view = null;
            if (old != null)
            {
                try { _form.Controls.Remove(old); } catch { }
                try { old.CoreWebView2InitializationCompleted -= OnInit; } catch { }
                try { old.Dispose(); } catch { }
            }
            await Task.Delay(120);
            if (gen != _gen) return;

            CoreWebView2Environment env;
            if (!_envs.TryGetValue(a.Id, out env))
            {
                try
                {
                    env = await CoreWebView2Environment.CreateAsync(null, _store.ProfileDir(a.Id));
                    _envs[a.Id] = env;
                    Log("ENV new " + a.Id);
                }
                catch (Exception ex)
                {
                    Log("ENV 失败 " + ex.Message);
                    MessageBox.Show("创建账号环境失败：" + ex.Message);
                    return;
                }
            }
            else Log("ENV reuse " + a.Id);
            _env = env;
            if (gen != _gen) return;

            var v = new WebView2();
            v.Dock = DockStyle.Fill;
            v.Visible = false;                // 必须在加入前就隐藏，否则控件一建窗口就闪白
            try { v.DefaultBackgroundColor = Color.FromArgb(0x0D, 0x11, 0x17); } catch { }
            v.CoreWebView2InitializationCompleted += OnInit;
            _form.Controls.Add(v);
            _view = v;
            Veil(true);          // 新控件会排到最上层，遮罩要再抬一次
            try { await v.EnsureCoreWebView2Async(env); }
            catch (Exception ex) { Log("内核初始化失败 " + ex.Message); }
            Log("REBUILD done " + a.Id);
        }

        /// <summary>
        /// 删账号时 WebView2 内核还占着文件，目录常常删不干净；
        /// 下次启动时把不属于任何账号的 profiles/<id> 一并清掉。
        /// </summary>
        private static void CleanOrphanProfiles()
        {
            try
            {
                string root = Path.Combine(_dir, "profiles");
                if (!Directory.Exists(root)) return;
                foreach (string d in Directory.GetDirectories(root))
                {
                    string id = Path.GetFileName(d);
                    if (_store.Find(id) != null) continue;
                    try
                    {
                        Directory.Delete(d, true);
                        Log("CLEAN 删除残留数据目录 " + id);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static string SettingsPath()
        {
            return System.IO.Path.Combine(_dir, "settings.json");
        }

        /// <summary>读设置（没有就返回空对象，前端会用默认值补齐）</summary>
        private static string LoadSettings()
        {
            try
            {
                if (File.Exists(SettingsPath()))
                {
                    string t = File.ReadAllText(SettingsPath(), Encoding.UTF8);
                    if (!string.IsNullOrEmpty(t.Trim())) return t;
                }
            }
            catch { }
            return "{}";
        }

        private static void SaveSettings(string json)
        {
            try
            {
                File.WriteAllText(SettingsPath(), json, new UTF8Encoding(false));
                Log("SETTINGS 已保存 " + json.Length + " 字节");
            }
            catch (Exception ex) { Log("SETTINGS 保存失败 " + ex.Message); }
        }

        /// <summary>往页面底部的状态栏写一句话</summary>
        private static void Status(string html, bool keep)
        {
            try
            {
                if (_view == null || _view.CoreWebView2 == null) return;
                string js = "(function(){var e=document.getElementById('status');if(e)e.innerHTML="
                    + JsStr(html) + ";})();";
                _view.CoreWebView2.ExecuteScriptAsync(js);
            }
            catch { }
        }

        /// <summary>
        /// QQ 的 openid / access_token 是会话 cookie，浏览器进程一退就没了。
        /// 把会话 cookie 复制一份、加上远期过期时间，账号才能真正"记住"。
        /// </summary>
        private static async Task PersistCookies()
        {
            try
            {
                CoreWebView2CookieManager mgr = _view.CoreWebView2.CookieManager;
                List<CoreWebView2Cookie> all = await CollectCookies();
                int n = 0;
                foreach (CoreWebView2Cookie c in all)
                {
                    if (string.IsNullOrEmpty(c.Name) || string.IsNullOrEmpty(c.Value)) continue;
                    if (!c.IsSession) continue;
                    CoreWebView2Cookie copy = mgr.CreateCookie(c.Name, c.Value, c.Domain, c.Path);
                    copy.Expires = DateTime.Now.AddYears(5);
                    copy.IsHttpOnly = c.IsHttpOnly;
                    copy.IsSecure = c.IsSecure;
                    try { copy.SameSite = c.SameSite; } catch { }
                    mgr.AddOrUpdateCookie(copy);
                    n++;
                }
                Log("PERSIST " + n + " 条会话 cookie");
            }
            catch (Exception ex) { Log("PERSIST 失败 " + ex.Message); }
        }

        /// <summary>把当前账号的 uin / 昵称写回账号库</summary>
        private static void SyncMeta()
        {
            if (_acct == null) return;
            // 注意：这里绝对不能用 .Result 同步等 cookie，
            // 那是把 UI 线程堵死等自己的回调 —— 典型的"假死"。
            string uin = _uin;
            if (!string.IsNullOrEmpty(uin))
            {
                // 同一个 QQ 只留一条：用户重复点「+ 添加账号」再登同一个号时自动合并
                foreach (Account other in _store.List.ToArray())
                {
                    if (other.Id != _acct.Id && other.Uin == uin)
                    {
                        Log("去重：账号 " + other.Id + " 和 " + _acct.Id + " 是同一个 QQ，删掉前者");
                        _store.Remove(other.Id);
                    }
                }
                _acct.Uin = uin;
                if (_acct.Nick.StartsWith("账号 ")) _acct.Nick = "QQ " + uin;
            }
            _acct.Last = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            _store.Save();
        }

        private static string AccountsJson()
        {
            var sb = new StringBuilder();
            sb.Append('[');
            for (int i = 0; i < _store.List.Count; i++)
            {
                Account a = _store.List[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"id\":").Append(JsStr(a.Id))
                  .Append(",\"nick\":").Append(JsStr(a.Nick))
                  .Append(",\"uin\":").Append(JsStr(a.Uin))
                  .Append(",\"last\":").Append(JsStr(a.Last))
                  .Append(",\"cur\":").Append(a.Id == _store.Current ? "true" : "false")
                  .Append('}');
            }
            sb.Append(']');
            return sb.ToString();
        }

        private static async Task<bool> HasLogin()
        {
            try
            {
                List<CoreWebView2Cookie> ck = await _view.CoreWebView2.CookieManager.GetCookiesAsync(GameBase + "/");
                string openid = Find(ck, "openid");
                string token = Find(ck, "access_token");
                _uin = Find(ck, "ptui_loginuin");
                if (string.IsNullOrEmpty(_uin)) _uin = Find(ck, "fake_id");
                return !string.IsNullOrEmpty(openid) && !string.IsNullOrEmpty(token);
            }
            catch { return false; }
        }

        /// <summary>打开登录弹窗（非模态，避开模态循环里 WebView2 不渲染的问题）</summary>
        private static async Task DoLogin()
        {
            if (_busy) return;
            _busy = true;
            try
            {
                var dlg = new LoginDialog(_env);
                var tcs = new TaskCompletionSource<bool>();
                dlg.FormClosed += (s, e) =>
                {
                    _form.Enabled = true;
                    _form.Activate();
                    tcs.TrySetResult(dlg.LoggedIn);
                };
                _form.Enabled = false;
                dlg.Show(_form);

                bool ok = await tcs.Task;
                if (ok && await HasLogin())
                {
                    await PersistCookies();
                    SyncMeta();
                    await LoadZones();
                }
                else
                {
                    ShowUI(_zonesJson, _uin);
                }
            }
            finally { _busy = false; _form.Enabled = true; }
        }

        /// <summary>从官方选区页把区服表读出来，然后显示我们自己的界面</summary>
        private static async Task LoadZones()
        {
            try
            {
                _view.CoreWebView2.Navigate(SelectUrl);

                for (int i = 0; i < 40; i++)
                {
                    await Task.Delay(500);
                    if (i % 6 == 0) Log("ZONES 等待 JSON_server (" + (i / 2) + "s)");
                    string raw = await _view.CoreWebView2.ExecuteScriptAsync(
                        "(function(){try{return JSON.stringify(window.JSON_server||{});}catch(e){return '{}';}})()");
                    string json = Unquote(raw);
                    if (!string.IsNullOrEmpty(json) && json.Length > 50 && json != "{}")
                    {
                        _zonesJson = json;
                        try
                        {
                            File.WriteAllText(Path.Combine(_dir, "zones.json"), json, Encoding.UTF8);
                        }
                        catch { }
                        Log("ZONES 拿到 " + json.Length + " 字节");
                        break;
                    }
                }
                if (string.IsNullOrEmpty(_zonesJson)) Log("ZONES 读取失败（未登录或页面没给数据）");
                ShowUI(_zonesJson, _uin);
            }
            catch (Exception ex)
            {
                Log("ZONES 异常 " + ex.Message);
                MessageBox.Show("读取区服失败：" + ex.Message);
                ShowUI("", _uin);
            }
        }

        private static void ShowUI(string zonesJson, string uin)
        {
            try
            {
                string html = File.ReadAllText(Path.Combine(_dir, "ui.html"), Encoding.UTF8);

                // 主题变量注入：读 bin	heme.css 替换 ui.html 里的占位标记。
                // 文件不存在就注入空串：ui.html 里每个 var() 都带 fallback，外观不变。
                try
                {
                    string themePath = Path.Combine(_dir, "theme.css");
                    string theme = File.Exists(themePath)
                        ? File.ReadAllText(themePath, Encoding.UTF8) : "";
                    html = html.Replace("/*__THEME_VARS__*/", theme);

                    // 记录主题哈希：工具据此判定"已生效"（比进程启动时间可靠，多开也成立）
                    try
                    {
                        string md5 = "";
                        if (File.Exists(themePath))
                        {
                            using (FileStream fs = File.OpenRead(themePath))
                            using (var m = System.Security.Cryptography.MD5.Create())
                                md5 = BitConverter.ToString(m.ComputeHash(fs))
                                        .Replace("-", "").ToLowerInvariant();
                        }
                        string logDir = Path.GetFullPath(Path.Combine(_dir, @"..\归档\临时"));
                        if (Directory.Exists(logDir))
                        {
                            File.AppendAllText(Path.Combine(logDir, "theme-load.log"),
                                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "	"
                                + System.Diagnostics.Process.GetCurrentProcess().Id + "	" + md5 + Environment.NewLine,
                                Encoding.UTF8);
                        }
                    }
                    catch { }
                }
                catch { }

                html = html.Replace("window.__SETTINGS__ || {}",
                                    "window.__SETTINGS__ || " + LoadSettings());
                html = html.Replace("window.__DATADIR__ || \"bin\\\\\"",
                                    JsStr(_dir));
                if (string.IsNullOrEmpty(zonesJson)) zonesJson = "{}";
                string inject = "<script>window.__RAW__ = " + zonesJson
                    + "; window.__UIN__ = " + JsStr(uin)
                    + "; window.__ACCTS__ = " + AccountsJson()
                    + "; window.__CUR__ = " + JsStr(_acct == null ? "" : _acct.Id)
                    + ";</script>";
                html = html.Replace("<script>\nvar RAW", inject + "\n<script>\nvar RAW");
                // 页面真正渲染好再露出窗口，避免看到白屏/中间态
                CoreWebView2 cw = _view.CoreWebView2;
                EventHandler<CoreWebView2NavigationCompletedEventArgs> once = null;
                once = delegate
                {
                    cw.NavigationCompleted -= once;
                    // NavigateToString 是异步的：调用后立刻撤遮罩就会看到一帧白页。
                    // 必须等这次导航完成（HTML 已上屏）才露出。
                    RevealUI();
                };
                cw.NavigationCompleted += once;
                cw.NavigateToString(html);

                // 兜底：万一回调没来，1.5 秒后也把遮罩撤掉
                var veilTimer = new Timer { Interval = 8000 };
                veilTimer.Tick += delegate
                {
                    veilTimer.Stop(); veilTimer.Dispose();
                    try { if (_view != null) _view.Visible = true; Veil(false); } catch { }
                    // 兜底只管"别把窗口永久遮住"，正常路径由 SwitchTo 结束时撤
                };
                veilTimer.Start();
            }
            catch (Exception ex) { MessageBox.Show("界面渲染失败：" + ex.Message); }
        }

        private static void OnMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            string msg;
            try { msg = e.TryGetWebMessageAsString(); } catch { return; }
            if (string.IsNullOrEmpty(msg)) return;

            // 绝对不能在 WebView2 的回调栈里做重建控件这类操作，
            // 先抛回 WinForms 自己的消息循环再处理。
            string copy = msg;
            try { _form.BeginInvoke((MethodInvoker)delegate { HandleMessage(copy); }); }
            catch { }
        }

        private static async void HandleMessage(string msg)
        {
            string action = Field(msg, "action");

            Log("MSG " + action + " " + (msg.Length > 120 ? msg.Substring(0, 120) : msg));

            if (action == "select")
            {
                await SwitchTo(Field(msg, "id"));
                return;
            }

            if (action == "wmin") { _form.WindowState = FormWindowState.Minimized; return; }
            if (action == "wmax") { ((ShellForm)_form).ToggleMax(); return; }
            if (action == "wclose") { _form.Close(); return; }
            if (action == "drag") { ((ShellForm)_form).BeginDrag(); return; }

            if (action == "add")
            {
                Account a = _store.Add();
                _store.Save();
                await SwitchTo(a.Id);
                await DoLogin();
                return;
            }

            if (action == "settings")
            {
                string b64 = Field(msg, "b64");
                string json = "";
                try
                {
                    if (!string.IsNullOrEmpty(b64))
                        json = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                }
                catch (Exception ex) { Log("SETTINGS 解码失败 " + ex.Message); }
                if (!string.IsNullOrEmpty(json)) SaveSettings(json);
                return;
            }

            if (action == "opendata")
            {
                try { System.Diagnostics.Process.Start("explorer.exe", "\"" + _dir + "\""); }
                catch { }
                return;
            }

            if (action == "clearcache")
            {
                try
                {
                    CoreWebView2 cm = _view != null ? _view.CoreWebView2 : null;
                    if (cm != null) cm.Profile.ClearBrowsingDataAsync();
                    Log("CACHE 已请求清理");
                }
                catch (Exception ex) { Log("CACHE 失败 " + ex.Message); }
                return;
            }

            if (action == "reorder")
            {
                string[] ids = Field(msg, "ids").Split(',');
                _store.Reorder(ids);
                Log("REORDER " + Field(msg, "ids"));
                ShowUI(_zonesJson, _uin);
                return;
            }

            if (action == "remove")
            {
                string id = Field(msg, "id");
                bool wasCur = (_acct != null && _acct.Id == id);

                // 先把环境缓存丢掉，profile 目录才可能删得干净
                CoreWebView2Environment dead;
                if (_envs.TryGetValue(id, out dead))
                {
                    _envs.Remove(id);
                    IDisposable d = dead as IDisposable;
                    if (d != null) { try { d.Dispose(); } catch { } }
                }
                _store.Remove(id);
                Log("REMOVE 账号 " + id + " 当前=" + _store.Current + " wasCur=" + wasCur);

                // 删标签 = 连登录态一起清掉：把该账号的浏览器数据目录也扔到后台删，
                // 免得 WebView2 进程还没退出、文件锁没放开时把界面卡住几秒。
                try
                {
                    string pdir = Path.Combine(Path.Combine(_dir, "profiles"), id);
                    System.Threading.Thread th = new System.Threading.Thread(
                        new System.Threading.ThreadStart(delegate { DeleteProfileDir(pdir, id); }));
                    th.IsBackground = true;
                    th.Start();
                }
                catch { }

                if (wasCur) await SwitchTo(_store.Current);
                else ShowUI(_zonesJson, _uin);      // 只重画右上角胶囊
                return;
            }

            if (action == "login" || action == "switch")
            {
                // 已经登录过（cookie 还在）就别再弹窗了，直接刷新区服
                if (await HasLogin()) { SyncMeta(); await LoadZones(); return; }
                await DoLogin();
                return;
            }

            if (action == "play")
            {
                List<string[]> zones = ParseZones(Field(msg, "zones"));
                if (zones.Count == 0) return;
                if (!await HasLogin()) { await DoLogin(); return; }

                Status("正在打开 <b>" + zones[0][1] + "</b>", true);
                await Play(zones);
                Status("已打开 <b>" + zones[0][1] + "</b>", false);
                return;
            }

            if (action == "logout")
            {
                string lid = Field(msg, "id");
                if (!string.IsNullOrEmpty(lid) && _acct != null && lid != _acct.Id)
                {
                    // 退出"别的"账号：不用先切过去，直接清它在磁盘上的登录态
                    Account other = _store.Find(lid);
                    if (other != null)
                    {
                        other.Uin = "";
                        other.Nick = "账号 " + other.Id.Substring(1);
                        _store.Save();
                        try { System.IO.Directory.Delete(_store.ProfileDir(lid), true); }
                        catch { }
                        Log("LOGOUT 其他账号 " + lid);
                        ShowUI(_zonesJson, _uin);
                    }
                    return;
                }
                await Logout();
            }
        }

        /// <summary>退出账号：Chromium 和 WinINET 两边的会话都清掉</summary>
        private static async Task Logout()
        {
            try
            {
                _view.CoreWebView2.CookieManager.DeleteAllCookies();
            }
            catch { }

            try
            {
                // 让系统 cookie 立即过期
                const string EXP = "; path=/; expires=Thu, 01 Jan 1970 00:00:01 GMT";
                foreach (string n in new[] { "uin", "fake_id", "skey", "p_skey", "openid", "access_token",
                                             "appid", "acctype", "ptui_loginuin", "sServerID", "sServerName",
                                             "lastLoginServerList", "tmpLastLoginInfo", "IED_LOG_INFO2_QC" })
                {
                    InternetSetCookie(GameBase + "/", null, n + "=" + EXP);
                }
            }
            catch { }

            _uin = "";
            _zonesJson = "";
            Log("LOGOUT 已清空会话");
            ShowUI("", "");
            await Task.Delay(200);
        }

        /// <summary>批量进服：一个账号可以一次开很多个区，cookie 是同一份，互不冲突</summary>
        private static async Task Play(List<string[]> zones)
        {
            try
            {
                List<CoreWebView2Cookie> all = await CollectCookies();
                string openid = Find(all, "openid");
                string token = Find(all, "access_token");
                string appid = Find(all, "appid");
                if (string.IsNullOrEmpty(appid)) appid = "102045649";
                if (string.IsNullOrEmpty(openid) || string.IsNullOrEmpty(token))
                {
                    MessageBox.Show("登录态已失效，请重新登录", "提示");
                    await DoLogin();
                    return;
                }

                string uin = null;
                foreach (string[] z in zones)
                {
                    string u = await Register(all, openid, token, appid, z[0]);
                    if (!string.IsNullOrEmpty(u)) uin = u;
                }
                if (string.IsNullOrEmpty(uin)) uin = Find(all, "ptui_loginuin");
                if (string.IsNullOrEmpty(uin) && _acct != null) uin = _acct.Uin;
                if (!string.IsNullOrEmpty(uin)) _uin = uin;

                // 存一份快照，给游戏窗口分标签用
                _lastCookies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (CoreWebView2Cookie c in all)
                {
                    if (!string.IsNullOrEmpty(c.Name) && !string.IsNullOrEmpty(c.Value))
                        _lastCookies[c.Name] = c.Value;
                }

                Bridge(all, _uin);
                LaunchMany(zones);
            }
            catch (Exception ex)
            {
                MessageBox.Show("进入游戏失败：" + ex.Message, "错误");
            }
        }

        private static List<string[]> ParseZones(string s)
        {
            var list = new List<string[]>();
            if (string.IsNullOrEmpty(s)) return list;
            string[] parts = s.Split(';');
            foreach (string part in parts)
            {
                if (part.Length == 0) continue;
                string[] kv = part.Split('|');
                if (kv.Length < 1 || kv[0].Length == 0) continue;
                list.Add(new string[] { kv[0], kv.Length > 1 ? kv[1] : kv[0] });
            }
            return list;
        }

        private static async Task<List<CoreWebView2Cookie>> CollectCookies()
        {
            var list = new List<CoreWebView2Cookie>();
            foreach (string u in new[] { GameBase + "/", "https://huoying.qq.com/", "https://graph.qq.com/", "https://qq.com/" })
            {
                try
                {
                    List<CoreWebView2Cookie> part = await _view.CoreWebView2.CookieManager.GetCookiesAsync(u);
                    foreach (CoreWebView2Cookie c in part)
                        if (!list.Exists(x => x.Name == c.Name)) list.Add(c);
                }
                catch { }
            }
            return list;
        }

        private static async Task<string> Register(List<CoreWebView2Cookie> ck,
            string openid, string token, string appid, string zone)
        {
            if (string.IsNullOrEmpty(openid) || string.IsNullOrEmpty(token)) return null;

            string url = LoginCgi + "?openid=" + openid + "&access_token=" + token
                + "&appid=" + appid + "&env=" + zone;
            string cookieHeader = BuildCookieHeader(ck);
            const string UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36";

            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;

                HttpWebRequest get = (HttpWebRequest)WebRequest.Create(url);
                get.Headers.Add("Cookie", cookieHeader);
                get.Referer = SelectUrl;
                get.UserAgent = UA;
                string csrf;
                using (HttpWebResponse r = (HttpWebResponse)get.GetResponse())
                    csrf = r.Headers["X-Csrf-Token"];
                if (string.IsNullOrEmpty(csrf)) return null;

                HttpWebRequest post = (HttpWebRequest)WebRequest.Create(url);
                post.Method = "POST";
                post.ContentType = "application/x-www-form-urlencoded";
                post.ContentLength = 0;
                post.Headers.Add("Cookie", cookieHeader);
                post.Headers.Add("X-Csrf-Token", csrf);
                post.Referer = SelectUrl;
                post.Headers.Add("Origin", "https://huoying.qq.com");
                post.UserAgent = UA;

                using (HttpWebResponse r2 = (HttpWebResponse)post.GetResponse())
                using (var sr = new StreamReader(r2.GetResponseStream(), Encoding.UTF8))
                {
                    string body = sr.ReadToEnd();
                    Log("REGISTER " + body);
                    Match m = Regex.Match(body, "\"uin\"\\s*:\\s*(\\d+)");
                    if (m.Success && m.Groups[1].Value != "0") return m.Groups[1].Value;
                }
            }
            catch (Exception ex) { Log("REGISTER 失败 " + ex.Message); }
            return null;
        }

        /// <summary>把 Chromium 的会话写进系统 WinINET（IE 用的那份）</summary>
        private static void Bridge(List<CoreWebView2Cookie> ck, string uin)
        {
            // 必须写成持久 cookie：不带 expires 的是会话 cookie，
            // 一旦没有 IE 进程持有 WinINET 会话就会被自动清掉，uin 会凭空消失。
            const string EXP = "; path=/; expires=Thu, 31 Dec 2099 23:59:59 GMT";

            int n = 0;
            foreach (CoreWebView2Cookie c in ck)
            {
                if (string.IsNullOrEmpty(c.Name)) continue;
                if (string.IsNullOrEmpty(c.Value)) continue;
                if (InternetSetCookie(GameBase + "/", null, c.Name + "=" + c.Value + EXP)) n++;
            }

            // 游戏服真正认的三个值
            if (!string.IsNullOrEmpty(uin))
            {
                InternetSetCookie(GameBase + "/", null, "uin=" + uin + EXP);
                InternetSetCookie(GameBase + "/", null, "fake_id=" + uin + EXP);
            }
            InternetSetCookie(GameBase + "/", null, "skey=@cWv1f4n5gvvss" + EXP);
            InternetSetCookie(GameBase + "/", null, "p_skey=@cWv1f4n5gvvss" + EXP);

            Log("BRIDGE " + n + " 条  uin=" + uin);
        }

        /// <summary>找到正在运行的游戏窗口（标题会变，所以按进程名找）</summary>
        private static IntPtr FindGameHostWindow()
        {
            IntPtr found = IntPtr.Zero;
            try
            {
                EnumWindows(delegate(IntPtr h, IntPtr l)
                {
                    if (!IsWindowVisible(h)) return true;
                    uint pid;
                    GetWindowThreadProcessId(h, out pid);
                    try
                    {
                        if (System.Diagnostics.Process.GetProcessById((int)pid).ProcessName == "GameHost")
                        {
                            found = h;
                            return false;
                        }
                    }
                    catch { }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return found;
        }

        /// <summary>
        /// 开一个新标签。
        /// 以前是把 JSON 直接塞进新进程、由它 SendMessage 给已有窗口——
        /// 只要游戏窗口正忙着加载 Flash，这个消息会阻塞住，点区服就像没反应。
        /// 现在改成：写一个队列文件 + PostMessage 通知（不阻塞），窗口空了自然会处理。
        /// </summary>
        private static void LaunchMany(List<string[]> zones)
        {
            string queueDir = Path.Combine(_dir, "queue");
            try { Directory.CreateDirectory(queueDir); } catch { }

            foreach (string[] z in zones)
            {
                string payload = BuildPayload(z[0], z[1]);
                string qf = Path.Combine(queueDir,
                    DateTime.Now.Ticks.ToString("D19") + "-" + Guid.NewGuid().ToString("N") + ".json");
                try { File.WriteAllText(qf, payload, new UTF8Encoding(false)); }
                catch (Exception ex) { Log("QUEUE 写入失败 " + ex.Message); }
            }
            Log("QUEUE " + zones.Count + " 个区服 uin=" + _uin);

            IntPtr h = FindGameHostWindow();
            if (h != IntPtr.Zero)
            {
                PostMessage(h, 0x8007, IntPtr.Zero, IntPtr.Zero);
                Log("POST 新标签 -> 窗口 " + h);
            }
            else
            {
                Log("POST 无窗口，启动 GameHost");
                try
                {
                    var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(_dir, "GameHost.exe"));
                    psi.UseShellExecute = false;
                    psi.WorkingDirectory = _dir;
                    System.Diagnostics.Process.Start(psi);
                }
                catch (Exception ex) { Log("启动失败 " + ex.Message); }
            }
        }

        private static string BuildPayload(string zone, string name)
        {
            var sb = new StringBuilder();
            sb.Append("{\"zone\":\"").Append(Esc(zone)).Append("\",");
            sb.Append("\"name\":\"").Append(Esc(name ?? zone)).Append("\",");
            sb.Append("\"uin\":\"").Append(Esc(_uin)).Append("\",");
            sb.Append("\"cookies\":{");

            bool first = true;
            foreach (string key in new[] { "openid", "access_token", "appid", "acctype",
                                          "ptui_loginuin", "ied_qq", "IED_LOG_INFO2",
                                          "IED_LOG_INFO2_QC", "sServerID", "sServerName",
                                          "lastLoginServerList", "tmpLastLoginInfo" })
            {
                if (_lastCookies == null || !_lastCookies.ContainsKey(key)) continue;
                string v = _lastCookies[key];
                if (string.IsNullOrEmpty(v)) continue;
                if (!first) sb.Append(',');
                first = false;
                sb.Append('"').Append(Esc(key)).Append("\":\"").Append(Esc(v)).Append('"');
            }
            sb.Append("}}");
            return sb.ToString();
        }

        private static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static string BuildCookieHeader(List<CoreWebView2Cookie> ck)
        {
            var sb = new StringBuilder();
            foreach (CoreWebView2Cookie c in ck)
            {
                if (string.IsNullOrEmpty(c.Name)) continue;
                if (sb.Length > 0) sb.Append("; ");
                sb.Append(c.Name).Append("=").Append(c.Value);
            }
            return sb.ToString();
        }

        private static string Find(List<CoreWebView2Cookie> ck, string name)
        {
            foreach (CoreWebView2Cookie c in ck)
                if (string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrEmpty(c.Value)) return c.Value;
            return null;
        }

        private static void Log(string s)
        {
            try
            {
                File.AppendAllText(Path.Combine(_dir, "login.log"),
                    DateTime.Now.ToString("HH:mm:ss") + " " + s + "\n", Encoding.UTF8);
            }
            catch { }
        }

        private static string JsStr(string s)
        {
            if (string.IsNullOrEmpty(s)) return "\"\"";
            return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        private static string Unquote(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length < 2 || s[0] != '"') return s;
            var sb = new StringBuilder();
            for (int i = 1; i < s.Length - 1; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length - 1)
                {
                    char n = s[++i];
                    if (n == 'n') sb.Append('\n');
                    else if (n == 'r') sb.Append('\r');
                    else if (n == 't') sb.Append('\t');
                    else if (n == 'u' && i + 4 < s.Length)
                    {
                        try { sb.Append((char)Convert.ToInt32(s.Substring(i + 1, 4), 16)); i += 4; }
                        catch { }
                    }
                    else sb.Append(n);
                }
                else sb.Append(s[i]);
            }
            return sb.ToString();
        }

        private static string Field(string json, string key)
        {
            string pat = "\"" + key + "\"";
            int i = json.IndexOf(pat);
            if (i < 0) return "";
            i = json.IndexOf(':', i + pat.Length);
            if (i < 0) return "";
            int st = json.IndexOf('"', i + 1);
            if (st < 0) return "";
            int en = json.IndexOf('"', st + 1);
            if (en < 0) return "";
            return json.Substring(st + 1, en - st - 1);
        }
    }
}
