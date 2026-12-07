using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace ThemeLab
{
    /// <summary>
    /// 视觉参数实验台（独立工具，不参与启动器运行）。
    ///
    /// 用途：调一套 CSS 变量 → 实时预览 → 导出 :root 代码，贴回主工程。
    ///
    /// 外观取 OW（守望先锋）风格：深蓝黑底、青色描边、切角几何、大写字母间距。
    /// 颜色可用「吸管」直接从屏幕取（同 PS 吸管），并记住最近 5 个颜色。
    ///
    /// 数据文件：同目录 lab.txt（当前值 + 最近颜色）。
    /// 若 ..\..\bin\theme.css 存在，启动时按里面同名变量初始化。
    /// </summary>
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main()
        {
            try { SetProcessDPIAware(); }
            catch { }
            Application.EnableVisualStyles();
            Application.Run(new LabForm());
        }
    }

    /// <summary>一套可调的变量定义</summary>
    internal sealed class VarDef
    {
        public string Name;      // 例如 --c-accent
        public string Label;     // 中文名
        public bool IsColor;
        public double Value;     // 颜色：ARGB 存为 int；数值：像素
        public double Min, Max, Step;
        public string Unit;
        public string Note;
        public string Group = "其他";     // 分组（用于列表显示）
        public bool ReadOnly;             // 派生变量：只读
        public string SavedText = "";     // 最近一次写回文件的值（三态用）
        public bool TextEditable;         // 文本型（如阴影、rgb），只能改文件

        public static VarDef MakeColor(string name, string label, string hex)
        {
            VarDef d = new VarDef();
            d.Name = name; d.Label = label; d.IsColor = true;
            d.Value = HexToArgb(hex);
            return d;
        }

        public static VarDef Number(string name, string label, double v, double min, double max, double step, string unit)
        {
            VarDef d = new VarDef();
            d.Name = name; d.Label = label; d.IsColor = false;
            d.Value = v; d.Min = min; d.Max = max; d.Step = step; d.Unit = unit;
            return d;
        }

        public static int HexToArgb(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return unchecked((int)0xFF000000);
            hex = hex.Trim().TrimStart('#');
            if (hex.Length == 3) hex = "" + hex[0] + hex[0] + hex[1] + hex[1] + hex[2] + hex[2];
            if (hex.Length != 6) return unchecked((int)0xFF000000);
            int r = Convert.ToInt32(hex.Substring(0, 2), 16);
            int g = Convert.ToInt32(hex.Substring(2, 2), 16);
            int b = Convert.ToInt32(hex.Substring(4, 2), 16);
            return (int)(0xFF000000u | (uint)(r << 16) | (uint)(g << 8) | (uint)b);
        }

        public Color AsColor { get { return Color.FromArgb(unchecked((int)Value)); } }

        public string Hex
        {
            get
            {
                Color c = AsColor;
                return "#" + c.R.ToString("x2") + c.G.ToString("x2") + c.B.ToString("x2");
            }
        }

        public string ValueText
        {
            get
            {
                if (IsColor) return Hex.ToUpperInvariant();
                if (Step >= 1) return ((int)Math.Round(Value)).ToString() + Unit;
                return Value.ToString("0.0") + Unit;
            }
        }
    }

    internal sealed class LabState
    {
        public List<VarDef> Vars = new List<VarDef>();
        public List<int> Recent = new List<int>();   // 最近 5 个颜色（ARGB）
        public const int RecentMax = 5;

        public LabState()
        {
            LoadFromTheme();
        }

        /// <summary>
        /// 从 theme.css 读取全部变量生成列表（不再硬编码）。
        /// 类型判定：hex/颜色名 → 颜色；数字+px → 数值；a,b,c → RGB 只读；其它 → 文本只读。
        /// 显示名与分组来自 labels.json，未登记的显示变量名原样、归入"其他"。
        /// </summary>
        public void LoadFromTheme()
        {
            Vars.Clear();
            try
            {
                string cssPath = ThemeCssPath;
                if (cssPath.Length == 0 || !System.IO.File.Exists(cssPath)) return;
                string css = System.IO.File.ReadAllText(cssPath, Encoding.UTF8);

                Dictionary<string, string[]> labels = LoadLabels();
                MatchCollection ms = Regex.Matches(css, @"^\s*(--[A-Za-z0-9_\-]+)\s*:\s*([^;]*);",
                    RegexOptions.Multiline);
                foreach (Match m in ms)
                {
                    string name = m.Groups[1].Value;
                    string val = m.Groups[2].Value.Trim();
                    VarDef d = ParseVar(name, val);
                    if (d == null) continue;

                    string[] meta;
                    if (labels.TryGetValue(name, out meta))
                    {
                        d.Label = meta[0];
                        d.Group = meta[1];
                    }
                    else
                    {
                        d.Label = name;
                        d.Group = "其他";
                    }
                    d.SavedText = val;
                    Vars.Add(d);
                }
            }
            catch { }
        }

        private static VarDef ParseVar(string name, string val)
        {
            VarDef d = new VarDef();
            d.Name = name;

            // 颜色：#rrggbb / #rgb
            if (Regex.IsMatch(val, @"^#[0-9a-fA-F]{3,8}$"))
            {
                d.IsColor = true;
                d.Value = VarDef.HexToArgb(val);
                return d;
            }
            // RGB 三元组（派生，只读）
            if (Regex.IsMatch(val, @"^\d{1,3}\s*,\s*\d{1,3}\s*,\s*\d{1,3}$"))
            {
                d.IsColor = false;
                d.ReadOnly = true;
                d.TextEditable = true;
                d.Value = 0;
                d.Min = 0; d.Max = 0; d.Step = 1; d.Unit = "";
                d.Note = "派生变量（由主色生成）";
                return d;
            }
            // 数值 + px
            Match m = Regex.Match(val, @"^(-?[\d.]+)px$");
            if (m.Success)
            {
                double v;
                if (!double.TryParse(m.Groups[1].Value, out v)) return null;
                d.IsColor = false;
                d.Value = v;
                d.Unit = "px";
                d.Step = 1;
                if (name.StartsWith("--fs-")) { d.Min = 8; d.Max = 32; }
                else if (name.StartsWith("--r-")) { d.Min = 0; d.Max = 32; }
                else if (name.StartsWith("--sp-")) { d.Min = 0; d.Max = 80; }
                else { d.Min = 0; d.Max = 200; }
                return d;
            }
            // 其它（阴影等）：文本只读
            d.IsColor = false;
            d.ReadOnly = true;
            d.TextEditable = true;
            d.Value = 0; d.Min = 0; d.Max = 0; d.Step = 1; d.Unit = "";
            d.Note = "文本值，请在 theme.css 中修改";
            return d;
        }

        private static Dictionary<string, string[]> LoadLabels()
        {
            Dictionary<string, string[]> map = new Dictionary<string, string[]>();
            try
            {
                string p = System.IO.Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory, "labels.json");
                if (!System.IO.File.Exists(p)) return map;
                string json = System.IO.File.ReadAllText(p, Encoding.UTF8);
                System.Web.Script.Serialization.JavaScriptSerializer js =
                    new System.Web.Script.Serialization.JavaScriptSerializer();
                Dictionary<string, object> root =
                    js.Deserialize<Dictionary<string, object>>(json);
                if (root == null) return map;
                foreach (KeyValuePair<string, object> kv in root)
                {
                    Dictionary<string, object> v = kv.Value as Dictionary<string, object>;
                    if (v == null) continue;
                    string lab = v.ContainsKey("label") ? Convert.ToString(v["label"]) : kv.Key;
                    string grp = v.ContainsKey("group") ? Convert.ToString(v["group"]) : "其他";
                    map[kv.Key] = new string[] { lab, grp };
                }
            }
            catch { }
            return map;
        }

        public VarDef Find(string name)
        {
            for (int i = 0; i < Vars.Count; i++) if (Vars[i].Name == name) return Vars[i];
            return null;
        }

        public void PushRecent(int argb)
        {
            for (int i = Recent.Count - 1; i >= 0; i--) if (Recent[i] == argb) Recent.RemoveAt(i);
            Recent.Insert(0, argb);
            while (Recent.Count > RecentMax) Recent.RemoveAt(Recent.Count - 1);
        }

        // ---------------- 存取 ----------------

        private static string FilePath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "lab.txt"); }
        }

        /// <summary>主工程样式表（存在就用来初始化，不存在就用内置默认）</summary>
        private static string ThemeCssPath
        {
            get
            {
                try
                {
                    string p = Path.GetFullPath(Path.Combine(
                        AppDomain.CurrentDomain.BaseDirectory, @"..\..\bin\theme.css"));
                    return p;
                }
                catch { return ""; }
            }
        }

        public void Load()
        {
            try
            {
                string css = ThemeCssPath;
                if (css.Length > 0 && File.Exists(css)) ApplyCss(File.ReadAllText(css));
            }
            catch { }

            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string raw in File.ReadAllLines(FilePath))
                {
                    string line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k == "recent")
                    {
                        Recent.Clear();
                        foreach (string h in v.Split(','))
                        {
                            if (h.Trim().Length == 0) continue;
                            Recent.Add(VarDef.HexToArgb(h));
                        }
                    }
                    else
                    {
                        VarDef d = Find(k);
                        if (d == null) continue;
                        if (d.IsColor) d.Value = VarDef.HexToArgb(v);
                        else { double n; if (double.TryParse(v, out n)) d.Value = n; }
                    }
                }
            }
            catch { }
        }

        private void ApplyCss(string css)
        {
            foreach (VarDef d in Vars)
            {
                int i = css.IndexOf(d.Name + ":");
                if (i < 0) continue;
                int end = css.IndexOf(';', i);
                if (end < 0) continue;
                string v = css.Substring(i + d.Name.Length + 1, end - i - d.Name.Length - 1).Trim();
                if (d.IsColor) d.Value = VarDef.HexToArgb(v);
                else
                {
                    double n;
                    string digits = new string(v.ToCharArray());
                    int k = 0;
                    StringBuilder sb = new StringBuilder();
                    while (k < digits.Length && (Char.IsDigit(digits[k]) || digits[k] == '.' || digits[k] == '-'))
                    { sb.Append(digits[k]); k++; }
                    if (double.TryParse(sb.ToString(), out n)) d.Value = n;
                }
            }
        }

        public void Save()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                foreach (VarDef d in Vars)
                    sb.AppendLine(d.Name + "=" + (d.IsColor ? d.Hex : d.Value.ToString("0.###")));
                StringBuilder r = new StringBuilder();
                for (int i = 0; i < Recent.Count; i++)
                {
                    if (i > 0) r.Append(',');
                    r.Append(new VarDef { Value = Recent[i] }.Hex);
                }
                sb.AppendLine("recent=" + r);
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        // ---------------- 变量引用次数（读 bin\theme.css） ----------------

        private static string _refPath = null;
        private static DateTime _refStamp = DateTime.MinValue;
        private static System.Collections.Generic.Dictionary<string, int> _refCache = null;

        private static string ThemeCss
        {
            get
            {
                try
                {
                    return System.IO.Path.GetFullPath(System.IO.Path.Combine(
                        AppDomain.CurrentDomain.BaseDirectory, @"..\..\bin\theme.css"));
                }
                catch { return ""; }
            }
        }

        /// <summary>
        /// 统计某个变量在主题样式表里被 var(--x) 引用的次数。
        /// 找不到样式表返回 -1（界面显示"—"，不编造数字）。
        /// </summary>
        public static int CountRefs(string varName)
        {
            try
            {
                string path = ThemeCss;
                if (path.Length == 0 || !System.IO.File.Exists(path)) return -1;

                DateTime stamp = System.IO.File.GetLastWriteTimeUtc(path);
                if (_refCache == null || _refPath != path || stamp != _refStamp)
                {
                    System.Collections.Generic.Dictionary<string, int> map =
                        new System.Collections.Generic.Dictionary<string, int>();
                    string css = System.IO.File.ReadAllText(path);
                    int i = 0;
                    while (true)
                    {
                        int at = css.IndexOf("var(", i, StringComparison.Ordinal);
                        if (at < 0) break;
                        int e = css.IndexOf(')', at);
                        if (e < 0) break;
                        string name = css.Substring(at + 4, e - at - 4).Trim();
                        int comma = name.IndexOf(',');
                        if (comma > 0) name = name.Substring(0, comma).Trim();
                        int n;
                        if (map.TryGetValue(name, out n)) map[name] = n + 1;
                        else map[name] = 1;
                        i = e + 1;
                    }
                    _refCache = map;
                    _refPath = path;
                    _refStamp = stamp;
                }
                int v;
                return _refCache.TryGetValue(varName, out v) ? v : 0;
            }
            catch { return -1; }
        }

        /// <summary>导出 :root 代码</summary>
        public string ExportCss()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(":root {");
            foreach (VarDef d in Vars)
            {
                if (d.Name == "--sh-alpha") continue;
                sb.AppendLine("  " + d.Name + ": " + (d.IsColor ? d.Hex : ((int)Math.Round(d.Value)).ToString() + "px") + ";");
            }
            VarDef sh = Find("--sh-alpha");
            double a = 0.55;
            if (sh != null) a = Math.Max(0, Math.Min(1, sh.Value / 100.0));
            sb.AppendLine("  --shadow: 0 10px 30px rgba(0,0,0," + a.ToString("0.00") + ");");
            sb.Append("}");
            return sb.ToString();
        }
    }
}
