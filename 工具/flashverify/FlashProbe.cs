using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

internal class AxFlash2 : AxHost
{
    public AxFlash2() : base("D27CDB6E-AE6D-11cf-96B8-444553540000") { }
    public object Ocx { get { return GetOcx(); } }
}

internal static class Probe
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Form f = new Form();
        f.Width = 900; f.Height = 620;
        AxFlash2 ax = new AxFlash2();
        ax.Dock = DockStyle.Fill;
        f.Controls.Add(ax);
        f.Show();
        Application.DoEvents();

        object ocx = ax.Ocx;
        Type t = ocx.GetType();
        Console.WriteLine("OCX 类型: " + t.FullName);
        Console.WriteLine("程序集: " + t.Assembly.FullName);

        string[] props = new string[] {
            "Movie", "ReadyState", "TotalFrames", "PercentLoaded", "IsPlaying",
            "FrameNum", "Playing", "Quality", "ScaleMode", "AlignMode",
            "BackgroundColor", "Loop", "FlashVars", "AllowScriptAccess",
            "BGColor", "Salign", "Base", "Menu", "Scale", "DeviceFont",
            "WMode", "SAlign", "OriginalWidth", "OriginalHeight"
        };
        foreach (string p in props)
        {
            try
            {
                object v = t.InvokeMember(p, BindingFlags.GetProperty, null, ocx, null);
                Console.WriteLine("  [OK]   " + p + " = " + (v == null ? "<null>" : v.ToString()));
            }
            catch (Exception e)
            {
                Exception inner = e.InnerException ?? e;
                Console.WriteLine("  [FAIL] " + p + "  " + inner.GetType().Name + " 0x" + inner.HResult.ToString("X8") + " " + inner.Message);
            }
        }

        string[] methods = new string[] { "LoadMovie", "Play", "Stop", "GotoFrame", "FlashVersion", "IsPlaying" };
        foreach (string m in methods)
        {
            try
            {
                object v = t.InvokeMember(m, BindingFlags.InvokeMethod, null, ocx, new object[] { });
                Console.WriteLine("  [M-OK] " + m + " = " + (v == null ? "<null>" : v.ToString()));
            }
            catch (Exception e)
            {
                Exception inner = e.InnerException ?? e;
                Console.WriteLine("  [M-FAIL] " + m + "  " + inner.GetType().Name + " 0x" + inner.HResult.ToString("X8"));
            }
        }

        f.Hide();
        Application.DoEvents();
    }
}
