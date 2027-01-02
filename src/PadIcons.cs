// The list of mouse controls, with a drawn icon for each button and touchpad gesture.
// Used by the settings window and by the on-screen list.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Text;
using System.Windows.Forms;

static class ControlList
{
    public const int Width = 832, Height = 512;
    const int TextLeft = 112, TextWidth = 290, HeadingHeight = 32, RowHeight = 31, LeastRowHeight = 24, MostRowHeight = 46;

    public static bool Grid;   // lines between the rows and the columns, which makes them easier to follow
    public static Profile Map = Profile.Make(false);   // the list shows what this profile does

    class Part { public string Title; public readonly List<string[]> Rows = new List<string[]>(); }

    // Icons are in braces.
    static List<Part> Parts()
    {
        Profile p = Map;
        var mouse = new Part { Title = "Mouse" };
        var media = new Part { Title = "Media" };
        var keyboard = new Part { Title = "Keyboard" };
        var other = new Part { Title = "Windows and this app" };
        AddStick(mouse, p.LeftStick, "{Left stick}");
        AddStick(mouse, p.RightStick, "{Right stick}");
        for (int a = 1; a < Profile.Names.Length; a++)
        {
            var action = (PadAction)a;
            Part part = action <= PadAction.ScrollDown ? mouse : action <= PadAction.FullScreen ? media : action <= PadAction.Forward ? keyboard : other;
            string icons = "";
            int count = 0;
            for (int b = 0; b < Profile.Buttons; b++)
            {
                if (p.Actions[b] != action) continue;
                if (count == 2) { part.Rows.Add(new[] { icons, Profile.Names[a] }); icons = ""; count = 0; }   // two fit in front of the text
                icons += (count++ == 0 ? "{" : " or {") + PadIcons.Name((PadButton)b) + "}";
            }
            if (count > 0) part.Rows.Add(new[] { icons, Profile.Names[a] });
        }
        keyboard.Rows.Add(new[] { "{D-pad} or {Left stick}", "While open: choose keys, Cross types" });
        var touch = new Part { Title = "Touchpad" };
        touch.Rows.Add(new[] { "{Slide}", "Slide: move the pointer" });
        touch.Rows.Add(new[] { "{Tap}", "Tap: left click" });
        touch.Rows.Add(new[] { "{Two-finger tap}", "Two-finger tap: right click" });
        touch.Rows.Add(new[] { "{Two-finger slide}", "Two-finger slide: scroll" });
        touch.Rows.Add(new[] { "{Pinch}", "Pinch: zoom in/out" });
        touch.Rows.Add(new[] { "{Tap and slide}", "Double tap and hold: drag" });
        var screen = new Part { Title = "On screen" };
        if (p.Media && p[PadButton.L3] == PadAction.None) screen.Rows.Add(new[] { "{L3}", "Show or hide the media bar" });
        screen.Rows.Add(new[] { "{L3} + {R3}", "Press together: controls overlay on or off" });
        screen.Rows.Add(new[] { "{D-pad}", "Up or down: resize the controls overlay" });
        screen.Rows.Add(new[] { "{Create}", "Hold: next profile" });
        var all = new List<Part> { mouse, media, keyboard, other, touch, screen };
        all.RemoveAll(x => x.Rows.Count == 0);
        return all;
    }

    static void AddStick(Part part, StickUse use, string icon)
    {
        if (use != StickUse.Nothing) part.Rows.Add(new[] { icon, use == StickUse.Pointer ? "Move the pointer" : "Scroll in any direction" });
    }

