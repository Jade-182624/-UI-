using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace Diag
{
    /// <summary>
    /// 诊断 SWF 启动时从页面拿到的登录信息：
    /// web.getUin() / web.getCookie('skey') / web.getCookie('uin') 等。
    /// 这些是 SWF 连服务器前唯一依赖的东西。
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            var sb = new StringBuilder();

            var f = new Form
            {
                Text = "Diag",
                ClientSize = new Size(1300, 760),
                StartPosition = FormStartPosition.Manual,
                Location = new Point(0, 0),
                TopMost = true
            };
            var wb = new WebBrowser { Dock = DockStyle.Fill, ScriptErrorsSuppressed = true };
            f.Controls.Add(wb);

            var t = new Timer { Interval = 3000 };
            int n = 0;
            t.Tick += (s, e) =>
            {
                n++;
                if (n == 1)
                {
                    wb.Navigate("https://game.huoying.qq.com/main.html?zone_id=8633&sServerID=8633&iUseQQConnect=1&sFrom=website");
                    return;
                }
                if (n < 3) return;
                t.Stop();
                try
                {
                    sb.AppendLine("URL = " + wb.Url);
                    sb.AppendLine("=== document.cookie ===");
                    sb.AppendLine(Eval(wb, "(function(){return document.cookie;})()"));
                    sb.AppendLine("");
                    sb.AppendLine("=== web 对象函数 ===");
                    sb.AppendLine("web.getUin()        = " + Eval(wb, "(function(){try{return web.getUin();}catch(e){return 'ERR:'+e.message;}})()"));
                    sb.AppendLine("web.getCookie('skey')   = " + Eval(wb, "(function(){try{return web.getCookie('skey');}catch(e){return 'ERR:'+e.message;}})()"));
                    sb.AppendLine("web.getCookie('p_skey') = " + Eval(wb, "(function(){try{return web.getCookie('p_skey');}catch(e){return 'ERR:'+e.message;}})()"));
                    sb.AppendLine("web.getCookie('uin')    = " + Eval(wb, "(function(){try{return web.getCookie('uin');}catch(e){return 'ERR:'+e.message;}})()"));
                    sb.AppendLine("web.getCookie('openid') = " + Eval(wb, "(function(){try{return web.getCookie('openid');}catch(e){return 'ERR:'+e.message;}})()"));
                    sb.AppendLine("");
                    sb.AppendLine("=== 运行时状态 ===");
                    sb.AppendLine("web.zone_id = " + Eval(wb, "(function(){try{return String(web.zone_id);}catch(e){return 'ERR';}})()"));
                    sb.AppendLine("web.ip      = " + Eval(wb, "(function(){try{return String(web.ip);}catch(e){return 'ERR';}})()"));
                    sb.AppendLine("web.port    = " + Eval(wb, "(function(){try{return String(web.port);}catch(e){return 'ERR';}})()"));
                    sb.AppendLine("web.host    = " + Eval(wb, "(function(){try{return String(web.host);}catch(e){return 'ERR';}})()"));
                    sb.AppendLine("web.entryVersion = " + Eval(wb, "(function(){try{return String(web.entryVersion);}catch(e){return 'ERR';}})()"));
                    sb.AppendLine("web.source  = " + Eval(wb, "(function(){try{return String(web.source);}catch(e){return 'ERR';}})()"));
                    sb.AppendLine("");
                    sb.AppendLine("=== SWF 实例 ===");
                    sb.AppendLine(Eval(wb, "(function(){try{var e=document.getElementById('entry');return e?'有 entry 元素':'无 entry';}catch(x){return 'ERR';}})()"));
                    sb.AppendLine("");
                    sb.AppendLine("=== 页面是否报错 ===");
                    sb.AppendLine(Eval(wb, "(function(){try{return typeof JSON_server + ' / ' + (window.JSON_server?Object.keys(JSON_server).length:0);}catch(e){return 'ERR';}})()"));

                    File.WriteAllText(Path.Combine(dir, "diag.txt"), sb.ToString(), Encoding.UTF8);
                    f.Close();
                }
                catch (Exception ex)
                {
                    sb.AppendLine("!! " + ex.Message);
                    File.WriteAllText(Path.Combine(dir, "diag.txt"), sb.ToString(), Encoding.UTF8);
                    f.Close();
                }
            };

            f.Shown += (s, e) => t.Start();
            Application.Run(f);
        }

        private static string Eval(WebBrowser wb, string js)
        {
            try
            {
                object r = wb.Document.InvokeScript("eval", new object[] { js });
                return r == null ? "(null)" : Convert.ToString(r);
            }
            catch (Exception ex) { return "EX:" + ex.Message; }
        }
    }
}
