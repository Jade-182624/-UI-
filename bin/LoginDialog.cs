using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ALauncher
{
    /// <summary>
    /// 登录弹窗：只负责让用户完成 QQ 登录。
    /// 用 Chromium 打开官网，登录成功后 cookie 落进同一容器，主窗口立刻能用。
    /// </summary>
    internal sealed class LoginDialog : Form
    {
        private readonly WebView2 _wv;
        private readonly CoreWebView2Environment _env;
        private readonly Label _tip;
        private readonly Timer _poll;
        private bool _done;
        private int _ticks;

        private const string GameBase = "https://game.huoying.qq.com";

        public bool LoggedIn { get; private set; }

        private static void L(string s)
        {
            try
            {
                File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "login.log"),
                    DateTime.Now.ToString("HH:mm:ss") + " [DLG] " + s + "\r\n", Encoding.UTF8);
            }
            catch { }
        }

        public LoginDialog(CoreWebView2Environment env)
        {
            _env = env;
            Text = "登录 QQ";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(980, 800);
            MinimumSize = new Size(760, 560);
            BackColor = Color.FromArgb(0x0D, 0x11, 0x17);
            Font = new Font("Microsoft YaHei UI", 9f);
            ShowInTaskbar = false;

            _tip = new Label
            {
                Dock = DockStyle.Top,
                Height = 34,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(14, 0, 0, 0),
                ForeColor = Color.FromArgb(0xB8, 0xC4, 0xD0),
                BackColor = Color.FromArgb(0x15, 0x1B, 0x23),
                Text = "  正在加载登录页…"
            };
            Controls.Add(_tip);

            _wv = new WebView2 { Dock = DockStyle.Fill };
            Controls.Add(_wv);
            _wv.BringToFront();

            _poll = new Timer { Interval = 900 };
            _poll.Tick += async (s, e) =>
            {
                if (_done) return;
                _ticks++;
                try
                {
                    if (_wv.CoreWebView2 == null) return;
                    List<CoreWebView2Cookie> ck = await _wv.CoreWebView2.CookieManager
                        .GetCookiesAsync(GameBase + "/");
                    string openid = null, token = null;
                    foreach (CoreWebView2Cookie c in ck)
                    {
                        if (string.Equals(c.Name, "openid", StringComparison.OrdinalIgnoreCase)) openid = c.Value;
                        if (string.Equals(c.Name, "access_token", StringComparison.OrdinalIgnoreCase)) token = c.Value;
                    }
                    if (!string.IsNullOrEmpty(openid) && !string.IsNullOrEmpty(token))
                    {
                        L("登录成功 openid=" + openid);
                        _done = true;
                        LoggedIn = true;
                        _poll.Stop();
                        Close();
                    }
                    else if (_ticks % 8 == 0)
                    {
                        L("等待登录… cookie数=" + ck.Count);
                    }
                }
                catch (Exception ex) { L("轮询异常 " + ex.Message); }
            };

            _wv.CoreWebView2InitializationCompleted += (s, e) =>
            {
                L("初始化完成 success=" + e.IsSuccess
                    + (e.IsSuccess ? "" : " err=" + (e.InitializationException == null ? "?" : e.InitializationException.Message)));
                if (!e.IsSuccess) { MessageBox.Show("登录窗内核初始化失败"); Close(); return; }
                try
                {
                    _wv.CoreWebView2.Settings.AreDevToolsEnabled = false;
                    _wv.CoreWebView2.Settings.IsStatusBarEnabled = false;

                    // 官网的「进入游戏」是 window.open，会弹出第二个窗口。
                    // 拦截下来在本窗口导航，只保留一个登录窗。
                    _wv.CoreWebView2.NewWindowRequested += (s3, e3) =>
                    {
                        e3.Handled = true;
                        L("拦截新窗口 -> " + e3.Uri);
                        try { _wv.CoreWebView2.Navigate(e3.Uri); } catch { }
                    };

                    _wv.CoreWebView2.NavigationCompleted += (s2, e2) =>
                    {
                        L("导航完成 " + _wv.CoreWebView2.Source + " ok=" + e2.IsSuccess);
                        // 首页需要点一下「进入游戏」才会弹登录框，自动帮用户点
                        AutoEnter();
                    };
                    L("开始导航");
                    _wv.CoreWebView2.Navigate("https://huoying.qq.com/");
                    _tip.Text = "  请扫码或密码登录 QQ，登录成功后会自动关闭";
                    _poll.Start();
                }
                catch (Exception ex) { L("初始化后异常 " + ex.Message); }
            };

            Shown += (s, e) =>
            {
                L("弹窗显示，开始初始化内核");
                try { _wv.EnsureCoreWebView2Async(_env); }
                catch (Exception ex) { L("Ensure 异常 " + ex.Message); }
            };
            FormClosed += (s, e) => { try { _poll.Stop(); } catch { } L("弹窗关闭 LoggedIn=" + LoggedIn); };
        }

        /// <summary>页面上找「进入游戏」并点击，弹出 QQ 登录框</summary>
        private async void AutoEnter()
        {
            try
            {
                await System.Threading.Tasks.Task.Delay(1500);
                if (_done) return;
                string r = await _wv.CoreWebView2.ExecuteScriptAsync(
                    "(function(){try{" +
                    "var els=document.querySelectorAll('a,div,span,button,img');" +
                    "for(var i=0;i<els.length;i++){" +
                    "var t=(els[i].innerText||els[i].textContent||'').replace(/\\s+/g,'');" +
                    "var alt=els[i].getAttribute('alt')||'';" +
                    "if(t==='进入游戏'||alt==='进入游戏'){els[i].click();return 'clicked';}" +
                    "}return 'notfound';" +
                    "}catch(e){return 'err:'+e.message;}})()");
                L("自动进入游戏: " + r);
            }
            catch (Exception ex) { L("自动点击异常 " + ex.Message); }
        }
    }
}