    // Draws the list in two columns of about the same height. The rows come closer together when there are many.
    // With more room than usual they get further apart.
    public static void Draw(Graphics g, float left, float top, float width = Width, float height = Height)
    {
        float columnWidth = width / 2 + 8;
        var lines = new List<string[]>();          // a heading has no second part
        var titles = new List<string>();           // the heading above each line
        foreach (Part p in Parts())
        {
            lines.Add(new[] { p.Title, null });
            titles.Add(p.Title);
            foreach (string[] r in p.Rows) { lines.Add(r); titles.Add(p.Title); }
        }
        int split = 0;
        float row = height > Height ? MostRowHeight : RowHeight, best = float.MaxValue;
        for (; row >= LeastRowHeight; row--)
        {
            best = float.MaxValue;
            for (int i = 1; i < lines.Count; i++)
            {
                if (lines[i - 1][1] == null) continue;   // no heading alone at the bottom
                float a = Tall(lines, 0, i, row), b = Tall(lines, i, lines.Count, row) + (lines[i][1] == null ? 0 : HeadingHeight);
                if (Math.Max(a, b) + (lines[i][1] == null ? 0 : 20) < best) { best = Math.Max(a, b) + (lines[i][1] == null ? 0 : 20); split = i; }
            }
            if (Math.Max(Tall(lines, 0, split, row), Tall(lines, split, lines.Count, row) + (lines[split][1] == null ? 0 : HeadingHeight)) <= height) break;
        }
        row = Math.Max(row, LeastRowHeight);

        using (var heading = new Font("Arial", 15, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var body = new Font("Arial", 15, GraphicsUnit.Pixel))
        using (var middle = new StringFormat { LineAlignment = StringAlignment.Center })
        {
            Action<string, float, float> title = (words, left2, y2) =>
            {
                using (Theme.At(y2 + 17)) using (var blue = new SolidBrush(Theme.Heading)) g.DrawString(words, heading, blue, left2 - 3, y2 + 8);
            };
            Action<float, float> under = (left2, y2) =>
            {
                if (Grid) using (Theme.At(y2)) using (var line = new Pen(Theme.Track, 1.2f)) g.DrawLine(line, left2 - 4, y2, left2 + columnWidth - 28, y2);
            };
            float x = left, y = top, lowest = top;
            for (int i = 0; i < lines.Count; i++)
            {
                if (i == split)
                {
                    x += columnWidth;
                    y = top;
                    if (lines[i][1] != null) { title(titles[i], x, y); y += HeadingHeight; under(x, y); }
                }
                if (lines[i][1] == null)
                {
                    title(lines[i][0], x, y);
                    y += HeadingHeight;
                    under(x, y);
                    continue;
                }
                using (Theme.At(y + row / 2))
                using (var grey = new SolidBrush(Theme.Dim))
                using (var text = new SolidBrush(Theme.Text))
                {
                    PadIcons.DrawLine(g, lines[i][0], body, grey, x, y + row / 2);
                    g.DrawString(lines[i][1], body, text, new RectangleF(x + TextLeft, y, TextWidth + 20, row), middle);
                }
                y += row;
                under(x, y);
                lowest = Math.Max(lowest, y);
            }
            if (Grid) using (Brush down = Theme.Ink(() => Theme.Track)) using (var line = new Pen(down, 1.2f)) g.DrawLine(line, left + columnWidth - 16, top + 4, left + columnWidth - 16, lowest);
        }
    }

    static float Tall(List<string[]> lines, int from, int to, float row)
    {
        float tall = 0;
        for (int i = from; i < to; i++) tall += lines[i][1] == null ? HeadingHeight : row;
        return tall;
    }

    // The same list in words, for screen readers.
    public static string Words()
    {
        var text = new StringBuilder();
        foreach (Part p in Parts())
            foreach (string[] r in p.Rows) text.Append(r[0].Replace("{", "").Replace("}", "")).Append(": ").Append(r[1]).Append(". ");
        return text.ToString();
    }
}

class ControlListView : Control
{
    readonly float scale;

    public ControlListView(float scale)
    {
        this.scale = scale;
        AccessibleRole = AccessibleRole.StaticText;
        TabStop = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        SetStyle(ControlStyles.Selectable, false);
        ShowProfile();
        Size = new Size((int)(ControlList.Width * scale), (int)(ControlList.Height * scale));
    }

