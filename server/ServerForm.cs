// Okno serwera dla Windows 10 / 11.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AgentXP
{
    static class ServerProgram
    {
        static readonly string ShowEvent = @"Local\AgentXP-Serwer-" + Proto.Port;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool AllowSetForegroundWindow(int pid);

        public const string AppName = "AgentXP-Serwer";

        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--mcp") { McpBridge.Run(args[1]); return; }
            App.FinishUpdate(args);
            App.Unblock();
            L.Init(ServerCore.SavedLanguage());
            Application.EnableVisualStyles();
            Theme.Accent = Color.FromArgb(30, 138, 90);
            Application.SetCompatibleTextRenderingDefault(false);
            var core = new ServerCore();
            var s = core.Settings;
            if (!s.AutostartKnown) { s.Autostart = Autostart.Exists(AppName); s.Save(); } // wersje do 1.6.9 trzymały to tylko w rejestrze
            if (s.Autostart) Autostart.Apply(AppName, true);
            var form = new ServerForm(core);
            try { core.Start(); }
            catch (SocketException e)
            {
                string where = L.T("Ikona działającego serwera (ciemny monitor z buzią) jest przy zegarze, w prawym dolnym rogu ekranu. Jeśli jej nie widać, kliknij tam strzałkę ^.");
                EventWaitHandle running;
                if (EventWaitHandle.TryOpenExisting(ShowEvent, out running))
                {
                    MessageBox.Show(L.T("AgentXP-Serwer już działa.") + "\n\n" + where + "\n\n" + L.T("Po kliknięciu OK otworzę jego okno."), "AgentXP", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    AllowSetForegroundWindow(-1);
                    running.Set();
                }
                else MessageBox.Show(L.F("Nie można uruchomić serwera (port {0}). Czy AgentXP-Serwer już działa?", Proto.Port) + "\n\n" + where + "\n\n" + e.Message, "AgentXP");
                return;
            }
            // Drugie uruchomienie programu tylko pokazuje okno tego pierwszego.
            var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEvent);
            ThreadPool.RegisterWaitForSingleObject(show, (x, y) =>
            {
                try { form.BeginInvoke(new Action(form.FromTray)); } catch (InvalidOperationException) { }
            }, null, -1, false);
            core.Updater.Start();
            form.FormClosed += delegate { Application.ExitThread(); };
            if (args.Contains(Autostart.Background)) form.HideToTray(); else form.Show();
            Application.Run();
            core.Stop();
        }
    }

    class ServerForm : Form
    {
        readonly ServerCore core;
        readonly TextBox code = new TextBox(), log = new TextBox();
        readonly Label claude = new Label(), clients = new Label(), ips = new Label();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly TabControl tabs = new TabControl();
        readonly TabPage chatPage = new TabPage(L.T("Rozmowy")), setupPage = new TabPage(L.T("Parowanie i ustawienia"));
        readonly ComboBox pcs = new ComboBox(), language = new ComboBox();
        readonly Label offline = new Label();
        ChatPanel panel;
        Book book;
        Action<Msg> viewer;

        volatile bool claudeReady; // zalogowany i podał listę modeli
        readonly Button update = new Button(), screen = new Button();
        readonly Label updateInfo = new Label();
        const string Title = "AgentXP-Serwer " + App.Version;

        public ServerForm(ServerCore c)
        {
            core = c;
            Text = Title;
            Icon = App.Icon(32);
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(940, 640);
            MinimumSize = new Size(760, 500);
            StartPosition = FormStartPosition.CenterScreen;

            // Strony muszą mieć rozmiar, zanim dostaną zakotwiczone kontrolki.
            chatPage.Size = setupPage.Size = new Size(932, 610);
            chatPage.UseVisualStyleBackColor = setupPage.UseVisualStyleBackColor = true;
            tabs.Dock = DockStyle.Fill;
            tabs.TabPages.Add(chatPage);
            tabs.TabPages.Add(setupPage);
            Controls.Add(tabs);
            BuildChat();

            AddLabel(L.T("Kod parowania (wpisz go na starym komputerze):"), 14, 14);
            code.SetBounds(16, 36, 230, 34);
            code.ReadOnly = true;
            code.Font = new Font("Consolas", 16f, FontStyle.Bold);
            code.TextAlign = HorizontalAlignment.Center;
            code.Text = core.Settings.Code;
            setupPage.Controls.Add(code);
            AddButton(L.T("Nowy kod"), 256, 37, 90, () =>
            {
                if (MessageBox.Show(this, L.T("Połączone komputery trzeba będzie sparować od nowa. Zmienić kod?"), Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                core.ChangeCode();
                code.Text = core.Settings.Code;
            });
            ips.SetBounds(360, 14, 550, 58);
            ShowAddresses();
            setupPage.Controls.Add(ips);

            claude.SetBounds(14, 84, 330, 20);
            claude.Text = L.T("Claude: sprawdzam...");
            setupPage.Controls.Add(claude);
            AddButton(L.T("Zainstaluj / zaloguj Claude"), 360, 78, 170, SetupClaude);
            AddButton(L.T("Sprawdź"), 536, 78, 88, CheckClaude);

            clients.SetBounds(14, 112, 900, 20);
            setupPage.Controls.Add(clients);

            var exec = new CheckBox { Text = L.T("Agent może uruchamiać programy na tym komputerze (Windows 11)"), Checked = core.Settings.AllowExec };
            exec.SetBounds(16, 138, 420, 22);
            exec.CheckedChanged += delegate { core.Settings.AllowExec = exec.Checked; core.Settings.Save(); };
            new ToolTip().SetToolTip(exec, L.T("Potrzebne do pracy z dokumentami Office, kompilacji itp.\nTakie programy nie są ograniczone do folderu roboczego."));
            setupPage.Controls.Add(exec);
            var auto = new CheckBox { Text = L.T("Uruchamiaj razem z Windows (w tle)"), Checked = core.Settings.Autostart };
            auto.SetBounds(446, 138, 340, 22);
            auto.CheckedChanged += delegate
            {
                core.Settings.Autostart = auto.Checked;
                core.Settings.Save();
                string err = Autostart.Apply(ServerProgram.AppName, auto.Checked);
                if (err != null) core.Write(L.F("nie udało się: {0}", err));
            };
            setupPage.Controls.Add(auto);
            language.DropDownStyle = ComboBoxStyle.DropDownList;
            language.Items.AddRange(L.Names);
            language.SelectedIndex = L.Current;
            language.SetBounds(796, 138, 120, 24);
            language.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            language.SelectedIndexChanged += delegate { ChangeLanguage(); };
            setupPage.Controls.Add(language);
            AddButton(L.T("Odblokuj w zaporze"), 16, 168, 150, Firewall);
            AddButton(L.T("Folder roboczy"), 174, 168, 120, () =>
            {
                Directory.CreateDirectory(ServerCore.WorkRoot);
                Process.Start(ServerCore.WorkRoot);
            });

            update.SetBounds(302, 168, 160, 28);
            update.Text = L.T("Sprawdź aktualizacje");
            update.Click += delegate { if (core.Updater.Ready == "") Task.Run(() => core.Updater.Check()); else InstallUpdate(); };
            setupPage.Controls.Add(update);
            updateInfo.SetBounds(470, 174, 450, 20);
            setupPage.Controls.Add(updateInfo);
            core.Updater.Changed += () => Ui(ShowUpdate);

            log.Multiline = true;
            log.ReadOnly = true;
            log.ScrollBars = ScrollBars.Vertical;
            log.BackColor = Color.White;
            log.SetBounds(16, 206, 900, 390);
            log.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            setupPage.Controls.Add(log);

            tray.Icon = App.Icon(SystemInformation.SmallIconSize.Width);
            tray.Text = "AgentXP-Serwer";
            tray.Click += delegate { FromTray(); };
            Resize += delegate { if (WindowState == FormWindowState.Minimized) HideToTray(); };
            // Po starcie razem z Windows sieć bywa gotowa dopiero po chwili.
            var settle = new System.Windows.Forms.Timer { Interval = 5000 };
            settle.Tick += delegate { settle.Stop(); ShowAddresses(); if (!claudeReady) CheckClaude(); CheckFirewall(); };
            NetworkChange.NetworkAddressChanged += delegate { Ui(() => { settle.Stop(); settle.Start(); }); };
            FormClosed += delegate { tray.Dispose(); };

            core.Log += s => Ui(() =>
            {
                if (log.TextLength > 500000) log.Clear();
                log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + s + "\r\n");
            });
            core.ClientsChanged += () => Ui(() => { ShowClients(); ShowBooks(); });
            core.BooksChanged += () => Ui(ShowBooks);
            CreateHandle(); // komunikaty mogą przyjść, zanim okno się pokaże
            ShowClients();
            ShowBooks();
            if (core.Books.Count == 0) tabs.SelectedTab = setupPage;
            Theme.Apply(this);
            CheckClaude();
            CheckFirewall();
        }

        bool? blocked;     // ostatni wynik sprawdzenia zapory
        bool firewallAsked; // pytamy najwyżej raz na uruchomienie

        void CheckFirewall()
        {
            string exe = Application.ExecutablePath;
            Task.Run(() =>
            {
                bool b = Zapora.Blocks(exe, Proto.Port);
                Ui(() =>
                {
                    if (blocked == b) return;
                    blocked = b;
                    if (!b) return;
                    core.Write(L.T("Zapora Windows blokuje połączenia ze starych komputerów. Kliknij „Odblokuj w zaporze”."));
                    if (firewallAsked) return;
                    firewallAsked = true;
                    FromTray();
                    if (MessageBox.Show(this, L.T("Zapora Windows blokuje połączenia do AgentXP-Serwer, więc stare komputery nie mogą się z nim połączyć.") + "\n\n"
                        + L.T("Odblokować teraz? Windows zapyta o zgodę administratora."), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                        Firewall();
                });
            });
        }

        // ---------- rozmowy ----------

        class PcItem
        {
            public Book Book;
            public override string ToString() { return Book.Name + "  (" + (Book.Online ? L.T("połączony") : L.T("rozłączony")) + ")"; }
        }

        void BuildChat()
        {
            chatPage.Controls.Add(new Label { Text = L.T("Stary komputer:"), AutoSize = true, Location = new Point(10, 12) });
            pcs.DropDownStyle = ComboBoxStyle.DropDownList;
            pcs.SetBounds(108, 8, 280, 24);
            pcs.SelectedIndexChanged += delegate { if (pcs.SelectedItem != null) ShowBook(((PcItem)pcs.SelectedItem).Book); };
            chatPage.Controls.Add(pcs);
            screen.Text = L.T("Ekran");
            screen.SetBounds(806, 6, 116, 27);
            screen.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            new ToolTip().SetToolTip(screen, L.T("Pokazuje ekran starego komputera, po zgodzie przy tamtym komputerze"));
            screen.Click += delegate { ShowScreen(); };
            chatPage.Controls.Add(screen);
            offline.SetBounds(398, 12, 400, 18);
            offline.ForeColor = Theme.Danger;
            chatPage.Controls.Add(offline);
            panel = new ChatPanel(ChatPanel.FromServer, Font, 0);
            panel.SetBounds(0, 40, 932, 570);
            panel.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            panel.SetOnline(false);
            screen.Enabled = false;
            offline.Text = L.T("Żaden komputer nie był połączony");
            panel.Post = m =>
            {
                var b = book; var v = viewer;
                if (b == null) return false;
                // "Stop" zamyka proces i chwilę czeka, a okno nie powinno
                if (m.Type == "stop") Task.Run(() => b.Handle(m, ChatPanel.FromServer, v));
                else b.Handle(m, ChatPanel.FromServer, v);
                return true;
            };
            chatPage.Controls.Add(panel);
        }

        void ShowScreen()
        {
            if (book == null) return;
            var f = Application.OpenForms.OfType<ScreenForm>().FirstOrDefault(x => x.Book == book);
            if (f == null) { f = new ScreenForm(book); f.Show(); }
            f.Activate();
        }

        void ShowBook(Book b)
        {
            if (b != book)
            {
                if (book != null) book.Detach(viewer);
                panel.Reset();
                book = b;
                viewer = m => Ui(() => { if (book == b) panel.Receive(m); });
                b.Attach(viewer);
            }
            panel.SetOnline(b.Online);
            screen.Enabled = b.Online;
            offline.Text = b.Online ? "" : L.T("Komputer rozłączony, można tylko czytać");
        }

        void ShowBooks()
        {
            var l = core.Books;
            if (l.Count == 0) return;
            // Bez wyboru: pokaż komputer, który jest połączony.
            var want = book ?? l.FirstOrDefault(b => b.Online) ?? l[0];
            pcs.BeginUpdate();
            pcs.Items.Clear();
            foreach (var b in l) pcs.Items.Add(new PcItem { Book = b });
            pcs.SelectedIndex = l.IndexOf(want);
            pcs.EndUpdate();
        }

        // ---------- ustawienia ----------

        void ShowUpdate()
        {
            string v = core.Updater.Ready;
            updateInfo.Text = core.Updater.Status;
            if (v == "") return;
            bool first = !Text.Contains(v);
            update.Text = L.F("Zainstaluj {0}", v);
            Theme.Primary(update);
            updateInfo.ForeColor = Theme.Good;
            Text = Title + " - " + L.F("jest nowa wersja {0}", v);
            if (first && tray.Visible) tray.ShowBalloonTip(10000, "AgentXP", L.F("jest nowa wersja {0}", v), ToolTipIcon.Info);
        }

        void ChangeLanguage()
        {
            if (language.SelectedIndex == L.Current) return;
            if (core.Books.Any(b => b.Busy) && MessageBox.Show(this, L.T("Agent właśnie pracuje i zostanie przerwany. Zmienić język teraz?"), Title, MessageBoxButtons.YesNo) != DialogResult.Yes)
            {
                language.SelectedIndex = L.Current;
                return;
            }
            core.Settings.Language = L.Codes[language.SelectedIndex];
            core.Settings.Save();
            App.Restart();
            Close();
        }

        void InstallUpdate()
        {
            string busy = core.Books.Any(b => b.Busy) ? L.T("Agent właśnie pracuje i zostanie przerwany.") + "\n\n" : "";
            if (MessageBox.Show(this, busy + L.F("Zainstalować wersję {0}? Serwer uruchomi się ponownie, a stare komputery połączą się same i zaproponują aktualizację u siebie.", core.Updater.Ready),
                Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            core.Updater.Install();
            Close();
        }

        void Ui(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { }
        }

        void AddLabel(string t, int x, int y) { setupPage.Controls.Add(new Label { Text = t, AutoSize = true, Location = new Point(x, y) }); }

        void AddButton(string t, int x, int y, int w, Action a)
        {
            var b = new Button { Text = t };
            b.SetBounds(x, y, w, 28);
            b.Click += delegate { try { a(); } catch (Exception e) { MessageBox.Show(this, e.Message, Text); } };
            setupPage.Controls.Add(b);
        }

        public void FromTray()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            tray.Visible = false;
        }

        public void HideToTray() { tray.Visible = true; Hide(); }

        void ShowAddresses()
        {
            ips.Text = L.T("Na starym komputerze ten serwer jest widoczny jako:") + "\n" + Environment.MachineName + "  (" + Addresses() + ")";
        }

        static string Addresses()
        {
            var l = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                    && n.GetIPProperties().GatewayAddresses.Count > 0)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork).Select(u => u.Address.ToString()).ToArray();
            return l.Length == 0 ? "(" + L.T("brak sieci") + ")" : string.Join(", ", l);
        }

        void ShowClients()
        {
            var l = core.Clients;
            clients.Text = L.F("Połączone komputery: {0}", l.Count == 0 ? L.T("brak") : string.Join(", ", l.Select(c => c.Name + " (" + c.Ip + ")")));
            clients.ForeColor = l.Count == 0 ? SystemColors.ControlText : Theme.Good;
        }

        void CheckClaude()
        {
            Task.Run(() =>
            {
                string t; bool ok = false;
                string found = null;
                try
                {
                    string exe = Claude.Find(core.Settings.ClaudePath);
                    found = exe;
                    if (exe != null) core.Write(L.F("Claude Code: {0}", exe));
                    if (exe == null) t = L.T("Claude: nie znaleziono Claude Code");
                    else { ok = Claude.LoggedIn(exe); t = ok ? L.T("Claude: gotowy, konto zalogowane") : L.T("Claude: trzeba się zalogować"); }
                }
                catch (Exception e) { t = "Claude: " + e.Message; }
                Ui(() => { claude.Text = t; claude.ForeColor = ok ? Theme.Good : Theme.Danger; });
                if (!ok) return;
                try
                {
                    var l = Claude.Models(found);
                    core.SetModels(l);
                    claudeReady = l.Count > 0;
                    core.Write(l.Count == 0 ? L.T("Claude nie podał listy modeli.") : L.F("Dostępne modele: {0}", l.Count - 1));
                }
                catch (Exception e) { core.Write(L.F("Nie udało się pobrać listy modeli: {0}", e.Message)); }
            });
        }

        void SetupClaude()
        {
            string exe = Claude.Find(core.Settings.ClaudePath);
            ProcessStartInfo si;
            bool fromVsCode = exe != null && exe.IndexOf(@"\.vscode\extensions\", StringComparison.OrdinalIgnoreCase) >= 0;
            DialogResult answer = DialogResult.No;
            if (exe == null)
                answer = MessageBox.Show(this, L.T("Pobrać i zainstalować Claude Code z oficjalnej strony claude.ai?"), Text, MessageBoxButtons.YesNo);
            else if (fromVsCode)
                answer = MessageBox.Show(this, L.T("Serwer używa teraz Claude Code z wtyczki VS Code. Po odinstalowaniu VS Code albo wtyczki przestanie działać.") + "\n\n"
                    + L.T("Doinstalować samodzielną wersję terminalową z oficjalnej strony claude.ai? Logowanie zostaje to samo.") + "\n\n"
                    + L.T("Tak: instaluj. Nie: tylko zaloguj ponownie."), Text, MessageBoxButtons.YesNoCancel);
            if (answer == DialogResult.Cancel || exe == null && answer != DialogResult.Yes) return;
            if (answer == DialogResult.Yes)
            {
                si = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"irm https://claude.ai/install.ps1 | iex; Read-Host 'Nacisnij Enter, aby zamknac to okno. Jesli serwer pokaze, ze trzeba sie zalogowac, kliknij przycisk jeszcze raz'\"");
            }
            else si = new ProcessStartInfo(exe, "auth login");
            si.UseShellExecute = false;
            Claude.CleanEnv(si);
            var p = Process.Start(si);
            p.EnableRaisingEvents = true;
            p.Exited += delegate { CheckClaude(); };
        }

        void Firewall()
        {
            string exe = Application.ExecutablePath;
            // Reguły blokujące (np. po kliknięciu "Anuluj" w okienku zapory) wygrywają z zezwalającymi, więc znikają wszystkie reguły tego pliku.
            string cmd = "/c netsh advfirewall firewall delete rule name=all dir=in program=\"" + exe + "\" & netsh advfirewall firewall delete rule name=\"AgentXP-Serwer\" & " +
                "netsh advfirewall firewall add rule name=\"AgentXP-Serwer\" dir=in action=allow program=\"" + exe + "\" remoteip=localsubnet profile=any";
            Process p;
            try { p = Process.Start(new ProcessStartInfo("cmd.exe", cmd) { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden }); }
            catch (System.ComponentModel.Win32Exception) { core.Write(L.T("Zapora: nie udało się dodać reguły.")); return; } // odmowa w okienku administratora
            p.WaitForExit(20000);
            core.Write(p.HasExited && p.ExitCode == 0 ? L.T("Zapora: dodano zgodę dla sieci lokalnej.") : L.T("Zapora: nie udało się dodać reguły."));
            blocked = null;
            CheckFirewall();
        }
    }
}
