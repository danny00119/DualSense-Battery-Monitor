// The "Controller mouse" window: speed settings and the full list of controls.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

// Speeds in percent of the normal speed.
class MouseSpeed
{
    public const int Slowest = 25, Fastest = 300, Normal = 100;
    public int Stick = Normal, Touchpad = Normal, Scroll = Normal;
    public int Pointer = 200;   // size of the pointer while the mouse is on, also in percent
}

class MouseForm : SoftForm, IFills
{
    readonly float scale;
    readonly MouseSpeed speed;
    readonly Action changed;
    readonly SpeedSlider stick, touchpad, scroll, listSize, pointer;
    readonly Button shortcut;
    readonly SmoothButton sound;
    public Action SwitchSound = delegate { };
    readonly SmoothList profile;
    readonly ControlListView list;
    readonly ProfileList profiles;
    readonly Func<Keys, bool> setShortcut;
    readonly Func<string> shortcutText;
    readonly SoftPanel speedCard, listCard;
    bool capturing;

    public MouseForm(float scale, Icon icon, ProfileList profiles, Action profileChanged, Action<bool> editProfiles, MouseSpeed speed, Action changed, int size, Action<int> sizeChanged, Action showOverlay, Func<string> shortcutText, Func<Keys, bool> setShortcut)
    {
        this.shortcutText = shortcutText;
        this.setShortcut = setShortcut;
        this.scale = scale;
        this.profiles = profiles;
        this.speed = speed;
        this.changed = changed;
        Text = "Controller mouse";
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScroll = true;
        KeyPreview = true;
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        Deactivate += delegate { StopCapture(); };
        Leave += delegate { StopCapture(); };

        var heading = new Font("Arial", 17 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        var body = new Font("Arial", 14 * scale, GraphicsUnit.Pixel);
        Font = body;
        Disposed += delegate { heading.Dispose(); body.Dispose(); };

        speedCard = new SoftPanel(scale) { Area = Area.Top, Bounds = new Rectangle(S(12), S(12), S(880), S(160)) };
        listCard = new SoftPanel(scale) { Location = new Point(S(12), S(184)) };
        Controls.Add(speedCard);
        Controls.Add(listCard);

        AddText(speedCard, "Speed and size", heading, 21, 15);
        stick = AddSlider("Stick pointer", speed.Stick, 0);
        touchpad = AddSlider("Touchpad pointer", speed.Touchpad, 1);
        scroll = AddSlider("Scrolling", speed.Scroll, 2);
        listSize = new SpeedSlider(scale, "Controls overlay size", size, ControlsOverlay.Smallest, ControlsOverlay.Largest(Theme.Dpi, Screen.PrimaryScreen.WorkingArea)) { Bounds = Place(3) };
        listSize.ValueChanged += delegate { sizeChanged(listSize.Value); };
        speedCard.Controls.Add(listSize);

        pointer = new SpeedSlider(scale, "Pointer size", speed.Pointer, BigPointer.Normal, BigPointer.Largest) { Bounds = new Rectangle(S(24), S(106), S(196), S(46)) };
        pointer.ValueChanged += delegate { speed.Pointer = pointer.Value; changed(); };
        speedCard.Controls.Add(pointer);
        var bigger = new SmoothButton { Text = "Bigger", AccessibleName = "Bigger pointer", Bounds = new Rectangle(S(236), S(114), S(92), S(30)) };
        bigger.Click += delegate { pointer.Value += 50; };
        speedCard.Controls.Add(bigger);
        var normal = new SmoothButton { Text = "Reset", AccessibleName = "Reset the pointer size", Bounds = new Rectangle(S(338), S(114), S(92), S(30)) };
        normal.Click += delegate { pointer.Value = BigPointer.Normal; };
        speedCard.Controls.Add(normal);
        var volume = new SpeedSlider(scale, "Keyboard sounds", Settings.KeyboardVolume, 0, 100) { Bounds = new Rectangle(S(448), S(106), S(196), S(46)) };
        volume.ValueChanged += delegate { Settings.KeyboardVolume = KeySounds.Volume = volume.Value; KeySounds.Play(KeySound.Press); };
        speedCard.Controls.Add(volume);
        sound = new SmoothButton { AccessibleName = "Turn the keyboard sounds on or off", Bounds = new Rectangle(S(660), S(114), S(94), S(30)) };
        sound.Click += delegate { SwitchSound(); KeySounds.Play(KeySound.Switch); };
        speedCard.Controls.Add(sound);
        var style = new SmoothList { AccessibleName = "Keyboard sound", Bounds = new Rectangle(S(760), S(114), S(96), S(30)) };
        style.Items.AddRange(KeySounds.Styles);
        style.SelectedIndex = KeySounds.Style = Settings.KeyboardStyle;
        style.SelectionChangeCommitted += delegate
        {
            Settings.KeyboardStyle = KeySounds.Style = style.SelectedIndex;
            KeySounds.Play(KeySound.Enter);   // to hear what it is like
        };
        speedCard.Controls.Add(style);
        KeySounds.On = Settings.KeyboardSounds;
        KeySounds.Volume = Settings.KeyboardVolume;
        ShowSound();

        var reset = new SmoothButton { Text = "Reset to 100%" };
        reset.Bounds = new Rectangle(S(726), S(12), S(130), S(30));
        reset.Click += delegate { stick.Value = touchpad.Value = scroll.Value = MouseSpeed.Normal; listSize.Value = ControlsOverlay.Normal; pointer.Value = BigPointer.Normal; };
        speedCard.Controls.Add(reset);

        AddText(listCard, "Controls", heading, 21, 17);
        int y = S(13);
        var show = new SmoothButton { Text = "Show on screen", Primary = true };
        show.Bounds = new Rectangle(S(726), y, S(130), S(30));
        show.Click += delegate { showOverlay(); };
        listCard.Controls.Add(show);
        var label = new SmoothLabel { Text = "Shortcut", TextAlign = ContentAlignment.MiddleLeft, Bounds = new Rectangle(S(448), y, S(70), S(30)) };
        listCard.Controls.Add(label);
        shortcut = new SmoothButton { Text = shortcutText(), AccessibleName = "Change the shortcut" };
        shortcut.Bounds = new Rectangle(S(520), y, S(196), S(30));
        shortcut.Click += delegate { capturing = true; shortcut.Text = "Press new keys..."; };
        listCard.Controls.Add(shortcut);
        profile = new SmoothList { AccessibleName = "Profile", Bounds = new Rectangle(S(120), y, S(154), S(30)) };
        profile.SelectionChangeCommitted += delegate 
        {
            if (profile.SelectedIndex == profiles.All.Count) { ShowProfile(); editProfiles(true); return; }
            profiles.Choose(profiles.All[profile.SelectedIndex]);
            profileChanged();
        };
        listCard.Controls.Add(profile);
        var edit = new SmoothButton { Text = "Edit profiles", Bounds = new Rectangle(S(282), y, S(98), S(30)) };
        edit.Click += delegate { editProfiles(false); };
        listCard.Controls.Add(edit);
        var grid = new SmoothButton { Text = "Grid", AccessibleName = "Lines between the controls", Primary = ControlList.Grid, Bounds = new Rectangle(S(388), y, S(52), S(30)) };
        grid.Click += delegate
        {
            Settings.Grid = ControlList.Grid = grid.Primary = !ControlList.Grid;
            grid.Invalidate();
            profileChanged();   // draws this list and the controls overlay again
        };
        listCard.Controls.Add(grid);
        list = new ControlListView(scale) { Location = new Point(S(24), S(50)) };
        listCard.Controls.Add(list);
        listCard.Size = new Size(S(880), list.Bottom + S(16));
        ShowProfile();

        int tallest = Screen.PrimaryScreen.WorkingArea.Height - S(60), height = listCard.Bottom + S(12);
        ClientSize = new Size(S(904) + (height > tallest ? SystemInformation.VerticalScrollBarWidth : 0), Math.Min(height, tallest));
    }

    public void Fill(int width, int height)
    {
        Rectangle r = Spread.Natural(speedCard);
        int edge = S(24), old = r.Width - 2 * edge;
        Spread.Card(speedCard, new Rectangle(r.X, r.Y, width - 2 * r.X, r.Height), 0, (c, at, more) =>
        {
            float wider = (old + more) / (float)old;
            if (c is SpeedSlider || at.Y > S(100)) return new Rectangle(edge + (int)((at.X - edge) * wider), at.Y, (int)(at.Width * wider), at.Height);
            if (at.X > S(700)) at.X += more; else if (at.X > S(440)) at.X += more / 2;
            return at;
        });
        r = Spread.Natural(listCard);
        Rectangle inside = Spread.Natural(list);
        var to = new Rectangle(r.X, r.Y, width - 2 * r.X, Math.Max(r.Height, height - r.Y - S(16)));
        Spread.Card(listCard, to, r.Height);
        list.Bounds = new Rectangle(inside.X, inside.Y, inside.Width + to.Width - r.Width, inside.Height + to.Height - r.Height);
        list.Invalidate();
    }

    int S(int value) { return (int)(value * scale); }
    Rectangle Place(int slider) { return new Rectangle(S(24 + slider * 212), S(52), S(196), S(46)); }

    // After the size was changed with the controller.
    public void ShowListSize(int size) { listSize.Value = size; }

    // After another profile was chosen or the profile was changed.
    public void ShowProfile()
    {
        profile.Items.Clear();
        foreach (Profile p in profiles.All) profile.Items.Add(p.Name);
        profile.Items.Add(ProfileForm.NewItem);
        profile.SelectedIndex = -1;
        profile.SelectedIndex = profiles.All.IndexOf(profiles.Current);
        list.ShowProfile();
    }

    public void ShowSound()
    {
        sound.Primary = KeySounds.On;
        sound.Text = KeySounds.On ? "Sound on" : "Sound off";
        sound.Invalidate();
    }

    public void ShowPointerSize(int size) { pointer.Value = size; }

    public void StopCapture()
    {
        capturing = false;
        shortcut.Text = shortcutText();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keys)
    {
        if (!capturing) return base.ProcessCmdKey(ref msg, keys);
        Keys key = keys & Keys.KeyCode;
        if (key == Keys.Escape) { StopCapture(); return true; }
        if (key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu || key == Keys.LWin || key == Keys.RWin) return true;
        if (!MainForm.IsUsableHotkey(keys)) shortcut.Text = "Use Ctrl + Shift + key";
        else if (!setShortcut(keys)) shortcut.Text = "In use, try another";
        else StopCapture();
        return true;
    }

    SpeedSlider AddSlider(string name, int value, int place)
    {
        var slider = new SpeedSlider(scale, name, value, MouseSpeed.Slowest, MouseSpeed.Fastest) { Bounds = Place(place) };
        slider.ValueChanged += delegate
        {
            speed.Stick = stick.Value;
            speed.Touchpad = touchpad.Value;
            speed.Scroll = scroll.Value;
            changed();
        };
        speedCard.Controls.Add(slider);
        return slider;
    }

    void AddText(Control card, string text, Font font, int x, int y)
    {
        card.Controls.Add(new SmoothLabel { Text = text, Font = font, Ink = () => Theme.Heading, AutoSize = true, Location = new Point(S(x), S(y)) });
    }
}

// A slider with its name and value above the line. 100% sits near the middle, so slow speeds are as easy to set as fast ones.
class SpeedSlider : Control
{
    const int Step = 5, Edge = 9;
    readonly float scale;
    readonly int least, most;
    int value;
    public event EventHandler ValueChanged;

