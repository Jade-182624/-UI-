using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace GameHost
{
    /// <summary>
    /// 布局持久化（layout persistence）：把窗口与侧栏的界面状态记下来，下次启动原样恢复。
    ///
    /// 两个文件分工：
    ///   bin\panel.txt  给人手改：侧栏的宽与高（注释齐全，改完保存即生效）
    ///   bin\shell.state 程序自己写：窗口位置尺寸 + 侧栏开合 + 上次宽度
    ///
    /// 为什么不把宽度只写一处：用户可能手改 txt，也可能拖边缘改；
    /// txt 为准、拖拽时回写 txt，两者始终一致。
    /// </summary>
    internal static class LayoutState
    {
        // 换行用字符码拼，避免源码里出现转义序列（历史教训：转义被吃坏过）
        private static readonly string NL = ((char)13).ToString() + ((char)10).ToString();
        private static readonly char[] WS = new char[] { (char)32, (char)9 };

        public const int PanelMinW = 160;
        public const int PanelMaxW = 420;
        public const int PanelMinH = 200;

        public static int PanelWidth = 232;
        /// <summary>侧栏高度：0 表示占满窗口高度</summary>
        public static int PanelHeight;
        /// <summary>药水卡片图标边长（像素）</summary>
        public static int IconSize = 30;
        /// <summary>卡片正面大号数字的字号（pt）</summary>
        public static int NumFont = 13;
        /// <summary>卡片背面「大/小 + 数量」的字号（pt）</summary>
        public static int DetailFont = 9;

        public const int NumFontMin = 8, NumFontMax = 30;
        public const int DetailFontMin = 7, DetailFontMax = 20;

        public const int IconMin = 16;
        public const int IconMax = 64;
        public static bool PanelOpen;
        public static Rectangle Window = Rectangle.Empty;

        // ---------------- 文件路径 ----------------

        private static string BaseDir { get { return AppDomain.CurrentDomain.BaseDirectory; } }

        public static string ConfigPath { get { return System.IO.Path.Combine(BaseDir, "panel.txt"); } }
        private static string StatePath { get { return System.IO.Path.Combine(BaseDir, "shell.state"); } }
        private static string LegacyPath { get { return System.IO.Path.Combine(BaseDir, "panel.state"); } }

        // ---------------- panel.txt（手改） ----------------

        private static string Template()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("# 辅助功能侧栏 —— 用记事本改下面的数字，保存后立刻生效，不必重启").Append(NL);
            sb.Append("#").Append(NL);
            sb.Append("# 宽：侧栏宽度，单位像素，范围 160 ~ 420").Append(NL);
            sb.Append("# 高：侧栏高度，单位像素；写 0 表示占满整个窗口高度，否则建议 200 以上").Append(NL);
            sb.Append("# 图标：体力药水图标的边长，单位像素，范围 16 ~ 64").Append(NL);
            sb.Append("# 正文字号：卡片正面大号数字的字号，范围 8 ~ 30").Append(NL);
            sb.Append("# 背文字号：卡片背面「大/小 + 数量」的字号，范围 7 ~ 20").Append(NL);
            sb.Append("#").Append(NL);
            sb.Append("# 拖动侧栏左边缘改宽度时，程序会自动把新宽度写回这里。").Append(NL);
            sb.Append(NL);
            sb.Append("宽=232").Append(NL);
            sb.Append("高=0").Append(NL);
            sb.Append("图标=30").Append(NL);
            sb.Append("正文字号=13").Append(NL);
            sb.Append("背文字号=9").Append(NL);
            return sb.ToString();
        }

        public static void EnsureConfig()
        {
            try
            {
                if (System.IO.File.Exists(ConfigPath)) return;
                System.IO.File.WriteAllText(ConfigPath, Template(), new UTF8Encoding(true));
            }
            catch { }
        }

        /// <summary>读 panel.txt 的宽/高；解析不出来就保持原值</summary>
        public static void LoadConfig()
        {
            EnsureConfig();
            try
            {
                if (!System.IO.File.Exists(ConfigPath)) return;
                string[] lines = System.IO.File.ReadAllLines(ConfigPath);
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    if (line.Length == 0) continue;
                    if (line[0] == '#' || line.StartsWith("//")) continue;

                    string key, val;
                    if (!SplitKey(line, out key, out val)) continue;

                    int n;
                    if (!int.TryParse(val, out n)) continue;

                    if (IsWidthKey(key)) PanelWidth = Clamp(n);
                    else if (IsHeightKey(key)) PanelHeight = n <= 0 ? 0 : Math.Max(PanelMinH, n);
                    else if (IsIconKey(key)) IconSize = ClampIcon(n);
                    else if (IsNumFontKey(key)) NumFont = ClampRange(n, NumFontMin, NumFontMax);
                    else if (IsDetailFontKey(key)) DetailFont = ClampRange(n, DetailFontMin, DetailFontMax);
                }
            }
            catch { }
        }

        private static bool IsWidthKey(string k)
        {
            return k == "宽" || k == "宽px" || k.Equals("width", StringComparison.OrdinalIgnoreCase)
                || k.Equals("w", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsIconKey(string k)
        {
            return k == "图标" || k.Equals("icon", StringComparison.OrdinalIgnoreCase)
                || k.Equals("iconsize", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsNumFontKey(string k)
        {
            return k == "正文字号" || k == "正面字号" || k.Equals("numfont", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsDetailFontKey(string k)
        {
            return k == "背文字号" || k == "背面字号" || k.Equals("detailfont", StringComparison.OrdinalIgnoreCase);
        }

        private static int ClampRange(int v, int min, int max)
        {
            if (v < min) v = min;
            if (v > max) v = max;
            return v;
        }

        public static int ClampIcon(int v)
        {
            if (v < IconMin) v = IconMin;
            if (v > IconMax) v = IconMax;
            return v;
        }

        private static bool IsHeightKey(string k)
        {
            return k == "高" || k == "高px" || k.Equals("height", StringComparison.OrdinalIgnoreCase)
                || k.Equals("h", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>支持 "宽=232"、"宽 232"、"宽:232"、"width=232"</summary>
        private static bool SplitKey(string line, out string key, out string val)
        {
            key = ""; val = "";
            int i = line.IndexOf('=');
            if (i < 0) i = line.IndexOf(':');
            if (i >= 0)
            {
                key = line.Substring(0, i).Trim();
                val = line.Substring(i + 1).Trim();
                return key.Length > 0 && val.Length > 0;
            }
            int sp = line.LastIndexOfAny(WS);
            if (sp <= 0) return false;
            key = line.Substring(0, sp).Trim();
            val = line.Substring(sp + 1).Trim();
            return key.Length > 0 && val.Length > 0;
        }

        /// <summary>把数值写回 panel.txt：只改对应那一行，手写注释与其它行原样保留</summary>
        public static void SaveConfig(int w, int h) { SaveConfig(w, h, IconSize, NumFont, DetailFont); }

        public static void SaveConfig(int w, int h, int icon) { SaveConfig(w, h, icon, NumFont, DetailFont); }

        public static void SaveConfig(int w, int h, int icon, int numFont, int detailFont)
        {
            EnsureConfig();
            try
            {
                List<string> list = new List<string>();
                if (System.IO.File.Exists(ConfigPath))
                    list.AddRange(System.IO.File.ReadAllLines(ConfigPath));

                bool hasW = false, hasH = false, hasI = false, hasN = false, hasD = false;
                for (int i = 0; i < list.Count; i++)
                {
                    string line = list[i].Trim();
                    if (line.Length == 0) continue;
                    if (line[0] == '#' || line.StartsWith("//")) continue;
                    string key, val;
                    if (!SplitKey(line, out key, out val)) continue;
                    if (IsWidthKey(key)) { list[i] = "宽=" + Clamp(w); hasW = true; }
                    else if (IsHeightKey(key)) { list[i] = "高=" + (h <= 0 ? 0 : h); hasH = true; }
                    else if (IsIconKey(key)) { list[i] = "图标=" + ClampIcon(icon); hasI = true; }
                    else if (IsNumFontKey(key)) { list[i] = "正文字号=" + ClampRange(numFont, NumFontMin, NumFontMax); hasN = true; }
                    else if (IsDetailFontKey(key)) { list[i] = "背文字号=" + ClampRange(detailFont, DetailFontMin, DetailFontMax); hasD = true; }
                }
                if (!hasW) list.Add("宽=" + Clamp(w));
                if (!hasH) list.Add("高=" + (h <= 0 ? 0 : h));
                if (!hasI) list.Add("图标=" + ClampIcon(icon));
                if (!hasN) list.Add("正文字号=" + ClampRange(numFont, NumFontMin, NumFontMax));
                if (!hasD) list.Add("背文字号=" + ClampRange(detailFont, DetailFontMin, DetailFontMax));

                System.IO.File.WriteAllText(ConfigPath,
                    string.Join(NL, list.ToArray()) + NL, new UTF8Encoding(true));
            }
            catch { }
        }

        // ---------------- shell.state（程序写） ----------------

        public static void LoadState()
        {
            try
            {
                string path = StatePath;
                if (!System.IO.File.Exists(path) && System.IO.File.Exists(LegacyPath)) path = LegacyPath;
                if (!System.IO.File.Exists(path)) return;

                foreach (string raw in System.IO.File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (line.Length == 0) continue;

                    // 旧格式：整个文件就是一个 0/1
                    if (line == "1" || line == "0") { PanelOpen = line == "1"; continue; }

                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1).Trim();

                    if (k == "panel") PanelOpen = v == "1";
                    else if (k == "panelw")
                    {
                        int w;
                        if (int.TryParse(v, out w)) PanelWidth = Clamp(w);
                    }
                    else if (k == "win")
                    {
                        string[] p = v.Split(',');
                        if (p.Length == 4)
                        {
                            int x, y, w, h;
                            if (int.TryParse(p[0], out x) && int.TryParse(p[1], out y)
                                && int.TryParse(p[2], out w) && int.TryParse(p[3], out h))
                                if (w >= 400 && h >= 300) Window = new Rectangle(x, y, w, h);
                        }
                    }
                }
            }
            catch { }
        }

        public static void SaveState()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("panel=").Append(PanelOpen ? "1" : "0").Append(NL);
                sb.Append("panelw=").Append(Clamp(PanelWidth)).Append(NL);
                if (Window.Width >= 400 && Window.Height >= 300)
                    sb.Append("win=").Append(Window.X).Append(',').Append(Window.Y)
                      .Append(',').Append(Window.Width).Append(',').Append(Window.Height).Append(NL);
                System.IO.File.WriteAllText(StatePath, sb.ToString());
            }
            catch { }
        }

        public static int Clamp(int w)
        {
            if (w < PanelMinW) w = PanelMinW;
            if (w > PanelMaxW) w = PanelMaxW;
            return w;
        }

        /// <summary>保存的窗口位置是否还落在某块屏幕上（否则会开到看不见的地方）</summary>
        public static bool IsWindowVisibleOnSomeScreen()
        {
            if (Window.Width < 400 || Window.Height < 300) return false;
            foreach (Screen s in Screen.AllScreens)
            {
                Rectangle inter = Rectangle.Intersect(s.WorkingArea, Window);
                if (inter.Width >= 120 && inter.Height >= 80) return true;
            }
            return false;
        }

        /// <summary>panel.txt 是否被改过（用时间戳+长度判断，够用且便宜）</summary>
        public static string ConfigStamp
        {
            get
            {
                try
                {
                    var fi = new System.IO.FileInfo(ConfigPath);
                    if (!fi.Exists) return "";
                    return fi.LastWriteTimeUtc.Ticks + ":" + fi.Length;
                }
                catch { return ""; }
            }
        }
    }
}
