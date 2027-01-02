// The app's own controls: rounded, with soft text, in the colours of the theme.
// Standard Windows controls follow the PC's own text settings, which can look sharp and jagged.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

class SmoothLabel : Label
{
    public Func<Color> Ink = () => Theme.Text;
    protected override void OnPaintBackground(PaintEventArgs e) { if (Theme.CardsFade) Theme.PaintBehind(e.Graphics, this); else base.OnPaintBackground(e); }

    static StringFormat Format(ContentAlignment align)
    {
        return new StringFormat { LineAlignment = align == ContentAlignment.MiddleLeft ? StringAlignment.Center : StringAlignment.Near };
    }

    // Measured the same way as it is drawn, so wrapped text always fits.
    public override Size GetPreferredSize(Size proposed)
    {
        int width = proposed.Width > 1 && proposed.Width < int.MaxValue ? proposed.Width : MaximumSize.Width > 0 ? MaximumSize.Width : 10000;
        using (var b = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(b))
        using (StringFormat format = Format(TextAlign))
        {
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            return Size.Ceiling(g.MeasureString(Text, Font, width, format));
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (Theme.In(this))
        {
            e.Graphics.TextRenderingHint = TextRenderingHint.AntiAlias;
            using (Brush brush = Height > Font.Height * 2 ? Theme.Ink(Ink) : new SolidBrush(Ink()))   // several lines can need different colours
            using (StringFormat format = Format(TextAlign))
                e.Graphics.DrawString(Text, Font, brush, ClientRectangle, format);
        }
    }
}

// A group of controls on a rounded card.
class SoftPanel : Panel
{
    readonly float scale;
    Area area;
    public Area Area { get { return area; } set { area = value; Recolor(); } }

    public SoftPanel(float scale)
    {
        this.scale = scale;
        Recolor();
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    public void Recolor()
    {
        using (Theme.In(area)) BackColor = Theme.Card;
        foreach (Control c in Controls) if (c is SmoothLink) ((SmoothLink)c).Recolor();
    }

    protected override void OnParentBackColorChanged(EventArgs e) { base.OnParentBackColorChanged(e); Recolor(); }
    protected override void OnLocationChanged(EventArgs e) { base.OnLocationChanged(e); if (Theme.Blends) Invalidate(true); }
    protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); if (Theme.Blends || Theme.CardsFade) Invalidate(true); }

    int S(int value) { return (int)(value * scale); }

    // A text on the left and a control on the right.
    public void AddRow(string text, Control control, int centre, int width, int height)
    {
        Controls.Add(new SmoothLabel
        {
            Text = text, TextAlign = ContentAlignment.MiddleLeft,
            Bounds = new Rectangle(S(16), S(centre - 14), S(322 - width), S(28))
        });
        control.Size = new Size(S(width), S(height));
        control.Location = new Point(S(344) - control.Width, S(centre) - control.Height / 2);
        Controls.Add(control);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        using (Theme.In(this))
        {
            Theme.PaintWindow(e.Graphics, this);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.ScaleTransform(scale, scale);
            Theme.DrawCard(e.Graphics, 0, 0, Width / scale, Height / scale);
            e.Graphics.ResetTransform();
        }
    }
}

class SmoothButton : Button
{
    public bool Primary;
    bool over, down;

