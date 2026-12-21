// Sprawdza prawdziwą mysz i klawiaturę na własnym okienku testowym (na chwilę rusza kursorem).
// Kompilować z plikami klienta: shared\*.cs client\*.cs test\WejscieTest.cs /main:AgentXP.WejscieTest
using System;
using System.Drawing;
using System.Windows.Forms;

namespace AgentXP
{
    static class WejscieTest
    {
        static int bad;
        static void Check(string n, bool ok) { Console.WriteLine((ok ? "OK    " : "BŁĄD  ") + n); if (!ok) bad++; }

        static void Wait(int ms) { DateTime end = DateTime.Now.AddMilliseconds(ms); while (DateTime.Now < end) { Application.DoEvents(); System.Threading.Thread.Sleep(10); } }

        static void Run(MethodInvoker a)
        {
            System.Threading.Thread t = new System.Threading.Thread(delegate() { a(); }); // jak operacje agenta: poza wątkiem okna
            t.Start();
            while (t.IsAlive) Wait(20);
            Wait(300);
        }

        [STAThread]
        static int Main()
        {
            L.Init("pl");
            Point old = Cursor.Position;
            Form f = new Form();
            f.TopMost = true;
            f.StartPosition = FormStartPosition.Manual;
            f.SetBounds(Screen.PrimaryScreen.WorkingArea.X + 40, Screen.PrimaryScreen.WorkingArea.Y + 40, 420, 300);
            Button b = new Button(); b.SetBounds(20, 20, 120, 40); b.Text = "Kliknij";
            int clicks = 0, right = 0, combo = 0;
            b.Click += delegate { clicks++; };
            b.MouseUp += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Right) right++; };
            TextBox t = new TextBox(); t.SetBounds(20, 80, 360, 24);
            t.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Control && e.Shift && e.KeyCode == Keys.S) combo++; };
            ListBox l = new ListBox(); l.SetBounds(20, 120, 200, 120);
            for (int i = 0; i < 100; i++) l.Items.Add("wiersz " + i);
            f.Controls.AddRange(new Control[] { b, t, l });
            f.Show();
            f.Activate();
            Wait(500);
            try
            {
                Point pb = b.PointToScreen(new Point(60, 20)), pt = t.PointToScreen(new Point(50, 10)), pl = l.PointToScreen(new Point(80, 50));
                Run(delegate { Input.Click(pb.X, pb.Y, false, false); });
                Check("kliknięcie", clicks == 1);
                Run(delegate { Input.Click(pb.X, pb.Y, true, false); });
                Check("prawy przycisk", right == 1 && clicks == 1);
                Run(delegate { Input.Click(pt.X, pt.Y, false, false); Input.Type("Zażółć gęślą jaźń 123"); });
                Check("pisanie z polskimi znakami", t.Text == "Zażółć gęślą jaźń 123");
                Run(delegate { Input.Keys("ctrl+shift+s"); });
                Check("skrót ctrl+shift+s", combo == 1 && t.Text == "Zażółć gęślą jaźń 123");
                Run(delegate { Input.Keys("home"); Input.Keys("shift+end"); Input.Keys("delete"); });
                Check("klawisze rozszerzone", t.Text == "");
                Run(delegate { Input.Scroll(pl.X, pl.Y, 5); });
                Check("kółko myszy", l.TopIndex > 0);
                bool threw = false;
                try { Input.Keys("ctrl+nieznany"); } catch (OpError) { threw = true; }
                Check("nieznany klawisz to błąd", threw);
            }
            finally
            {
                f.Close();
                Cursor.Position = old;
            }
            Console.WriteLine(bad == 0 ? "Wejście działa." : "Błędów: " + bad);
            return bad;
        }
    }
}
