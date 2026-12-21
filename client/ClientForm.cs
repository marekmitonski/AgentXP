// Okno klienta dla starego komputera (Windows 98 - 7).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Net;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AgentXP
{
    static class ClientProgram
    {
        [STAThread]
        static void Main(string[] args)
        {
            App.FinishUpdate(args);
            App.Unblock();
            Application.EnableVisualStyles();
            Theme.Accent = Color.FromArgb(47, 111, 219);
            Application.SetCompatibleTextRenderingDefault(false);
            string lang = "";
            foreach (KeyValuePair<string, string> kv in Ini.Load("klient.ini")) if (kv.Key == "jezyk") lang = kv.Value;
            L.Init(lang);
            ClientForm f = new ClientForm(lang);
            if (Array.IndexOf(args, Autostart.Background) >= 0) f.WindowState = FormWindowState.Minimized;
            Application.Run(f);
        }
    }

    class ClientForm : Form
    {
        readonly ClientCore core = new ClientCore();
        readonly Button servers = new Button();
        readonly Button add = new Button(), remove = new Button(), toggle = new Button();
        readonly ListView folders = new ListView();
        readonly ComboBox mode = new ComboBox();
        readonly CheckBox startBox = new CheckBox(), viewBox = new CheckBox();
        const string AppName = "AgentXP-Klient";
        readonly ToolTip tip = new ToolTip();
        readonly Label status = new Label();
        readonly ChatPanel panel;
        readonly List<SavedServer> saved = new List<SavedServer>(); // pierwszy = ostatnio używany
        readonly object approveLock = new object();
        Form openDialog;
        string openDialogThread = "", connectedId = "", shownId = "";
        string offered = ""; // wersja, o którą już zapytano
        readonly ComboBox language = new ComboBox();
        string languageCode;
        readonly ScreenShare screen;
        MsgHandler onExplained;
        Banner controlBanner;      // agent steruje myszą i klawiaturą
        string controlThread = "";
        FormWindowState beforeControl;
        bool online, loading = true;

        public ClientForm(string lang)
        {
            languageCode = lang;
            Text = "AgentXP " + App.Version;
            Icon = App.Icon(32);
            Font = new Font("Tahoma", 8.25f);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(880, 600);
            MinimumSize = new Size(700, 520);
            StartPosition = FormStartPosition.CenterScreen;

            BuildTop();
            panel = new ChatPanel(ChatPanel.FromPc, Font, 282);
            panel.SetBounds(0, 40, 880, 562);
            panel.Anchor = TL | AnchorStyles.Right | AnchorStyles.Bottom;
            panel.Post = PostChat;
            panel.TakeSnip = delegate { return Snip.Take(this); };
            panel.AnswerReady += delegate { if (!ContainsFocus) FlashWindow(Handle, true); };
            Controls.Add(panel);
            BuildFolders(panel.Extra);
            LoadSettings();
            Theme.Apply(this);

            core.OnStatus = delegate(string t, bool c) { Ui(delegate { SetStatus(t, c); }); };
            core.OnMessage = delegate(Msg m) { Ui(delegate { FromServer(m); }); };
            core.Ops.Approve = Approve;
            screen = new ScreenShare(this, core);
            screen.NoAsk = viewBox.Checked;
            core.Ops.TakeScreen = screen.ForAgent;
            core.Ops.Steer = Steer;

            Shown += delegate
            {
                if (saved.Count > 0) Connect(saved[0]);
                else
                {
                    panel.Notice(L.T("Witaj! Zrób trzy rzeczy:\n  1. Uruchom AgentXP-Serwer na komputerze z Windows 11.\n  2. Kliknij Serwery..., wybierz go z listy i wpisz kod parowania z jego okna.\n  3. Po lewej dodaj foldery, które agent ma widzieć.\n"));
                    SetStatus(L.T("Niepołączony"), false);
                    ChooseServer();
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
            Place(servers, L.T("Serwery..."), 10, 8, 90, 25, TL);
            servers.Click += delegate { ChooseServer(); };
            Place(status, "", 110, 8, 630, 25, TL | AnchorStyles.Right);
            status.TextAlign = ContentAlignment.MiddleLeft;
            Place(language, "", 760, 9, 110, 21, AnchorStyles.Top | AnchorStyles.Right);
            language.DropDownStyle = ComboBoxStyle.DropDownList;
            language.Items.AddRange(L.Names);
            language.SelectedIndex = L.Current;
            language.SelectedIndexChanged += delegate
            {
                if (language.SelectedIndex == L.Current) return;
                languageCode = L.Codes[language.SelectedIndex];
                SaveSettings();
                App.Restart();
                Close();
            };
            Panel top = Theme.Header(38);
            top.SetBounds(0, 0, 880, 38);
            top.Anchor = TL | AnchorStyles.Right;
            top.Controls.AddRange(new Control[] { servers, status, language });
            Controls.Add(top);
        }

        void BuildFolders(Panel p)
        {
            p.Controls.Add(Lbl(L.T("Foldery dostępne dla agenta:"), 10, 6));
            Place(folders, "", 10, 24, 244, 122, TL | AnchorStyles.Bottom);
            folders.View = View.Details;
            folders.FullRowSelect = true;
            folders.HideSelection = false;
            folders.ShowItemToolTips = true;
            folders.Columns.Add(L.T("Folder"), 144);
            folders.Columns.Add(L.T("Dostęp"), 80);
            Place(add, L.T("Dodaj..."), 10, 150, 74, 24, BL);
            Place(remove, L.T("Usuń"), 88, 150, 60, 24, BL);
            Place(toggle, L.T("Zmień dostęp"), 152, 150, 102, 24, BL);
            add.Click += delegate
            {
                using (FolderBrowserDialog d = new FolderBrowserDialog())
                {
                    d.Description = L.T("Wybierz folder, który agent ma widzieć:");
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
            Label l = Lbl(L.T("Zgody na tym komputerze:"), 10, 182);
            l.Anchor = BL;
            p.Controls.Add(l);
            Place(mode, "", 10, 200, 244, 21, BL);
            mode.DropDownStyle = ComboBoxStyle.DropDownList;
            mode.Items.AddRange(new object[] { L.T("Pytaj o każdą zmianę"), L.T("Pytaj o polecenia i usuwanie"), L.T("Nie pytaj o nic") });
            mode.SelectedIndexChanged += delegate
            {
                if (!loading && mode.SelectedIndex == FileOps.AskNever && MessageBox.Show(this,
                    L.T("Agent będzie mógł bez pytania uruchamiać na tym komputerze dowolne polecenia, także poza udostępnionymi folderami, oraz oglądać ekran.\n\nNa pewno?"),
                    "AgentXP", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                {
                    mode.SelectedIndex = FileOps.AskDangerous;
                    return;
                }
                core.Ops.Mode = mode.SelectedIndex;
                SaveSettings();
            };
            Place(startBox, L.T("Uruchamiaj razem z Windows"), 10, 228, 244, 22, BL);
            startBox.CheckedChanged += delegate
            {
                if (loading) return;
                string err = Autostart.Apply(AppName, startBox.Checked);
                if (err != null) status.Text = L.F("nie udało się: {0}", err);
                SaveSettings();
            };
            Place(viewBox, L.T("Podgląd ekranu bez pytania"), 10, 252, 244, 22, BL);
            tip.SetToolTip(viewBox, L.T("Komputer z Windows 11 może w każdej chwili oglądać ten ekran. Gdy to robi, na górze ekranu jest czerwony pasek."));
            viewBox.CheckedChanged += delegate
            {
                if (loading) return;
                if (viewBox.Checked && MessageBox.Show(this, L.T("Komputer z Windows 11 będzie mógł w każdej chwili oglądać ten ekran, bez pytania. Gdy to robi, na górze ekranu widać czerwony pasek.\n\nWłączyć?"),
                    "AgentXP", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                {
                    viewBox.Checked = false;
                    return;
                }
                screen.NoAsk = viewBox.Checked;
                SaveSettings();
            };
            p.Controls.AddRange(new Control[] { folders, add, remove, toggle, mode, startBox, viewBox });
        }

        // ---------- foldery i ustawienia ----------

        static void SetAccess(ListViewItem i, bool write)
        {
            ((Share)i.Tag).Write = write;
            i.SubItems[1].Text = write ? L.T("zapis i odczyt") : L.T("tylko odczyt");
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
            SavedServer old = new SavedServer(); // zapis z wersji 1.0: jeden serwer
            foreach (KeyValuePair<string, string> kv in Ini.Load("klient.ini"))
            {
                if (kv.Key == "kod") old.Code = kv.Value;
                else if (kv.Key == "adres") old.Address = kv.Value;
                else if (kv.Key == "serwer") { SavedServer s = SavedServer.Parse(kv.Value); if (s != null) saved.Add(s); }
                else if (kv.Key == "autostart") startBox.Checked = kv.Value == "1";
                else if (kv.Key == "ekran") viewBox.Checked = kv.Value == "1";
                else if (kv.Key == "zgody") { if (!int.TryParse(kv.Value, out m) || m < 0 || m > 2) m = FileOps.AskDangerous; }
                else if (kv.Key == "folder" && kv.Value.Length > 3)
                    try { AddShare(kv.Value.Substring(3), kv.Value.StartsWith("rw|")); } catch { }
            }
            if (Proto.NormalizeCode(old.Code).Length == 12) saved.Add(old);
            mode.SelectedIndex = m;
            if (startBox.Checked) Autostart.Apply(AppName, true); // ścieżka mogła się zmienić
            core.Ops.Mode = m;
        }

        void SaveSettings()
        {
            if (loading) return;
            List<KeyValuePair<string, string>> l = new List<KeyValuePair<string, string>>();
            foreach (SavedServer s in saved) l.Add(new KeyValuePair<string, string>("serwer", s.ToString()));
            l.Add(new KeyValuePair<string, string>("jezyk", languageCode));
            l.Add(new KeyValuePair<string, string>("autostart", startBox.Checked ? "1" : "0"));
            l.Add(new KeyValuePair<string, string>("ekran", viewBox.Checked ? "1" : "0"));
            l.Add(new KeyValuePair<string, string>("zgody", mode.SelectedIndex.ToString()));
            foreach (Share s in core.Ops.Shares)
                l.Add(new KeyValuePair<string, string>("folder", (s.Write ? "rw|" : "ro|") + s.Path));
            try { Ini.Save("klient.ini", l); } catch (Exception e) { status.Text = L.F("Nie zapisano ustawień: {0}", e.Message); }
        }

        // ---------- połączenie ----------

        void ChooseServer()
        {
            using (ServerDialog d = new ServerDialog(saved, online ? connectedId : "", Font))
                if (d.ShowDialog(this) == DialogResult.OK) Connect(d.Chosen);
        }

        void Connect(SavedServer s)
        {
            for (int i = saved.Count - 1; i >= 0; i--)
                if (saved[i] == s || s.Id != "" && saved[i].Id == s.Id || s.Id == "" && saved[i].Id == "" && saved[i].Address == s.Address) saved.RemoveAt(i);
            saved.Insert(0, s);
            offered = "";
            SaveSettings();
            core.Start(s);
        }

        /// Po udanym połączeniu znamy już Id i nazwę, także gdy adres był wpisany ręcznie.
        void Greeted(Msg hello)
        {
            SavedServer s = saved[0];
            s.Id = hello.Str("id").Replace("|", "");
            s.Name = hello.Str("name").Replace("|", "");
            IPAddress ip;
            if (s.Address == "" || IPAddress.TryParse(s.Address, out ip)) s.Address = hello.Str("address");
            for (int i = saved.Count - 1; i > 0; i--) if (saved[i].Id == s.Id) saved.RemoveAt(i);
            SaveSettings();
            connectedId = s.Id;
            if (shownId != s.Id) panel.Reset(); else panel.Reconnected();
            shownId = s.Id;
            panel.FocusInput();
        }

        void SetStatus(string t, bool c)
        {
            status.Text = t;
            status.ForeColor = c ? Theme.Good : Theme.Danger;
            online = c;
            panel.SetOnline(c);
            if (c) return;
            CloseDialog(null);
            screen.End();
            EndControl(null);
        }

        // ---------- rozmowa ----------

        bool PostChat(Msg m)
        {
            string id = m.Str("thread");
            if (m.Type == "stop") { core.Ops.EndTurn(id); CloseDialog(id); EndControl(id); }
            if (m.Type == "chat" && folders.Items.Count == 0)
                MessageBox.Show(this, L.T("Nie udostępniono żadnego folderu, więc agent nie zobaczy plików na tym komputerze.\nFoldery dodasz po lewej stronie okna."), "AgentXP");
            return core.Send(m);
        }

        void FromServer(Msg m)
        {
            if (m.Type == "hello") { Greeted(m); return; }
            if (m.Type == "update") { OfferUpdate(m.Str("version"), m.Bytes("data")); return; }
            if (m.Type == "explained") { if (onExplained != null) onExplained(m); return; }
            if (m.Type == "look") { screen.Look(m, saved[0].Name); return; }
            if (m.Type == "lookend") { screen.End(); return; }
            if (m.Type == "undo") { UndoChanges(m.Str("thread")); return; }
            if (m.Type == "cancel" || m.Type == "done")
            {
                CloseDialog(m.Str("thread"));
                EndControl(m.Str("thread"));
                SendUndoable(m.Str("thread"));
            }
            panel.Receive(m);
        }

        // ---------- sterowanie przez agenta ----------

        /// Wołane z wątku operacji. Okno programu jest zminimalizowane, żeby agent nie klikał w nie przez pomyłkę.
        Msg Steer(string thread, Msg q)
        {
            Rectangle bars = Rectangle.Empty;
            Invoke(new MethodInvoker(delegate
            {
                StartControl(thread);
                bars = controlBanner.Bounds;
                if (screen.View != null) bars = Rectangle.Union(bars, screen.View.Bounds);
            }));
            int x = (int)q.Num("x"), y = (int)q.Num("y");
            string a = q.Str("action");
            if (a != "type" && a != "key" && (bars.Contains(x, y) || a == "drag" && bars.Contains((int)q.Num("x2"), (int)q.Num("y2"))))
                throw new OpError("To czerwony pasek AgentXP na górze ekranu. Nie klikaj go.");
            switch (a)
            {
                case "click": Input.Click(x, y, q.Str("button") == "right", q.Num("double") == 1); break;
                case "drag": Input.Drag(x, y, (int)q.Num("x2"), (int)q.Num("y2")); break;
                case "scroll": Input.Scroll(x, y, (int)q.Num("amount")); break;
                case "type": Input.Type(q.Str("text")); break;
                case "key": Input.Keys(q.Str("keys")); break;
                default: throw new OpError("Nieznana czynność: " + a);
            }
            if (q.Num("noshot") == 1)
            {
                System.Threading.Thread.Sleep(400); // kolejny krok z tej samej serii: stare programy muszą nadążyć
                return null;
            }
            bool hidden = false;
            Invoke(new MethodInvoker(delegate { hidden = WindowState == FormWindowState.Minimized; }));
            if (!hidden) return screen.ForAgent(); // ktoś przywrócił okno: na chwilę je ukryj
            using (Bitmap b = ScreenShare.Settled()) return ScreenShare.Pack(b);
        }

        void StartControl(string thread)
        {
            if (controlBanner != null && controlThread == thread) return;
            EndControl(null);
            controlThread = thread;
            beforeControl = WindowState;
            controlBanner = new Banner(L.T("Agent steruje tym komputerem"), L.T("Zatrzymaj agenta"), delegate
            {
                string t = controlThread;
                PostChat(new Msg("stop").Set("thread", t));
            }, screen.View != null ? screen.View.Height : 0);
            controlBanner.Show();
            WindowState = FormWindowState.Minimized;
        }

        void EndControl(string thread)
        {
            if (controlBanner == null || thread != null && thread != controlThread) return;
            controlBanner.Close();
            controlBanner = null;
            if (beforeControl != FormWindowState.Minimized && WindowState == FormWindowState.Minimized) WindowState = beforeControl;
        }

        void SendUndoable(string thread)
        {
            Journal j = core.Ops.LastChanges(thread);
            core.Send(new Msg("undoable").Set("thread", thread).Set("n", j == null ? 0 : j.Changes.Count));
        }

        void UndoChanges(string thread)
        {
            Journal j = core.Ops.LastChanges(thread);
            if (j == null) { SendUndoable(thread); return; }
            if (MessageBox.Show(this, L.T("Cofnąć zmiany z ostatniej odpowiedzi agenta, która coś zmieniła?") + "\n\n" + j.Describe(15)
                + (j.RanCommands ? "\n" + L.T("Agent uruchamiał też polecenia. Ich skutków nie da się cofnąć.") : ""),
                "AgentXP", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            System.Threading.Thread t = new System.Threading.Thread(delegate() // kopiowanie może potrwać
            {
                string report = core.Ops.Undo(thread, j);
                core.Send(new Msg("undone").Set("thread", thread).Set("text", report));
                SendUndoable(thread);
            });
            t.IsBackground = true;
            t.Start();
        }

        /// Nową wersję przysyła serwer, ale o podmianie programu decyduje człowiek przy tym komputerze.
        void OfferUpdate(string version, byte[] data)
        {
            if (offered == version || !App.Newer(version, App.Version)) return;
            offered = version;
            if (MessageBox.Show(this, L.F("Serwer ma nową wersję programu: {0} (tutaj jest {1}).\n\nZainstalować teraz? Program uruchomi się ponownie.", version, App.Version),
                "AgentXP", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                string f = System.IO.Path.Combine(Ini.Dir, "AgentXP-Klient-nowy.exe");
                System.IO.File.WriteAllBytes(f, data);
                if (App.VersionOf(f) != version) throw new System.IO.IOException(L.T("przysłany plik jest uszkodzony."));
                SaveSettings();
                App.ReplaceAndRestart(f, OldWindows.Is9x);
                System.IO.File.Delete(f);
                Close();
            }
            catch (Exception e)
            {
                MessageBox.Show(this, L.F("Nie udało się zaktualizować programu: {0}\n\nMożesz skopiować AgentXP-Klient.exe ręcznie.", e.Message), "AgentXP");
            }
        }

        [DllImport("user32.dll")]
        static extern bool FlashWindow(IntPtr h, bool invert);

        // ---------- pytanie o zgodę ----------

        bool Approve(Turn turn, string kind, string text)
        {
            lock (approveLock) // jedno okno naraz
            {
                if (kind == "write" && turn.WritesAllowed || kind == "screen" && turn.ScreenAllowed) return true;
                if (turn.Cancelled) return false;
                bool ok = false;
                try { Invoke(new MethodInvoker(delegate { ok = ShowApproval(turn, kind, text); })); }
                catch (InvalidOperationException) { }
                return ok;
            }
        }

        /// null = niezależnie od wątku
        void CloseDialog(string thread) { if (openDialog != null && (thread == null || thread == openDialogThread)) openDialog.DialogResult = DialogResult.No; }

        bool ShowApproval(Turn turn, string kind, string text)
        {
            if (!online || turn.Cancelled) return false;
            ThreadInfo th = panel.Find(turn.Thread);
            core.Send(new Msg("asking").Set("thread", turn.Thread)); // żeby było to widać także na Windows 11
            using (Form d = new Form())
            {
                d.Text = L.T("Agent prosi o zgodę") + (th == null ? "" : ": " + th.Title);
                d.Icon = Icon;
                d.Font = Font;
                d.ClientSize = new Size(520, 282);
                d.MinimumSize = new Size(536, 300);
                d.StartPosition = FormStartPosition.CenterParent;
                d.MinimizeBox = d.MaximizeBox = false;
                d.ShowInTaskbar = false;
                d.TopMost = true;
                TextBox t = new TextBox();
                t.Multiline = true;
                t.ReadOnly = true;
                t.ScrollBars = ScrollBars.Vertical;
                Place(t, text.Replace("\r\n", "\n").Replace("\n", "\r\n"), 10, 10, 500, 118, TL | BR);
                t.Select(0, 0);
                Button explain = new Button();
                TextBox why = new TextBox();
                Place(explain, L.T("Wyjaśnij prostym językiem"), 10, 134, 190, 24, BL);
                why.Multiline = true;
                why.ReadOnly = true;
                why.ScrollBars = ScrollBars.Vertical;
                Place(why, "", 10, 162, 500, 76, BL | AnchorStyles.Right);
                string id = Guid.NewGuid().ToString("N");
                explain.Click += delegate
                {
                    explain.Enabled = false;
                    why.Text = L.T("Pytam...");
                    if (!core.Send(new Msg("explain").Set("id", id).Set("lang", L.EnglishName).Set("text", text))) why.Text = "";
                };
                onExplained = delegate(Msg m)
                {
                    if (m.Str("id") != id) return;
                    why.Text = m.Str("text") == "" ? L.T("Nie udało się uzyskać wyjaśnienia.")
                        : m.Str("text").Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n\r\n" + L.T("(To ocena AI i może się mylić.)");
                };
                Button yes = new Button(), all = new Button(), no = new Button();
                Place(yes, L.T("Zezwól"), 10, 246, 90, 26, BL);
                yes.DialogResult = DialogResult.Yes;
                Place(all, kind == "screen" ? L.T("Zezwól na wszystkie zrzuty w tej odpowiedzi") : L.T("Zezwól na wszystkie zapisy w tej odpowiedzi"), 106, 246, 300, 26, BL);
                all.DialogResult = DialogResult.Retry;
                all.Visible = kind == "write" || kind == "screen";
                Place(no, L.T("Odmów"), 420, 246, 90, 26, BR);
                no.DialogResult = DialogResult.No;
                d.Controls.AddRange(new Control[] { t, explain, why, yes, all, no });
                Theme.Apply(d);
                Theme.Primary(yes);
                d.CancelButton = no; // celowo bez AcceptButton: Enter podczas pisania nie może wyrazić zgody
                openDialog = d;
                openDialogThread = turn.Thread;
                DialogResult r;
                try { r = d.ShowDialog(this); } finally { openDialog = null; onExplained = null; }
                if (r == DialogResult.Retry && kind == "screen") turn.ScreenAllowed = true;
                else if (r == DialogResult.Retry) turn.WritesAllowed = true;
                return !turn.Cancelled && (r == DialogResult.Yes || r == DialogResult.Retry);
            }
        }
    }
}
