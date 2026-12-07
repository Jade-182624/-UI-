using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace ThemeLab
{
    /// <summary>备份列表：最近 10 份，可一键恢复</summary>
    internal sealed class BackupForm : Form
    {
        public bool Restored;
        public string RestoredDir = "";

        private readonly List<string> _dirs;
        private readonly ListBox _list;
        private readonly Button _btnRestore;
        private readonly Label _hint;

        public BackupForm(List<string> dirs)
        {
            _dirs = dirs;
            Text = "备份";
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(520, 340);
            BackColor = Ow.Bg;
            ForeColor = Ow.Text;
            Font = Ow.FontUI(9f, false);

            Label title = new Label();
            title.Text = "最近备份（新的在上）";
            title.SetBounds(12, 10, 300, 20);
            title.ForeColor = Ow.TextDim;
            Controls.Add(title);

            _list = new ListBox();
            _list.SetBounds(12, 34, 496, 220);
            _list.BackColor = Ow.Panel2;
            _list.ForeColor = Ow.Text;
            _list.BorderStyle = BorderStyle.FixedSingle;
            _list.Font = Ow.FontMono(9f);
            foreach (string d in dirs)
                _list.Items.Add(Path.GetFileName(d));
            if (_list.Items.Count > 0) _list.SelectedIndex = 0;
            Controls.Add(_list);

            _hint = new Label();
            _hint.SetBounds(12, 258, 496, 20);
            _hint.ForeColor = Ow.TextMute;
            _hint.Text = dirs.Count == 0 ? "还没有备份。" : "恢复前会自动再备一份，避免覆盖当前状态。";
            Controls.Add(_hint);

            _btnRestore = new Button();
            _btnRestore.Text = "恢复选中备份";
            _btnRestore.SetBounds(330, 288, 120, 30);
            _btnRestore.BackColor = Ow.CyanDim;
            _btnRestore.ForeColor = Ow.Text;
            _btnRestore.FlatStyle = FlatStyle.Flat;
            _btnRestore.Enabled = dirs.Count > 0;
            _btnRestore.Click += delegate { DoRestore(); };
            Controls.Add(_btnRestore);

            Button close = new Button();
            close.Text = "关闭";
            close.SetBounds(456, 288, 52, 30);
            close.BackColor = Ow.Panel2;
            close.ForeColor = Ow.Text;
            close.FlatStyle = FlatStyle.Flat;
            close.Click += delegate { Close(); };
            Controls.Add(close);
        }

        private void DoRestore()
        {
            int i = _list.SelectedIndex;
            if (i < 0 || i >= _dirs.Count) return;
            string dir = _dirs[i];

            DialogResult ok = MessageBox.Show(this,
                "从这份备份恢复？\r\n\r\n" + Path.GetFileName(dir) +
                "\r\n\r\n恢复前会先把当前文件再备一份。",
                "确认恢复", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
            if (ok != DialogResult.OK) return;

            if (SourceWriter.Restore(dir))
            {
                Restored = true;
                RestoredDir = dir;
                Close();
            }
            else
            {
                MessageBox.Show(this, "恢复失败：找不到备份文件或没有写权限。",
                    "失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
