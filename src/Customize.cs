// The "Customize" window, and the small floating window of compact mode.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

// What the user has chosen. Saved in the registry by Settings.
class Look
{
    public static readonly string[] SizeNames = { "Small", "Normal", "Large", "Extra large" };
    public static readonly int[] Sizes = { 85, 100, 125, 150 };   // percent
    public const int Smallest = 70, Largest = 400;                // by dragging the edge of the window
    public static readonly string[] AccentNames = { "Blue", "Purple", "Pink", "Green", "Orange", "Red", "Custom..." };   // the first one is the theme's own colour
    public static readonly Color[] Accents = { Theme.DefaultAccent, Color.FromArgb(150, 105, 240), Color.FromArgb(230, 80, 160),
        Color.FromArgb(40, 170, 105), Color.FromArgb(235, 125, 40), Color.FromArgb(225, 70, 75) };

    public int Size = 100, CompactSize = 100, CompactOpacity = 100;
    public bool PlayTime = true, DrainRate = true, Health = true, Compact, CompactOnTop = true, Panes = true;
}

class CustomizeForm : SoftForm, IFills
{
    readonly float scale;
    readonly ToggleSwitch compact;
    SmoothList accentBox, themeBox;
    SmoothButton copyButton;   // instead of the colours while a built-in theme is chosen
    ButtonRow colors;
    SmoothButton resetColors;
    Color accent = Theme.CurrentAccent;