    public void ShowProfile() { AccessibleName = ControlList.Words(); Invalidate(); }

    protected override void OnPaintBackground(PaintEventArgs e) { if (Theme.CardsFade) Theme.PaintBehind(e.Graphics, this); else base.OnPaintBackground(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (Theme.In(this, scale))
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.AntiAlias;
            e.Graphics.ScaleTransform(scale, scale);
            ControlList.Draw(e.Graphics, 0, 0, Width / scale, Height / scale);
        }
    }
}

// Simple drawings, made here from lines and circles.
static class PadIcons
{
    public const int Height = 26;
    public const string SticksHint = "{L3} + {R3} Press together to see the controls";
    public const string SticksBar = "{L3} + {R3} See the controls while mouse is on";   // in the main window

    // Draws text with icon names in braces, with its middle at "centreY". Returns the width.
    public static float DrawLine(Graphics g, string line, Font font, Brush ink, float x, float centreY, bool outlined = false)
    {
        float start = x;
        foreach (string part in line.Split('{', '}'))
        {
            if (part == "") continue;
            if (line.Contains("{" + part + "}")) { x += Draw(g, part, x, centreY - Height / 2f); continue; }
            SizeF size = g.MeasureString(part.Trim(), font);
            if (outlined) using (var format = new StringFormat(StringFormatFlags.NoWrap)) Theme.Write(g, part.Trim(), font, Theme.Text, new RectangleF(x + 1, centreY - size.Height / 2 - 0.5f, size.Width + 20, size.Height + 2), format);
            else g.DrawString(part.Trim(), font, ink, x + 1, centreY - size.Height / 2 - 0.5f);
            x += size.Width + 2;
        }
        return x - start;
    }

    // The name of a button's icon.
    public static string Name(PadButton b)
    {
        return b <= PadButton.Left ? "D-pad " + b.ToString().ToLowerInvariant() : b == PadButton.Touchpad ? "Press" : b.ToString();
    }

    static Color Pressed { get { return Theme.Primary; } }

