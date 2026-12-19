// Okno klienta dla Windows XP / 7.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AgentXP
{
    static class ClientProgram
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new ClientForm());
        }
    }

    class ClientForm : Form
    {
        readonly ClientCore core = new ClientCore();
        readonly TextBox code = new TextBox(), address = new TextBox(), input = new TextBox();
        readonly Button connect = new Button(), send = new Button(), stop = new Button(), fresh = new Button();
        readonly Button add = new Button(), remove = new Button(), toggle = new Button();
        readonly ListView folders = new ListView();
        readonly ComboBox mode = new ComboBox();
        readonly RichTextBox chat = new RichTextBox();
        readonly Label status = new Label();
        readonly object approveLock = new object();
        Form openDialog;
        bool busy, online, atLineStart = true, loading = true;
        string lastKind = "";

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        public ClientForm()
        {
            Text = "AgentXP";
            Font = new Font("Tahoma", 8.25f);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(860, 560);
            MinimumSize = new Size(640, 420);
            StartPosition = FormStartPosition.CenterScreen;

            BuildTop();
            BuildLeft();
            BuildChat();
            LoadSettings();

            core.OnStatus = delegate(string t, bool c) { Ui(delegate { SetStatus(t, c); }); };
            core.OnMessage = delegate(Msg m) { Ui(delegate { FromServer(m); }); };
            core.Ops.Approve = Approve;

            Shown += delegate
            {
                if (Proto.NormalizeCode(code.Text).Length == 12) Connect();
                else
                {
                    Append("info", "Witaj! Zrób trzy rzeczy:\n  1. Uruchom AgentXP-Serwer na komputerze z Windows 11.\n  2. Przepisz z niego kod parowania do pola u góry i kliknij Połącz.\n  3. Po lewej dodaj foldery, które agent ma widzieć.\n");
                    code.Focus();
                }
            };
            FormClosing += delegate { SaveSettings(); core.Stop(); };
            loading = false;
        }

        void Ui(MethodInvoker a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); }
            catch (InvalidOperationException) { }
        }

        // ---------- budowa okna ----------

        static Label Lbl(string t, int x, int y)
        {
            Label l = new Label();
            l.Text = t; l.AutoSize = true; l.Location = new Point(x, y);
            return l;
        }

        static void Place(Control c, string text, int x, int y, int w, int h, AnchorStyles a)
        {
            c.Text = text; c.SetBounds(x, y, w, h); c.Anchor = a;
        }

        const AnchorStyles TL = AnchorStyles.Top | AnchorStyles.Left;
        const AnchorStyles BL = AnchorStyles.Bottom | AnchorStyles.Left;
        const AnchorStyles BR = AnchorStyles.Bottom | AnchorStyles.Right;

        void BuildTop()
        {
            Controls.Add(Lbl("Kod parowania:", 10, 14));
            Place(code, "", 96, 11, 120, 21, TL);
            code.CharacterCasing = CharacterCasing.Upper;
            Controls.Add(Lbl("Adres serwera:", 228, 14));
            Place(address, "", 312, 11, 120, 21, TL);
            new ToolTip().SetToolTip(address, "Zostaw puste, a program sam znajdzie serwer w sieci.");
            Place(connect, "Połącz", 442, 9, 80, 24, TL);
            connect.Click += delegate { Connect(); };
            Place(status, "Niepołączony", 532, 7, 318, 30, TL | AnchorStyles.Right);
            status.TextAlign = ContentAlignment.MiddleLeft;
            Controls.AddRange(new Control[] { code, address, connect, status });
        }

        void BuildLeft()
        {
            Controls.Add(Lbl("Foldery dostępne dla agenta:", 10, 46));
            Place(folders, "", 10, 64, 250, 366, TL | AnchorStyles.Bottom);
            folders.View = View.Details;
            folders.FullRowSelect = true;
            folders.HideSelection = false;
            folders.ShowItemToolTips = true;
            folders.Columns.Add("Folder", 160);
            folders.Columns.Add("Dostęp", 84);
            Place(add, "Dodaj...", 10, 436, 78, 24, BL);
            Place(remove, "Usuń", 94, 436, 60, 24, BL);
            Place(toggle, "Zmień dostęp", 160, 436, 100, 24, BL);
            add.Click += delegate
            {
                using (FolderBrowserDialog d = new FolderBrowserDialog())
                {
                    d.Description = "Wybierz folder, który agent ma widzieć:";
                    if (d.ShowDialog(this) == DialogResult.OK) AddShare(d.SelectedPath, true);
                }
            };
            remove.Click += delegate
            {
                foreach (ListViewItem i in folders.SelectedItems) i.Remove();
                SharesChanged();
            };
            toggle.Click += delegate
            {
                foreach (ListViewItem i in folders.SelectedItems) SetAccess(i, !((Share)i.Tag).Write);
                SharesChanged();
            };
            Label l = Lbl("Zgody na tym komputerze:", 10, 470);
            l.Anchor = BL;
            Controls.Add(l);
            Place(mode, "", 10, 487, 250, 21, BL);
            mode.DropDownStyle = ComboBoxStyle.DropDownList;
            mode.Items.AddRange(new object[] { "Pytaj o każdą zmianę", "Pytaj o polecenia i usuwanie", "Nie pytaj o nic" });
            mode.SelectedIndexChanged += delegate
            {
                if (!loading && mode.SelectedIndex == FileOps.AskNever && MessageBox.Show(this,
                    "Agent będzie mógł bez pytania uruchamiać na tym komputerze dowolne polecenia, także poza udostępnionymi folderami.\n\nNa pewno?",
                    "AgentXP", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                {
                    mode.SelectedIndex = FileOps.AskDangerous;
                    return;
                }
                core.Ops.Mode = mode.SelectedIndex;
                SaveSettings();
            };
            Place(fresh, "Nowa rozmowa", 10, 524, 120, 26, BL);
            fresh.Click += delegate
            {
                if (busy || !core.Send(new Msg("new"))) return;
                chat.Clear();
                atLineStart = true;
                Append("info", "Zaczynamy nową rozmowę.\n");
            };
            Controls.AddRange(new Control[] { folders, add, remove, toggle, mode, fresh });
        }

        void BuildChat()
        {
            Place(chat, "", 270, 46, 580, 414, TL | AnchorStyles.Right | AnchorStyles.Bottom);
            chat.ReadOnly = true;
            chat.BackColor = Color.White;
            chat.HideSelection = true;
            chat.Font = new Font("Tahoma", 9.75f);
            chat.LinkClicked += delegate(object s, LinkClickedEventArgs e)
            {
                if (e.LinkText.StartsWith("http://") || e.LinkText.StartsWith("https://"))
                    try { System.Diagnostics.Process.Start(e.LinkText); } catch { }
            };
            Place(input, "", 270, 468, 480, 82, BL | AnchorStyles.Right);
            input.Multiline = true;
            input.AcceptsReturn = true;
            input.ScrollBars = ScrollBars.Vertical;
            input.Font = chat.Font;
            input.AllowDrop = true;
            input.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; SendChat(); }
                if (e.KeyCode == Keys.A && e.Control) { e.SuppressKeyPress = true; input.SelectAll(); }
            };
            input.DragEnter += delegate(object s, DragEventArgs e)
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            input.DragDrop += delegate(object s, DragEventArgs e)
            {
                foreach (string p in (string[])e.Data.GetData(DataFormats.FileDrop))
                    input.SelectedText = "\"" + p + "\" ";
                input.Focus();
            };
            Place(send, "Wyślij", 758, 468, 92, 48, BR);
            send.Click += delegate { SendChat(); };
            Place(stop, "Stop", 758, 522, 92, 28, BR);
            stop.Enabled = false;
            stop.Click += delegate { core.Ops.CancelAll(); CloseDialog(); core.Send(new Msg("stop")); };
            Controls.AddRange(new Control[] { chat, input, send, stop });
            send.Enabled = false;
        }

        // ---------- foldery i ustawienia ----------

        static void SetAccess(ListViewItem i, bool write)
        {
            ((Share)i.Tag).Write = write;
            i.SubItems[1].Text = write ? "zapis i odczyt" : "tylko odczyt";
        }

        void AddShare(string path, bool write)
        {
            path = FileOps.Canonical(path);
            foreach (ListViewItem x in folders.Items)
                if (string.Equals(((Share)x.Tag).Path, path, StringComparison.OrdinalIgnoreCase)) return;
            ListViewItem i = new ListViewItem(new string[] { path, "" });
            i.Tag = new Share(path, write);
            i.ToolTipText = path;
            SetAccess(i, write);
            folders.Items.Add(i);
            SharesChanged();
        }

        void SharesChanged()
        {
            List<Share> l = new List<Share>();
            foreach (ListViewItem i in folders.Items)
            {
                Share s = (Share)i.Tag;
                l.Add(new Share(s.Path, s.Write));
            }
            core.Ops.Shares = l;
            if (loading) return;
            SaveSettings();
            core.SendInfo();
        }

        void LoadSettings()
        {
            int m = FileOps.AskDangerous;
            foreach (KeyValuePair<string, string> kv in Ini.Load("klient.ini"))
            {
                if (kv.Key == "kod") code.Text = kv.Value;
                else if (kv.Key == "adres") address.Text = kv.Value;
                else if (kv.Key == "zgody") { if (!int.TryParse(kv.Value, out m) || m < 0 || m > 2) m = FileOps.AskDangerous; }
                else if (kv.Key == "folder" && kv.Value.Length > 3)
                    try { AddShare(kv.Value.Substring(3), kv.Value.StartsWith("rw|")); } catch { }
            }
            mode.SelectedIndex = m;
            core.Ops.Mode = m;
        }

        void SaveSettings()
        {
            if (loading) return;
            List<KeyValuePair<string, string>> l = new List<KeyValuePair<string, string>>();
            l.Add(new KeyValuePair<string, string>("kod", code.Text.Trim()));
            l.Add(new KeyValuePair<string, string>("adres", address.Text.Trim()));
            l.Add(new KeyValuePair<string, string>("zgody", mode.SelectedIndex.ToString()));
            foreach (Share s in core.Ops.Shares)
                l.Add(new KeyValuePair<string, string>("folder", (s.Write ? "rw|" : "ro|") + s.Path));
            try { Ini.Save("klient.ini", l); } catch (Exception e) { status.Text = "Nie zapisano ustawień: " + e.Message; }
        }

        // ---------- rozmowa ----------

        void Connect()
        {
            if (Proto.NormalizeCode(code.Text).Length != 12)
            {
                MessageBox.Show(this, "Kod parowania ma 12 znaków, np. ABCD-EFGH-2345.\nZobaczysz go w oknie serwera na Windows 11.", "AgentXP");
                return;
            }
            SaveSettings();
            core.Start(code.Text, address.Text.Trim());
        }

        void SetStatus(string t, bool c)
        {
            status.Text = t;
            status.ForeColor = c ? Color.Green : Color.Firebrick;
            online = c;
            if (!c)
            {
                if (busy) Append("error", "\nPołączenie zostało przerwane.\n");
                CloseDialog();
                busy = false;
            }
            UpdateButtons();
        }

        void UpdateButtons()
        {
            send.Enabled = online && !busy;
            stop.Enabled = online && busy;
            fresh.Enabled = online && !busy;
        }

        void SendChat()
        {
            string t = input.Text.Trim();
            if (t == "" || busy || !online) return;
            if (folders.Items.Count == 0)
                Append("info", "Uwaga: nie udostępniono żadnego folderu, więc agent nie widzi plików na tym komputerze.\n");
            core.Ops.BeginTurn();
            if (!core.Send(new Msg("chat").Set("text", t))) return;
            input.Clear();
            Append("user", "\nTy: " + t.Replace("\r\n", "\n") + "\n\n");
            busy = true;
            UpdateButtons();
        }

        void FromServer(Msg m)
        {
            switch (m.Type)
            {
                case "hello":
                    input.Focus();
                    if (m.Num("resumed") == 1) Append("info", "Połączono. Agent pamięta poprzednią rozmowę.\n");
                    else Append("info", "Połączono. Napisz na dole, co mam zrobić.\n");
                    break;
                case "text": Append(m.Str("kind"), m.Str("text")); break;
                case "done":
                    if (!atLineStart) Append("agent", "\n");
                    core.Ops.BeginTurn();
                    busy = false;
                    UpdateButtons();
                    if (!ContainsFocus) FlashWindow(Handle, true);
                    break;
            }
        }

        [DllImport("user32.dll")]
        static extern bool FlashWindow(IntPtr h, bool invert);

        void Append(string kind, string text)
        {
            if (text == "") return;
            if (kind != lastKind && !atLineStart) text = "\n" + text.TrimStart('\n');
            lastKind = kind;
            if (chat.TextLength > 2000000) chat.Clear(); // stary komputer, mało pamięci
            chat.SelectionStart = chat.TextLength;
            chat.SelectionLength = 0;
            chat.SelectionColor = kind == "user" ? Color.Navy : kind == "error" ? Color.Firebrick
                : kind == "agent" ? Color.Black : Color.Gray;
            chat.SelectionFont = kind == "user" ? new Font(chat.Font, FontStyle.Bold) : chat.Font;
            chat.AppendText(text);
            atLineStart = text.EndsWith("\n");
            SendMessage(chat.Handle, 0x115, (IntPtr)7, IntPtr.Zero); // WM_VSCROLL, SB_BOTTOM
        }

        // ---------- pytanie o zgodę ----------

        bool Approve(string kind, string text)
        {
            lock (approveLock) // jedno okno naraz
            {
                if (kind == "write" && core.Ops.WritesAllowedThisTurn) return true;
                if (!online || !busy) return false;
                bool ok = false;
                try { Invoke(new MethodInvoker(delegate { ok = ShowApproval(kind, text); })); }
                catch (InvalidOperationException) { }
                return ok;
            }
        }

        void CloseDialog() { if (openDialog != null) openDialog.DialogResult = DialogResult.No; }

        bool ShowApproval(string kind, string text)
        {
            using (Form d = new Form())
            {
                d.Text = "Agent prosi o zgodę";
                d.Font = Font;
                d.ClientSize = new Size(520, 250);
                d.MinimumSize = new Size(440, 200);
                d.StartPosition = FormStartPosition.CenterParent;
                d.MinimizeBox = d.MaximizeBox = false;
                d.ShowInTaskbar = false;
                d.TopMost = true;
                TextBox t = new TextBox();
                t.Multiline = true;
                t.ReadOnly = true;
                t.ScrollBars = ScrollBars.Vertical;
                Place(t, text.Replace("\r\n", "\n").Replace("\n", "\r\n"), 10, 10, 500, 194, TL | BR);
                t.Select(0, 0);
                Button yes = new Button(), all = new Button(), no = new Button();
                Place(yes, "Zezwól", 10, 214, 90, 26, BL);
                yes.DialogResult = DialogResult.Yes;
                Place(all, "Zezwól na wszystkie zapisy w tej odpowiedzi", 106, 214, 260, 26, BL);
                all.DialogResult = DialogResult.Retry;
                all.Visible = kind == "write";
                Place(no, "Odmów", 420, 214, 90, 26, BR);
                no.DialogResult = DialogResult.No;
                d.Controls.AddRange(new Control[] { t, yes, all, no });
                d.CancelButton = no; // celowo bez AcceptButton: Enter podczas pisania nie może wyrazić zgody
                openDialog = d;
                DialogResult r;
                try { r = d.ShowDialog(this); } finally { openDialog = null; }
                if (r == DialogResult.Retry) core.Ops.WritesAllowedThisTurn = true;
                return r == DialogResult.Yes || r == DialogResult.Retry;
            }
        }
    }
}
