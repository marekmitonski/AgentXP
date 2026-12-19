// Okno serwera dla Windows 10 / 11.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AgentXP
{
    static class ServerProgram
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--mcp") { McpBridge.Run(args[1]); return; }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var core = new ServerCore();
            var form = new ServerForm(core);
            try { core.Start(); }
            catch (SocketException e)
            {
                MessageBox.Show("Nie można uruchomić serwera (port " + Proto.Port + "). Czy AgentXP-Serwer już działa?\n\n" + e.Message, "AgentXP");
                return;
            }
            Application.Run(form);
            core.Stop();
        }
    }

    class ServerForm : Form
    {
        readonly ServerCore core;
        readonly TextBox code = new TextBox(), log = new TextBox();
        readonly Label claude = new Label(), clients = new Label(), ips = new Label();
        readonly NotifyIcon tray = new NotifyIcon();

        public ServerForm(ServerCore c)
        {
            core = c;
            Text = "AgentXP-Serwer";
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(640, 500);
            MinimumSize = new Size(656, 440);
            StartPosition = FormStartPosition.CenterScreen;

            AddLabel("Kod parowania (wpisz go na starym komputerze):", 14, 14);
            code.SetBounds(16, 36, 230, 34);
            code.ReadOnly = true;
            code.Font = new Font("Consolas", 16f, FontStyle.Bold);
            code.TextAlign = HorizontalAlignment.Center;
            code.Text = core.Settings.Code;
            Controls.Add(code);
            AddButton("Nowy kod", 256, 37, 90, () =>
            {
                if (MessageBox.Show(this, "Połączone komputery trzeba będzie sparować od nowa. Zmienić kod?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                core.ChangeCode();
                code.Text = core.Settings.Code;
            });
            ips.SetBounds(360, 14, 270, 58);
            ips.Text = "Adres tego komputera:\n" + Addresses();
            Controls.Add(ips);

            claude.SetBounds(14, 84, 330, 20);
            claude.Text = "Claude: sprawdzam...";
            Controls.Add(claude);
            AddButton("Zainstaluj / zaloguj Claude", 360, 78, 170, SetupClaude);
            AddButton("Sprawdź", 536, 78, 88, CheckClaude);

            clients.SetBounds(14, 112, 610, 20);
            Controls.Add(clients);

            var exec = new CheckBox { Text = "Agent może uruchamiać programy na tym komputerze (Windows 11)", Checked = core.Settings.AllowExec };
            exec.SetBounds(16, 138, 420, 22);
            exec.CheckedChanged += delegate { core.Settings.AllowExec = exec.Checked; core.Settings.Save(); };
            new ToolTip().SetToolTip(exec, "Potrzebne do pracy z dokumentami Office, kompilacji itp.\nTakie programy nie są ograniczone do folderu roboczego.");
            Controls.Add(exec);
            AddLabel("Model:", 450, 141);
            var model = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };
            model.Items.AddRange(new object[] { "domyślny", "opus", "sonnet", "haiku" });
            model.SetBounds(504, 137, 120, 24);
            model.Text = core.Settings.Model == "" ? "domyślny" : core.Settings.Model;
            model.TextChanged += delegate
            {
                string m = model.Text.Trim();
                core.Settings.Model = m == "domyślny" ? "" : m;
                core.Settings.Save();
            };
            Controls.Add(model);

            AddButton("Odblokuj w zaporze", 16, 168, 150, Firewall);
            AddButton("Folder roboczy", 174, 168, 120, () =>
            {
                Directory.CreateDirectory(ServerCore.WorkRoot);
                Process.Start(ServerCore.WorkRoot);
            });

            log.Multiline = true;
            log.ReadOnly = true;
            log.ScrollBars = ScrollBars.Vertical;
            log.BackColor = Color.White;
            log.SetBounds(16, 206, 608, 280);
            log.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(log);

            tray.Icon = SystemIcons.Application;
            tray.Text = "AgentXP-Serwer";
            tray.Click += delegate { Show(); WindowState = FormWindowState.Normal; Activate(); tray.Visible = false; };
            Resize += delegate { if (WindowState == FormWindowState.Minimized) { tray.Visible = true; Hide(); } };
            FormClosed += delegate { tray.Dispose(); };

            core.Log += s => Ui(() =>
            {
                if (log.TextLength > 500000) log.Clear();
                log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + s + "\r\n");
            });
            core.ClientsChanged += () => Ui(ShowClients);
            CreateHandle(); // komunikaty mogą przyjść, zanim okno się pokaże
            ShowClients();
            CheckClaude();
        }

        void Ui(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { }
        }

        void AddLabel(string t, int x, int y) { Controls.Add(new Label { Text = t, AutoSize = true, Location = new Point(x, y) }); }

        void AddButton(string t, int x, int y, int w, Action a)
        {
            var b = new Button { Text = t };
            b.SetBounds(x, y, w, 28);
            b.Click += delegate { try { a(); } catch (Exception e) { MessageBox.Show(this, e.Message, Text); } };
            Controls.Add(b);
        }

        static string Addresses()
        {
            var l = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                    && n.GetIPProperties().GatewayAddresses.Count > 0)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork).Select(u => u.Address.ToString()).ToArray();
            return l.Length == 0 ? "(brak sieci)" : string.Join(", ", l);
        }

        void ShowClients()
        {
            var l = core.Clients;
            clients.Text = l.Count == 0 ? "Połączone komputery: brak" : "Połączone komputery: " + string.Join(", ", l.Select(c => c.Name + " (" + c.Ip + ")"));
            clients.ForeColor = l.Count == 0 ? SystemColors.ControlText : Color.Green;
        }

        void CheckClaude()
        {
            Task.Run(() =>
            {
                string t; bool ok = false;
                try
                {
                    string exe = Claude.Find(core.Settings.ClaudePath);
                    if (exe == null) t = "Claude: nie znaleziono Claude Code";
                    else { ok = Claude.LoggedIn(exe); t = ok ? "Claude: gotowy, konto zalogowane" : "Claude: trzeba się zalogować"; }
                }
                catch (Exception e) { t = "Claude: " + e.Message; }
                Ui(() => { claude.Text = t; claude.ForeColor = ok ? Color.Green : Color.Firebrick; });
            });
        }

        void SetupClaude()
        {
            string exe = Claude.Find(core.Settings.ClaudePath);
            ProcessStartInfo si;
            if (exe == null)
            {
                if (MessageBox.Show(this, "Pobrać i zainstalować Claude Code z oficjalnej strony claude.ai?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                si = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"irm https://claude.ai/install.ps1 | iex; Read-Host 'Nacisnij Enter, a potem kliknij przycisk jeszcze raz, aby sie zalogowac'\"");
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
            string cmd = "/c netsh advfirewall firewall delete rule name=\"AgentXP-Serwer\" & " +
                "netsh advfirewall firewall add rule name=\"AgentXP-Serwer\" dir=in action=allow program=\"" + exe + "\" remoteip=localsubnet profile=any";
            var p = Process.Start(new ProcessStartInfo("cmd.exe", cmd) { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
            p.WaitForExit(20000);
            core.Write(p.HasExited && p.ExitCode == 0 ? "Zapora: dodano zgodę dla sieci lokalnej." : "Zapora: nie udało się dodać reguły.");
        }
    }
}
