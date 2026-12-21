// Ekran tego komputera: podgląd na serwerze (zawsze po zgodzie, z widocznym paskiem) i zrzut dla agenta.
// Na każde "look" z serwera odpowiada dokładnie jedno "frame", więc wolny komputer sam wyznacza tempo.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace AgentXP
{
    delegate Bitmap ShotHandler();

    class ScreenShare
    {
        const int MaxSide = 1600;

        readonly Form owner;
        readonly ClientCore core;
        bool asking, refused;
        public bool NoAsk;   // użytkownik pozwolił oglądać ekran bez pytania (pasek i tak jest widoczny)
        volatile bool on;
        bool wanted;      // serwer nadal czeka
        byte[] last;      // żeby nie wysyłać drugi raz tego samego
        Banner banner;

        public ScreenShare(Form owner, ClientCore core) { this.owner = owner; this.core = core; }

        /// Pasek podglądu, jeśli jest widoczny.
        public Form View { get { return banner; } }

        public static Bitmap Shot()
        {
            Rectangle r = SystemInformation.VirtualScreen; // wszystkie monitory
            Bitmap b = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppRgb);
            try { using (Graphics g = Graphics.FromImage(b)) g.CopyFromScreen(r.Location, Point.Empty, r.Size); }
            catch { b.Dispose(); throw; }
            return b;
        }

        /// Na chwilę ukrywa okno programu, żeby nie zasłaniało ekranu.
        public static Bitmap Behind(Form owner, ShotHandler take)
        {
            bool hide = OldWindows.Is9x; // przezroczystość okien jest dopiero od Windows 2000
            double opacity = owner.Opacity;
            if (hide) owner.Hide(); else owner.Opacity = 0;
            try
            {
                Application.DoEvents();
                Thread.Sleep(300); // system musi odmalować to, co było pod oknem
                return take();
            }
            finally { if (hide) owner.Show(); else owner.Opacity = opacity; }
        }

        public static Msg Pack(Bitmap b)
        {
            Rectangle s = SystemInformation.VirtualScreen; // współrzędne, w których agent potem klika
            return new Msg("shot").Set("data", Pictures.ForAgent(b)).Set("sx", s.X).Set("sy", s.Y).Set("sw", s.Width).Set("sh", s.Height);
        }

        /// Zrzut po ruchu agenta: czeka, aż ekran przestanie się zmieniać (od 0,5 do ok. 2 s),
        /// zamiast zawsze czekać tyle samo. Woła się z wątku operacji.
        public static Bitmap Settled()
        {
            Thread.Sleep(300);
            Bitmap last = Shot();
            int[] lp = Pixels(last);
            for (int i = 0; i < 8; i++)
            {
                Thread.Sleep(200);
                Bitmap b = Shot();
                int[] p = Pixels(b);
                bool same = Same(lp, p);
                last.Dispose();
                last = b;
                lp = p;
                if (same) break;
            }
            return last;
        }

        static int[] Pixels(Bitmap b)
        {
            BitmapData d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try
            {
                int[] p = new int[d.Stride / 4 * b.Height];
                Marshal.Copy(d.Scan0, p, 0, p.Length);
                return p;
            }
            finally { b.UnlockBits(d); }
        }

        static bool Same(int[] a, int[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// Zrzut dla agenta. Wywoływane z wątku operacji, zgoda jest już sprawdzona.
        public Msg ForAgent()
        {
            Msg r = null;
            Exception error = null;
            owner.Invoke(new MethodInvoker(delegate
            {
                try
                {
                    using (Bitmap b = Behind(owner, Shot)) r = Pack(b);
                }
                catch (Exception e) { error = e; }
            }));
            if (error != null) throw new OpError("Nie udało się odczytać ekranu (może jest zablokowany): " + error.Message);
            return r;
        }

        // ---------- podgląd (wszystko poza zrzutem w wątku okna) ----------

        public void Look(Msg m, string server)
        {
            wanted = true;
            if (m.Num("start") == 1) { refused = false; last = null; }
            if (refused) { Refuse(); return; }
            if (on) { Send(); return; }
            if (asking) return;
            DialogResult r = DialogResult.Yes;
            asking = !NoAsk;
            if (!NoAsk) try
            {
                r = MessageBox.Show(owner, L.F("Pokazywać ekran tego komputera na komputerze {0}?\n\nBędzie widać wszystko, także rzeczy spoza udostępnionych folderów. Podgląd można w każdej chwili przerwać.", server),
                    "AgentXP", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2, (MessageBoxOptions)0x40000); // MB_TOPMOST
            }
            finally { asking = false; }
            if (!wanted) return; // w międzyczasie zamknięto podgląd albo zerwało się połączenie
            if (r != DialogResult.Yes) { refused = true; Refuse(); return; }
            on = true;
            banner = new Banner(L.F("Ekran jest oglądany z komputera {0}", server), L.T("Przerwij"), delegate { refused = true; Hide(); }, 0);
            banner.Show();
            Send();
        }

        /// Serwer zamknął podgląd albo nie ma połączenia.
        public void End() { wanted = false; Hide(); }

        void Hide()
        {
            on = false;
            last = null;
            if (banner != null) { banner.Close(); banner = null; }
        }

        void Refuse() { core.Send(new Msg("frame").Set("state", "no")); }

        void Send()
        {
            Thread t = new Thread(delegate()
            {
                Msg m = new Msg("frame");
                try
                {
                    byte[] j;
                    using (Bitmap b = Shot())
                    {
                        Rectangle area = SystemInformation.VirtualScreen;
                        using (Graphics g = Graphics.FromImage(b))
                            Cursors.Arrow.Draw(g, new Rectangle(Cursor.Position.X - area.X, Cursor.Position.Y - area.Y, 32, 32));
                        if (Math.Max(b.Width, b.Height) <= MaxSide) j = Pictures.Jpeg(b, 70);
                        else using (Bitmap s = Pictures.Scale(b, MaxSide)) j = Pictures.Jpeg(s, 70);
                    }
                    if (Same(j, last)) m.Set("state", "same"); else m.Set("state", "ok").Set("data", j);
                    last = j;
                }
                catch (Exception) { m.Set("state", "error"); last = null; } // zablokowany ekran, wygaszacz z hasłem
                if (on) core.Send(m); else Refuse();
            });
            t.IsBackground = true;
            t.Priority = ThreadPriority.BelowNormal; // podgląd nie może przeszkadzać w pracy
            t.Start();
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

    }

    /// Pasek na górze ekranu, widoczny przez cały czas podglądu. Nie zabiera innym programom klawiatury.
class Banner : Form
    {
        public Banner(string text, string button, MethodInvoker stop, int top)
        {
            Font = new Font("Tahoma", 8.25f, FontStyle.Bold);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            BackColor = Theme.Danger;
            Label l = new Label();
            l.Text = text;
            l.ForeColor = Color.White;
            l.AutoSize = true;
            l.Location = new Point(10, 8);
            Controls.Add(l);
            Button b = new Button();
            b.Text = button;
            Theme.Plain(b);
            b.SetBounds(l.Right + 10, 3, Math.Max(96, TextRenderer.MeasureText(button, Font).Width + 20), 24);
            b.Click += delegate { stop(); };
            Controls.Add(b);
            Rectangle s = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(b.Right + 4, 30);
            Location = new Point(s.X + (s.Width - Width) / 2, s.Y + top);
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { CreateParams p = base.CreateParams; p.ExStyle |= 0x08000008; return p; } // WS_EX_TOPMOST, WS_EX_NOACTIVATE
        }
    }
}
