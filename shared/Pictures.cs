// Obrazy w rozmowie: przygotowanie do wysłania, miniatury i wstawianie do okna rozmowy.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace AgentXP
{
    public static class Pictures
    {
        public const int MaxCount = 4;                  // w jednej wiadomości; razem mieszczą się w ramce protokołu
        public const int MaxBytes = 3 * 1024 * 1024;    // po zakodowaniu base64 poniżej limitu 5 MB
        const int MaxSide = 2000;

        public static Bitmap Scale(Image i, int max)
        {
            double k = Math.Min(1.0, (double)max / Math.Max(i.Width, i.Height));
            Bitmap b = new Bitmap(Math.Max(1, (int)(i.Width * k)), Math.Max(1, (int)(i.Height * k)), PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(Color.White);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(i, new Rectangle(0, 0, b.Width, b.Height), new Rectangle(0, 0, i.Width, i.Height), GraphicsUnit.Pixel);
            }
            return b;
        }

        /// Zrzut dla agenta: mniejszy obraz to szybsze kodowanie na starym komputerze i szybsza odpowiedź modelu.
        public static byte[] ForAgent(Image i)
        {
            using (Bitmap b = Scale(i, 1280)) return Jpeg(b, 80);
        }

        public static byte[] Jpeg(Image i, long quality)
        {
            foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
                if (c.MimeType == "image/jpeg")
                    using (EncoderParameters p = new EncoderParameters(1))
                    {
                        p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                        MemoryStream ms = new MemoryStream();
                        i.Save(ms, c, p);
                        return ms.ToArray();
                    }
            throw new IOException("Brak obsługi JPEG w systemie.");
        }

        /// PNG, a dla dużych zdjęć JPEG.
        public static byte[] Prepare(Image i)
        {
            using (Bitmap b = Scale(i, MaxSide))
            {
                MemoryStream ms = new MemoryStream();
                b.Save(ms, ImageFormat.Png);
                if (ms.Length <= MaxBytes) return ms.ToArray();
                byte[] j = Jpeg(b, 85);
                return j.Length <= MaxBytes ? j : Jpeg(b, 50);
            }
        }

        public static byte[] Thumb(byte[] data)
        {
            using (Image i = Load(data))
            using (Bitmap b = Scale(i, 320)) return Jpeg(b, 80);
        }

        public static Image Load(byte[] data) { return Image.FromStream(new MemoryStream(data)); }

        /// "png", "jpg" albo "" (to nie jest obsługiwany obraz).
        public static string Kind(byte[] b)
        {
            if (b.Length > 8 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G') return "png";
            if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "jpg";
            return "";
        }

        public static bool IsImageFile(string path)
        {
            string e = Path.GetExtension(path).ToLowerInvariant();
            return e == ".png" || e == ".jpg" || e == ".jpeg" || e == ".bmp" || e == ".gif";
        }

        [DllImport("gdiplus.dll")]
        static extern uint GdipEmfToWmfBits(IntPtr emf, uint size, byte[] buffer, int mapMode, int flags);
        [DllImport("gdi32.dll")]
        static extern bool DeleteEnhMetaFile(IntPtr h);

        /// Obraz jako metaplik w RTF, bo pole tekstowe Windows XP nie pokazuje PNG.
        public static string Rtf(Image i)
        {
            Metafile mf;
            using (Graphics screen = Graphics.FromHwnd(IntPtr.Zero))
            {
                IntPtr dc = screen.GetHdc();
                try { mf = new Metafile(new MemoryStream(), dc, new Rectangle(0, 0, i.Width, i.Height), MetafileFrameUnit.Pixel, EmfType.EmfOnly); }
                finally { screen.ReleaseHdc(dc); }
            }
            byte[] wmf;
            using (mf)
            {
                using (Graphics g = Graphics.FromImage(mf)) g.DrawImage(i, new Rectangle(0, 0, i.Width, i.Height));
                IntPtr h = mf.GetHenhmetafile();
                try
                {
                    wmf = new byte[GdipEmfToWmfBits(h, 0, null, 8, 0)]; // 8 = MM_ANISOTROPIC
                    GdipEmfToWmfBits(h, (uint)wmf.Length, wmf, 8, 0);
                }
                finally { DeleteEnhMetaFile(h); }
            }
            if (wmf.Length == 0) throw new IOException("Nie udało się przygotować podglądu.");
            StringBuilder sb = new StringBuilder(wmf.Length * 2 + 200);
            sb.Append(@"{\rtf1\ansi{\pict\wmetafile8\picw").Append(i.Width * 2540 / 96).Append(@"\pich").Append(i.Height * 2540 / 96)
                .Append(@"\picwgoal").Append(i.Width * 15).Append(@"\pichgoal").Append(i.Height * 15).Append(' ');
            foreach (byte b in wmf) sb.Append(b.ToString("x2"));
            return sb.Append("}}").ToString();
        }

        /// Okno z obrazem w pełnej wielkości.
        public static void Show(Control owner, byte[] data)
        {
            using (Image i = Load(data))
            using (Form f = new Form())
            using (PictureBox p = new PictureBox())
            {
                Rectangle area = Screen.FromControl(owner).WorkingArea;
                f.Text = L.T("Obraz (Esc zamyka)");
                f.Icon = App.Icon(32);
                f.ClientSize = new Size(Math.Max(200, Math.Min(i.Width, area.Width - 60)), Math.Max(120, Math.Min(i.Height, area.Height - 80)));
                f.StartPosition = FormStartPosition.CenterParent;
                f.ShowInTaskbar = f.MinimizeBox = false;
                f.KeyPreview = true;
                f.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) f.Close(); };
                p.Dock = DockStyle.Fill;
                p.BackColor = Color.White;
                p.SizeMode = i.Width > f.ClientSize.Width || i.Height > f.ClientSize.Height ? PictureBoxSizeMode.Zoom : PictureBoxSizeMode.CenterImage;
                p.Image = i;
                f.Controls.Add(p);
                f.ShowDialog(owner);
            }
        }
    }

    /// Pole tekstowe, które przed zwykłym wklejeniem sprawdza, czy w schowku jest obraz.
    public class PasteBox : TextBox
    {
        public delegate bool PasteHandler();
        public PasteHandler Pasting; // true = obsłużone

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x302 && Pasting != null && Pasting()) return; // WM_PASTE: Ctrl+V, Shift+Insert i menu
            base.WndProc(ref m);
        }
    }
}
