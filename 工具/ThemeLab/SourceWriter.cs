using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ThemeLab
{
    /// <summary>一次写回的结果</summary>
    internal sealed class WriteResult
    {
        public bool Ok;
        public string Message = "";
        public string BackupDir = "";
        public List<string> ChangedLines = new List<string>();
        public List<string> Diff = new List<string>();
    }

    /// <summary>
    /// 安全写回：备份 → 精确匹配行 → 保持原编码/换行 → 写后校验 → 失败还原。
    ///
    /// 关键纪律：
    ///   · 只改 `--变量: 值;` 这一行，其它字节不动
    ///   · 编码与换行按原文件探测结果保持（不强制 UTF-8/LF）
    ///   · 写后重新解析校验：目标值正确 + 其余内容哈希不变
    ///   · 任一校验失败 → 从备份整体还原
    /// </summary>
    internal static class SourceWriter
    {
        private const int KeepBackups = 10;

        private static string BackupRoot
        {
            get
            {
                try
                {
                    string root = Path.GetFullPath(Path.Combine(
                        AppDomain.CurrentDomain.BaseDirectory, @"..\..\归档\临时"));
                    Directory.CreateDirectory(root);
                    return root;
                }
                catch { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "backups"); }
            }
        }

        /// <summary>备份文件，返回备份目录</summary>
        public static string Backup(string file, string tag)
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string dir = Path.Combine(BackupRoot, "theme-bak-" + stamp + (tag.Length > 0 ? "-" + tag : ""));
            Directory.CreateDirectory(dir);
            File.Copy(file, Path.Combine(dir, Path.GetFileName(file)), true);

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("time=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("source=" + file);
            sb.AppendLine("size=" + new FileInfo(file).Length);
            File.WriteAllText(Path.Combine(dir, "manifest.txt"), sb.ToString(), new UTF8Encoding(false));

            PruneBackups();
            return dir;
        }

        /// <summary>只保留最近 KeepBackups 份备份</summary>
        private static void PruneBackups()
        {
            try
            {
                string[] dirs = Directory.GetDirectories(BackupRoot, "theme-bak-*");
                if (dirs.Length <= KeepBackups) return;
                Array.Sort(dirs, StringComparer.Ordinal);
                int remove = dirs.Length - KeepBackups;
                for (int i = 0; i < remove; i++)
                {
                    try { Directory.Delete(dirs[i], true); } catch { }
                }
            }
            catch { }
        }

        public static List<string> ListBackups()
        {
            List<string> list = new List<string>();
            try
            {
                string[] dirs = Directory.GetDirectories(BackupRoot, "theme-bak-*");
                Array.Sort(dirs, StringComparer.Ordinal);
                Array.Reverse(dirs);   // 新的在前
                foreach (string d in dirs) list.Add(d);
            }
            catch { }
            return list;
        }

        /// <summary>文件文本信息（编码/换行）</summary>
        private sealed class TextInfo
        {
            public bool Bom;
            public string NewLine;
            public string Text;
        }

        private static TextInfo ReadText(string path)
        {
            byte[] raw = File.ReadAllBytes(path);
            TextInfo ti = new TextInfo();
            ti.Bom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
            ti.Text = ti.Bom
                ? Encoding.UTF8.GetString(raw, 3, raw.Length - 3)
                : Encoding.UTF8.GetString(raw);
            int crlf = 0, lf = 0;
            for (int i = 0; i < ti.Text.Length; i++)
            {
                if (ti.Text[i] == '\n')
                {
                    if (i > 0 && ti.Text[i - 1] == '\r') crlf++;
                    else lf++;
                }
            }
            ti.NewLine = (crlf > 0 && lf == 0) ? "\r\n" : "\n";
            return ti;
        }

        private static void WriteText(string path, TextInfo ti, string text)
        {
            byte[] body = Encoding.UTF8.GetBytes(text);
            if (!ti.Bom) { File.WriteAllBytes(path, body); return; }
            byte[] all = new byte[body.Length + 3];
            all[0] = 0xEF; all[1] = 0xBB; all[2] = 0xBF;
            Array.Copy(body, 0, all, 3, body.Length);
            File.WriteAllBytes(path, all);
        }

        /// <summary>除目标变量行之外的内容哈希（用于校验"其它内容未变"）</summary>
        private static string HashExcept(string text, HashSet<string> skipVars, out int skipped)
        {
            skipped = 0;
            StringBuilder sb = new StringBuilder();
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            Regex varLine = new Regex(@"^\s*(--[A-Za-z0-9_\-]+)\s*:");
            foreach (string line in lines)
            {
                Match m = varLine.Match(line);
                if (m.Success && skipVars.Contains(m.Groups[1].Value)) { skipped++; continue; }
                sb.Append(line).Append('\n');
            }
            using (var md5 = System.Security.Cryptography.MD5.Create())
            {
                byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                return BitConverter.ToString(h);
            }
        }

        /// <summary>
        /// 把 values（变量名 → 新值文本）写回文件。
        /// 只改匹配到的行；没匹配到的变量追加到 :root 块末尾。
        /// </summary>
        public static WriteResult Write(string file, Dictionary<string, string> values, string tag)
        {
            WriteResult r = new WriteResult();
            if (values == null || values.Count == 0)
            {
                r.Message = "没有需要保存的改动";
                return r;
            }
            if (!File.Exists(file))
            {
                r.Message = "目标文件不存在：" + file;
                return r;
            }

            string backupDir = "";
            string original = "";
            TextInfo ti = null;
            try
            {
                ti = ReadText(file);
                original = ti.Text;
                backupDir = Backup(file, tag);
                r.BackupDir = backupDir;

                HashSet<string> targetVars = new HashSet<string>(values.Keys);
                int skippedBefore;
                string hashBefore = HashExcept(original, targetVars, out skippedBefore);

                string[] lines = original.Replace("\r\n", "\n").Split('\n');
                bool crlfFile = (ti.NewLine == "\r\n");

                // 逐行替换（保留行尾）
                Regex varLine = new Regex(@"^(\s*)(--[A-Za-z0-9_\-]+)(\s*:\s*)([^;]*)(;.*)$");
                HashSet<string> done = new HashSet<string>();
                int dupGuard = 0;
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    string tailCr = "";
                    if (crlfFile && line.EndsWith("\r")) { tailCr = "\r"; line = line.Substring(0, line.Length - 1); }

                    Match m = varLine.Match(line);
                    if (m.Success)
                    {
                        string vname = m.Groups[2].Value;
                        string newVal;
                        if (values.TryGetValue(vname, out newVal))
                        {
                            if (!done.Add(vname)) dupGuard++;             // 同一变量出现多次
                            if (dupGuard > 0) continue;                    // 先处理，后面统一拒绝
                            lines[i] = m.Groups[1].Value + vname + m.Groups[3].Value + newVal + m.Groups[5].Value + tailCr;
                            r.ChangedLines.Add(vname + " = " + newVal);
                            r.Diff.Add("- " + (m.Groups[1].Value + vname + m.Groups[3].Value + m.Groups[4].Value + m.Groups[5].Value));
                            r.Diff.Add("+ " + (m.Groups[1].Value + vname + m.Groups[3].Value + newVal + m.Groups[5].Value));
                            continue;
                        }
                    }
                    lines[i] = line + tailCr;
                }

                if (dupGuard > 0)
                {
                    r.Message = "文件里有重复的变量声明，已拒绝写入（避免歧义）";
                    return r;
                }

                // 未匹配的变量：区分"被外部删除"与"工具新增"
                HashSet<string> existed = VarsInAnyBackup(tag);
                List<string> toAppend = new List<string>();
                List<string> removed = new List<string>();
                foreach (KeyValuePair<string, string> kv in values)
                {
                    if (done.Contains(kv.Key)) continue;
                    if (existed.Contains(kv.Key)) removed.Add(kv.Key);
                    else toAppend.Add(kv.Key);
                }

                if (removed.Count > 0)
                {
                    // 文件里没了、但上一次备份里存在 → 判定被外部改过，拒绝写入
                    StringBuilder sbMsg = new StringBuilder();
                    for (int i = 0; i < removed.Count && i < 5; i++)
                    {
                        if (i > 0) sbMsg.Append("、");
                        sbMsg.Append(removed[i]);
                    }
                    if (removed.Count > 5) sbMsg.Append(" 等 " + removed.Count + " 个");
                    r.Ok = false;
                    r.Message = "变量 " + sbMsg + " 已不存在，可能被外部修改；"
                        + "请检查文件或从备份恢复（未写入任何内容）";
                    return r;
                }

                List<string> outLines = new List<string>(lines);
                if (toAppend.Count > 0)
                {
                    int rootEnd = -1;
                    for (int i = 0; i < outLines.Count; i++)
                    {
                        if (outLines[i].Trim() == "}") { rootEnd = i; break; }
                    }
                    if (rootEnd < 0)
                    {
                        r.Message = "找不到 :root { } 块，无法追加变量";
                        return r;
                    }
                    int insertAt = rootEnd;
                    for (int i = 0; i < toAppend.Count; i++)
                    {
                        string line = "  " + toAppend[i] + ": " + values[toAppend[i]] + ";";
                        outLines.Insert(insertAt + i, line);
                        r.ChangedLines.Add(toAppend[i] + " = " + values[toAppend[i]] + "（新增）");
                        r.Diff.Add("+ " + line);
                    }
                }

                string updated = string.Join(ti.NewLine, outLines.ToArray());
                if (ti.NewLine == "\r\n")
                    updated = string.Join("\r\n", outLines.ConvertAll(delegate(string s) { return s.TrimEnd('\r'); }).ToArray());

                WriteText(file, ti, updated);

                // ---- 写后校验 ----
                TextInfo after = ReadText(file);
                int skippedAfter;
                string hashAfter = HashExcept(after.Text, targetVars, out skippedAfter);

                if (hashBefore != hashAfter)
                {
                    WriteText(file, ti, original);
                    r.Message = "校验失败：目标行以外的内容被改动，已自动还原";
                    r.Ok = false;
                    return r;
                }

                // 目标值校验
                foreach (KeyValuePair<string, string> kv in values)
                {
                    string got = ReadValue(after.Text, kv.Key);
                    if (got == null || got.Trim() != kv.Value.Trim())
                    {
                        WriteText(file, ti, original);
                        r.Message = "校验失败：" + kv.Key + " 写入后读回不一致（" + (got == null ? "未找到" : got.Trim()) + "），已自动还原";
                        r.Ok = false;
                        return r;
                    }
                }

                r.Ok = true;
                r.Message = "已写入 " + values.Count + " 个变量";
                return r;
            }
            catch (Exception ex)
            {
                try { if (ti != null && original.Length > 0) WriteText(file, ti, original); } catch { }
                r.Ok = false;
                r.Message = "写入失败（源文件未修改）：" + ex.Message;
                return r;
            }
        }

        /// <summary>
        /// 读最近一份备份里的变量名集合。
        /// 用来区分两种"文件里没有该变量"：
        ///   备份里有 → 被外部删了（拒绝写入）
        ///   备份里也没有 → 工具新增（允许追加）
        /// </summary>
        public static HashSet<string> VarsInAnyBackup(string tag)
        {
            HashSet<string> set = new HashSet<string>();
            try
            {
                string[] dirs = Directory.GetDirectories(BackupRoot,
                    "theme-bak-*" + (tag.Length > 0 ? "-" + tag : ""));
                if (dirs.Length == 0) return set;
                Array.Sort(dirs, StringComparer.Ordinal);

                // 遍历现存备份（最多 10 份），取并集：
                // 只取最新一份会失效——最新备份可能正好是"被删之后"的状态
                for (int i = 0; i < dirs.Length; i++)
                {
                    string[] files = Directory.GetFiles(dirs[i], "*.css");
                    if (files.Length == 0) continue;
                    try
                    {
                        TextInfo ti = ReadText(files[0]);
                        foreach (Match m in Regex.Matches(ti.Text,
                            @"^\s*(--[A-Za-z0-9_\-]+)\s*:", RegexOptions.Multiline))
                            set.Add(m.Groups[1].Value);
                    }
                    catch { }
                }
            }
            catch { }
            return set;
        }

        /// <summary>从文本里读某个变量的值</summary>
        public static string ReadValue(string text, string varName)
        {
            Regex re = new Regex(@"^\s*" + Regex.Escape(varName) + @"\s*:\s*([^;]*);", RegexOptions.Multiline);
            Match m = re.Match(text);
            return m.Success ? m.Groups[1].Value : null;
        }

        /// <summary>从备份恢复文件</summary>
        public static bool Restore(string backupDir)
        {
            try
            {
                string[] manifest = File.ReadAllLines(Path.Combine(backupDir, "manifest.txt"), Encoding.UTF8);
                string source = "";
                foreach (string line in manifest)
                    if (line.StartsWith("source=")) source = line.Substring(7).Trim();
                if (source.Length == 0) return false;

                string name = Path.GetFileName(source);
                string backupFile = Path.Combine(backupDir, name);
                if (!File.Exists(backupFile)) return false;

                // 恢复前也备一份，避免覆盖掉当前状态
                Backup(source, "prerestore");
                File.Copy(backupFile, source, true);
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// 检查 ui.html 里引用了、但 theme.css 里没定义的变量。
        /// 这类拼写错误会被 var(--x, 原值) 静默吞掉，必须显式列出来。
        /// </summary>
        public static List<string> CheckUndefinedVars(string htmlFile, string themeFile)
        {
            List<string> missing = new List<string>();
            try
            {
                if (!File.Exists(htmlFile) || !File.Exists(themeFile)) return missing;
                string html = File.ReadAllText(htmlFile, Encoding.UTF8);
                string theme = File.ReadAllText(themeFile, Encoding.UTF8);

                HashSet<string> defined = new HashSet<string>();
                foreach (Match m in Regex.Matches(theme, @"(--[A-Za-z0-9_\-]+)\s*:"))
                    defined.Add(m.Groups[1].Value);

                HashSet<string> used = new HashSet<string>();
                foreach (Match m in Regex.Matches(html, @"var\(\s*(--[A-Za-z0-9_\-]+)"))
                    used.Add(m.Groups[1].Value);

                foreach (string v in used)
                    if (!defined.Contains(v)) missing.Add(v);
                missing.Sort(StringComparer.Ordinal);
            }
            catch { }
            return missing;
        }
    }
}
