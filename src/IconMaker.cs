using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

internal static class IconMaker
{
    static GraphicsPath Round(float l, float t, float w, float h, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(l, t, d, d, 180, 90);
        p.AddArc(l + w - d, t, d, d, 270, 90);
        p.AddArc(l + w - d, t + h - d, d, d, 0, 90);
        p.AddArc(l, t + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static Bitmap Render(int size)
    {
        var img = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(img))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.ScaleTransform(size / 256f, size / 256f);

            Color dark = Color.FromArgb(20, 20, 20);
            using (var p = Round(8, 8, 240, 240, 55))
            using (var b = new SolidBrush(dark))
                g.FillPath(b, p);

            using (var cloud = new GraphicsPath())
            {
                cloud.StartFigure();
                cloud.AddBezier(75, 174, 54, 174, 42, 157, 42, 137);
                cloud.AddBezier(42, 137, 42, 117, 56, 101, 75, 99);
                cloud.AddBezier(75, 99, 80, 78, 95, 63, 117, 63);
                cloud.AddBezier(117, 63, 139, 63, 157, 78, 164, 99);
                cloud.AddBezier(164, 99, 189, 94, 209, 112, 209, 135);
                cloud.AddBezier(209, 135, 209, 157, 192, 174, 170, 174);
                cloud.AddLine(170, 174, 75, 174);
                cloud.CloseFigure();
                using (var b = new SolidBrush(Color.White))
                    g.FillPath(b, cloud);
            }

            if (size >= 24)
            {
                using (var pen = new Pen(dark, 8) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(pen, new[] { new PointF(88, 140), new PointF(126, 113), new PointF(166, 140) });
                using (var b = new SolidBrush(dark))
                {
                    foreach (var pt in new[] { new PointF(88, 140), new PointF(126, 113), new PointF(166, 140) })
                        g.FillEllipse(b, pt.X - 10, pt.Y - 10, 20, 20);
                }
            }
            else
            {
                using (var b = new SolidBrush(dark))
                    g.FillEllipse(b, 115, 111, 25, 25);
            }
        }
        return img;
    }

    static int Main(string[] args)
    {
        if (args.Length != 2) return 1;
        var sizes = new[] { 16, 24, 32, 48, 64, 128, 256 };
        var frames = new List<byte[]>();
        foreach (int n in sizes)
        {
            using (var im = Render(n))
            using (var m = new MemoryStream())
            {
                im.Save(m, ImageFormat.Png);
                frames.Add(m.ToArray());
                if (n == 256) im.Save(args[1], ImageFormat.Png);
            }
        }
        using (var stream = File.Create(args[0]))
        using (var w = new BinaryWriter(stream))
        {
            w.Write((ushort)0);
            w.Write((ushort)1);
            w.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
                w.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
                w.Write((byte)0);
                w.Write((byte)0);
                w.Write((ushort)1);
                w.Write((ushort)32);
                w.Write(frames[i].Length);
                w.Write(offset);
                offset += frames[i].Length;
            }
            foreach (var f in frames) w.Write(f);
        }
        return 0;
    }
}
