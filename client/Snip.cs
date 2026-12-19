// Wycinek ekranu: przyciemniony zrzut, na którym zaznacza się myszą prostokąt. Esc lub prawy przycisk rezygnuje.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;
using System.Windows.Forms;

namespace AgentXP
{
    class Snip : Form
    {
        readonly Bitmap full, dim;
        Point from;
        Rectangle sel;
        bool dragging;

        /// Na chwilę ukrywa okno programu, żeby nie zasłaniało ekranu. Zwraca null, gdy użytkownik zrezygnował.
        public static Bitmap Take(Form owner)
        {
            bool hide = OldWindows.Is9x; // przezroczystość okien jest dopiero od Windows 2000
            double opacity = owner.Opacity;
            Rectangle r = SystemInformation.VirtualScreen; // wszystkie monitory
            if (hide) owner.Hide(); else owner.Opacity = 0;
            try
            {
                Application.DoEvents();
                Thread.Sleep(300); // system musi odmalować to, co było pod oknem
                using (Bitmap shot = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(shot)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                    using (Snip s = new Snip(shot, r))
                        return s.ShowDialog() == DialogResult.OK ? shot.Clone(s.sel, PixelFormat.Format24bppRgb) : null;
                }
            }
            finally { if (hide) owner.Show(); else owner.Opacity = opacity; owner.Activate(); }
        }

        Snip(Bitmap shot, Rectangle area)
        {
            full = shot;
            dim = new Bitmap(shot.Width, shot.Height, PixelFormat.Format32bppRgb);
            using (Graphics g = Graphics.FromImage(dim))
            using (Brush b = new SolidBrush(Color.FromArgb(110, Color.Black)))
            using (Font f = new Font("Tahoma", 14f, FontStyle.Bold))
            {
                g.DrawImage(shot, new Rectangle(Point.Empty, shot.Size));
                g.FillRectangle(b, 0, 0, dim.Width, dim.Height);
                Rectangle p = Screen.PrimaryScreen.Bounds;
                g.DrawString(L.T("Zaznacz myszą fragment ekranu. Esc = rezygnacja."), f, Brushes.White, p.X - area.X + 20, p.Y - area.Y + 20);
            }
            Text = L.T("Wycinek");
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            Bounds = area;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            Cursor = Cursors.Cross;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); Activate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Rectangle c = e.ClipRectangle; // na starym komputerze malujemy tylko to, co się zmieniło
            e.Graphics.DrawImage(dim, c, c, GraphicsUnit.Pixel);
            Rectangle s = Rectangle.Intersect(c, sel);
            if (s.Width > 0 && s.Height > 0) e.Graphics.DrawImage(full, s, s, GraphicsUnit.Pixel);
            if (sel.Width > 0 && sel.Height > 0) e.Graphics.DrawRectangle(Pens.Red, sel.X - 1, sel.Y - 1, sel.Width + 1, sel.Height + 1);
        }

        void Mark(Point to)
        {
            Rectangle old = sel;
            sel = Rectangle.Intersect(ClientRectangle, Rectangle.FromLTRB(Math.Min(from.X, to.X), Math.Min(from.Y, to.Y),
                Math.Max(from.X, to.X), Math.Max(from.Y, to.Y)));
            Rectangle dirty = old.Width == 0 || old.Height == 0 ? sel : Rectangle.Union(old, sel);
            dirty.Inflate(3, 3);
            Invalidate(dirty);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { DialogResult = DialogResult.Cancel; return; }
            if (e.Button != MouseButtons.Left) return;
            dragging = true;
            from = e.Location;
            Mark(from);
        }

        protected override void OnMouseMove(MouseEventArgs e) { if (dragging) Mark(e.Location); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!dragging || e.Button != MouseButtons.Left) return;
            dragging = false;
            Mark(e.Location);
            if (sel.Width >= 5 && sel.Height >= 5) DialogResult = DialogResult.OK; // samo kliknięcie nic nie wycina
        }

        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; }

        protected override void Dispose(bool disposing)
        {
            if (disposing) dim.Dispose();
            base.Dispose(disposing);
        }
    }
}
