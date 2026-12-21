// Wspólny wygląd okien: płaskie przyciski, jasne tło, główne przyciski w kolorze programu (klient niebieski, serwer zielony).
// Tylko zwykłe właściwości WinForms, więc działa tak samo od Windows 98 do 11.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AgentXP
{
    public static class Theme
    {
        public static Color Accent = C(0x2F6FDB); // serwer ustawia zielony
        public static readonly Color Back = C(0xF3F4F6), Surface = Color.White, Line = C(0xD3D8DF), Text = C(0x1F2328),
            Muted = C(0x6B7280), Danger = C(0xC0392B), Good = C(0x1E8A5A), Hover = C(0xEDF0F4), Pressed = C(0xE1E5EB);
        const string PrimaryTag = "primary";

        static Color C(int rgb) { return Color.FromArgb(255, Color.FromArgb(rgb)); }

        static Color Darker(Color c, double k) { return Color.FromArgb((int)(c.R * k), (int)(c.G * k), (int)(c.B * k)); }

        /// Styl dla okna i wszystkiego w środku. Wołać po dodaniu kontrolek.
        public static void Apply(Control root)
        {
            Style(root);
            foreach (Control c in root.Controls) Apply(c);
        }

        static void Style(Control c)
        {
            Button b = c as Button;
            if (b != null) { if (!PrimaryTag.Equals(b.Tag)) Plain(b); return; }
            TextBoxBase t = c as TextBoxBase;
            if (t != null)
            {
                t.BorderStyle = BorderStyle.FixedSingle;
                if (t.ReadOnly) t.BackColor = Surface;
                return;
            }
            if (c is ListView) { ((ListView)c).BorderStyle = BorderStyle.FixedSingle; return; }
            TabPage p = c as TabPage;
            if (p != null) { p.UseVisualStyleBackColor = false; p.BackColor = Back; return; }
            if ((c is Form || c is Panel || c is UserControl) && c.BackColor == SystemColors.Control) c.BackColor = Back;
            if ((c is Label || c is CheckBox) && c.ForeColor == SystemColors.ControlText) c.ForeColor = Text;
        }

        public static void Plain(Button b)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.UseVisualStyleBackColor = false;
            b.BackColor = Surface;
            if (b.ForeColor == SystemColors.ControlText) b.ForeColor = Text;
            b.FlatAppearance.BorderColor = Line;
            b.FlatAppearance.MouseOverBackColor = Hover;
            b.FlatAppearance.MouseDownBackColor = Pressed;
        }

        /// Najważniejszy przycisk w oknie, w kolorze programu. Wyłączony wygląda jak zwykły.
        public static void Primary(Button b)
        {
            b.Tag = PrimaryTag;
            b.FlatStyle = FlatStyle.Flat;
            b.UseVisualStyleBackColor = false;
            EventHandler paint = delegate
            {
                b.BackColor = b.Enabled ? Accent : Pressed;
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderColor = b.Enabled ? Accent : Line;
                b.FlatAppearance.MouseOverBackColor = Darker(Accent, 0.9);
                b.FlatAppearance.MouseDownBackColor = Darker(Accent, 0.8);
            };
            b.EnabledChanged += paint;
            paint(null, null);
        }

        /// Biały pasek na górze okna z cienką linią pod spodem.
        public static Panel Header(int height)
        {
            Panel p = new Panel();
            p.Height = height;
            p.BackColor = Surface;
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Line)) e.Graphics.DrawLine(pen, 0, p.Height - 1, p.Width, p.Height - 1);
            };
            return p;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref RECT r);

        /// Margines wewnątrz pola rozmowy, żeby tekst nie dotykał ramki.
        public static void Pad(RichTextBox box, int x, int y)
        {
            EventHandler set = delegate
            {
                if (!box.IsHandleCreated) return;
                RECT r = new RECT();
                r.Left = x; r.Top = y; r.Right = Math.Max(x + 10, box.ClientSize.Width - x); r.Bottom = Math.Max(y + 10, box.ClientSize.Height - y);
                SendMessage(box.Handle, 0xB3, IntPtr.Zero, ref r); // EM_SETRECT
            };
            box.HandleCreated += set;
            box.Resize += set;
        }
    }
}