    // "changed" is called after the details or the compact window changed, "resized" after the app size did.
    public CustomizeForm(float scale, Icon icon, Look look, Action changed, Action resized, Action<bool> setCompact, Action setPanes)
    {
        this.scale = scale;
        Text = "Customize";
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        Font = new Font("Arial", 14 * scale, GraphicsUnit.Pixel);

        SoftPanel card = AddCard("Look", 16, 7 * 36);
        themeBox = new SmoothList { AccessibleName = "Theme" };
        ShowThemes();
        themeBox.CanRemove = i => i < Theme.All.Count && Theme.IsCopy(Theme.All[i]);
        themeBox.Removed += i => AskToDelete(Theme.All[i]);
        themeBox.SelectedIndexChanged += delegate { ChooseTheme(themeBox.SelectedIndex); };
        card.AddRow("Theme", themeBox, 58, 150, 28);
        copyButton = new SmoothButton { Text = "Make a copy to change its colours", AccessibleName = "Make a copy of this theme that you can change", Bounds = new Rectangle(S(16), S(80), S(328), S(28)) };
        copyButton.Click += delegate { CopyTheme(); };
        card.Controls.Add(copyButton);

        // The parts of a controller theme.
        colors = new ButtonRow(5 * scale) { Bounds = new Rectangle(S(16), S(80), S(328), S(28)) };
        string[] parts = { "Grips", "Middle", "Touchpad" }, places = { "main cards", "background", "top cards" };
        for (int i = 0; i < parts.Length; i++)
        {
            int part = i;
            var button = new ColorButton { Text = parts[i], AccessibleName = parts[i] + ": colour of the " + places[i], Color = () => PartColor(part), Fade = () => Theme.Fade(part) };
            button.Click += delegate { ShowPartMenu(button, part); };
            colors.Controls.Add(button);
        }
        resetColors = new SmoothButton { Text = "Reset", AccessibleName = "Reset the colours of this theme", Font = new Font("Arial", 12.6f * scale, GraphicsUnit.Pixel) };
        resetColors.Click += delegate { for (int part = 0; part < Theme.AllParts; part++) ChangePart(part, null); };
        colors.Controls.Add(resetColors);
        card.Controls.Add(colors);

        accentBox = new SmoothList { AccessibleName = "Accent colour" };
        accentBox.Items.AddRange(Look.AccentNames);
        accentBox.ItemColor = i => i == 0 && Theme.GetChange(Theme.Choice, Theme.AccentPart) == null && Theme.IsController ? Theme.UsedAccent : i < Look.Accents.Length ? AccentAt(i) : accent;
        ShowThemeColors();
        accentBox.SelectionChangeCommitted += delegate { ChangeAccent(); };
        card.AddRow("Accent colour", accentBox, 130, 150, 28);

        var lines = new ButtonRow(5 * scale);
        lines.Controls.Add(LineButton("Buttons", "Outline of the buttons", "ButtonLine", Theme.ButtonLine));
        lines.Controls.Add(LineButton("Text", "Outline of the text on buttons", "TextLine", Theme.TextLine));
        card.AddRow("Outlines", lines, 166, 200, 28);

        var size = new SmoothList { AccessibleName = "App size" };
        size.Items.AddRange(Look.SizeNames);
        if (Array.IndexOf(Look.Sizes, look.Size) < 0) size.Items.Add(look.Size + "%");   // set by dragging
        size.SelectedIndex = Array.IndexOf(Look.Sizes, look.Size) < 0 ? Look.Sizes.Length : Array.IndexOf(Look.Sizes, look.Size);
        size.SelectedIndexChanged += delegate { if (size.SelectedIndex < Look.Sizes.Length) look.Size = Look.Sizes[size.SelectedIndex]; resized(); };
        card.AddRow("App size", size, 202, 150, 28);

        AddSwitch(card, "Everything in one window", 238, look.Panes, on => { look.Panes = on; setPanes(); });
        AddSwitch(card, "Colourblind mode", 274, Theme.ColorBlind, on => { Settings.ColorBlind = Theme.ColorBlind = on; changed(); });

        card = AddCard("Battery details", card.Bottom, 3 * 36);
        AddSwitch(card, "Play time left", 58, look.PlayTime, on => { look.PlayTime = on; changed(); });
        AddSwitch(card, "Drain rate", 94, look.DrainRate, on => { look.DrainRate = on; changed(); });
        AddSwitch(card, "Battery health", 130, look.Health, on => { look.Health = on; changed(); });

        card = AddCard("Compact mode", card.Bottom, 2 * 36 + 60);
        compact = AddSwitch(card, "Show only the battery", 58, look.Compact, setCompact);
        AddSwitch(card, "Keep on top of other apps", 94, look.CompactOnTop, on => { look.CompactOnTop = on; changed(); });
        AddSlider(card, "Size", 18, 120, look.CompactSize, CompactForm.Smallest, CompactForm.Largest, v => { look.CompactSize = v; changed(); });
        AddSlider(card, "Opacity", 188, 120, look.CompactOpacity, 30, 100, v => { look.CompactOpacity = v; changed(); });
        ClientSize = new Size(S(392), card.Bottom + S(16));
    }

    // After compact mode was switched somewhere else.
    public void ShowCompact(bool on) { compact.Checked = on; }

    public void Fill(int width, int height)
    {
        int all = 0, last = 0;
        foreach (Control c in Controls) { all += Spread.Natural(c).Height; last = Math.Max(last, Spread.Natural(c).Bottom); }
        int more = Math.Max(0, height - S(16) - last), y = S(16);
        foreach (Control c in Controls)   // in the order they were added, from the top
        {
            Rectangle r = Spread.Natural(c);
            r = new Rectangle(r.X, y, width - 2 * r.X, r.Height + (int)((long)more * r.Height / all));
            Spread.Card(c, r, S(40));
            y = r.Bottom + S(12);
        }
    }

    int S(int value) { return (int)(value * scale); }

