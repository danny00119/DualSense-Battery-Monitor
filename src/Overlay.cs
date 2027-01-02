// The controls list shown over all other programs. It fades in and out, and clicks go through it.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

class ControlsOverlay : FloatingForm
{
    public const int Smallest = 60, Normal = 100;   // size in percent
    const int PanelWidth = 880;
    Rectangle screen;

    public ControlsOverlay() { Text = "Controls"; }

    public bool Showing { get { return showing; } }
    public Rectangle ShownOn { get { return screen; } }
    protected override bool ClickThrough { get { return true; } }

    public void Toggle(float scale, int percent, string closeHint)
    {
        if (!showing && progress == 0)
        {
            screen = Screen.FromPoint(MousePosition).WorkingArea;
            Redraw(scale, percent, closeHint);
        }
        Fade(!showing);
    }

    // The largest size that fits on a screen, in percent.
    public static int Largest(float scale, Rectangle screen)
    {
        float fits = Math.Min(screen.Width * 0.95f / PanelWidth, screen.Height * 0.94f / PanelHeight());
        return Math.Max(Smallest, (int)(fits / scale * 100) / 5 * 5);
    }

    // A new size, theme or text while it is on screen.
    public void Refresh(float scale, int percent, string closeHint)
    {
        if (!Visible) return;
        Redraw(scale, percent, closeHint);
        Present();
    }

    void Redraw(float scale, int percent, string closeHint)
    {
        percent = Math.Min(percent, Largest(scale, screen));
        using (Bitmap b = Draw(scale * percent / 100, closeHint, "Size: " + percent + "%")) SetPicture(b);
        place = new Point(screen.Left + (screen.Width - pictureSize.Width) / 2, screen.Top + (screen.Height - pictureSize.Height) / 2);
    }

    static int PanelHeight() { return ControlList.Height + 104; }

    static Bitmap Draw(float scale, string closeHint, string sizeText)
    {
        int height = PanelHeight();
        var picture = new Bitmap((int)(PanelWidth * scale), (int)(height * scale), PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(picture))
        using (Theme.InCard(0, height))
        using (var title = new Font("Arial", 20, FontStyle.Bold, GraphicsUnit.Pixel))
        using (Brush text = Theme.Ink(() => Theme.Text))
        using (var body = new Font("Arial", 15, GraphicsUnit.Pixel))
        using (Brush grey = Theme.Ink(() => Theme.Dim))
        using (var right = new StringFormat { Alignment = StringAlignment.Far })
        using (GraphicsPath shape = PadIcons.Box(1, 1, PanelWidth - 2, height - 2, 36, 36))
        using (Brush back = Theme.CardFill(0, height, 238))
        using (var edge = new Pen(Theme.Hover, 1.2f))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.ScaleTransform(scale, scale);
            g.FillPath(back, shape);
            g.DrawPath(edge, shape);
            g.DrawString("Controller mouse: " + ControlList.Map.Name, title, text, 20, 20);
            ControlList.Draw(g, 24, 52);
            g.DrawString(closeHint, body, grey, 21, height - 34);
            g.DrawString(sizeText, body, grey, new RectangleF(PanelWidth - 224, height - 34, 200, 22), right);
        }
        return picture;
    }
}

// A small bar at the top of the screen for films and music: what the main buttons do, each with its symbol. It comes by itself
// for a few seconds, and the button that was pressed lights up. All symbols are drawn here from simple shapes.
class MediaBar : FloatingForm
{
    public const int Seconds = 5;
    const int High = 76, Cell = 58, Space = 18;
    // In groups. Actions that no button has are left out.
    static readonly PadAction[][] groups =
    {
        new[] { PadAction.Previous, PadAction.Back10, PadAction.PlayPause, PadAction.Forward10, PadAction.Next },
        new[] { PadAction.VolumeDown, PadAction.VolumeUp, PadAction.MuteSound },
        new[] { PadAction.FullScreen }
    };

    readonly Timer hide = new Timer { Interval = Seconds * 1000 }, dim = new Timer { Interval = 350 };
    Profile map;
    Rectangle screen;
    int percent;

    public MediaBar()
    {
        Text = "Media controls";
        hide.Tick += delegate { Away(); };
        dim.Tick += delegate { dim.Stop(); if (Visible) { Redraw(PadAction.None); Present(); } };
    }

    public bool Showing { get { return showing; } }
    protected override bool ClickThrough { get { return true; } }
    protected override int Slide { get { return -16; } }   // it comes down from the edge

    // Shows the bar, or keeps it for another few seconds. "used" is what was just pressed.
    public void Open(Profile profile, int size, PadAction used)
    {
        map = profile;
        percent = size;
        if (progress == 0) screen = Screen.FromPoint(MousePosition).WorkingArea;
        if (!Redraw(used)) { Away(); return; }
        if (Visible) Present();
        if (!showing) Fade(true);
        hide.Stop();
        hide.Start();
        dim.Stop();
        if (used != PadAction.None) dim.Start();
    }

    public void Away()
    {
        hide.Stop();
        dim.Stop();
        if (showing) Fade(false);
    }

    bool Redraw(PadAction used)
    {
        float scale = Math.Max(Theme.Dpi, screen.Height / 1080f) * percent / 100;
        using (Bitmap b = Draw(map, scale, screen.Width * 0.94f, used))
        {
            if (b == null) return false;
            SetPicture(b);
        }
        place = new Point(screen.Left + (screen.Width - pictureSize.Width) / 2, screen.Top + screen.Height / 90);
        return true;
    }