    public SmoothButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = BigPointer.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { over = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { over = down = false; base.OnMouseLeave(e); Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { down = e.Button == MouseButtons.Left; base.OnMouseDown(e); Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; base.OnMouseUp(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (Theme.In(this))
        {
            Graphics g = e.Graphics;
            Theme.PaintBehind(g, this);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            float corner = Math.Min(Height * 0.62f, 22);
            using (GraphicsPath p = PadIcons.Box(1, 1, Width - 3, Height - 3, corner, corner))
            using (Brush fill = Theme.ButtonFill(this, Primary, over && !down))
            {
                g.FillPath(fill, p);
                Theme.DrawButtonLine(g, this, corner);
                if (Focused && ShowFocusCues) using (var ring = new Pen(Primary ? Theme.Text : Theme.Accent, 2)) g.DrawPath(ring, p);
            }
            DrawContent(g);
        }
    }

    protected virtual void DrawContent(Graphics g)
    {
        using (var centre = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            Theme.Write(g, Text, Font, !Enabled ? Theme.Dim : Primary ? Color.White : Theme.Text, new RectangleF(0, 0, Width, Height + 1), centre);
    }
}

// Shows the controller shortcut for the controls list, with icons. Clicking it opens the list too.
class SticksHint : SmoothButton
{
    readonly float scale;

    public SticksHint(float scale)
    {
        this.scale = scale;
        AccessibleName = "Show the controls. On the controller, press both sticks in together (L3 and R3).";
    }

    protected override void DrawContent(Graphics g)
    {
        g.ScaleTransform(scale, scale);
        using (var font = new Font("Arial", 13, GraphicsUnit.Pixel))
        using (var ink = new SolidBrush(Theme.Text)) PadIcons.DrawLine(g, PadIcons.SticksBar, font, ink, 8, Height / scale / 2, Theme.TextLine.On);
        g.ResetTransform();
    }
}

// The button for the look of the app: a colourful blend, a small palette, and on hover a glow and a light that slides across once.
class PaletteButton : SmoothButton
{
    readonly Timer timer = new Timer { Interval = 15 };
    float glow, shine = 1;   // shine: 0 = at the left edge, 1 = gone
    bool inside;

    public PaletteButton()
    {
        timer.Tick += delegate
        {
            glow = inside ? Math.Min(1, glow + 0.12f) : Math.Max(0, glow - 0.08f);
            shine = Math.Min(1, shine + 0.035f);
            if (glow == (inside ? 1 : 0) && shine == 1) timer.Stop();
            Invalidate();
        };
    }

    protected override void OnMouseEnter(EventArgs e) { inside = true; shine = 0; timer.Start(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { inside = false; timer.Start(); base.OnMouseLeave(e); }
    protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }

    // From about the accent colour to its next neighbours in the rainbow. White text can be read on all three.
    public static Color[] Blend()
    {
        float hue = Theme.UsedAccent.GetHue();
        return Array.ConvertAll(new[] { -10f, 35f, 90f }, x => Theme.Readable(PadPaint.FromHue((hue + x + 360) % 360, 0.72f, 0.92f), System.Drawing.Color.White, 4.5));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (Theme.In(this))
        {
            Graphics g = e.Graphics;
            Theme.PaintBehind(g, this);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            Color[] colors = Blend();
            float edge = Height * 0.11f, w = Width - 1 - 2 * edge, h = Height - 1 - 2 * edge, corner = h * 0.7f;
            for (int i = 3; i > 0 && glow > 0; i--)
                using (GraphicsPath ring = PadIcons.Box(edge - edge * i / 3, edge - edge * i / 3, w + 2 * edge * i / 3, h + 2 * edge * i / 3, corner + edge * i, corner + edge * i))
                using (var soft = new LinearGradientBrush(new RectangleF(-1, 0, Width + 2, Height), System.Drawing.Color.FromArgb((int)(glow * 75), colors[0]), System.Drawing.Color.FromArgb((int)(glow * 75), colors[2]), 0f)) g.FillPath(soft, ring);
            using (GraphicsPath body = PadIcons.Box(edge, edge, w, h, corner, corner))
            using (var fill = new LinearGradientBrush(new RectangleF(-1, 0, Width + 2, Height), colors[0], colors[2], 20f))
            {
                fill.InterpolationColors = new ColorBlend { Colors = colors, Positions = new[] { 0f, 0.45f, 1f } };
                g.FillPath(fill, body);
                if (shine < 1)
                {
                    float x = -h + (Width + 2 * h) * shine;
                    Region before = g.Clip;
                    g.SetClip(body, CombineMode.Intersect);
                    using (var light = new SolidBrush(System.Drawing.Color.FromArgb(60, 255, 255, 255)))
                        g.FillPolygon(light, new[] { new PointF(x, 0), new PointF(x + h * 0.5f, 0), new PointF(x + h * 0.1f, Height), new PointF(x - h * 0.4f, Height) });
                    g.Clip = before;
                }
                if (glow == 0) Theme.DrawButtonLine(g, this, corner);
                if (Focused && ShowFocusCues) using (var ring = new Pen(Theme.Text, 2)) g.DrawPath(ring, body);
            }
            using (var font = new Font("Arial", h * 0.5f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var format = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            {
                float icon = h * 0.62f, text = g.MeasureString(Text, font, 1000, format).Width, left = (Width - icon * 1.35f - text) / 2;
                DrawPalette(g, left, (Height - icon) / 2, icon, colors[1]);
                Theme.Write(g, Text, font, System.Drawing.Color.White, new RectangleF(left + icon * 1.35f, 0, text + 4, Height + 1), format);
            }
        }
    }

    // A painter's palette with three spots of paint and a hole for the thumb.
    public static void DrawPalette(Graphics g, float x, float y, float size, Color hole)
    {
        g.FillEllipse(Brushes.White, x, y, size * 1.08f, size);
        float dot = size * 0.23f;
        Action<Color, float, float> spot = (c, dx, dy) => { using (var b = new SolidBrush(c)) g.FillEllipse(b, x + size * dx, y + size * dy, dot, dot); };
        spot(System.Drawing.Color.FromArgb(235, 65, 85), 0.17f, 0.34f);
        spot(System.Drawing.Color.FromArgb(245, 165, 30), 0.38f, 0.12f);
        spot(System.Drawing.Color.FromArgb(35, 170, 110), 0.66f, 0.2f);
        using (var b = new SolidBrush(hole)) g.FillEllipse(b, x + size * 0.58f, y + size * 0.58f, size * 0.28f, size * 0.26f);
    }
}

// A small button that shows a colour.
class ColorButton : SmoothButton
{
    public Func<Color> Color;
    public Func<Color?> Fade;

    protected override void DrawContent(Graphics g)
    {
        float size = Height * 0.46f, font = Height * 0.45f;
        using (var face = new Font("Arial", font, GraphicsUnit.Pixel))
        using (var format = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
        {
            float text = g.MeasureString(Text, face, 1000, format).Width, left = (Width - 1 - text - size * 1.35f) / 2;
            SmoothList.DrawDot(g, Color(), left, (Height - size) / 2 - 0.5f, size, Fade());
            Theme.Write(g, Text, face, Enabled ? Theme.Text : Theme.Dim, new RectangleF(left + size * 1.35f, 0, text + 4, Height + 1), format);
        }
    }
}

// Buttons next to each other that share the whole width.
class ButtonRow : Panel
{
    readonly float gap;
    protected override void OnPaintBackground(PaintEventArgs e) { if (Theme.CardsFade) Theme.PaintBehind(e.Graphics, this); else base.OnPaintBackground(e); }
    public ButtonRow(float gap) { this.gap = gap; }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        float wide = (Width - gap * (Controls.Count - 1)) / Math.Max(1, Controls.Count);
        for (int i = 0; i < Controls.Count; i++) Controls[i].Bounds = new Rectangle((int)(i * (wide + gap)), 0, (int)wide, Height);
    }
}

// A small button with a tick once its shortcut exists.
class ShortcutButton : SmoothButton
{
    bool on;

    public bool On
    {
        get { return on; }
        set { on = value; AccessibleName = Text + (on ? ", added" : ""); Invalidate(); }
    }

    protected override void DrawContent(Graphics g)
    {
        float size = Height * 0.43f, tick = on ? size * 0.95f : 0;
        using (var font = new Font("Arial", size, GraphicsUnit.Pixel))
        using (var format = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
        {
            float text = g.MeasureString(Text, font, 1000, format).Width, x = (Width - 1 - text - tick) / 2, y = Height / 2f;
            if (on)
                using (var pen = new Pen(Theme.Accent, Height / 13f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(pen, new[] { new PointF(x, y), new PointF(x + size * 0.25f, y + size * 0.25f), new PointF(x + size * 0.68f, y - size * 0.28f) });
            Theme.Write(g, Text, font, Theme.Text, new RectangleF(x + tick, 0, text + 4, Height + 1), format);
        }
    }
}

class SmoothLink : LinkLabel
{
    public SmoothLink()
    {
        UseCompatibleTextRendering = true;
        LinkColor = Theme.Link;
    }
    protected override void OnPaintBackground(PaintEventArgs e) { if (Theme.CardsFade) Theme.PaintBehind(e.Graphics, this); else base.OnPaintBackground(e); }
    protected override void OnParentBackColorChanged(EventArgs e) { base.OnParentBackColorChanged(e); Recolor(); }
    public void Recolor() { using (Theme.In(this)) { LinkColor = Theme.Link; ActiveLinkColor = Theme.Text; } }
    protected override void OnPaint(PaintEventArgs e) { Recolor(); e.Graphics.TextRenderingHint = TextRenderingHint.AntiAlias; base.OnPaint(e); }
}

// On/off switch. Its knob slides when it changes.
class ToggleSwitch : CheckBox
{
    readonly Timer timer = new Timer { Interval = 10 };
    float at;   // 0 = off, 1 = on

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = BigPointer.Hand;
        timer.Tick += delegate
        {
            at = Checked ? Math.Min(1, at + 0.12f) : Math.Max(0, at - 0.12f);
            if (at == (Checked ? 1 : 0)) timer.Stop();
            Invalidate();
        };
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        if (IsHandleCreated && Visible) timer.Start(); else at = Checked ? 1 : 0;
        base.OnCheckedChanged(e);
    }

    protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }

    static Color Mix(Color a, Color b, float t)
    {
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (Theme.In(this))
        {
            Graphics g = e.Graphics;
            Theme.PaintBehind(g, this);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float h = Height - 4, w = Width - 4, knob = h - 6, eased = at * at * (3 - 2 * at), x = 5 + (w - h) * eased;
            using (GraphicsPath path = PadIcons.Box(2, 2, w, h, h, h))
            using (var fill = new SolidBrush(Enabled ? Theme.Track : Mix(Theme.Card, Theme.Track, 0.5f)))
            using (Brush on = Theme.AccentFill(this, Width, (int)(eased * 255)))
            {
                g.FillPath(fill, path);
                if (Enabled && eased > 0) g.FillPath(on, path);
                if (Focused && ShowFocusCues) using (var ring = new Pen(Theme.Text, 1.5f)) g.DrawPath(ring, path);
            }
            using (var shadow = new SolidBrush(Color.FromArgb(45, 0, 0, 0))) g.FillEllipse(shadow, x - 0.5f, 6, knob + 1, knob + 1);
            using (var white = new SolidBrush(Enabled ? Color.White : Mix(Theme.Card, Color.White, 0.5f))) g.FillEllipse(white, x, 5, knob, knob);
        }
    }
}

// A picture of a window, shown instead of its controls while the window is being resized.
class SizePreview : Control
{
    readonly Bitmap picture;

    public SizePreview(Bitmap picture)
    {
        this.picture = picture;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
        e.Graphics.DrawImage(picture, ClientRectangle);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) picture.Dispose();
    }
}

// Drop-down list. An item can have a colour, shown as a small dot before its name.
class SmoothList : SmoothButton
{
    public readonly List<string> Items = new List<string>();
    public Func<int, Color> ItemColor;
    public int PaletteItem = -1;   // this one shows a small palette instead of one colour
    public event EventHandler SelectedIndexChanged, SelectionChangeCommitted;   // the second one only when the user picked it
    public Func<int, bool> CanRemove = i => false;   // these have an x in the list
    public event Action<int> Removed;
    int selected = -1;
    DateTime closed = DateTime.MinValue;

    public SmoothList() { AccessibleRole = AccessibleRole.ComboBox; }

    public int SelectedIndex
    {
        get { return selected; }
        set
        {
            if (value == selected) return;
            selected = value;
            Text = value < 0 ? "" : Items[value];
            Invalidate();
            if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
        }
    }

    public string SelectedItem
    {
        get { return selected < 0 ? null : Items[selected]; }
        set { SelectedIndex = Items.IndexOf(value); }
    }

    void Choose(int index)
    {
        SelectedIndex = index;
        if (SelectionChangeCommitted != null) SelectionChangeCommitted(this, EventArgs.Empty);
    }

    protected override bool IsInputKey(Keys key) { return key == Keys.Up || key == Keys.Down || base.IsInputKey(key); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) { e.Handled = true; OnClick(EventArgs.Empty); }
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        if ((DateTime.UtcNow - closed).TotalMilliseconds < 200) return;   // this click has just closed the list
        var menu = new SoftMenu { Font = Font, ShowImageMargin = ItemColor != null, MinimumSize = new Size(Width, 0) };
        for (int i = 0; i < Items.Count; i++)
        {
            int index = i;
            ToolStripMenuItem item = CanRemove(i) ? new RemovableItem() : new ToolStripMenuItem();
            item.Text = Items[i];
            if (ItemColor != null) item.Image = Dot(ItemColor(i), i == PaletteItem);
            item.Click += delegate
            {
                var removable = item as RemovableItem;
                if (removable == null || !removable.OnCross) Choose(index);
                else if (Removed != null) BeginInvoke((Action)delegate { Removed(index); });   // after the list has closed
            };
            if (i == selected) item.Tag = SoftMenu.Current;
            menu.Add(item);
        }
        if (menu.Items.OfType<RemovableItem>().Any())   // room for the x
        {
            Size size = menu.GetPreferredSize(Size.Empty);
            menu.MinimumSize = new Size(Math.Max(Width, size.Width + menu.Items[0].GetPreferredSize(Size.Empty).Height), 0);
            foreach (ToolStripItem item in menu.Items)
            {
                int height = item.GetPreferredSize(Size.Empty).Height;
                item.AutoSize = false;
                item.Size = new Size(menu.MinimumSize.Width - 1, height);
            }
        }
        menu.Closed += delegate { closed = DateTime.UtcNow; BeginInvoke((Action)menu.Dispose); };
        menu.Show(this, new Point(0, Height + 2));
        if (selected >= 0) menu.Items[selected].Select();
    }

    static Bitmap Dot(Color color, bool palette)
    {
        var b = new Bitmap(16, 16);
        using (Graphics g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (palette) DrawSmallPalette(g, 0, 1, 14); else DrawDot(g, color, 1, 1, 13);
        }
        return b;
    }

    static void DrawSmallPalette(Graphics g, float x, float y, float size)
    {
        PaletteButton.DrawPalette(g, x, y, size, Theme.Card);
        using (var edge = new Pen(Color.FromArgb(150, Theme.Dim))) g.DrawEllipse(edge, x, y, size * 1.08f, size);
    }

    public static void DrawDot(Graphics g, Color color, float x, float y, float size, Color? fade = null)
    {
        using (Brush fill = fade == null ? (Brush)new SolidBrush(color) : new LinearGradientBrush(new RectangleF(x, y - 1, size, size + 2), color, fade.Value, 90f)) g.FillEllipse(fill, x, y, size, size);
        using (var edge = new Pen(Color.FromArgb(90, Theme.Dim))) g.DrawEllipse(edge, x, y, size, size);
    }

    protected override void DrawContent(Graphics g)
    {
        float left = Height * 0.32f, size = Height * 0.46f;
        if (ItemColor != null && selected >= 0)
        {
            if (selected == PaletteItem) DrawSmallPalette(g, left - 2, (Height - size) / 2 - 1.5f, size + 2);
            else DrawDot(g, ItemColor(selected), left, (Height - size) / 2 - 0.5f, size);
            left += size + Height * 0.1f;
        }
        using (var format = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center })
            Theme.Write(g, Text, Font, Theme.Text, new RectangleF(left, 0, Width - left, Height + 1), format);
        float x = Width - Height * 0.52f, y = Height * 0.47f, a = Height * 0.13f;
        using (var pen = new Pen(Theme.Dim, Height / 16f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawLines(pen, new[] { new PointF(x - a, y - a / 2), new PointF(x, y + a / 2), new PointF(x + a, y - a / 2) });
    }
}

class SoftMenu : ContextMenuStrip
{
    public static readonly object Current = new object();   // marks the item that is chosen now

    public SoftMenu() { Renderer = new SoftMenuRenderer(); BackColor = Theme.Card; }

    public void Add(ToolStripItem item)
    {
        item.Padding = new Padding(0, 4, 0, 4);
        Items.Add(item);
    }

    protected override void OnOpening(System.ComponentModel.CancelEventArgs e) { BackColor = Theme.Card; base.OnOpening(e); }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Region old = Region;
        using (GraphicsPath p = PadIcons.Box(0, 0, Width, Height, 14, 14)) Region = new Region(p);
        if (old != null) old.Dispose();
    }
}

// An item with an x at its right end.
class RemovableItem : ToolStripMenuItem
{
    public bool OnCross { get; private set; }   // the pointer is on the x

    int Cross { get { return Height; } }   // the width of that part

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); SetOnCross(e.X >= Width - Cross - 4); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetOnCross(false); }

    void SetOnCross(bool on)
    {
        if (on == OnCross) return;
        OnCross = on;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        float x = Width - 4 - Cross / 2f, y = Height / 2f, r = Height * 0.13f;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (OnCross) using (var red = new SolidBrush(Color.FromArgb(206, 58, 62))) e.Graphics.FillEllipse(red, x - r * 2.4f, y - r * 2.4f, r * 4.8f, r * 4.8f);
        using (var pen = new Pen(OnCross ? Color.White : Theme.Dim, Math.Max(1.5f, Height / 16f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            e.Graphics.DrawLine(pen, x - r, y - r, x + r, y + r);
            e.Graphics.DrawLine(pen, x - r, y + r, x + r, y - r);
        }
    }
}

class SoftMenuRenderer : ToolStripProfessionalRenderer
{
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(Theme.Card); }
    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath p = PadIcons.Box(0.5f, 0.5f, e.ToolStrip.Width - 2, e.ToolStrip.Height - 2, 14, 14))
        using (var pen = new Pen(Theme.Hover)) e.Graphics.DrawPath(pen, p);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath p = PadIcons.Box(4, 1, e.Item.Width - 8, e.Item.Height - 2, 10, 10))
        using (var fill = new SolidBrush(Theme.Control)) e.Graphics.FillPath(fill, p);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using (var pen = new Pen(Theme.Border)) e.Graphics.DrawLine(pen, 10, e.Item.Height / 2, e.Item.Width - 10, e.Item.Height / 2);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        Rectangle r = e.ImageRectangle;
        float x = r.X + r.Width / 2f, y = r.Y + r.Height / 2f;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(Theme.Accent, 2) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            e.Graphics.DrawLines(pen, new[] { new PointF(x - 4.5f, y), new PointF(x - 1.5f, y + 3.5f), new PointF(x + 4.5f, y - 3.5f) });
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.Graphics.TextRenderingHint = TextRenderingHint.AntiAlias;
        using (var brush = new SolidBrush(e.Item.Tag == SoftMenu.Current ? Theme.Accent : e.Item.Enabled ? Theme.Text : Theme.Dim))
        using (var format = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center })
            e.Graphics.DrawString(e.Text, e.TextFont, brush, new RectangleF(e.TextRectangle.X, 0, e.TextRectangle.Width + 20, e.Item.Height), format);
    }
}
