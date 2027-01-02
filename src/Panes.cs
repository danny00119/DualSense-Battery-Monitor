// The settings, help and test windows can also be shown inside the main window, next to each other. A pane holds one of them.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

enum PaneKind { Mouse, Customize, Help, Tester, Profiles }

// A window that can use more room than it needs, when it is a pane.
interface IFills { void Fill(int width, int height); }

// Spreads the controls of a card over a larger one. The controls keep their height, so the text keeps its size.
static class Spread
{
    static readonly ConditionalWeakTable<Control, object> natural = new ConditionalWeakTable<Control, object>();

    // Where it was before anything was spread.
    public static Rectangle Natural(Control c) { return (Rectangle)natural.GetValue(c, x => x.Bounds); }

    // What is above "head" stays there. Wide controls get wider, and the ones on the right stay on the right.
    public static void Card(Control card, Rectangle to, int head, Func<Control, Rectangle, int, Rectangle> sideways = null)
    {
        Rectangle was = Natural(card);
        foreach (Control c in card.Controls) Natural(c);
        int more = to.Width - was.Width;
        card.Bounds = to;
        foreach (Control c in card.Controls)
        {
            Rectangle r = Natural(c);
            int centre = r.Top + r.Height / 2;
            if (centre > head) r.Y = head + (int)((centre - head) * (float)(to.Height - head) / (was.Height - head)) - r.Height / 2;
            if (sideways != null) r = sideways(c, r, more);
            else if (r.Width > was.Width * 0.55f) r.Width += more;
            else if (r.Left + r.Width / 2 > was.Width / 2) r.X += more;
            c.Bounds = r;
        }
    }
}

class Pane : Control
{
    public const int Header = 40;
    public readonly PaneKind Kind;
    public readonly Form Content;
    readonly float scale;
    public readonly float ContentScale;
    readonly PaneButton close, pop;

    // Sizes at 100%. Help fits any height, because it scrolls.
    public static int Wide(PaneKind kind) { return kind == PaneKind.Mouse ? 904 : kind == PaneKind.Customize ? 392 : kind == PaneKind.Help ? 460 : kind == PaneKind.Profiles ? ProfileForm.Wide : 900; }
    public static int High(PaneKind kind) { return Header + (kind == PaneKind.Mouse ? 778 : kind == PaneKind.Customize ? 688 : kind == PaneKind.Help ? 400 : kind == PaneKind.Profiles ? ProfileForm.High : 640); }

    public Pane(PaneKind kind, Form content, float scale, float contentScale, Action popOut)
    {
        ContentScale = contentScale;
        Kind = kind;
        Content = content;
        this.scale = scale;
        BackColor = Theme.Window;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);

        int width = (int)(Wide(kind) * scale);
        close = new PaneButton(true) { AccessibleName = "Close " + content.Text, Bounds = new Rectangle(width - S(40), S(11), S(24), S(24)) };
        close.Click += delegate { Content.Close(); };
        pop = new PaneButton(false) { AccessibleName = "Open " + content.Text + " in its own window", Bounds = new Rectangle(width - S(70), S(11), S(24), S(24)) };
        pop.Click += delegate { popOut(); };
        Controls.Add(pop);
        Controls.Add(close);

        content.TopLevel = false;
        content.FormBorderStyle = FormBorderStyle.None;
        content.StartPosition = FormStartPosition.Manual;
        content.Location = new Point(1, S(Header));
        Controls.Add(content);
    }

    int S(int value) { return (int)(value * scale); }

    // The test is a picture, so it becomes larger as a whole.
    public static float TesterScale(Size pane, float scale) { return Math.Min((pane.Width - 1) / 900f, (pane.Height - (int)(Header * scale)) / 640f); }

    public void Place(Rectangle bounds)
    {
        Bounds = bounds;
        close.Left = bounds.Width - S(40);
        pop.Left = bounds.Width - S(70);
        var room = new Size(bounds.Width - 1, bounds.Height - S(Header));
        if (Kind == PaneKind.Tester) Content.Bounds = new Rectangle(1 + Math.Max(0, (room.Width - (int)(900 * ContentScale)) / 2), S(Header), (int)(900 * ContentScale), (int)(640 * ContentScale));
        else Content.Size = room;
        var fills = Content as IFills;
        if (fills != null) fills.Fill(room.Width, room.Height);
        if (!Content.Visible) Content.Show();
    }

    protected override void OnPaintBackground(PaintEventArgs e) { Theme.PaintWindow(e.Graphics, this); }

    public void ShowTheme() { BackColor = Theme.Window; Invalidate(true); }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (Theme.In(this))
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            using (var font = new Font("Arial", 17 * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var ink = new SolidBrush(Theme.Text)) g.DrawString(Content.Text, font, ink, 18 * scale, 13 * scale);
            using (var line = new Pen(Theme.Border)) g.DrawLine(line, 0, 16 * scale, 0, Height - 16 * scale);
        }
    }
}

// The small round buttons of a pane: close, or open in its own window.
class PaneButton : HelpButton
{
    readonly bool close;
    public PaneButton(bool close) { this.close = close; }

    protected override void DrawSymbol(Graphics g, Brush ink)
    {
        float a = Height * 0.34f, b = Height * 0.62f;
        using (var pen = new Pen(ink, Height / 14f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            if (close) { g.DrawLine(pen, a, a, b, b); g.DrawLine(pen, a, b, b, a); return; }
            g.DrawLine(pen, a, b, b, a);   // an arrow to the top right
            g.DrawLines(pen, new[] { new PointF(Height * 0.43f, a), new PointF(b, a), new PointF(b, Height * 0.53f) });
        }
    }
}