    // Null when the profile has none of these actions.
    static Bitmap Draw(Profile map, float scale, float widest, PadAction used)
    {
        float width = Space;
        foreach (PadAction[] group in groups)
        {
            int count = Array.FindAll(group, a => Array.IndexOf(map.Actions, a) >= 0).Length;
            if (count > 0) width += count * Cell + Space;
        }
        if (width == Space) return null;
        scale = Math.Min(scale, widest / width);
        var picture = new Bitmap((int)(width * scale), (int)(High * scale), PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(picture))
        using (Theme.InCard(0, High))
        using (GraphicsPath shape = PadIcons.Box(1, 1, width - 2, High - 2, 32, 32))
        using (Brush back = Theme.CardFill(0, High, 236))
        using (var edge = new Pen(Theme.Hover, 1.2f))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.ScaleTransform(scale, scale);
            g.FillPath(back, shape);
            g.DrawPath(edge, shape);
            float x = Space;
            foreach (PadAction[] group in groups)
            {
                bool any = false;
                foreach (PadAction action in group)
                {
                    int button = Array.IndexOf(map.Actions, action);
                    if (button < 0) continue;
                    if (!any && x > Space) using (Theme.At(High / 2f)) using (var line = new Pen(Theme.Track, 1.2f)) g.DrawLine(line, x - Space / 2f, 18, x - Space / 2f, High - 18);
                    any = true;
                    DrawItem(g, action, PadIcons.Name((PadButton)button), x + Cell / 2f, action == used);
                    x += Cell;
                }
                if (any) x += Space;
            }
        }
        return picture;
    }

    static void DrawItem(Graphics g, PadAction action, string button, float x, bool lit)
    {
        const float SymbolY = 24, ButtonY = 55;
        using (Theme.At(SymbolY))
        {
            bool main = action == PadAction.PlayPause, filled = main || lit;
            if (filled) using (var fill = new SolidBrush(lit ? Theme.Mix(Theme.Primary, Color.White, 0.22) : Theme.Primary)) g.FillEllipse(fill, x - 17, SymbolY - 17, 34, 34);
            using (var ink = new SolidBrush(filled ? Color.White : Theme.Text))
            using (var pen = new Pen(ink, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                GraphicsState saved = g.Save();
                g.TranslateTransform(x, SymbolY);
                Symbol(g, action, ink, pen);
                g.Restore(saved);
            }
        }
        using (Theme.At(ButtonY))
        using (var font = new Font("Arial", 12, GraphicsUnit.Pixel))
        {
            string line = "{" + button + "}";
            float wide;
            using (var measure = new Bitmap(1, 1)) using (Graphics m = Graphics.FromImage(measure)) wide = PadIcons.DrawLine(m, line, font, Brushes.Black, 0, 0);
            using (var ink = new SolidBrush(Theme.Dim)) PadIcons.DrawLine(g, line, font, ink, x - wide / 2, ButtonY);
        }
    }

    // Around the point 0, 0, about 22 wide.
    static void Symbol(Graphics g, PadAction action, Brush ink, Pen pen)
    {
        switch (action)
        {
            case PadAction.PlayPause:
                Triangle(g, ink, -9, 10, 7);
                g.FillRectangle(ink, 4, -7, 3, 14);
                g.FillRectangle(ink, 9, -7, 3, 14);
                break;
            case PadAction.Next:
            case PadAction.Previous:
                if (action == PadAction.Previous) g.ScaleTransform(-1, 1);
                Triangle(g, ink, -9, 9, 7);
                Triangle(g, ink, -1, 9, 7);
                g.FillRectangle(ink, 8, -7, 2.6f, 14);
                break;
            case PadAction.Forward10:
            case PadAction.Back10:
                // A turning arrow around the number of seconds.
                int way = action == PadAction.Forward10 ? 1 : -1;
                g.DrawArc(pen, -11, -11, 22, 22, way > 0 ? -45 : 225, way * 300);
                using (var head = new GraphicsPath())
                {
                    head.AddPolygon(new[] { new PointF(way * 11.5f, -11.5f), new PointF(way * 11.5f, -3.5f), new PointF(way * 3.5f, -4.5f) });
                    g.FillPath(ink, head);
                }
                using (var font = new Font("Arial", 10.5f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString("10", font, ink, new RectangleF(-12, -11, 24, 24), centre);
                break;
            case PadAction.VolumeDown:
            case PadAction.VolumeUp:
            case PadAction.MuteSound:
                g.FillPolygon(ink, new[] { new PointF(-12, -4), new PointF(-8, -4), new PointF(-2, -9), new PointF(-2, 9), new PointF(-8, 4), new PointF(-12, 4) });
                if (action == PadAction.MuteSound) { g.DrawLine(pen, 3.5f, -4, 11, 4); g.DrawLine(pen, 11, -4, 3.5f, 4); break; }
                g.DrawLine(pen, 3, 0, 11, 0);
                if (action == PadAction.VolumeUp) g.DrawLine(pen, 7, -4, 7, 4);
                break;
            default:   // full screen: four corners
                foreach (int a in new[] { -1, 1 })
                    foreach (int b in new[] { -1, 1 })
                        g.DrawLines(pen, new[] { new PointF(a * 10, b * 3), new PointF(a * 10, b * 8), new PointF(a * 4.5f, b * 8) });
                break;
        }
    }

    static void Triangle(Graphics g, Brush ink, float x, float wide, float half)
    {
        g.FillPolygon(ink, new[] { new PointF(x, -half), new PointF(x + wide, 0), new PointF(x, half) });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { hide.Dispose(); dim.Dispose(); }
        base.Dispose(disposing);
    }
}
