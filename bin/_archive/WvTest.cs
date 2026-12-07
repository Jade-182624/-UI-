using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace WvTest
{
    /// <summary>
    /// 验证：用 Chromium 走官方的 QcGameLogin 流程，
    /// 看 selfSaveLoginServerId 能否成功（不弹登录框、能跳到 main.html）。
    /// 如果成功，说明「Chromium 负责登录、IE 只负责跑 Flash」这条混合路线可行。
    /// </summary>
    internal static class Program
    {
        private static string Dir;
        private static WebView2 _view;
        private static Form _form;
        private static StringBuilder _log = new StringBuilder();
        private static int _stage;

        [STAThread]
        private static void Main()
        {
            Dir = AppDomain.CurrentDomain.BaseDirectory;
            Application.EnableVisualStyles();

            _form = new Form
            {
                Text = "WV-Test",
                ClientSize = new Size(1400, 880),
                StartPosition = FormStartPosition.CenterScreen,
                BackColor = Color.Black
            };
            _view = new WebView2 { Dock = DockStyle.Fill };
            _form.Controls.Add(_view);
            _view.CoreWebView2InitializationCompleted += OnInit;
            _form.Shown += (s, e) => _view.EnsureCoreWebView2Async();
            Application.Run(_form);
        }

        private static void L(string s) { _log.AppendLine("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + s); }

        private static void OnInit(object sender, CoreWebView2InitializationCompletedEventArgs e)
        {
            if (!e.IsSuccess) { L("初始化失败"); Save(); return; }
            CoreWebView2 c = _view.CoreWebView2;
            c.Settings.AreDevToolsEnabled = false;
            c.NavigationCompleted += OnNav;
            L("加载选区页");
            c.Navigate("https://huoying.qq.com/server/website/");
        }

        private static void OnNav(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            CoreWebView2 c = _view.CoreWebView2;
            string url = c.Source;
            L("导航完成: " + url);

            if (url.IndexOf("main.html", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                L("*** 已跳转到 main.html —— 登录登记成功 ***");
                var t2 = new Timer { Interval = 3000 };
                t2.Tick += (s, ev) => { t2.Stop(); Shot("wv_game.png"); Save(); _form.Close(); };
                t2.Start();
                return;
            }

            if (_stage == 0)
            {
                _stage = 1;
                // 等页面脚本把 JSON_server 铺好
                var t = new Timer { Interval = 1000 };
                int n = 0;
                t.Tick += (s, ev) =>
                {
                    n++;
                    if (n < 6) return;
                    t.Stop();
                    c.ExecuteScriptAsync(
                        "(function(){try{return (typeof QcGameLogin=='function' && window.JSON_server && JSON_server['8633']) ? 'ready':'no';}catch(e){return 'err:'+e.message;}})()")
                        .ContinueWith(task =>
                        {
                            string r = task.Result;
                            L("就绪检查: " + r);
                            if (r != null && r.Contains("ready"))
                            {
                                L("执行 QcGameLogin('8633')");
                                c.ExecuteScriptAsync("(function(){try{QcGameLogin('8633');return 'called';}catch(e){return 'err:'+e.message;}})()")
                                 .ContinueWith(t3 => L("调用结果: " + t3.Result));
                            }
                            else
                            {
                                L("页面未就绪，放弃");
                                Shot("wv_fail.png"); Save(); _form.Close();
                            }
                        });
                };
                t.Start();

                // 40 秒后无论结果如何都收尾
                var guard = new Timer { Interval = 40000 };
                guard.Tick += (s, ev) =>
                {
                    guard.Stop();
                    L("超时收尾，当前 URL: " + c.Source);
                    Shot("wv_timeout.png"); Save(); _form.Close();
                };
                guard.Start();
            }
        }

        private static void Shot(string name)
        {
            try
            {
                Rectangle r = _form.Bounds;
                using (var bmp = new Bitmap(r.Width, r.Height))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(r.Left, r.Top, 0, 0, r.Size);
                    bmp.Save(Path.Combine(Dir, name), System.Drawing.Imaging.ImageFormat.Png);
                }
                L("截图: " + name);
            }
            catch (Exception ex) { L("截图失败: " + ex.Message); }
        }

        private static void Save()
        {
            try { File.WriteAllText(Path.Combine(Dir, "wvtest.log"), _log.ToString(), Encoding.UTF8); } catch { }
        }
    }
}
