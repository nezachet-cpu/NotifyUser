using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

// Builds Assets\logo.png and Assets\app.ico from the designer sources
// Assets\notification-logo.png (transparent, any size) and
// Assets\notification-icon.png (square, opaque; corners are cut to a rounded square).
// Usage: MakeAssets.exe <Assets directory>
static class MakeAssets
{
    // Colour step: rounding channels to multiples of 6 removes invisible noise and
    // keeps the embedded images small (the exe must stay around 100-200 KB).
    static int Q = 6;

    static int Main(string[] args)
    {
        string assets = args.Length > 0 ? args[0] : "Assets";
        int logoHeight = 88;
        int[] pngSizes = { 64, 128, 256 };

        // ---- logo: crop to the opaque content (+ small margin) and downscale.
        using (Bitmap src = new Bitmap(Path.Combine(assets, "notification-logo.png")))
        {
            Rectangle box = OpaqueBounds(src, 8);
            int margin = (int)(box.Height * 0.04);
            box.Inflate(margin, margin);
            box.Intersect(new Rectangle(0, 0, src.Width, src.Height));
            int w = (int)Math.Round(box.Width * (double)logoHeight / box.Height);
            using (Bitmap dst = new Bitmap(w, logoHeight, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(dst))
                {
                    g.Clear(Color.Transparent);
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    using (ImageAttributes ia = new ImageAttributes())
                    {
                        ia.SetWrapMode(WrapMode.TileFlipXY);
                        g.DrawImage(src, new Rectangle(0, 0, w, logoHeight), box.X, box.Y, box.Width, box.Height, GraphicsUnit.Pixel, ia);
                    }
                }

                ClearInvisible(dst);
                dst.Save(Path.Combine(assets, "logo.png"), ImageFormat.Png);
                Console.WriteLine("logo.png " + w + "x" + logoHeight + " from " + box + ", " + new FileInfo(Path.Combine(assets, "logo.png")).Length + " bytes");
            }
        }

        // ---- icon: rounded-square mask over the opaque source, then all sizes.
        using (Bitmap src = new Bitmap(Path.Combine(assets, "notification-icon.png")))
        using (Bitmap masked = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(masked))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float r = src.Width * 0.232f;
                using (GraphicsPath path = RoundedRect(new RectangleF(0.5f, 0.5f, src.Width - 1f, src.Height - 1f), r))
                using (TextureBrush brush = new TextureBrush(src))
                {
                    g.FillPath(brush, path);
                }
            }

            int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
            List<byte[]> images = new List<byte[]>();
            foreach (int s in sizes)
            {
                using (Bitmap scaled = Scale(masked, s))
                {
                    bool png = Array.IndexOf(pngSizes, s) >= 0;
                    images.Add(png ? Png(scaled) : Dib(scaled));
                }
            }

            string ico = Path.Combine(assets, "app.ico");
            using (FileStream fs = File.Create(ico))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                bw.Write((ushort)0); bw.Write((ushort)1); bw.Write((ushort)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    bw.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    bw.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    bw.Write((byte)0); bw.Write((byte)0);
                    bw.Write((ushort)1); bw.Write((ushort)32);
                    bw.Write(images[i].Length); bw.Write(offset);
                    offset += images[i].Length;
                }

                foreach (byte[] img in images) bw.Write(img);
            }

            Console.WriteLine("app.ico " + new FileInfo(ico).Length + " bytes");
        }

        return 0;
    }

    static Rectangle OpaqueBounds(Bitmap b, int threshold)
    {
        BitmapData d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        byte[] buf = new byte[d.Stride * b.Height];
        System.Runtime.InteropServices.Marshal.Copy(d.Scan0, buf, 0, buf.Length);
        b.UnlockBits(d);
        int minX = b.Width, minY = b.Height, maxX = -1, maxY = -1;
        for (int y = 0; y < b.Height; y++)
            for (int x = 0; x < b.Width; x++)
                if (buf[y * d.Stride + x * 4 + 3] > threshold)
                {
                    if (x < minX) minX = x; if (x > maxX) maxX = x;
                    if (y < minY) minY = y; if (y > maxY) maxY = y;
                }
        return Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1);
    }

    // Fully transparent pixels keep their garbage RGB in the source; zero them so the PNG compresses well.
    static void ClearInvisible(Bitmap b)
    {
        BitmapData d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        byte[] buf = new byte[d.Stride * b.Height];
        System.Runtime.InteropServices.Marshal.Copy(d.Scan0, buf, 0, buf.Length);
        for (int i = 0; i < buf.Length; i += 4)
            if (buf[i + 3] == 0) { buf[i] = 0; buf[i + 1] = 0; buf[i + 2] = 0; } else if (Q > 1) { for (int k = 0; k < 4; k++) { int v = (buf[i + k] + Q / 2) / Q * Q; buf[i + k] = (byte)(v > 255 ? 255 : v); } }
        System.Runtime.InteropServices.Marshal.Copy(buf, 0, d.Scan0, buf.Length);
        b.UnlockBits(d);
    }

    static Bitmap Scale(Bitmap src, int size)
    {
        // Step down by halves for a sharper small icon.
        Bitmap current = src;
        bool owned = false;
        while (current.Width / 2 >= size * 2)
        {
            Bitmap half = Resize(current, current.Width / 2);
            if (owned) current.Dispose();
            current = half; owned = true;
        }

        Bitmap result = Resize(current, size);
        if (owned) current.Dispose();
        return result;
    }

    static Bitmap Resize(Bitmap src, int size)
    {
        Bitmap dst = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(dst))
        {
            g.Clear(Color.Transparent);
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (ImageAttributes ia = new ImageAttributes())
            {
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(src, new Rectangle(0, 0, size, size), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
            }
        }

        ClearInvisible(dst);
        return dst;
    }

    static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = radius * 2;
        GraphicsPath p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static byte[] Png(Bitmap b)
    {
        using (MemoryStream ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); return ms.ToArray(); }
    }

    static byte[] Dib(Bitmap b)
    {
        int s = b.Width;
        using (MemoryStream ms = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(ms))
        {
            w.Write(40); w.Write(s); w.Write(s * 2); w.Write((ushort)1); w.Write((ushort)32);
            w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            for (int y = s - 1; y >= 0; y--)
                for (int x = 0; x < s; x++)
                {
                    Color c = b.GetPixel(x, y);
                    w.Write(c.B); w.Write(c.G); w.Write(c.R); w.Write(c.A);
                }
            int maskStride = ((s + 31) / 32) * 4;
            for (int y = s - 1; y >= 0; y--)
            {
                byte[] row = new byte[maskStride];
                for (int x = 0; x < s; x++)
                    if (b.GetPixel(x, y).A == 0) row[x / 8] |= (byte)(0x80 >> (x % 8));
                w.Write(row);
            }
            return ms.ToArray();
        }
    }
}




