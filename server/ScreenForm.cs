// Podgląd ekranu starego komputera. Prosi o kolejny obraz dopiero, gdy przyjdzie poprzedni.
using System;
using System.Drawing;
using System.Windows.Forms;

namespace AgentXP
{
    class ScreenForm : Form
    {
        const int PauseMs = 700;

        public readonly Book Book;
        readonly PictureBox box = new PictureBox();
        readonly Label info = new Label();
        readonly Timer timer = new Timer { Interval = 200 };
        ClientSession pc;
        bool waiting, refused;
        DateTime next;

        public ScreenForm(Book b)
        {
            Book = b;
            Text = L.F("Ekran komputera {0}", b.Name);
            Icon = App.Icon(32);
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(1000, 750);
            MinimumSize = new Size(320, 240);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.Black;
            box.Dock = DockStyle.Fill;
            box.SizeMode = PictureBoxSizeMode.Zoom;
            info.Dock = DockStyle.Top;
            info.Height = 40;
            info.Padding = new Padding(8);
            info.BackColor = SystemColors.Info;
            info.ForeColor = SystemColors.InfoText;
            Controls.Add(box);
            Controls.Add(info);
            timer.Tick += delegate { Step(); };
            timer.Start();
            FormClosed += delegate { timer.Dispose(); Leave(); if (box.Image != null) box.Image.Dispose(); };
            Step();
        }

        void Say(string t) { info.Text = t; info.Visible = t != ""; }

        new void Leave()
        {
            if (pc == null) return;
            pc.Frame = null;
            pc.Post(new Msg("lookend"));
            pc = null;
        }

        void Step()
        {
            var now = Book.Pc;
            bool start = now != pc;
            if (start)
            {
                Leave();
                pc = now;
                waiting = refused = false;
                if (pc == null) { Say(L.F("Komputer {0} jest rozłączony.", Book.Name)); return; }
                pc.Frame = m => { try { BeginInvoke(new Action(() => { if (now == pc) Show(m); })); } catch (InvalidOperationException) { } };
                Say(L.F("Czekam na zgodę na komputerze {0}...", Book.Name));
            }
            if (pc == null || waiting || refused || !start && (DateTime.UtcNow < next || WindowState == FormWindowState.Minimized)) return;
            waiting = true;
            pc.Post(new Msg("look").Set("start", start ? 1 : 0));
        }

        void Show(Msg m)
        {
            waiting = false;
            next = DateTime.UtcNow.AddMilliseconds(PauseMs);
            switch (m.Str("state"))
            {
                case "no":
                    refused = true;
                    Picture(null);
                    Say(L.T("Nie ma zgody na podgląd. Żeby zapytać ponownie, zamknij to okno i otwórz je jeszcze raz."));
                    break;
                case "error": Say(L.T("Ekranu nie można teraz odczytać (np. jest zablokowany).")); break;
                case "ok":
                    try { Picture(Pictures.Load(m.Bytes("data"))); } catch (ArgumentException) { return; }
                    Say("");
                    break;
            }
        }

        void Picture(Image i)
        {
            var old = box.Image;
            box.Image = i;
            if (old != null) old.Dispose();
        }
    }
}
