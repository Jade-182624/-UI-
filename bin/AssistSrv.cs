using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace GameProcNs
{
    /// <summary>
    /// 辅助模块的本地投递服务（自研，无外部依赖）。
    /// 用裸 TcpListener 实现最小 HTTP/1.1，避免 HttpListener 需要 URL ACL / 管理员权限。
    /// 只监听 127.0.0.1，只提供 crossdomain.xml 与 modules 目录下的 .swf。
    /// 端口从 8787 起自动挑一个空闲的；引导器按同一端口段逐个尝试。
    /// </summary>
    internal static class AssistSrv
    {
        public const int PortFrom = 8787;
        public const int PortCount = 12;

        private const string CrossPolicy =
            "<?xml version=\"1.0\"?>\r\n<cross-domain-policy>" +
            "<site-control permitted-cross-domain-policies=\"all\"/>" +
            "<allow-access-from domain=\"*\" to-ports=\"*\" secure=\"false\"/>" +
            "</cross-domain-policy>";

        private static System.Net.Sockets.TcpListener _listener;
        private static System.Threading.Thread _thread;
        private static string _dir;
        private static volatile bool _run;
        private static int _port;
        private static int _served;

        public static int Port { get { return _port; } }

        public static bool Start(string assistDir)
        {
            try
            {
                if (Environment.GetEnvironmentVariable("EASY_ASSIST_SRV") == "0")
                {
                    Program.Log("SRV 未启动：EASY_ASSIST_SRV=0");
                    return false;
                }
                _dir = System.IO.Path.Combine(assistDir, "modules");
                if (!System.IO.Directory.Exists(_dir))
                {
                    Program.Log("SRV 未启动：缺少 modules 目录");
                    return false;
                }
                for (int i = 0; i < PortCount; i++)
                {
                    int p = PortFrom + i;
                    try
                    {
                        var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, p);
                        l.Start();
                        _listener = l;
                        _port = p;
                        break;
                    }
                    catch { }
                }
                if (_listener == null)
                {
                    Program.Log("SRV 未启动：8787-" + (PortFrom + PortCount - 1) + " 全部被占用");
                    return false;
                }
                _run = true;
                _thread = new System.Threading.Thread(Loop);
                _thread.IsBackground = true;
                _thread.Name = "assist-srv";
                _thread.Start();
                Program.Log("SRV 已启动 http://127.0.0.1:" + _port + "/  目录=" + _dir);
                return true;
            }
            catch (Exception ex)
            {
                Program.Log("SRV 启动失败 " + ex.Message);
                return false;
            }
        }

        public static void Stop()
        {
            _run = false;
            try { if (_listener != null) _listener.Stop(); }
            catch { }
            _listener = null;
        }

        /// <summary>单线程串行接受连接：模块只在启动时取一次，不需要并发</summary>
        private static void Loop()
        {
            while (_run)
            {
                System.Net.Sockets.TcpClient c = null;
                try { c = _listener.AcceptTcpClient(); }
                catch
                {
                    if (!_run) return;
                    continue;
                }
                try { Serve(c); }
                catch { }
                finally { try { c.Close(); } catch { } }
            }
        }

        private static void Serve(System.Net.Sockets.TcpClient c)
        {
            try { c.ReceiveTimeout = 5000; }
            catch { }
            System.IO.Stream s = c.GetStream();
            byte[] buf = new byte[4096];
            int n = s.Read(buf, 0, buf.Length);
            if (n <= 0) return;

            string req = Encoding.ASCII.GetString(buf, 0, n);
            int sp = req.IndexOf(' ');
            if (sp < 0) return;
            int sp2 = req.IndexOf(' ', sp + 1);
            if (sp2 < 0) return;
            string path = req.Substring(sp + 1, sp2 - sp - 1);
            int q = path.IndexOf('?');
            if (q >= 0) path = path.Substring(0, q);

            byte[] body = null;
            string type = "application/octet-stream";
            if (path == "/crossdomain.xml")
            {
                body = Encoding.ASCII.GetBytes(CrossPolicy);
                type = "text/x-cross-domain-policy";
            }
            else
            {
                string name = System.IO.Path.GetFileName(path);
                if (name.Length > 2 && name.IndexOf("..") < 0
                    && name.ToLowerInvariant().EndsWith(".swf"))
                {
                    string f = System.IO.Path.Combine(_dir, name);
                    if (System.IO.File.Exists(f))
                    {
                        body = System.IO.File.ReadAllBytes(f);
                        type = "application/x-shockwave-flash";
                    }
                }
            }

            if (body == null)
            {
                WriteHead(s, "404 Not Found", "text/plain", 0);
                Write(s, new byte[0]);
                return;
            }
            WriteHead(s, "200 OK", type, body.Length);
            Write(s, body);
            _served++;
            if (_served <= 20) Program.Log("SRV 投递 " + path + " " + body.Length + " 字节");
        }

        private static void WriteHead(System.IO.Stream s, string status, string type, int len)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(status).Append("\r\n");
            sb.Append("Content-Type: ").Append(type).Append("\r\n");
            sb.Append("Content-Length: ").Append(len).Append("\r\n");
            sb.Append("Cache-Control: no-store, no-cache, must-revalidate\r\n");
            sb.Append("Pragma: no-cache\r\n");
            sb.Append("Expires: 0\r\n");
            sb.Append("Access-Control-Allow-Origin: *\r\n");
            sb.Append("Connection: close\r\n\r\n");
            Write(s, Encoding.ASCII.GetBytes(sb.ToString()));
        }

        private static void Write(System.IO.Stream s, byte[] b)
        {
            s.Write(b, 0, b.Length);
            s.Flush();
        }
    }
}