    // Draws an icon and returns the width it takes.
    public static float Draw(Graphics g, string name, float x, float y)
    {
        GraphicsState saved = g.Save();
        g.TranslateTransform(x, y);
        float width;
        using (var fill = new SolidBrush(Theme.Key))
        using (var edge = new Pen(Theme.KeyEdge, 1.3f))
        using (var light = new Pen(Theme.Text, 2) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            switch (name)
            {
                case "Triangle": case "Circle": case "Cross": case "Square":
                    width = 26;
                    g.FillEllipse(fill, 1, 1, 24, 24);
                    g.DrawEllipse(edge, 1, 1, 24, 24);
                    Shape(g, name);
                    break;
                case "L1": case "R1":
                    width = 34;
                    using (GraphicsPath p = Box(1, 5, 32, 16, 6, 6)) { g.FillPath(fill, p); g.DrawPath(edge, p); }
                    Letters(g, name, 17, 13, 12, Theme.Text);
                    break;
                case "L2": case "R2":
                    width = 34;
                    using (GraphicsPath p = Box(3, 1, 28, 24, 20, 6)) { g.FillPath(fill, p); g.DrawPath(edge, p); }
                    Letters(g, name, 17, 13, 12, Theme.Text);
                    break;
                case "Left stick": case "Right stick":
                    width = 26;
                    g.DrawEllipse(edge, 1, 1, 24, 24);
                    g.FillEllipse(fill, 5, 5, 16, 16);
                    g.DrawEllipse(edge, 5, 5, 16, 16);
                    Letters(g, name.Substring(0, 1), 13, 13, 11, Theme.Text);
                    break;
                case "L3": case "R3":   // a stick pressed in
                    width = 26;
                    using (var pressed = new SolidBrush(Pressed)) g.FillEllipse(pressed, 1, 1, 24, 24);
                    g.DrawEllipse(edge, 1, 1, 24, 24);
                    Letters(g, name, 13, 13, 11, Color.White);
                    break;
                case "PS":   // only letters: the real symbol is a trademark
                    width = 26;
                    g.FillEllipse(fill, 1, 1, 24, 24);
                    g.DrawEllipse(edge, 1, 1, 24, 24);
                    Letters(g, name, 13, 13, 11, Theme.Text);
                    break;
                case "D-pad": case "D-pad up": case "D-pad right": case "D-pad down": case "D-pad left":
                    width = 26;
                    using (var p = new GraphicsPath())
                    {
                        p.AddPolygon(new[] { new PointF(9, 1), new PointF(17, 1), new PointF(17, 9), new PointF(25, 9), new PointF(25, 17), new PointF(17, 17),
                            new PointF(17, 25), new PointF(9, 25), new PointF(9, 17), new PointF(1, 17), new PointF(1, 9), new PointF(9, 9) });
                        g.FillPath(fill, p);
                        g.DrawPath(edge, p);
                    }
                    using (var arrow = new SolidBrush(Theme.Text))
                    using (var faint = new SolidBrush(Theme.KeyEdge))
                        for (int i = 0; i < 4; i++)
                        {
                            bool lit = name == "D-pad" || name == "D-pad " + new[] { "up", "right", "down", "left" }[i];
                            g.FillPolygon(lit ? arrow : faint, new[] { new PointF(13, 3.5f), new PointF(16, 7.5f), new PointF(10, 7.5f) });
                            g.TranslateTransform(13, 13);
                            g.RotateTransform(90);
                            g.TranslateTransform(-13, -13);
                        }
                    break;
                case "Options":
                    width = 26;
                    using (GraphicsPath p = Box(6, 1, 14, 24, 12, 12)) { g.FillPath(fill, p); g.DrawPath(edge, p); }
                    for (int i = 0; i < 3; i++) g.DrawLine(light, 10, 9 + i * 4, 16, 9 + i * 4);
                    break;
                case "Mute":   // a wide, flat button with a crossed-out microphone
                    width = 36;
                    using (GraphicsPath p = Box(1, 5, 34, 16, 14, 14)) { g.FillPath(fill, p); g.DrawPath(edge, p); }
                    using (GraphicsPath p = Box(16, 7.5f, 4, 6.5f, 4, 4)) g.DrawPath(light, p);
                    g.DrawArc(light, 14, 8.5f, 8, 7.5f, 0, 180);
                    g.DrawLine(light, 18, 16, 18, 18.3f);
                    g.DrawLine(light, 12.5f, 18, 23.5f, 7.5f);
                    break;
                case "Create":
                    width = 26;
                    using (GraphicsPath p = Box(6, 1, 14, 24, 12, 12)) { g.FillPath(fill, p); g.DrawPath(edge, p); }
                    g.DrawLine(light, 13, 10.3f, 13, 14.3f);
                    g.DrawLine(light, 9.5f, 12.3f, 11, 15.8f);
                    g.DrawLine(light, 16.5f, 12.3f, 15, 15.8f);
                    break;
                default:
                    width = 44;
                    Touchpad(g, name, fill, edge, light);
                    break;
            }
        }
        g.Restore(saved);
        return width;
    }

