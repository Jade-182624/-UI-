using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ThemeLab
{
    /// <summary>一个可编辑项目</summary>
    internal sealed class ProjectDef
    {
        public string Id;
        public string Name;
        public string ProcessName;      // 例：ALauncher.exe
        public string Dir;              // 项目目录
        public List<string> Files = new List<string>();   // 参与写回的源码文件（相对 Dir）
        public string Build;            // 构建命令（相对 Dir），空 = 不支持重编
        public string Note;
    }

    /// <summary>一次窗口解析结果</summary>
    internal sealed class WindowBinding
    {
        public ProjectDef Project;
        public IntPtr Hwnd;
        public int Pid;
        public string ProcessPath;
        public string Title;
        public bool Editable;
        public string Reason = "";       // 不可编辑原因
        public List<string> Warnings = new List<string>();
    }

    /// <summary>
    /// 窗口 → 项目 → 源码。
    /// 内置表 + projects.json 覆盖（只按 id 覆盖写到的键）。
    /// 进程识别只认顶层窗口的所属进程，不追踪 WebView2/CEF 子进程。
    /// </summary>
    internal static class ProjectRegistry
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(string path, uint access, uint share, IntPtr sa,
            uint disposition, uint flags, IntPtr template);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandleW(IntPtr h, StringBuilder buf, uint len, uint flags);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr h);

        public static readonly List<ProjectDef> Projects = new List<ProjectDef>();
        /// <summary>额外允许的根（projects.json 的 extraRoots，本版默认空，不做 UI）</summary>
        public static readonly List<string> ExtraRoots = new List<string>();

        private static string BaseDir { get { return AppDomain.CurrentDomain.BaseDirectory; } }

        /// <summary>工具目录的上一级（实验\），用于定位 bin</summary>
        private static string LabRoot
        {
            get
            {
                try { return Path.GetFullPath(Path.Combine(BaseDir, @"..\..")); }
                catch { return BaseDir; }
            }
        }

        private static string BinDir
        {
            get { return Path.Combine(LabRoot, "bin"); }
        }

        public static string OverridePath
        {
            get { return Path.Combine(BaseDir, "projects.json"); }
        }

        static ProjectRegistry()
        {
            BuildDefaults();
            ApplyOverrides();
        }

        private static void BuildDefaults()
        {
            Projects.Clear();

            ProjectDef a = new ProjectDef();
            a.Id = "alauncher";
            a.Name = "启动器";
            a.ProcessName = "ALauncher.exe";
            a.Dir = BinDir;
            a.Files.Add("theme.css");
            a.Build = @"scripts\build.ps1";
            a.Note = "界面在 ui.html，启动时由 Main.cs 注入 theme.css";
            Projects.Add(a);

            ProjectDef g = new ProjectDef();
            g.Id = "gamehost";
            g.Name = "游戏外壳";
            g.ProcessName = "GameHost.exe";
            g.Dir = BinDir;
            g.Files.Add("theme.css");
            g.Build = @"scripts\build.ps1";
            g.Note = "WinForms 自绘；theme.css 尚未被 Theme.cs 读取（等 A2/接入后生效）";
            Projects.Add(g);

            ProjectDef p = new ProjectDef();
            p.Id = "gameproc";
            p.Name = "游戏进程";
            p.ProcessName = "GameProc.exe";
            p.Dir = BinDir;
            p.Build = @"scripts\build.ps1";
            p.Note = "IE + Flash，样式不来自源码，只读";
            Projects.Add(p);
        }

        /// <summary>projects.json 只覆盖写明了的字段，其余沿用内置</summary>
        private static void ApplyOverrides()
        {
            try
            {
                string path = OverridePath;
                if (!File.Exists(path)) return;
                string json = File.ReadAllText(path, Encoding.UTF8);
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(json);
                if (root == null) return;

                object listObj;
                if (root.TryGetValue("projects", out listObj) && listObj is object[])
                {
                    foreach (object o in (object[])listObj)
                    {
                        Dictionary<string, object> d = o as Dictionary<string, object>;
                        if (d == null) continue;
                        string id = Str(d, "id");
                        ProjectDef p = Find(id);
                        if (p == null) continue;
                        Override(p, d);
                    }
                }
                object ex;
                if (root.TryGetValue("extraRoots", out ex) && ex is object[])
                {
                    ExtraRoots.Clear();
                    foreach (object o in (object[])ex)
                    {
                        string r = Convert.ToString(o);
                        if (r != null && r.Trim().Length > 0) ExtraRoots.Add(r.Trim());
                    }
                }

                else
                {
                    // 也支持 { "alauncher": {...}, "gamehost": {...} } 直接按 id 覆盖
                    foreach (KeyValuePair<string, object> kv in root)
                    {
                        ProjectDef p = Find(kv.Key);
                        if (p == null) continue;
                        Dictionary<string, object> d = kv.Value as Dictionary<string, object>;
                        if (d == null) continue;
                        Override(p, d);
                    }
                }
            }
            catch { }
        }

        private static void Override(ProjectDef p, Dictionary<string, object> d)
        {
            string s;
            s = Str(d, "name"); if (s.Length > 0) p.Name = s;
            s = Str(d, "process"); if (s.Length > 0) p.ProcessName = s;
            s = Str(d, "dir"); if (s.Length > 0) p.Dir = s;
            s = Str(d, "build"); if (s.Length > 0) p.Build = s;
            s = Str(d, "note"); if (s.Length > 0) p.Note = s;

            object f;
            if (d.TryGetValue("files", out f) && f is object[])
            {
                p.Files.Clear();
                foreach (object o in (object[])f)
                    if (o != null) p.Files.Add(Convert.ToString(o));
            }
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null) return Convert.ToString(v);
            return "";
        }

        public static ProjectDef Find(string id)
        {
            foreach (ProjectDef p in Projects) if (p.Id == id) return p;
            return null;
        }

        /// <summary>枚举注册表中进程的顶层窗口（只认顶层，不碰子进程）</summary>
        public static List<WindowBinding> EnumerateWindows()
        {
            List<WindowBinding> list = new List<WindowBinding>();
            foreach (ProjectDef p in Projects)
            {
                string exe = p.ProcessName;
                string bare = exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    ? exe.Substring(0, exe.Length - 4) : exe;
                Process[] procs = null;
                try { procs = Process.GetProcessesByName(bare); }
                catch { }
                if (procs == null || procs.Length == 0)
                {
                    WindowBinding b = new WindowBinding();
                    b.Project = p;
                    b.Editable = false;
                    b.Reason = "进程未运行";
                    list.Add(b);
                    continue;
                }
                foreach (Process pr in procs)
                {
                    try
                    {
                        IntPtr h = pr.MainWindowHandle;
                        if (h == IntPtr.Zero) continue;
                        WindowBinding b = Bind(p, h, pr);
                        list.Add(b);
                    }
                    catch { }
                    finally { try { pr.Dispose(); } catch { } }
                }
            }
            return list;
        }

        /// <summary>工具目录的上级（实验\），所有写回必须落在它之内</summary>
        public static string AllowedRoot
        {
            get
            {
                try { return Path.GetFullPath(Path.Combine(BaseDir, @"..\..")); }
                catch { return BaseDir; }
            }
        }

        private static string Norm(string p)
        {
            try
            {
                string full = Path.GetFullPath(p);
                if (full.EndsWith("" + Path.DirectorySeparatorChar)) full = full.TrimEnd(Path.DirectorySeparatorChar);
                return full;
            }
            catch { return ""; }
        }

        private static bool IsUnder(string child, string root)
        {
            if (child.Length == 0 || root.Length == 0) return false;
            if (string.Equals(child, root, StringComparison.OrdinalIgnoreCase)) return true;
            return child.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>符号链接展开后的真实路径（打不开就原样返回）</summary>
        private static string RealPath(string dir)
        {
            IntPtr h = IntPtr.Zero;
            try
            {
                h = CreateFileW(dir, 0, 0x00000001 | 0x00000002 | 0x00000004, IntPtr.Zero,
                    3, 0x02000000, IntPtr.Zero);   // OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS
                if (h == IntPtr.Zero || h.ToInt64() == -1) return dir;
                StringBuilder sb = new StringBuilder(1024);
                uint n = GetFinalPathNameByHandleW(h, sb, 1024, 0);
                if (n == 0) return dir;
                string real = sb.ToString();
                if (real.StartsWith(@"\\?\")) real = real.Substring(4);
                return real;
            }
            catch { return dir; }
            finally { if (h != IntPtr.Zero && h.ToInt64() != -1) CloseHandle(h); }
        }

        /// <summary>
        /// 写回目录必须落在允许范围内。
        /// 校验两次：规范化后一次，符号链接展开后一次；任一次出界即拒绝。
        /// 越界不降级、不重试，写日志。
        /// </summary>
        public static bool IsPathAllowed(string dir, out string reason)
        {
            reason = "";
            if (string.IsNullOrEmpty(dir) || dir.Trim().Length == 0) { reason = "目录为空"; return false; }
            if (dir.IndexOf('*') >= 0 || dir.IndexOf('?') >= 0) { reason = "目录含通配符"; return LogDeny(dir, reason); }

            string root = Norm(AllowedRoot);
            string full = Norm(dir);
            if (full.Length == 0) { reason = "路径不合法"; return LogDeny(dir, reason); }

            bool ok1 = IsUnder(full, root);
            if (!ok1)
            {
                foreach (string extra in ExtraRoots)
                {
                    string e = Norm(extra);
                    if (e.Length > 0 && IsUnder(full, e)) { ok1 = true; break; }
                }
            }
            if (!ok1) { reason = "目录不在允许范围内（限 " + root + "）"; return LogDeny(dir, reason); }

            // 第二次：展开符号链接后仍须在范围内
            string real = Norm(RealPath(full));
            bool ok2 = IsUnder(real, root);
            if (!ok2)
            {
                foreach (string extra in ExtraRoots)
                {
                    string e = Norm(extra);
                    if (e.Length > 0 && IsUnder(real, e)) { ok2 = true; break; }
                }
            }
            if (!ok2) { reason = "目录经符号链接解析后越界（" + real + "）"; return LogDeny(dir, reason); }

            return true;
        }

        private static bool LogDeny(string dir, string reason)
        {
            try
            {
                string log = Path.Combine(BaseDir, "lab.log");
                File.AppendAllText(log,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ")
                    + "DENY dir=" + dir + " reason=" + reason + Environment.NewLine,
                    Encoding.UTF8);
            }
            catch { }
            return false;
        }

        /// <summary>把一个顶层窗口解析成绑定结果（含可编辑判定）</summary>
        public static WindowBinding Bind(ProjectDef p, IntPtr hwnd, Process proc)
        {
            WindowBinding b = new WindowBinding();
            b.Project = p;
            b.Hwnd = hwnd;
            try
            {
                b.Pid = proc.Id;
                b.Title = proc.MainWindowTitle;
                try { b.ProcessPath = proc.MainModule.FileName; } catch { b.ProcessPath = ""; }
            }
            catch { }

            if (p.Files.Count == 0)
            {
                b.Editable = false;
                b.Reason = "该项目没有可写样式文件（" + (p.Note.Length > 0 ? p.Note : "只读") + "）";
                return b;
            }

            string denyReason;
            if (!IsPathAllowed(p.Dir, out denyReason))
            {
                b.Editable = false;
                b.Reason = denyReason;
                return b;
            }

            foreach (string rel in p.Files)
            {
                string full = Path.Combine(p.Dir, rel);
                if (!File.Exists(full))
                {
                    b.Editable = false;
                    b.Reason = "源码文件缺失：" + rel;
                    return b;
                }
            }

            // 同源粗筛：源码比产物新 = 可能改了没重编
            try
            {
                if (b.ProcessPath.Length > 0 && File.Exists(b.ProcessPath))
                {
                    DateTime exeTime = File.GetLastWriteTime(b.ProcessPath);
                    foreach (string rel in p.Files)
                    {
                        string full = Path.Combine(p.Dir, rel);
                        if (File.GetLastWriteTime(full) > exeTime.AddSeconds(2))
                        {
                            b.Warnings.Add(rel + " 比程序新，疑似改了没重编");
                            break;
                        }
                    }
                }
            }
            catch { }

            b.Editable = true;
            return b;
        }

        /// <summary>当前正在编辑的目标文件（取项目的第一个文件）</summary>
        public static string ThemeFileOf(ProjectDef p)
        {
            if (p == null || p.Files.Count == 0) return "";
            return Path.Combine(p.Dir, p.Files[0]);
        }
    }
}
