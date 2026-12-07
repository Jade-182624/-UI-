using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ALauncher
{
    internal sealed class Account
    {
        public string Id = "";
        public string Nick = "";
        public string Uin = "";
        public string Last = "";
    }

    /// <summary>
    /// 账号库。每个账号对应一个独立的 WebView2 数据目录，
    /// cookie / 缓存 / 登录态物理隔离，所以切账号不用重新登录。
    /// </summary>
    internal sealed class AccountStore
    {
        private readonly string _bin;
        private readonly string _file;

        public readonly List<Account> List = new List<Account>();
        public string Current = "";

        public AccountStore(string binDir)
        {
            _bin = binDir;
            _file = Path.Combine(binDir, "accounts.txt");
            Load();
            if (List.Count == 0)
            {
                Add();
                Save();
            }
            if (string.IsNullOrEmpty(Current) || Find(Current) == null)
                Current = List[0].Id;
        }

        public string ProfileDir(string id)
        {
            string d = Path.Combine(_bin, "profiles", id);
            try { Directory.CreateDirectory(d); }
            catch { }
            return d;
        }

        public Account Find(string id)
        {
            foreach (Account a in List)
                if (a.Id == id) return a;
            return null;
        }

        public Account Cur { get { return Find(Current); } }

        public Account Add()
        {
            int n = 1;
            while (Find("p" + n) != null) n++;
            var a = new Account();
            a.Id = "p" + n;
            a.Nick = "账号 " + n;
            List.Add(a);
            return a;
        }

        /// <summary>按给定 id 顺序重排账号（拖拽排序用），多出来的留在末尾</summary>
        public void Reorder(string[] ids)
        {
            var ordered = new List<Account>();
            if (ids != null)
            {
                foreach (string id in ids)
                {
                    Account a = Find(id);
                    if (a != null && !ordered.Contains(a)) ordered.Add(a);
                }
            }
            foreach (Account a in List) if (!ordered.Contains(a)) ordered.Add(a);
            List.Clear();
            List.AddRange(ordered);
            Save();
        }

        public void Remove(string id)
        {
            Account a = Find(id);
            if (a == null || List.Count <= 1) return;
            List.Remove(a);
            if (Current == id) Current = List[0].Id;
            try { Directory.Delete(ProfileDir(id), true); }
            catch { }
            Save();
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(_file)) return;
                string[] lines = File.ReadAllLines(_file, Encoding.UTF8);
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    if (line.Length == 0) continue;
                    if (line.StartsWith("current="))
                    {
                        Current = line.Substring(8).Trim();
                        continue;
                    }
                    string[] p = line.Split('|');
                    if (p.Length < 2) continue;
                    var a = new Account();
                    a.Id = p[0];
                    a.Nick = p[1];
                    if (p.Length > 2) a.Uin = p[2];
                    if (p.Length > 3) a.Last = p[3];
                    List.Add(a);
                }
            }
            catch { }
        }

        public void Save()
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append("current=").Append(Current).Append("\r\n");
                foreach (Account a in List)
                {
                    sb.Append(a.Id).Append('|')
                      .Append(a.Nick).Append('|')
                      .Append(a.Uin).Append('|')
                      .Append(a.Last).Append("\r\n");
                }
                File.WriteAllText(_file, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