    static void Shape(Graphics g, string name)
    {
        Color color = name == "Triangle" ? (Theme.Dark ? Color.FromArgb(80, 215, 175) : Color.FromArgb(0, 145, 110))
            : name == "Circle" ? (Theme.Dark ? Color.FromArgb(245, 115, 115) : Color.FromArgb(215, 60, 65))
            : name == "Cross" ? (Theme.Dark ? Color.FromArgb(130, 170, 250) : Color.FromArgb(50, 100, 210))
            : Theme.Dark ? Color.FromArgb(230, 150, 210) : Color.FromArgb(190, 70, 160);
        using (var pen = new Pen(color, 2.2f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            if (name == "Triangle") g.DrawPolygon(pen, new[] { new PointF(13, 6), new PointF(19, 16.5f), new PointF(7, 16.5f) });
            else if (name == "Circle") g.DrawEllipse(pen, 7.5f, 7.5f, 11, 11);
            else if (name == "Square") g.DrawRectangle(pen, 8, 8, 10, 10);
            else { g.DrawLine(pen, 8.5f, 8.5f, 17.5f, 17.5f); g.DrawLine(pen, 17.5f, 8.5f, 8.5f, 17.5f); }
        }
    }

    static void Touchpad(Graphics g, string gesture, Brush fill, Pen edge, Pen light)
    {
        using (GraphicsPath p = Box(1, 1, 42, 24, 8, 12))
        {
            g.FillPath(fill, p);
            if (gesture == "Press") using (var pressed = new SolidBrush(Pressed)) g.FillPath(pressed, p);
            g.DrawPath(edge, p);
        }
        switch (gesture)
        {
            case "Slide": Dot(g, 13, 13, false); Arrow(g, light, 20, 13, 34, 13); break;
            case "Tap": Dot(g, 22, 13, true); break;
            case "Two-finger tap": Dot(g, 14, 13, true); Dot(g, 30, 13, true); break;
            case "Press":
                using (var white = new Pen(Color.White, 2) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { Arrow(g, white, 22, 6, 22, 16); g.DrawLine(white, 15, 20, 29, 20); }
                break;
            case "Two-finger slide": Dot(g, 11, 13, false); Dot(g, 33, 13, false); Arrow(g, light, 22, 13, 22, 5); Arrow(g, light, 22, 13, 22, 21); break;
            case "Pinch": Dot(g, 17, 13, false); Dot(g, 27, 13, false); Arrow(g, light, 11, 13, 5, 13); Arrow(g, light, 33, 13, 39, 13); break;
            case "Tap and slide": Dot(g, 13.5f, 13, true); Arrow(g, light, 24, 13, 37, 13); break;
        }
    }

    static void Dot(Graphics g, float x, float y, bool tap)
    {
        using (var b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, x - 3.5f, y - 3.5f, 7, 7);
        if (tap) using (var ring = new Pen(Theme.Accent, 1.3f)) g.DrawEllipse(ring, x - 6.5f, y - 6.5f, 13, 13);
    }

    static void Arrow(Graphics g, Pen pen, float x1, float y1, float x2, float y2)
    {
        double angle = Math.Atan2(y2 - y1, x2 - x1);
        g.DrawLine(pen, x1, y1, x2, y2);
        for (int side = -1; side <= 1; side += 2)
            g.DrawLine(pen, x2, y2, x2 - 4.2f * (float)Math.Cos(angle + side * 0.75), y2 - 4.2f * (float)Math.Sin(angle + side * 0.75));
    }

    // Centred by the shape of the letters themselves. Fonts leave uneven space around them, most of all around an L.
    static void Letters(Graphics g, string text, float x, float y, float size, Color color)
    {
        using (var path = new GraphicsPath())
        using (var family = new FontFamily("Arial"))
        using (var brush = new SolidBrush(color))
        {
            path.AddString(text, family, (int)FontStyle.Bold, size, PointF.Empty, StringFormat.GenericTypographic);
            RectangleF r = path.GetBounds();
            using (var move = new Matrix()) { move.Translate(x - r.X - r.Width / 2, y - r.Y - r.Height / 2); path.Transform(move); }
            g.FillPath(brush, path);
        }
    }

    // A rounded box. "top" and "bottom" are the diameters of its corners.
    public static GraphicsPath Box(float x, float y, float w, float h, float top, float bottom)
    {
        var p = new GraphicsPath();
        p.AddArc(x, y, top, top, 180, 90);
        p.AddArc(x + w - top, y, top, top, 270, 90);
        p.AddArc(x + w - bottom, y + h - bottom, bottom, bottom, 0, 90);
        p.AddArc(x, y + h - bottom, bottom, bottom, 90, 90);
        p.CloseFigure();
        return p;
    }
}
