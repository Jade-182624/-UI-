    /// <summary>
    /// 体力药水辅助（自研）。分两层，互不依赖：
    ///   交付层：接管 wininet!InternetReadFile，把 entry.swf 的字节流换成打过补丁的版本；
    ///   采集层：轮询 Flash 写出的 easyPotion.sol，把一行状态文本解析后落盘。
    /// 三重关闭（任一即可，关掉后不装钩子、不写日志，游戏行为与原生一致）：
    ///   1) 环境变量 EASY_POTION=0
    ///   2) settings.json 里 recordPotionGains=false
    ///   3) 删除 bin\assist 目录
    /// </summary>
    internal static class Potion
    {
        private const string PatchName = "entry-patch.swf";
        private const string BaseHeadName = "entry-base.head";
        private const string BaseMetaName = "entry-base.txt";
        private const string SolName = "easyPotion.sol";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string procName);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualAlloc(IntPtr addr, UIntPtr size, uint allocType, uint protect);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualProtect(IntPtr addr, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32.dll")]
        private static extern bool FlushInstructionCache(IntPtr process, IntPtr addr, UIntPtr size);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate bool ReadFileFn(IntPtr hFile, IntPtr lpBuffer, uint toRead, out uint read);

        private const uint MEM_COMMIT = 0x1000;
        private const uint MEM_RESERVE = 0x2000;
        private const uint PAGE_EXECUTE_READWRITE = 0x40;

        private static byte[] _patch;
        private static byte[] _baseHead;
        private static int _baseTotal;
        private static int _baseDeclared;
        private static IntPtr _target;
        private static IntPtr _trampoline;
        private static ReadFileFn _hookDelegate;
        private static ReadFileFn _original;
        private static readonly object _gate = new object();
        private static readonly Dictionary<IntPtr, int> _states = new Dictionary<IntPtr, int>();
        private static System.Threading.Timer _timer;
        private static string _solPath;
        private static int _lastSeq = -1;

        /// <summary>入口：由 Program.Main 在创建 WebBrowser 之前调用</summary>
        public static void Install()
        {
            try
            {
                if (Environment.GetEnvironmentVariable("EASY_POTION") == "0")
                {
                    Program.Log("POTION 未启用：EASY_POTION=0");
                    return;
                }
                if (!ReadSwitch("recordPotionGains"))
                {
                    Program.Log("POTION 未启用：settings.json 里 recordPotionGains 不是 true");
                    return;
                }
                string dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assist");
                if (!System.IO.Directory.Exists(dir))
                {
                    Program.Log("POTION 未启用：缺少 assist 目录");
                    return;
                }
                if (!LoadData(dir)) return;
                if (!InstallHook()) return;
                _timer = new System.Threading.Timer(Tick, null, 3000, 2000);
                Program.Log("POTION 已启用：补丁 " + _patch.Length + " 字节，基线 " + _baseTotal + "/" + _baseDeclared);
            }
            catch (Exception ex)
            {
                Program.Log("POTION 启用失败 " + ex.Message);
            }
        }

        private static bool ReadSwitch(string key)
        {
            try
            {
                string path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json");
                if (!System.IO.File.Exists(path)) return false;
                string raw = System.IO.File.ReadAllText(path);
                int i = raw.IndexOf("\"" + key + "\"");
                if (i < 0) return false;
                int colon = raw.IndexOf(':', i);
                if (colon < 0) return false;
                int end = raw.IndexOfAny(new[] { ',', '}', '\r', '\n' }, colon);
                if (end < 0) end = raw.Length;
                return raw.Substring(colon, end - colon).ToLowerInvariant().Contains("true");
            }
            catch { return false; }
        }

        private static bool LoadData(string dir)
        {
            try
            {
                string p = System.IO.Path.Combine(dir, PatchName);
                string h = System.IO.Path.Combine(dir, BaseHeadName);
                string m = System.IO.Path.Combine(dir, BaseMetaName);
                if (!System.IO.File.Exists(p) || !System.IO.File.Exists(h) || !System.IO.File.Exists(m))
                {
                    Program.Log("POTION 未启用：assist 文件不全");
                    return false;
                }
                _patch = System.IO.File.ReadAllBytes(p);
                _baseHead = System.IO.File.ReadAllBytes(h);
                string meta = System.IO.File.ReadAllText(m).Trim();
                string[] parts = meta.Split(';');
                if (parts.Length < 2) { Program.Log("POTION 未启用：基线格式错误"); return false; }
                int.TryParse(parts[0], out _baseTotal);
                int.TryParse(parts[1], out _baseDeclared);
                if (_baseTotal <= 0 || _baseDeclared <= 0 || _patch.Length != _baseTotal)
                {
                    Program.Log("POTION 未启用：补丁与基线长度不符");
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                Program.Log("POTION 读取数据失败 " + ex.Message);
                return false;
            }
        }

        /// <summary>把 wininet!InternetReadFile 开头 5 字节改成跳转；只接受标准热补丁前导</summary>
        private static bool InstallHook()
        {
            IntPtr mod = GetModuleHandle("wininet.dll");
            if (mod == IntPtr.Zero) { Program.Log("POTION 未启用：wininet 未加载"); return false; }
            IntPtr fn = GetProcAddress(mod, "InternetReadFile");
            if (fn == IntPtr.Zero) { Program.Log("POTION 未启用：找不到 InternetReadFile"); return false; }

            byte[] head = new byte[5];
            Marshal.Copy(fn, head, 0, 5);
            if (head[0] != 0x8B || head[1] != 0xFF || head[2] != 0x55 || head[3] != 0x8B || head[4] != 0xEC)
            {
                Program.Log("POTION 未启用：前导不是标准热补丁形式 " + BitConverter.ToString(head));
                return false;
            }

            IntPtr tramp = VirtualAlloc(IntPtr.Zero, (UIntPtr)64, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
            if (tramp == IntPtr.Zero) { Program.Log("POTION 未启用：VirtualAlloc 失败"); return false; }
            Marshal.Copy(head, 0, tramp, 5);
            byte[] back = Jmp((IntPtr)(tramp.ToInt64() + 5), (IntPtr)(fn.ToInt64() + 5));
            Marshal.Copy(back, 0, (IntPtr)(tramp.ToInt64() + 5), 5);

            _hookDelegate = new ReadFileFn(OnRead);
            byte[] patch = Jmp(fn, Marshal.GetFunctionPointerForDelegate(_hookDelegate));
            uint old;
            if (!VirtualProtect(fn, (UIntPtr)5, PAGE_EXECUTE_READWRITE, out old))
            {
                Program.Log("POTION 未启用：VirtualProtect 失败");
                return false;
            }
            Marshal.Copy(patch, 0, fn, 5);
            VirtualProtect(fn, (UIntPtr)5, old, out old);
            FlushInstructionCache(GetCurrentProcess(), fn, (UIntPtr)5);

            _target = fn;
            _trampoline = tramp;
            _original = (ReadFileFn)Marshal.GetDelegateForFunctionPointer(tramp, typeof(ReadFileFn));
            return true;
        }

        private static byte[] Jmp(IntPtr from, IntPtr to)
        {
            long rel = to.ToInt64() - (from.ToInt64() + 5);
            if (rel < int.MinValue || rel > int.MaxValue) throw new InvalidOperationException("跳转距离超出 ±2GB");
            byte[] b = new byte[5];
            b[0] = 0xE9;
            int r = (int)rel;
            b[1] = (byte)(r & 0xFF);
            b[2] = (byte)((r >> 8) & 0xFF);
            b[3] = (byte)((r >> 16) & 0xFF);
            b[4] = (byte)((r >> 24) & 0xFF);
            return b;
        }

        /// <summary>钩子主体：先让原函数把真实数据读进来（保持 wininet 内部状态），再按偏移换成补丁内容</summary>
        private static bool OnRead(IntPtr hFile, IntPtr lpBuffer, uint toRead, out uint read)
        {
            bool ok = _original(hFile, lpBuffer, toRead, out read);
            if (!ok || read == 0) return ok;
            try
            {
                lock (_gate)
                {
                    int pos;
                    if (_states.TryGetValue(hFile, out pos))
                    {
                        pos = Fill(lpBuffer, (int)read, pos);
                        if (pos >= _patch.Length) _states.Remove(hFile);
                        else _states[hFile] = pos;
                        return true;
                    }
                    if (read < 16) return ok;
                    byte c0 = Marshal.ReadByte(lpBuffer, 0);
                    byte c1 = Marshal.ReadByte(lpBuffer, 1);
                    byte c2 = Marshal.ReadByte(lpBuffer, 2);
                    bool isSwf = (c0 == (byte)'C' && c1 == (byte)'W' && c2 == (byte)'S')
                              || (c0 == (byte)'F' && c1 == (byte)'W' && c2 == (byte)'S');
                    if (!isSwf) return ok;
                    if (!MatchBase(lpBuffer, (int)read)) return ok;
                    int declared = Marshal.ReadInt32(lpBuffer, 4);
                    if (declared != _baseDeclared) return ok;
                    int p0 = Fill(lpBuffer, (int)read, 0);
                    if (p0 < _patch.Length) _states[hFile] = p0;
                    Program.Log("POTION 命中 entry.swf，开始替换（首块 " + read + " 字节）");
                    return true;
                }
            }
            catch (Exception ex)
            {
                Program.Log("POTION 替换异常 " + ex.Message);
                return ok;
            }
        }

        /// <summary>首块与预存基线逐字节比对，确认服务器这份 SWF 就是我们打过补丁的那一版</summary>
        private static bool MatchBase(IntPtr buf, int len)
        {
            int n = Math.Min(len, _baseHead.Length);
            if (n < 16) return false;
            byte[] cur = new byte[n];
            Marshal.Copy(buf, cur, 0, n);
            for (int i = 0; i < n; i++)
                if (cur[i] != _baseHead[i]) return false;
            return true;
        }

        private static int Fill(IntPtr buf, int count, int pos)
        {
            int remain = _patch.Length - pos;
            int copy = Math.Min(count, remain > 0 ? remain : 0);
            if (copy > 0) Marshal.Copy(_patch, pos, buf, copy);
            for (int i = copy; i < count; i++) Marshal.WriteByte(buf, i, 0);
            return pos + copy;
        }

        // —— 采集层 ——

        private static void Tick(object state)
        {
            try
            {
                if (_solPath == null || !System.IO.File.Exists(_solPath))
                    _solPath = FindSol();
                if (_solPath == null) return;

                byte[] bytes;
                using (var fs = new System.IO.FileStream(_solPath, System.IO.FileMode.Open,
                           System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite))
                {
                    bytes = new byte[fs.Length];
                    fs.Read(bytes, 0, bytes.Length);
                }
                string text = Encoding.GetEncoding(28591).GetString(bytes);
                int at = text.IndexOf("STATE:", StringComparison.Ordinal);
                if (at < 0) return;
                string line = text.Substring(at);
                int nul = line.IndexOf('\0');
                if (nul >= 0) line = line.Substring(0, nul);

                string state = Field(line, "STATE");
                if (state != "attached") return;
                string qq = Field(line, "QQ");
                if (qq.Length == 0) return;

                int seq;
                int.TryParse(Field(line, "SEQ"), out seq);
                if (seq <= _lastSeq) return;

                string gains = Field(line, "GAIN");
                if (_lastSeq >= 0 && gains.Length > 0) AppendLog(qq, gains);
                _lastSeq = seq;
            }
            catch (Exception ex)
            {
                Program.Log("POTION 采集异常 " + ex.Message);
            }
        }

        private static string FindSol()
        {
            try
            {
                string root = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    @"Macromedia\Flash Player\#SharedObjects");
                if (!System.IO.Directory.Exists(root)) return null;
                foreach (string host in System.IO.Directory.GetDirectories(root))
                {
                    string dom = System.IO.Path.Combine(host, "res.huoying.qq.com");
                    if (!System.IO.Directory.Exists(dom)) continue;
                    foreach (string ver in System.IO.Directory.GetDirectories(dom))
                    {
                        string swf = System.IO.Path.Combine(ver, "entry.swf");
                        if (!System.IO.Directory.Exists(swf)) continue;
                        string f = System.IO.Path.Combine(swf, SolName);
                        if (System.IO.File.Exists(f)) return f;
                    }
                }
            }
            catch { }
            return null;
        }

        private static string Field(string line, string key)
        {
            int i = line.IndexOf(key + ":", StringComparison.Ordinal);
            if (i < 0) return "";
            i += key.Length + 1;
            int e = line.IndexOf('|', i);
            if (e < 0) e = line.Length;
            return line.Substring(i, e - i).Trim();
        }

        private static string PotionName(int id)
        {
            if (id == 10200008) return "体力药水（大）";
            if (id == 10200009) return "体力药水";
            if (id == 10200010) return "体力药水（小）";
            return "药水" + id;
        }

        private static void AppendLog(string qq, string gains)
        {
            try
            {
                string dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "体力药水日志");
                System.IO.Directory.CreateDirectory(dir);
                string file = System.IO.Path.Combine(dir, qq + "-" + Program.ZoneId + "区.log");
                string stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                StringBuilder sb = new StringBuilder();
                string[] rows = gains.Split(',');
                foreach (string row in rows)
                {
                    string[] kv = row.Split(':');
                    if (kv.Length != 2) continue;
                    int id, n;
                    if (!int.TryParse(kv[0], out id)) continue;
                    if (!int.TryParse(kv[1], out n) || n <= 0) continue;
                    sb.Append(stamp).Append('\t').Append(PotionName(id)).Append("\t+").Append(n).Append('\n');
                }
                if (sb.Length == 0) return;
                System.IO.File.AppendAllText(file, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Program.Log("POTION 写日志失败 " + ex.Message);
            }
        }
    }

