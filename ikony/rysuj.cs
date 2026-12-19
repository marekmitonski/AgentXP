// Rysuje ikony programów: stary monitor z buzią robota. Jasny = klient, ciemny = serwer.
// csc ikony\rysuj.cs, potem rysuj.exe ikony
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static class Rysuj
{
    static GraphicsPath Round(float x, float y, float w, float h, float r)
    {
        GraphicsPath p = new GraphicsPath();
        p.AddArc(x, y, 2 * r, 2 * r, 180, 90); p.AddArc(x + w - 2 * r, y, 2 * r, 2 * r, 270, 90);
        p.AddArc(x + w - 2 * r, y + h - 2 * r, 2 * r, 2 * r, 0, 90); p.AddArc(x, y + h - 2 * r, 2 * r, 2 * r, 90, 90);
        p.CloseFigure();
        return p;
    }

    static void Fill(Graphics g, GraphicsPath p, Color top, Color bottom)
    {
        RectangleF b = p.GetBounds();
        b.Inflate(1, 1);
        using (LinearGradientBrush br = new LinearGradientBrush(b, top, bottom, 90f)) g.FillPath(br, p);
    }

    static Color C(int rgb) { return Color.FromArgb(255, Color.FromArgb(rgb)); }

    static Bitmap Draw(int size, bool server)
    {
        const int K = 4; // większy rysunek i zmniejszenie dają gładkie krawędzie
        using (Bitmap big = new Bitmap(size * K, size * K, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(big))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(size * K / 64f, size * K / 64f); // dalej współrzędne 0-64
                bool small = size <= 20;
                Color edge = server ? C(0x1B2430) : C(0x6B5F49);
                float pen = small ? 3.6f : 2.2f;
                using (Pen e = new Pen(edge, pen))
                {
                    // antenka
                    using (Pen a = new Pen(edge, small ? 5 : 3)) g.DrawLine(a, 32, 13, 32, 6);
                    float r = small ? 5.5f : 4.5f;
                    using (Brush b = new SolidBrush(C(0xFF8A1F))) g.FillEllipse(b, 32 - r, 6.5f - r, 2 * r, 2 * r);
                    // podstawa
                    using (GraphicsPath p = Round(17, 50, 30, 10.5f, 3)) { Fill(g, p, server ? C(0x4A596B) : C(0xD8CBAE), server ? C(0x2B3746) : C(0xB5A684)); g.DrawPath(e, p); }
                    // obudowa
                    using (GraphicsPath p = Round(4, 12, 56, 41, 8)) { Fill(g, p, server ? C(0x6B7D92) : C(0xFBF4E2), server ? C(0x3A4858) : C(0xD6C8A8)); g.DrawPath(e, p); }
                }
                // ekran
                using (GraphicsPath p = Round(small ? 9.5f : 10.5f, small ? 17.5f : 18.5f, small ? 45 : 43, small ? 30 : 28, 5))
                    Fill(g, p, server ? C(0x1FA36B) : C(0x3C8DF0), server ? C(0x0B5C3B) : C(0x1246A8));
                // buzia
                using (Brush w = new SolidBrush(Color.White))
                {
                    float ew = small ? 6.5f : 5.5f, eh = small ? 10 : 9;
                    g.FillEllipse(w, 23 - ew / 2, 23, ew, eh);
                    g.FillEllipse(w, 41 - ew / 2, 23, ew, eh);
                }
                using (Pen s = new Pen(Color.White, small ? 4 : 2.8f))
                {
                    s.StartCap = s.EndCap = LineCap.Round;
                    g.DrawArc(s, 24, 29.5f, 16, 11.5f, 20, 140);
                }
            }
            Bitmap r2 = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(r2))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(big, new Rectangle(0, 0, size, size), 0, 0, big.Width, big.Height, GraphicsUnit.Pixel);
            }
            return r2;
        }
    }

    /// Obraz ikony jako DIB. 8 bitów (paleta 6x6x6) jest dla Windows 98-2000, które nie znają przezroczystości 32-bitowej.
    static byte[] Dib(Bitmap b, bool full)
    {
        int n = b.Width, maskRow = (n + 31) / 32 * 4, row = full ? n * 4 : (n + 3) / 4 * 4;
        MemoryStream ms = new MemoryStream();
        BinaryWriter w = new BinaryWriter(ms);
        w.Write(40); w.Write(n); w.Write(2 * n); w.Write((short)1); w.Write((short)(full ? 32 : 8)); w.Write(0); w.Write((row + maskRow) * n);
        w.Write(0); w.Write(0); w.Write(0); w.Write(0);
        if (!full)
            for (int i = 0; i < 256; i++)
            {
                int gray = (i - 216) * 255 / 39;
                if (i < 216) { w.Write((byte)(i % 6 * 51)); w.Write((byte)(i / 6 % 6 * 51)); w.Write((byte)(i / 36 * 51)); } else { w.Write((byte)gray); w.Write((byte)gray); w.Write((byte)gray); }
                w.Write((byte)0);
            }
        for (int y = n - 1; y >= 0; y--)
            for (int x = 0; x < row / (full ? 4 : 1); x++)
            {
                Color c = x < n ? b.GetPixel(x, y) : Color.Black;
                if (full) w.Write(c.ToArgb());
                else w.Write((byte)(x >= n || c.A < 128 ? 0 : (c.R + 25) / 51 * 36 + (c.G + 25) / 51 * 6 + (c.B + 25) / 51));
            }
        for (int y = n - 1; y >= 0; y--)
        {
            byte[] m = new byte[maskRow];
            for (int x = 0; x < n; x++) if (b.GetPixel(x, y).A < (full ? 1 : 128)) m[x / 8] |= (byte)(0x80 >> x % 8);
            w.Write(m);
        }
        return ms.ToArray();
    }

    static void Save(string file, bool server)
    {
        List<byte[]> data = new List<byte[]>();
        List<int[]> info = new List<int[]>(); // rozmiar, bity
        foreach (int bits in new int[] { 8, 32 })
            foreach (int n in new int[] { 16, 20, 24, 32, 48, 64, 256 })
            {
                if (bits == 8 && n != 16 && n != 32 && n != 48) continue;
                using (Bitmap b = Draw(n, server))
                    if (n < 256) data.Add(Dib(b, bits == 32));
                    else { MemoryStream ms = new MemoryStream(); b.Save(ms, ImageFormat.Png); data.Add(ms.ToArray()); }
                info.Add(new int[] { n, bits });
            }
        using (BinaryWriter w = new BinaryWriter(File.Create(file)))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)data.Count);
            int at = 6 + 16 * data.Count;
            for (int i = 0; i < data.Count; i++)
            {
                w.Write((byte)info[i][0]); w.Write((byte)info[i][0]); w.Write((short)0); w.Write((short)1); w.Write((short)info[i][1]);
                w.Write(data[i].Length); w.Write(at);
                at += data[i].Length;
            }
            foreach (byte[] d in data) w.Write(d);
        }
    }

    static void Main(string[] a)
    {
        Save(Path.Combine(a[0], "klient.ico"), false);
        Save(Path.Combine(a[0], "serwer.ico"), true);
        using (Bitmap b = Draw(128, false)) b.Save(Path.Combine(a[0], "klient.png"));
        using (Bitmap b = Draw(128, true)) b.Save(Path.Combine(a[0], "serwer.png"));
    }
}
