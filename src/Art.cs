// Draws all DualSense Controller Info App artwork from scratch: the app icon, the Store tiles and the controller in the test window.
// The controller is an original design. Only the button positions match the test window's highlights.
// build-store.ps1 compiles and runs this. Usage: Art.exe <output folder>
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static class Art
{
    static readonly Color Teal = Color.FromArgb(45, 212, 191);

    static void Main(string[] args)
    {
        string root = args[0], assets = Path.Combine(root, "Assets");
        Directory.CreateDirectory(assets);

        Save(Render(925, 630, 925, 630, g => { g.TranslateTransform(-50, -200); Controller(g); }), Path.Combine(root, "controller.png"));
        WriteIco(Path.Combine(root, "app.ico"), new[] { 16, 20, 24, 32, 40, 48, 64, 128, 256 });

        foreach (int size in new[] { 16, 24, 32, 48, 256 })
        {
            Save(Icon(size), Path.Combine(assets, "Square44x44Logo.targetsize-" + size + ".png"));
            Save(Icon(size), Path.Combine(assets, "Square44x44Logo.targetsize-" + size + "_altform-unplated.png"));
        }
        foreach (int scale in new[] { 100, 200 })
        {
            Save(Icon(44 * scale / 100), Path.Combine(assets, "Square44x44Logo.scale-" + scale + ".png"));
            Save(Icon(50 * scale / 100), Path.Combine(assets, "StoreLogo.scale-" + scale + ".png"));
            Save(Tile(150 * scale / 100, 150 * scale / 100), Path.Combine(assets, "Square150x150Logo.scale-" + scale + ".png"));
            Save(Tile(310 * scale / 100, 150 * scale / 100), Path.Combine(assets, "Wide310x150Logo.scale-" + scale + ".png"));
        }
        Save(Icon(300), Path.Combine(root, "store-logo-300.png"));
    }

    // Draws at four times the size and shrinks it, which gives smooth edges.
    static Bitmap Render(int width, int height, float unitsWide, float unitsHigh, Action<Graphics> draw)
    {
        int over = width > 600 ? 2 : 4;
        using (var large = new Bitmap(width * over, height * over, PixelFormat.Format32bppPArgb))
        {
            using (Graphics g = Graphics.FromImage(large))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(large.Width / unitsWide, large.Height / unitsHigh);
                draw(g);
            }
            var result = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(result))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(large, new Rectangle(0, 0, width, height));
            }
            return result;
        }
    }

    static void Save(Bitmap b, string path) { using (b) b.Save(path, ImageFormat.Png); }

    static GraphicsPath Round(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        p.AddArc(x, y, 2 * r, 2 * r, 180, 90);
        p.AddArc(x + w - 2 * r, y, 2 * r, 2 * r, 270, 90);
        p.AddArc(x + w - 2 * r, y + h - 2 * r, 2 * r, 2 * r, 0, 90);
        p.AddArc(x, y + h - 2 * r, 2 * r, 2 * r, 90, 90);
        p.CloseFigure();
        return p;
    }

    // ---- Icon: a gamepad with a heartbeat line, on a 256-unit square ----

    static Bitmap Icon(int size)
    {
        return Render(size, size, 256, 256, g =>
        {
            using (GraphicsPath back = Round(6, 6, 244, 244, 56))
            using (var fill = new LinearGradientBrush(new Point(0, 0), new Point(256, 256), Color.FromArgb(46, 38, 110), Color.FromArgb(14, 116, 144)))
                g.FillPath(fill, back);
            Pad(g, size <= 24);
        });
    }

    static Bitmap Tile(int width, int height)
    {
        return Render(width, height, 256f * width / height, 256, g =>
        {
            g.TranslateTransform((256f * width / height - 256) / 2 + 38, 38);
            g.ScaleTransform(0.7f, 0.7f);
            Pad(g, false);
        });
    }

    static void Pad(Graphics g, bool simple)
    {
        using (var body = new GraphicsPath())
        {
            body.AddBezier(78, 72, 100, 66, 156, 66, 178, 72);
            body.AddBezier(178, 72, 218, 78, 238, 150, 232, 184);
            body.AddBezier(232, 184, 226, 208, 200, 206, 186, 186);
            body.AddBezier(186, 186, 176, 170, 168, 164, 156, 164);
            body.AddLine(156, 164, 100, 164);
            body.AddBezier(100, 164, 88, 164, 80, 170, 70, 186);
            body.AddBezier(70, 186, 56, 206, 30, 208, 24, 184);
            body.AddBezier(24, 184, 18, 150, 38, 78, 78, 72);
            body.CloseFigure();
            g.FillPath(Brushes.White, body);
        }
        PointF[] beat = { new PointF(46, 120), new PointF(92, 120), new PointF(108, 90), new PointF(132, 150), new PointF(148, 120), new PointF(210, 120) };
        using (var pen = new Pen(Color.FromArgb(13, 148, 136), simple ? 20 : 13) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLines(pen, beat);
    }

    static void WriteIco(string path, int[] sizes)
    {
        var images = new List<byte[]>();
        foreach (int n in sizes)
            using (Bitmap b = Icon(n))
            using (var m = new MemoryStream())
            {
                if (n >= 128) b.Save(m, ImageFormat.Png);
                else
                {
                    var w = new BinaryWriter(m);
                    w.Write(40); w.Write(n); w.Write(n * 2); w.Write((short)1); w.Write((short)32);
                    w.Write(0); w.Write(n * n * 4);
                    for (int i = 0; i < 4; i++) w.Write(0);
                    for (int y = n - 1; y >= 0; y--) for (int x = 0; x < n; x++) w.Write(b.GetPixel(x, y).ToArgb());
                    w.Write(new byte[(n + 31) / 32 * 4 * n]);
                }
                images.Add(m.ToArray());
            }
        using (var w = new BinaryWriter(File.Create(path)))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)sizes[i]); w.Write((byte)sizes[i]);   // 256 is stored as 0
                w.Write((short)0); w.Write((short)1); w.Write((short)32);
                w.Write(images[i].Length); w.Write(offset);
                offset += images[i].Length;
            }
            foreach (byte[] image in images) w.Write(image);
        }
    }

    // ---- Controller for the test window, in the coordinates that Tester.cs uses ----

    static void Controller(Graphics g)
    {
        // Shoulder buttons, partly behind the body
        foreach (float x in new[] { 155f, 741f })
            using (GraphicsPath p = Round(x, 212, 128, 60, 16))
            using (var b = new SolidBrush(Color.FromArgb(94, 104, 130))) g.FillPath(b, p);

        using (var body = new GraphicsPath())
        {
            body.AddLine(330, 212, 694, 212);
            body.AddBezier(694, 212, 750, 212, 780, 246, 824, 248);
            body.AddBezier(824, 248, 900, 254, 926, 330, 946, 430);
            body.AddBezier(946, 430, 972, 560, 984, 690, 954, 772);
            body.AddBezier(954, 772, 934, 826, 878, 830, 848, 784);
            body.AddBezier(848, 784, 802, 712, 774, 634, 700, 630);
            body.AddLine(700, 630, 324, 630);
            body.AddBezier(324, 630, 250, 634, 222, 712, 176, 784);
            body.AddBezier(176, 784, 146, 830, 90, 826, 70, 772);
            body.AddBezier(70, 772, 40, 690, 52, 560, 78, 430);
            body.AddBezier(78, 430, 98, 330, 124, 254, 200, 248);
            body.AddBezier(200, 248, 244, 246, 274, 212, 330, 212);
            body.CloseFigure();
            using (var fill = new LinearGradientBrush(new Point(0, 205), new Point(0, 830), Color.FromArgb(84, 94, 122), Color.FromArgb(46, 52, 70))) g.FillPath(fill, body);
            using (var edge = new Pen(Color.FromArgb(122, 134, 166), 4)) g.DrawPath(edge, body);
        }

        // Touch area with a heartbeat line
        using (GraphicsPath p = Round(342, 221, 340, 190, 22))
        using (var b = new SolidBrush(Color.FromArgb(38, 43, 58)))
        using (var edge = new Pen(Teal, 3)) { g.FillPath(b, p); g.DrawPath(edge, p); }
        using (var pen = new Pen(Color.FromArgb(90, Teal), 6) { LineJoin = LineJoin.Round })
            g.DrawLines(pen, new[] { new PointF(380, 316), new PointF(470, 316), new PointF(494, 270), new PointF(530, 362), new PointF(554, 316), new PointF(644, 316) });

        // Direction pad: four separate rounded keys
        float[,] keys = { { 216, 337, 50, 54 }, { 216, 434, 50, 54 }, { 169, 385, 54, 50 }, { 266, 385, 54, 50 } };
        for (int i = 0; i < 4; i++)
            using (GraphicsPath p = Round(keys[i, 0] - keys[i, 2] / 2, keys[i, 1] - keys[i, 3] / 2, keys[i, 2], keys[i, 3], 14))
            using (var b = new SolidBrush(Color.FromArgb(28, 32, 44))) g.FillPath(b, p);

        // Action buttons: plain coloured discs, no symbols
        Disc(g, 806, 317, 30, Color.FromArgb(251, 191, 36));
        Disc(g, 873, 385, 30, Color.FromArgb(251, 113, 133));
        Disc(g, 806, 452, 30, Teal);
        Disc(g, 739, 385, 30, Color.FromArgb(167, 139, 250));

        // Small buttons: two pills at the top, centre button and mute
        foreach (float x in new[] { 291f, 733f }) Pill(g, x, 284, 24, 42);
        Pill(g, 512, 510, 54, 46);
        using (var pen = new Pen(Teal, 5)) g.DrawEllipse(pen, 500, 498, 24, 24);
        Pill(g, 512, 566, 46, 15);

        foreach (float x in new[] { 363f, 661f })
        {
            Disc(g, x, 516, 65, Color.FromArgb(28, 32, 44));
            using (var pen = new Pen(Teal, 4)) g.DrawEllipse(pen, x - 62, 516 - 62, 124, 124);
            Disc(g, x, 516, 42, Color.FromArgb(62, 70, 92));
        }
    }

    static void Disc(Graphics g, float x, float y, float r, Color c) { using (var b = new SolidBrush(c)) g.FillEllipse(b, x - r, y - r, 2 * r, 2 * r); }

    static void Pill(Graphics g, float x, float y, float w, float h)
    {
        using (GraphicsPath p = Round(x - w / 2, y - h / 2, w, h, Math.Min(w, h) / 2 - 0.5f))
        using (var b = new SolidBrush(Color.FromArgb(28, 32, 44))) g.FillPath(b, p);
    }
}
