// Otwiera okna w każdym języku i sprawdza, czy napisy się mieszczą. Zapisuje też zrzuty.
// Kompilowany dwa razy: z plikami klienta i (z /define:SERWER) z plikami serwera. Parametr: folder na zrzuty.
// Ustawiać AGENTXP_HOME na pusty folder, żeby nie ruszyć prawdziwych ustawień.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace AgentXP
{
    static class OknaTest
    {
        static int bad;
        static string dir, lang;
        static readonly List<Form> seen = new List<Form>();

        [STAThread]
        static int Main(string[] a)
        {
            dir = a[0];
            Directory.CreateDirectory(dir);
            Application.EnableVisualStyles();
            foreach (string code in L.Codes)
            {
                lang = code;
                L.Init(code);
                Timer t = new Timer(); // okna modalne też trzeba sprawdzić i zamknąć
                t.Interval = 150;
                t.Tick += delegate
                {
                    foreach (Form f in new List<Form>(Arr()))
                        if (f.Modal && !seen.Contains(f)) { seen.Add(f); Look(f); f.DialogResult = DialogResult.Cancel; }
                };
                t.Start();
#if SERWER
                ServerCore core = new ServerCore();
                Form main = new ServerForm(core);
                main.Show();
                foreach (TabControl tabs in Find<TabControl>(main))
                    foreach (TabPage p in tabs.TabPages) { tabs.SelectedTab = p; Look(main); }
#else
                Form main = new ClientForm(code);
                main.Show();
                Application.DoEvents();
                
                typeof(ClientForm).GetField("online", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(main, true); // bez połączenia nie ma pytań o zgodę
                MethodInfo approve = typeof(ClientForm).GetMethod("ShowApproval", BindingFlags.NonPublic | BindingFlags.Instance);
                approve.Invoke(main, new object[] { new Turn("x"), "write", L.T("Utworzyć nowy plik?") + "\r\n\r\nC:\\a.txt" });
                Look(main);
                if (code == "pl") AgentShot(main);
#endif
                typeof(ChatPanel).GetMethod("EditNotes", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(Find<ChatPanel>(main)[0], null);
                t.Dispose();
                main.Dispose();
            }
            Console.WriteLine(bad == 0 ? "Okna: wszystkie napisy się mieszczą (" + seen.Count + " okien dialogowych)." : "Okna: błędów " + bad);
            return bad;
        }

#if !SERWER
        /// Zrzut dla agenta robi wątek operacji, a okno na chwilę znika i ma wrócić.
        static void AgentShot(Form main)
        {
            ScreenShare s = (ScreenShare)typeof(ClientForm).GetField("screen", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(main);
            byte[] b = null;
            System.Threading.Thread t = new System.Threading.Thread(delegate() { try { b = s.ForAgent().Bytes("data"); } catch (Exception e) { Bad(e.Message); } });
            t.Start();
            while (t.IsAlive) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
            if (b == null || Pictures.Kind(b) == "" || main.Opacity != 1 || !main.Visible) Bad("zrzut dla agenta");

            // Sterowanie: czerwony pasek i zminimalizowane okno, potem powrót.
            BindingFlags all = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(ClientForm).GetMethod("StartControl", all).Invoke(main, new object[] { "x" });
            Form bar = (Form)typeof(ClientForm).GetField("controlBanner", all).GetValue(main);
            if (bar == null || !bar.Visible || main.WindowState != FormWindowState.Minimized) Bad("pasek sterowania");
            else Look(bar);
            typeof(ClientForm).GetMethod("EndControl", all).Invoke(main, new object[] { "x" });
            if (!bar.IsDisposed || main.WindowState != FormWindowState.Normal) Bad("koniec sterowania");
        }
#endif

        static Form[] Arr() { Form[] r = new Form[Application.OpenForms.Count]; for (int i = 0; i < r.Length; i++) r[i] = Application.OpenForms[i]; return r; }

        static List<T> Find<T>(Control c) where T : Control
        {
            List<T> r = new List<T>();
            foreach (Control x in c.Controls) { if (x is T) r.Add((T)x); r.AddRange(Find<T>(x)); }
            return r;
        }

        static void Bad(string what) { bad++; Console.WriteLine(lang + ": " + what); }

        static void Look(Form f)
        {
            Application.DoEvents();
            foreach (Control c in Find<Control>(f))
            {
                if (!c.Visible || c.Text == "") continue;
                if (c is Button && !c.AutoSize && TextRenderer.MeasureText(c.Text, c.Font).Width + 4 > c.Width) Bad("przycisk za wąski: " + c.Text + " (" + c.Width + ")");
                if (c is CheckBox && TextRenderer.MeasureText(c.Text, c.Font).Width + 16 > c.Width) Bad("pole wyboru za wąskie: " + c.Text);
                if (c is Label && !c.AutoSize && TextRenderer.MeasureText(c.Text, c.Font, new Size(c.Width, 1000), TextFormatFlags.WordBreak).Height > c.Height) Bad("napis ucięty: " + c.Text);
                if (c is Label || c is CheckBox)
                    foreach (Control o in c.Parent.Controls)
                        if (o != c && o.Visible && o.Text + o.GetType().Name != "Label" && c.Bounds.IntersectsWith(o.Bounds)) Bad("napis zachodzi na sąsiada: " + c.Text);
            }
            foreach (ComboBox c in Find<ComboBox>(f))
                foreach (object o in c.Items) if (c.Visible && TextRenderer.MeasureText(o.ToString(), c.Font).Width + 18 > c.Width) Bad("lista za wąska: " + o);
            foreach (ListView l in Find<ListView>(f))
                foreach (ColumnHeader h in l.Columns) if (TextRenderer.MeasureText(h.Text, l.Font).Width + 8 > h.Width) Bad("kolumna za wąska: " + h.Text);
            using (Bitmap b = new Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(b, new Rectangle(Point.Empty, f.Size));
                string name = f.GetType().Name + (f.GetType() == typeof(Form) ? (f.Controls.Count > 4 ? "Zgoda" : "Instrukcje") : "");
                for (int i = 0; ; i++)
                {
                    string p = Path.Combine(dir, lang + "-" + name + (i == 0 ? "" : i.ToString()) + ".png");
                    if (File.Exists(p)) continue;
                    b.Save(p, ImageFormat.Png);
                    break;
                }
            }
        }
    }
}