    public SpeedSlider(float scale, string name, int value, int least, int most)
    {
        this.scale = scale;
        this.least = least;
        this.most = Math.Max(most, least + Step);
        this.value = Math.Max(least, Math.Min(this.most, value));
        AccessibleName = name;
        AccessibleRole = AccessibleRole.Slider;
        TabStop = true;
        Cursor = BigPointer.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
    }

    public int Value
    {
        get { return value; }
        set
        {
            int next = Math.Max(least, Math.Min(most, value));
            if (next == this.value) return;
            this.value = next;
            Invalidate();
            AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
            if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
        }
    }

    // From 0 it is an even line, such as for a volume.
    double Place(int value) { return least == 0 ? (double)value / most : Math.Max(0, Math.Min(1, Math.Log((double)value / least) / Math.Log((double)most / least))); }

    void SetFromMouse(int x)
    {
        double place = Math.Max(0, Math.Min(1, (x / scale - Edge) / (Width / scale - 2 * Edge)));
        Value = (int)Math.Round((least == 0 ? most * place : least * Math.Pow((double)most / least, place)) / Step) * Step;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button == MouseButtons.Left && e.Y > Height * 0.4) SetFromMouse(e.X);
        else Capture = false;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button == MouseButtons.Left && Capture) SetFromMouse(e.X);
    }

    protected override bool IsInputKey(Keys key)
    {
        return key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down || base.IsInputKey(key);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) Value -= Step;
        else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) Value += Step;
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaintBackground(PaintEventArgs e) { if (Theme.CardsFade) Theme.PaintBehind(e.Graphics, this); else base.OnPaintBackground(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (Theme.In(this))
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.ScaleTransform(scale, scale);
            float width = Width / scale, line = 33, length = width - 2 * Edge, x = Edge + length * (float)Place(value), normal = Edge + length * (float)Place(MouseSpeed.Normal);
            using (var font = new Font("Arial", 14, GraphicsUnit.Pixel))
            using (var text = new SolidBrush(Theme.Text))
            using (var right = new StringFormat { Alignment = StringAlignment.Far })
            {
                g.DrawString(AccessibleName, font, text, 0, 0);
                g.DrawString(value + "%", font, text, new RectangleF(width - 80, 0, 80, 20), right);
            }
            using (var back = new Pen(Theme.Track, 5) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (Brush accent = Theme.AccentFill(this, width))
            using (var front = new Pen(accent, 5) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(back, Edge, line, width - Edge, line);
                g.DrawLine(front, Edge, line, x, line);
            }
            if (least > 0) using (var tick = new Pen(Theme.Dim, 1.5f)) g.DrawLine(tick, normal, line + 7, normal, line + 11);
            using (var shadow = new SolidBrush(Color.FromArgb(55, 0, 0, 0))) g.FillEllipse(shadow, x - 9, line - 8, 18, 18);
            g.FillEllipse(Brushes.White, x - 8, line - 8, 16, 16);
            if (Focused && ShowFocusCues) using (var ring = new Pen(Theme.Accent, 2)) g.DrawEllipse(ring, x - 9, line - 9, 18, 18);
        }
    }

    protected override AccessibleObject CreateAccessibilityInstance() { return new SliderInfo(this); }

    class SliderInfo : ControlAccessibleObject
    {
        readonly SpeedSlider slider;
        public SliderInfo(SpeedSlider slider) : base(slider) { this.slider = slider; }
        public override string Value { get { return slider.Value + "%"; } set { int v; if (int.TryParse(value.TrimEnd('%'), out v)) slider.Value = v; } }
    }
}
