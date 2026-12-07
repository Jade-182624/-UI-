using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

/// <summary>
/// 离线 SWF 验证器：用系统 Flash ActiveX 直接加载 SWF，判定两件事
///   1) PercentLoaded == 100 —— SWF 被 Flash 接受
///   2) 我们的 AS3 是否真的执行（通过 SharedObject 落盘判断）
/// 不联网、不启动游戏。
/// </summary>
internal class AxFlash : AxHost
{
    public AxFlash() : base("D27CDB6E-AE6D-11cf-96B8-444553540000") { }
    public object Ocx { get { return GetOcx(); } }
}

internal static class Program
{
    private static string SolRoot()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Macromedia\Flash Player\#SharedObjects");
    }

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.WriteLine("用法: FlashVerify.exe <swf路径> [等待毫秒]");
            return 2;
        }
        string swf;
        bool isUrl = args[0].StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                  || args[0].StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        int waitMs = args.Length > 1 ? int.Parse(args[1]) : 8000;
        if (isUrl)
        {
            swf = args[0];
            Console.WriteLine("加载(URL): " + swf);
        }
        else
        {
            swf = Path.GetFullPath(args[0]);
            if (!File.Exists(swf)) { Console.WriteLine("文件不存在: " + swf); return 2; }
            Console.WriteLine("加载: " + swf + "  (" + new FileInfo(swf).Length + " 字节)");
        }

        DateTime before = DateTime.Now;

        Application.EnableVisualStyles();
        Form f = new Form();
        f.Text = "Flash Verify";
        f.StartPosition = FormStartPosition.CenterScreen;
        f.Width = 900;
        f.Height = 620;

        AxFlash ax = new AxFlash();
        ax.Dock = DockStyle.Fill;
        f.Controls.Add(ax);
        f.Show();
        Application.DoEvents();

        object ocx = ax.Ocx;
        Type t = ocx.GetType();
        int rc = 0;
        try
        {
            t.InvokeMember("Movie", BindingFlags.SetProperty, null, ocx, new object[] { swf });
        }
        catch (Exception e)
        {
            Console.WriteLine("设置 Movie 失败: " + e.Message);
            rc = 3;
        }

        DateTime end = DateTime.Now.AddMilliseconds(waitMs);
        while (DateTime.Now < end)
        {
            Application.DoEvents();
            System.Threading.Thread.Sleep(50);
        }

        try
        {
            object rs = t.InvokeMember("ReadyState", BindingFlags.GetProperty, null, ocx, null);
            int ready = Convert.ToInt32(rs);
            string[] names = new string[] { "uninitialized", "loading", "loaded", "interactive", "complete" };
            string rn = (ready >= 0 && ready < names.Length) ? names[ready] : "?";
            Console.WriteLine("ReadyState   = " + ready + " (" + rn + ")");
            try
            {
                object total = t.InvokeMember("TotalFrames", BindingFlags.GetProperty, null, ocx, null);
                Console.WriteLine("TotalFrames  = " + total);
            }
            catch (Exception te) { Console.WriteLine("TotalFrames  不可用: " + (te.InnerException ?? te).Message); }
            try
            {
                object cur = t.InvokeMember("FrameNum", BindingFlags.GetProperty, null, ocx, null);
                Console.WriteLine("FrameNum     = " + cur);
            }
            catch { }
            try
            {
                object fv = t.InvokeMember("FlashVersion", BindingFlags.InvokeMethod, null, ocx, new object[] { });
                int v = Convert.ToInt32(fv);
                Console.WriteLine("FlashVersion = " + v + " (" + (v >> 24) + "." + ((v >> 16) & 0xFF) + ")");
            }
            catch { }
            if (ready < 3) rc = 1;
        }
        catch (Exception e)
        {
            Console.WriteLine("读取 ReadyState 失败: " + e.Message);
            if (e.InnerException != null) Console.WriteLine("  内层: " + e.InnerException.GetType().Name + ": " + e.InnerException.Message);
            rc = 4;
        }

        f.Hide();
        Application.DoEvents();
        System.Threading.Thread.Sleep(400);

        // 检查我们的 AS3 是否执行：找 easyProbe.sol
        string root = SolRoot();
        Console.WriteLine("SOL 根目录: " + root);
        bool found = false;
        if (Directory.Exists(root))
        {
            foreach (string p in Directory.GetFiles(root, "easyProbe.sol", SearchOption.AllDirectories))
            {
                FileInfo fi = new FileInfo(p);
                if (fi.LastWriteTime >= before.AddSeconds(-2))
                {
                    Console.WriteLine("命中 SOL: " + p + "  (" + fi.Length + " 字节, " + fi.LastWriteTime.ToString("HH:mm:ss") + ")");
                    found = true;
                }
            }
        }
        Console.WriteLine(found ? "AS3 执行: 是（SOL 已写出）" : "AS3 执行: 未检测到（SOL 未写出）");
        if (!found) rc = found ? rc : 5;

        return rc;
    }
}