    SoftPanel AddCard(string title, int below, int content)
    {
        var card = new SoftPanel(scale) { Location = new Point(S(16), below + (Controls.Count == 0 ? S(16) - below : S(12))), Size = new Size(S(360), S(content + 46)) };
        var font = new Font("Arial", 16 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        var heading = new SmoothLabel { Text = title, Font = font, Ink = () => Theme.Heading, AutoSize = true, Location = new Point(S(14), S(13)) };
        heading.Disposed += delegate { font.Dispose(); };
        card.Controls.Add(heading);
        Controls.Add(card);
        return card;
    }

    static ToggleSwitch AddSwitch(SoftPanel card, string text, int centre, bool on, Action<bool> changed)
    {
        var box = new ToggleSwitch { Checked = on, AccessibleName = text };
        box.CheckedChanged += delegate { changed(box.Checked); };
        card.AddRow(text, box, centre, 50, 28);
        return box;
    }

    void AddSlider(SoftPanel card, string name, int x, int y, int value, int least, int most, Action<int> changed)
    {
        var slider = new SpeedSlider(scale, name, value, least, most) { Bounds = new Rectangle(S(x), S(y), S(154), S(46)) };
        slider.ValueChanged += delegate { changed(slider.Value); };
        card.Controls.Add(slider);
    }

    // The themes that are not a controller have no parts to choose, so their buttons only show what they use.
    static Color PartColor(int part)
    {
        if (Theme.IsController) return Theme.Part(part);
        using (Theme.In(Area.Main)) return part == 1 ? Theme.Window : Theme.Card;
    }

    // All themes, and then what can be done with the chosen one.
    void ShowThemes()
    {
        List<ThemeChoice> all = Theme.All;
        showingThemes = true;
        themeBox.Items.Clear();
        foreach (ThemeChoice t in all) themeBox.Items.Add(Theme.NameOf(t));
        themeBox.Items.Add("Make a copy");
        if (Theme.IsCopy(Theme.Choice)) themeBox.Items.Add("Delete this copy");
        themeBox.SelectedIndex = -1;   // so a new name at the same place is shown too
        themeBox.SelectedIndex = all.IndexOf(Theme.Choice);
        showingThemes = false;
    }
    bool showingThemes;

    void ChooseTheme(int index)
    {
        if (showingThemes) return;
        List<ThemeChoice> all = Theme.All;
        if (index < all.Count) { Settings.Theme = Theme.Choice = all[index]; ShowThemes(); return; }
        ShowThemes();
        if (index == all.Count) CopyTheme();
        else AskToDelete(Theme.Choice);
    }

    void AskToDelete(ThemeChoice theme)
    {
        if (MessageBox.Show(TopLevelControl, "Delete \"" + Theme.NameOf(theme) + "\" and its colours?", App.Name, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK) DeleteTheme(theme);
    }

    void CopyTheme()
    {
        ThemeChoice? copy = Theme.MakeCopy(Theme.Choice);
        if (copy == null) { MessageBox.Show(TopLevelControl, "There is no room for more themes. Delete a copy first.", App.Name); return; }
        Settings.SaveThemeCopy(copy.Value);
        Settings.Theme = Theme.Choice = copy.Value;
        ShowThemes();
    }

    void DeleteTheme(ThemeChoice theme)
    {
        if (theme == Theme.Choice) Settings.Theme = Theme.Choice = ThemeChoice.Custom;
        Settings.DeleteThemeCopy(theme);
        ShowThemes();
    }

    static Color AccentAt(int i) { return i == 0 ? Theme.NormalAccent : Look.Accents[i]; }

    bool PickColor(ref Color color)
    {
        using (var dialog = new ColorDialog { Color = color, FullOpen = true })
        {
            if (dialog.ShowDialog(TopLevelControl) != DialogResult.OK) return false;
            color = Color.FromArgb(255, dialog.Color);
            return true;
        }
    }

    void ShowPartMenu(Control button, int part)
    {
        var menu = new SoftMenu { Font = Font, ShowImageMargin = false };
        menu.Add(new ToolStripMenuItem("Colour...", null, delegate { Color picked = PartColor(part); if (PickColor(ref picked)) ChangePart(part, picked); }));
        menu.Add(new ToolStripMenuItem("Fade into...", null, delegate { PickFade(part); }));
        menu.Add(new ToolStripMenuItem("No fade", null, delegate { RemoveFade(part); }) { Enabled = Theme.Fade(part) != null });
        menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
        menu.Show(button, new Point(0, button.Height + 2));
    }

    // Adds, changes or removes an outline.
    ColorButton LineButton(string text, string name, string setting, Outline line)
    {
        var button = new ColorButton { Text = text, AccessibleName = name, Color = () => !line.On ? Color.Transparent : line.Color ?? (line == Theme.TextLine ? Theme.Card : Theme.Text), Fade = () => null };
        Action<Action> change = set => { set(); Settings.SaveOutline(setting, line); Theme.OutlineChanged(); };
        button.Click += delegate
        {
            var menu = new SoftMenu { Font = Font, ShowImageMargin = false };
            menu.Add(new ToolStripMenuItem(line.On ? "Remove outline" : "Add outline", null, delegate { change(() => line.On = !line.On); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Add(new ToolStripMenuItem("Colour...", null, delegate
            {
                Color picked = line.Color ?? Color.White;
                if (PickColor(ref picked)) change(() => { line.Color = picked; line.On = true; });
            }));
            menu.Add(new ToolStripMenuItem("Automatic colour", null, delegate { change(() => { line.Color = null; line.On = true; }); }) { Tag = line.On && line.Color == null ? SoftMenu.Current : null });
            menu.Items.Add(new ToolStripSeparator());
            for (int i = 0; i < Outline.Widths.Length; i++)
            {
                int width = i;
                menu.Add(new ToolStripMenuItem(Outline.Widths[i], null, delegate { change(() => { line.Width = width; line.On = true; }); }) { Tag = line.On && line.Width == i ? SoftMenu.Current : null });
            }
            menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
            menu.Show(button, new Point(0, button.Height + 2));
        };
        return button;
    }

    void PickFade(int part)
    {
        Color picked = Theme.Fade(part) ?? Theme.Part(part);
        if (PickColor(ref picked)) ChangePart(Theme.FadeOf + part, picked);
    }

    static void RemoveFade(int part) { ChangePart(Theme.FadeOf + part, Theme.NoFade); }

    static void ChangePart(int part, Color? color)
    {
        if (!Theme.CanEdit) return;
        Settings.SaveThemeColor(Theme.Choice, part, color);
        Theme.SetChange(Theme.Choice, part, color);
    }

    protected override void ThemeChanged() { ShowThemeColors(); base.ThemeChanged(); }

    void ShowThemeColors()
    {
        foreach (Control c in colors.Controls) c.Enabled = Theme.CanEdit;
        resetColors.Enabled = Theme.CanEdit && Theme.IsChanged;
        colors.Visible = Theme.CanEdit;
        copyButton.Visible = !Theme.CanEdit;
        accentBox.Enabled = !Theme.IsController || Theme.CanEdit;
        accentBox.Items[0] = Theme.IsController ? "Theme colour" : Look.AccentNames[0];
        accentBox.Items.RemoveRange(Look.AccentNames.Length, accentBox.Items.Count - Look.AccentNames.Length);
        if (Theme.CanEdit) accentBox.Items.AddRange(new[] { "Fade into...", "No fade" });
        accent = Theme.CurrentAccent;
        SelectAccent();
    }

    void SelectAccent()
    {
        int i = 0;
        while (i < Look.Accents.Length && AccentAt(i).ToArgb() != accent.ToArgb()) i++;
        accentBox.SelectedIndex = -1;   // so a new name for the same item is shown too
        accentBox.SelectedIndex = i;    // the last item is "Custom..."
    }

    void ChangeAccent()
    {
        if (accentBox.SelectedIndex > Look.Accents.Length)
        {
            bool remove = accentBox.SelectedIndex > Look.Accents.Length + 1;
            SelectAccent();
            if (remove) RemoveFade(Theme.AccentPart); else PickFade(Theme.AccentPart);
            return;
        }
        Color picked = accent;
        if (accentBox.SelectedIndex < Look.Accents.Length) picked = AccentAt(accentBox.SelectedIndex);
        else if (!PickColor(ref picked)) { SelectAccent(); return; }
        accent = picked;
        SelectAccent();
        if (Theme.IsController) ChangePart(Theme.AccentPart, picked.ToArgb() == Theme.NormalAccent.ToArgb() ? (Color?)null : picked);
        else Settings.Accent = Theme.BaseAccent = picked;
    }
}

struct BatteryPicture
{
    public string Text;
    public int Percent;      // below 0 = unknown
    public Color Color;
    public bool Charging;

    // The battery symbol, also used in the main window. "h" is the height of its body, which is 2.7 times as wide.
    public void DrawBattery(Graphics g, float x, float y, float h)
    {
        float w = h * 2.7f, gap = h * 0.11f, corner = h * 0.52f;
        using (var pen = new Pen(Theme.Dim, Math.Max(1.6f, h * 0.054f)))
        using (GraphicsPath outline = PadIcons.Box(x, y, w, h, corner, corner)) g.DrawPath(pen, outline);
        using (var tipColor = new SolidBrush(Theme.Dim))
        using (GraphicsPath tip = PadIcons.Box(x + w + h * 0.09f, y + h * 0.3f, h * 0.11f, h * 0.4f, h * 0.11f, h * 0.11f)) g.FillPath(tipColor, tip);
        if (Percent < 0) return;
        float inner = h - 2 * gap, innerCorner = Math.Max(1, corner - 2 * gap);
        using (var fill = new SolidBrush(Color))
        using (GraphicsPath level = PadIcons.Box(x + gap, y + gap, (w - 2 * gap) * Math.Max(Percent, 12) / 100f, inner, innerCorner, innerCorner)) g.FillPath(fill, level);
        if (!Charging) return;
        float cx = x + w / 2, cy = y + h / 2, u = h * 0.3f;
        using (var bolt = new GraphicsPath())
        using (var edge = new Pen(Theme.Card, h * 0.09f) { LineJoin = LineJoin.Round })
        {
            bolt.AddPolygon(new[] { new PointF(cx + u * 0.35f, cy - u), new PointF(cx - u * 0.7f, cy + u * 0.2f), new PointF(cx - u * 0.05f, cy + u * 0.2f),
                new PointF(cx - u * 0.35f, cy + u), new PointF(cx + u * 0.7f, cy - u * 0.2f), new PointF(cx + u * 0.05f, cy - u * 0.2f) });
            g.DrawPath(edge, bolt);
            using (var ink = new SolidBrush(Theme.Text)) g.FillPath(ink, bolt);
        }
    }
}

// Only the percentage and the battery. It can be dragged anywhere, and a double-click opens the full window again.
class CompactForm : FloatingForm
{
    public const int Smallest = 60, Largest = 300;
    const int PanelWidth = 222, RowHeight = 62, Edge = 8;   // the edge is room for the shadow

    readonly Look look;
    readonly Action open;
    readonly ContextMenuStrip menu;
    List<BatteryPicture> rows = new List<BatteryPicture>();
    float scale;
    bool over, dragging, moved;
    Point grabbed;

    public CompactForm(Look look, Icon icon, ContextMenuStrip menu, Action open)
    {
        this.look = look;
        this.menu = menu;
        this.open = open;
        Text = App.Name;
        Icon = icon;
        AccessibleName = "Battery level. Double-click to open the full window.";
    }

    protected override bool Activates { get { return true; } }   // so its menu closes like any other
    protected override void FadedOut() { Close(); }

    public void Start()
    {
        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        place = Settings.CompactPlace ?? new Point(area.Right - pictureSize.Width - 20, area.Top + 20);
        KeepOnScreen();
        Fade(true);
    }

    public void FadeAway() { Fade(false); }

    public void Display(List<BatteryPicture> batteries)
    {
        rows = batteries;
        Redraw();
    }

    void Redraw()
    {
        scale = Theme.Dpi * look.CompactSize / 100;
        var middle = new Point(place.X + pictureSize.Width / 2, place.Y + pictureSize.Height / 2);
        bool resized;
        using (Bitmap b = Draw())
        {
            resized = pictureSize != Size.Empty && b.Size != pictureSize;
            SetPicture(b);
        }
        if (resized) place = new Point(middle.X - pictureSize.Width / 2, middle.Y - pictureSize.Height / 2);
        Strength = look.CompactOpacity / 100.0;
        if (!IsHandleCreated) { OnTop = look.CompactOnTop; return; }
        if (resized) { KeepOnScreen(); Settings.CompactPlace = place; }
        if (OnTop != look.CompactOnTop) SetOnTop(look.CompactOnTop);
        Present();
    }

    void KeepOnScreen()
    {
        Rectangle area = Screen.FromRectangle(new Rectangle(place, pictureSize)).WorkingArea;
        int edge = (int)(Edge * scale);
        place = new Point(Math.Max(area.Left - edge, Math.Min(area.Right + edge - pictureSize.Width, place.X)),
            Math.Max(area.Top - edge, Math.Min(area.Bottom + edge - pictureSize.Height, place.Y)));
    }

    Bitmap Draw()
    {
        using (Theme.In(Area.Top))
        {
            int height = RowHeight * Math.Max(1, rows.Count);
            var b = new Bitmap((int)((PanelWidth + 2 * Edge) * scale), (int)((height + 2 * Edge) * scale), PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(b))
            using (var big = new Font("Arial", 34, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Theme.InCard(0, height))
            using (Brush ink = Theme.Ink(() => Theme.Text))
            using (var middle = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center })
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                g.ScaleTransform(scale, scale);
                g.TranslateTransform(Edge, Edge);
                Theme.Shadow(g, 0, 0, PanelWidth, height, 24, 6);
                Theme.DrawCard(g, 0, 0, PanelWidth, height);
                for (int i = 0; i < rows.Count; i++)
                {
                    float y = i * RowHeight;
                    g.DrawString(rows[i].Text, big, ink, new RectangleF(9, y, 104, RowHeight + 3), middle);
                    using (Theme.At(y + RowHeight / 2f)) rows[i].DrawBattery(g, 112, y + (RowHeight - 33) / 2f, 33);
                }
                if (over)
                {
                    // Shown while the mouse is over it: opens the full window.
                    RectangleF r = OpenButton;
                    using (var fill = new SolidBrush(Theme.Primary)) g.FillEllipse(fill, r);
                    using (var pen = new Pen(Color.White, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) DrawArrows(g, pen, r);
                }
            }
            return b;
        }
    }

    static RectangleF OpenButton { get { return new RectangleF(PanelWidth - 25, 5, 20, 20); } }

    // Two arrows pointing away from each other: make larger.
    public static void DrawArrows(Graphics g, Pen pen, RectangleF r)
    {
        float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, far = r.Width * 0.22f, near = r.Width * 0.06f, head = r.Width * 0.2f;
        for (int s = -1; s <= 1; s += 2)
        {
            g.DrawLine(pen, cx + s * near, cy - s * near, cx + s * far, cy - s * far);
            g.DrawLines(pen, new[] { new PointF(cx + s * (far - head), cy - s * far), new PointF(cx + s * far, cy - s * far), new PointF(cx + s * far, cy - s * (far - head)) });
        }
    }

    bool OnOpenButton(Point p)
    {
        RectangleF r = OpenButton;
        r.Inflate(3, 3);
        return r.Contains(p.X / scale - Edge, p.Y / scale - Edge);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over = true; Redraw(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = false; Redraw(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        dragging = true;
        moved = false;
        grabbed = e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!dragging) return;
        if (!moved && Math.Abs(e.X - grabbed.X) + Math.Abs(e.Y - grabbed.Y) < 4) return;   // a click with a small wobble
        moved = true;
        place.Offset(e.X - grabbed.X, e.Y - grabbed.Y);
        Present();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right) { menu.Show(MousePosition); return; }
        if (!dragging) return;
        dragging = false;
        if (moved)
        {
            KeepOnScreen();
            Present();
            Settings.CompactPlace = place;
        }
        else if (OnOpenButton(e.Location)) open();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && !OnOpenButton(e.Location)) open();
    }
}
