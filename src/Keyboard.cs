// The keyboard for typing with the controller. It shows over other programs and never takes the focus, so the text goes to the program in front.
// The letters come from the keyboard layouts that are installed in Windows, so it works in any of their languages.
using System;
using Accessibility;
using System.Threading;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

enum KeyAction { Left, Right, Up, Down, Press, Backspace, Space, Enter, Shift, Symbols, Language, CaretLeft, CaretRight, Sound, Close }

// Where the keyboard is and which key is chosen. The enlarged view follows it.
class KeyboardSpot
{
    public readonly Rectangle Area;
    public readonly Point Key;
    public readonly Rectangle Text;   // where the typed text goes
    public KeyboardSpot(Rectangle area, Point key, Rectangle text) { Area = area; Key = key; Text = text; }
}

// The blinking line of the text field in use. Windows knows it for most programs, web browsers included.
static class TextCaret
{
    static int busy;
    static Rectangle found;

    public static Rectangle Last { get { lock (typeof(TextCaret)) return found; } }

    // Empty if it is not known. Asked on another thread, because the other program may be slow to answer.
    public static Rectangle Find(int wait)
    {
        if (Interlocked.Exchange(ref busy, 1) == 1) return Rectangle.Empty;
        var done = new ManualResetEvent(false);
        ThreadPool.QueueUserWorkItem(delegate
        {
            Rectangle now = Rectangle.Empty;
            try { now = Ask(); }
            catch (Exception) { }   // the program was just closed, or does not tell
            lock (typeof(TextCaret)) found = now;
            busy = 0;
            done.Set();
        });
        return done.WaitOne(wait) ? Last : Rectangle.Empty;
    }

    static Rectangle Ask()
    {
        IntPtr window = GetForegroundWindow();
        int process;
        var info = new ThreadInfo { Size = Marshal.SizeOf(typeof(ThreadInfo)) };
        if (!GetGUIThreadInfo(GetWindowThreadProcessId(window, out process), ref info) || info.Focus == IntPtr.Zero) return Rectangle.Empty;
        Guid kind = typeof(IAccessible).GUID;
        object caret;
        if (AccessibleObjectFromWindow(info.Focus, 0xFFFFFFF8, ref kind, out caret) != 0 || caret == null) return Rectangle.Empty;
        int x, y, width, height;
        ((IAccessible)caret).accLocation(out x, out y, out width, out height, 0);
        Marshal.ReleaseComObject(caret);
        var place = new Rectangle(x, y, Math.Max(1, width), height);
        Edges e;
        GetWindowRect(window, out e);
        return height > 0 && height < 400 && Rectangle.FromLTRB(e.Left, e.Top, e.Right, e.Bottom).Contains(place.Location) ? place : Rectangle.Empty;
    }

    [StructLayout(LayoutKind.Sequential)] struct Edges { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct ThreadInfo { public int Size, Flags; public IntPtr Active, Focus, Capture, Menu, Moving, Caret; public Edges Place; }
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(int thread, ref ThreadInfo info);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Edges place);
    [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(IntPtr window, uint part, ref Guid kind, [MarshalAs(UnmanagedType.Interface)] out object found);
}

// Which keys there are, which one is chosen and what it types.
class KeyBoard
{
    public const int Columns = 12, Rows = 5, BottomRow = 4;

    // The places of the keys on a real keyboard (scan codes). 0 = the @ sign, which is hard to reach in many languages.
    static readonly byte[][] places =
    {
        new byte[] { 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13 },
        new byte[] { 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27 },
        new byte[] { 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 43 },
        new byte[] { 41, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 0 }
    };
    static readonly string[] symbols = { "1234567890-=", "!@#$%^&*()_+", "[]{}<>\\|/?~`", ".,:;'\"\u201E\u201C\u201D\u2026\u20AC\u2116" };

    public static readonly KeyAction[] Bottom = { KeyAction.Shift, KeyAction.Symbols, KeyAction.Language, KeyAction.Space, KeyAction.Backspace, KeyAction.Enter };
    static readonly int[] bottomStarts = { 0, 2, 4, 5, 8, 10, 12 };

    IntPtr[] layouts = new IntPtr[1];
    int layout;
    bool chosen;      // the user picked a language, so it is used the next time too
    int aim;          // the column it came along, so going over a wide key and back returns to the same key
    readonly string[,] texts = new string[BottomRow, Columns];

    public int Row { get; private set; }
    public int Column { get; private set; }   // in the bottom row: which key
    public bool SymbolsShown { get; private set; }
    public int Shift { get; private set; }    // 1 = for the next letter, 2 = stays on

    public Action<string> Type = delegate { };
    public Action<ushort> Tap = delegate { };

    public void Open(IntPtr current)
    {
        var found = new IntPtr[32];
        int count = GetKeyboardLayoutList(found.Length, found);
        Array.Resize(ref found, Math.Max(1, count));
        IntPtr wanted = chosen && Array.IndexOf(found, layouts[layout]) >= 0 ? layouts[layout] : current;
        layouts = found;
        layout = Math.Max(0, Array.IndexOf(layouts, wanted));
        Row = 2;
        Column = aim = 4;   // in the middle, so nothing is far away
        SymbolsShown = false;
        Shift = 0;
        ReadTexts();
    }

    public int Languages { get { return layouts.Length; } }

    public string Language
    {
        get
        {
            try { return CultureInfo.GetCultureInfo((int)(layouts[layout].ToInt64() & 0xFFFF)).TwoLetterISOLanguageName.ToUpperInvariant(); }
            catch (ArgumentException) { return "?"; }
        }
    }

    public string Text(int row, int column) { return texts[row, column]; }

    public static int Start(int row, int column) { return row == BottomRow ? bottomStarts[column] : column; }
    public static int Span(int row, int column) { return row == BottomRow ? bottomStarts[column + 1] - bottomStarts[column] : 1; }
    public static int KeysIn(int row) { return row == BottomRow ? Bottom.Length : Columns; }

    public void Choose(int row, int column)
    {
        Row = row;
        Column = column;
        aim = Start(row, column);
    }

    public void Do(KeyAction action)
    {
        switch (action)
        {
            case KeyAction.Left: Choose(Row, (Column + KeysIn(Row) - 1) % KeysIn(Row)); break;
            case KeyAction.Right: Choose(Row, (Column + 1) % KeysIn(Row)); break;
            case KeyAction.Up: GoToRow((Row + Rows - 1) % Rows); break;
            case KeyAction.Down: GoToRow((Row + 1) % Rows); break;
            case KeyAction.Press:
                if (Row == BottomRow) { Do(Bottom[Column]); break; }
                if (texts[Row, Column] == "") break;
                Type(texts[Row, Column]);
                if (Shift == 1) { Shift = 0; ReadTexts(); }
                break;
            case KeyAction.Backspace: Tap(0x08); break;
            case KeyAction.Space: Tap(0x20); break;
            case KeyAction.Enter: Tap(0x0D); break;
            case KeyAction.CaretLeft: Tap(0x25); break;
            case KeyAction.CaretRight: Tap(0x27); break;
            case KeyAction.Shift:
                if (SymbolsShown) { SymbolsShown = false; Shift = 1; }
                else Shift = (Shift + 1) % 3;
                ReadTexts();
                break;
            case KeyAction.Symbols: SymbolsShown = !SymbolsShown; Shift = 0; ReadTexts(); break;
            case KeyAction.Language:
                layout = (layout + 1) % layouts.Length;
                chosen = true;
                SymbolsShown = false;
                ReadTexts();
                break;
        }
    }

    void GoToRow(int row)
    {
        Row = row;
        Column = row == BottomRow ? Array.FindLastIndex(bottomStarts, s => s <= aim) : aim;
    }

    void ReadTexts()
    {
        var held = new byte[256];
        if (Shift == 1) held[0x10] = 0x80;
        if (Shift == 2) held[0x14] = 1;
        for (int row = 0; row < BottomRow; row++)
            for (int i = 0; i < Columns; i++)
            {
                byte place = places[row][i];
                texts[row, i] = SymbolsShown ? symbols[row][i].ToString() : place == 0 ? "@" : Letter(place, held, layouts[layout]);
            }
    }

    static string Letter(uint place, byte[] held, IntPtr layout)
    {
        var text = new StringBuilder(8);
        int length = ToUnicodeEx(MapVirtualKeyExW(place, 3, layout), place, held, text, text.Capacity, 4, layout);   // 4 = leave the real keyboard alone
        if (length < 0) length = 1;   // an accent that waits for a letter: typed on its own
        string s = text.ToString();
        s = s.Substring(0, Math.Min(length, s.Length));
        return s != "" && char.IsControl(s[0]) ? "" : s;
    }

    [DllImport("user32.dll")] static extern int GetKeyboardLayoutList(int count, IntPtr[] list);
    [DllImport("user32.dll")] static extern uint MapVirtualKeyExW(uint code, uint type, IntPtr layout);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ToUnicodeEx(uint key, uint scan, byte[] state, StringBuilder text, int size, uint flags, IntPtr layout);
}

class KeyboardForm : FloatingForm
{
    const int Unit = 72, RowHeight = 62, Edge = 20, Gap = 6, HintHeight = 40;   // before it is scaled to the screen
    const int PanelWidth = KeyBoard.Columns * Unit + 2 * Edge, PanelHeight = KeyBoard.Rows * RowHeight + Edge + HintHeight;
    const double PartOfScreen = 0.54;

    readonly KeyBoard keys = new KeyBoard { Type = PadMouse.Type, Tap = PadMouse.TapKey };
    Rectangle screen;
    float scale;
    bool atTop;

    // Everything that moves. Times are in seconds.
    const double PopTime = 0.2, RingTime = 0.4, FlyTime = 0.45;
    class Effect { public RectangleF Key; public string Text; public double Age; }
    readonly Timer motion = new Timer { Interval = 10 };
    readonly Stopwatch clock = new Stopwatch();
    readonly List<Effect> effects = new List<Effect>();   // a ring around a pressed key, and the letter that flies up from it
    RectangleF glow;                 // where the highlight is now, on its way to the chosen key
    KeyAction? popped;               // a key of the bottom row that was just used
    double popAge = 1, pressAge = 1;
    Bitmap still;                    // the keyboard without anything that moves

    public Action Changed = delegate { }, SwitchSound = delegate { };
    public Func<double> Zoom = () => 1;        // how much the screen is enlarged
    readonly Timer watch = new Timer { Interval = 150 };   // the typed text moves on
    Rectangle typed;
    double zoom = 1;
    int percent;

    public KeyboardForm()
    {
        Text = "Controller keyboard";
        motion.Tick += delegate { Animate(); };
        watch.Tick += delegate { FollowText(); };
    }

    protected override double FadeSeconds { get { return 0.34; } }
    protected override int Slide { get { return (int)(70 * scale) * (atTop ? -1 : 1); } }   // in from the nearest edge of the screen

    public KeyBoard Keys { get { return keys; } }

    // Null while it is closed.
    public KeyboardSpot Spot
    {
        get
        {
            if (!showing) return null;
            RectangleF k = KeyPlace(keys.Row, keys.Column);
            return new KeyboardSpot(new Rectangle(place, pictureSize), new Point(place.X + (int)((k.X + k.Width / 2) * scale), place.Y + (int)((k.Y + k.Height / 2) * scale)), typed);
        }
    }

    public void Toggle(int percent)
    {
        if (showing) { CloseKeyboard(); return; }
        // Without a text cursor, the text field is usually where the pointer just clicked.
        Point pointer = MousePosition;
        typed = TextCaret.Find(150);
        if (typed.IsEmpty) typed = new Rectangle(pointer.X, pointer.Y - 12, 1, 24);
        screen = Screen.FromRectangle(typed).WorkingArea;
        zoom = Zoom();
        int process;
        keys.Open(GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), out process)));
        effects.Clear();
        popAge = pressAge = 1;
        glow = KeyPlace(keys.Row, keys.Column);
        atTop = false;
        SetSize(percent);
        if (zoom == 1) { atTop = typed.Bottom > place.Y - 12; SetSize(percent); }   // the text stays free
        else watch.Start();
        Redraw();
        Fade(true);
        KeySounds.Play(KeySound.Open);
        Changed();
    }

    public void CloseKeyboard()
    {
        if (!showing) return;
        watch.Stop();
        Fade(false);
        KeySounds.Play(KeySound.Close);
        Changed();
    }

    // A new size or theme while it is open.
    public void Refresh(int percent)
    {
        if (!showing) return;
        SetSize(percent);
        Redraw();
        Changed();
    }

    public void Do(KeyAction action)
    {
        if (!showing) return;
        if (action == KeyAction.Close) { CloseKeyboard(); return; }
        if (action == KeyAction.Sound)
        {
            SwitchSound();
            KeySounds.Play(KeySound.Switch);   // only heard when it was switched on
            return;
        }
        bool bottom = action == KeyAction.Press && keys.Row == KeyBoard.BottomRow;
        KeyAction used = bottom ? KeyBoard.Bottom[keys.Column] : action;
        RectangleF key = KeyPlace(keys.Row, keys.Column);
        string text = used == KeyAction.Press ? keys.Text(keys.Row, keys.Column) : "";
        keys.Do(action);

        RectangleF now = KeyPlace(keys.Row, keys.Column);
        int place = Array.IndexOf(KeyBoard.Bottom, used);
        if (place >= 0) key = KeyPlace(KeyBoard.BottomRow, place);
        bool moved = action < KeyAction.Press, empty = used == KeyAction.Press && text == "";
        if (!empty) KeySounds.Play(Sound(used), Middle(moved ? now : key), moved ? KeySounds.RowPitch(keys.Row) : 1);
        if (action == KeyAction.Press) pressAge = 0;
        if (place >= 0) { popped = used; popAge = 0; }
        if (place >= 0 || text != "") effects.Add(new Effect { Key = key, Text = text });
        if (effects.Count > 8) effects.RemoveAt(0);
        if (!moved && !empty) Redraw();   // letters may have changed
        if (!motion.Enabled) { clock.Restart(); motion.Start(); }
        Changed();
    }

    static KeySound Sound(KeyAction action)
    {
        return action < KeyAction.Press ? KeySound.Move : action == KeyAction.Press ? KeySound.Press : action == KeyAction.Space ? KeySound.Space :
            action == KeyAction.Backspace ? KeySound.Delete : action == KeyAction.Enter ? KeySound.Enter :
            action == KeyAction.CaretLeft || action == KeyAction.CaretRight ? KeySound.Caret : KeySound.Switch;
    }

    static double Middle(RectangleF key) { return (key.X + key.Width / 2) / PanelWidth * 2 - 1; }

    void Animate()
    {
        double seconds = Math.Min(0.05, clock.Elapsed.TotalSeconds);
        clock.Restart();
        RectangleF goal = KeyPlace(keys.Row, keys.Column);
        float step = (float)(1 - Math.Exp(-seconds * 26));
        glow = new RectangleF(glow.X + (goal.X - glow.X) * step, glow.Y + (goal.Y - glow.Y) * step, glow.Width + (goal.Width - glow.Width) * step, glow.Height + (goal.Height - glow.Height) * step);
        bool there = Math.Abs(glow.X - goal.X) + Math.Abs(glow.Y - goal.Y) + Math.Abs(glow.Width - goal.Width) < 0.5f;
        if (there) glow = goal;
        popAge += seconds;
        pressAge += seconds;
        foreach (Effect e in effects) e.Age += seconds;
        effects.RemoveAll(e => e.Age >= Math.Max(RingTime, FlyTime));
        if (there && popAge >= PopTime && pressAge >= PopTime && effects.Count == 0) motion.Stop();
        Draw();
    }

    // Only while the screen is enlarged. The keyboard moves along when the text gets under it or too far away to see both.
    void FollowText()
    {
        Rectangle now = TextCaret.Find(0);
        if (now.IsEmpty) now = TextCaret.Last;
        if (!showing || now.IsEmpty || now == typed || !screen.Contains(now.Location)) return;
        typed = now;
        var area = new Rectangle(place, pictureSize);
        Rectangle both = Rectangle.Union(area, now);
        if (area.IntersectsWith(Rectangle.Inflate(now, 0, 6)) || both.Width > screen.Width / zoom * 0.96 || both.Height > screen.Height / zoom * 0.96)
        {
            SetSize(percent);
            Redraw();
        }
        Changed();
    }

    void SetSize(int percent)
    {
        this.percent = percent;
        double width = Math.Max(screen.Width * PartOfScreen, Math.Min(PanelWidth, screen.Width)) * percent / 100;
        width = Math.Min(width, Math.Min(screen.Width * 0.96, screen.Height * 0.6 * PanelWidth / PanelHeight));
        double seenWide = screen.Width / zoom, seenHigh = screen.Height / zoom;
        if (zoom > 1) width = Math.Min(width, Math.Min(seenWide * 0.92, seenHigh * 0.62 * PanelWidth / PanelHeight));
        scale = (float)(width / PanelWidth);
        int height = (int)(PanelHeight * scale), margin = screen.Height / 60;
        if (zoom > 1)
        {
            // Enlarged, only a part of the screen is seen. So it goes right below the text, or above it, with a few lines of room.
            int room = (int)Math.Max(8, Math.Min(Math.Max(40, typed.Height * 2.5), (seenHigh - height - typed.Height) * 0.8));
            atTop = typed.Bottom + room + height > screen.Bottom;
            int left = typed.X - (int)width / 2;
            place = new Point(Math.Max(screen.Left + 4, Math.Min(screen.Right - (int)width - 4, left)), Math.Max(screen.Top, atTop ? typed.Top - room - height : typed.Bottom + room));
            return;
        }
        place = new Point(screen.Left + (screen.Width - (int)width) / 2, atTop ? screen.Top + margin : screen.Bottom - height - margin);
    }

    static RectangleF KeyPlace(int row, int column)
    {
        return new RectangleF(Edge + KeyBoard.Start(row, column) * Unit + Gap / 2f, Edge + row * RowHeight + Gap / 2f, KeyBoard.Span(row, column) * Unit - Gap, RowHeight - Gap);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0021 /* WM_MOUSEACTIVATE */) { m.Result = new IntPtr(3); return; }   // the click counts, but the text field keeps the focus
        base.WndProc(ref m);
    }

    // A tap on the touchpad, or a real mouse.
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        for (int row = 0; row < KeyBoard.Rows; row++)
            for (int i = 0; i < KeyBoard.KeysIn(row); i++)
                if (KeyPlace(row, i).Contains(e.X / scale, e.Y / scale))
                {
                    keys.Choose(row, i);
                    Do(KeyAction.Press);
                    return;
                }
    }

    void Draw()
    {
        using (Bitmap b = Picture()) SetPicture(b);
        if (Visible) Present();
    }

    void Redraw()
    {
        if (still != null) still.Dispose();
        still = null;
        Draw();
    }

    // A pressed key gets smaller and springs back.
    static float Pop(double age) { return age >= PopTime ? 0 : (float)(Math.Sin(age / PopTime * Math.PI * 1.5) * (1 - age / PopTime)); }

    static RectangleF Grow(RectangleF r, float by) { r.Inflate(by, by); return r; }
    static GraphicsPath Box(RectangleF k, float round = 12) { return PadIcons.Box(k.X, k.Y, k.Width, k.Height, round, round); }

    void Prepare(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.ScaleTransform(scale, scale);
    }

    Bitmap Picture()
    {
        if (still == null) still = Still();
        var picture = still.Clone(new Rectangle(Point.Empty, still.Size), PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(picture))
        using (Theme.InCard(0, PanelHeight))
        using (Theme.At(glow.Y + glow.Height / 2))
        using (var ring = new Pen(Theme.Text, 2.5f))
        {
            Prepare(g);
            int place = popped == null ? -1 : Array.IndexOf(KeyBoard.Bottom, popped.Value);
            if (place >= 0 && popAge < PopTime) using (Theme.At(KeyPlace(KeyBoard.BottomRow, 0).Y + RowHeight / 2)) DrawKey(g, KeyBoard.BottomRow, place, Grow(KeyPlace(KeyBoard.BottomRow, place), -5 * Pop(popAge)), Theme.Hover, Theme.Text);

            RectangleF k = Grow(glow, 1.5f - 6 * Pop(pressAge));
            for (int i = 7; i > 0; i--)   // a soft glow around the chosen key
                using (GraphicsPath around = Box(Grow(k, i * 1.7f), 12 + i * 1.7f))
                using (var soft = new SolidBrush(Color.FromArgb(13, Theme.Accent))) g.FillPath(soft, around);
            using (GraphicsPath box = Box(k))
            using (Brush accent = Chosen(k))
            {
                g.FillPath(accent, box);
                // The letters turn white exactly where the highlight is, also while it moves.
                GraphicsState before = g.Save();
                g.SetClip(box, CombineMode.Intersect);
                for (int row = 0; row < KeyBoard.Rows; row++)
                    for (int i = 0; i < KeyBoard.KeysIn(row); i++)
                        if (KeyPlace(row, i).IntersectsWith(k)) DrawKey(g, row, i, KeyPlace(row, i), null, Color.White);
                g.Restore(before);
                g.DrawPath(ring, box);
            }
            foreach (Effect e in effects) using (Theme.At(e.Key.Y)) DrawEffect(g, e);
        }
        return picture;
    }

    static void DrawEffect(Graphics g, Effect e)
    {
        double part = e.Age / RingTime, out1 = 1 - (1 - part) * (1 - part);
        if (part < 1)
            using (GraphicsPath box = Box(Grow(e.Key, 2 + (float)out1 * 13), 14 + (float)out1 * 9))
            using (var pen = new Pen(Color.FromArgb((int)(210 * (1 - part)), Theme.Accent), 3.5f - 2.5f * (float)part)) g.DrawPath(pen, box);
        part = e.Age / FlyTime;
        if (e.Text == "" || part >= 1) return;
        float size = 25 + 9 * (float)part, up = 20 + 34 * (float)(1 - (1 - part) * (1 - part));
        using (var font = new Font("Arial", size, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var ink = new SolidBrush(Color.FromArgb((int)(255 * (1 - part * part)), Theme.Text)))
        using (StringFormat centre = Centre()) g.DrawString(e.Text, font, ink, new RectangleF(e.Key.X - 20, e.Key.Y - up, e.Key.Width + 40, e.Key.Height), centre);
    }

    static StringFormat Centre()
    {
        return new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
    }

    void DrawKey(Graphics g, int row, int i, RectangleF k, Color? fill, Color color)
    {
        if (fill != null)
            using (GraphicsPath box = Box(k))
            using (var brush = new SolidBrush(fill.Value)) g.FillPath(brush, box);
        bool bottom = row == KeyBoard.BottomRow;
        KeyAction action = bottom ? KeyBoard.Bottom[i] : KeyAction.Press;
        using (var font = new Font("Arial", bottom ? 17 : 25, GraphicsUnit.Pixel))
        using (var ink = new SolidBrush(color))
        using (StringFormat centre = Centre())
        {
            if (!bottom) { g.DrawString(keys.Text(row, i), font, ink, k, centre); return; }
            if (action == KeyAction.Language) { g.DrawString(keys.Language, font, ink, k, centre); return; }   // too narrow for its icon
            PadIcons.DrawLine(g, "{" + Button(action) + "}", font, ink, k.X + 9, k.Y + k.Height / 2);
            g.DrawString(Word(action), font, ink, new RectangleF(k.X + 38, k.Y, k.Width - 44, k.Height), centre);
        }
    }

    Bitmap Still()
    {
        var picture = new Bitmap((int)(PanelWidth * scale), (int)(PanelHeight * scale), PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(picture))
        using (var hint = new Font("Arial", 15, GraphicsUnit.Pixel))
        using (Theme.InCard(0, PanelHeight))
        using (Brush dim = Theme.Ink(() => Theme.Dim))
        using (GraphicsPath shape = PadIcons.Box(1, 1, PanelWidth - 2, PanelHeight - 2, 28, 28))
        using (Brush back = Theme.CardFill(0, PanelHeight, 244))
        using (var edge = new Pen(Theme.Hover, 1.2f))
        {
            Prepare(g);
            g.FillPath(back, shape);
            g.DrawPath(edge, shape);
            for (int row = 0; row < KeyBoard.Rows; row++)
                for (int i = 0; i < KeyBoard.KeysIn(row); i++)
                {
                    KeyAction action = row == KeyBoard.BottomRow ? KeyBoard.Bottom[i] : KeyAction.Press;
                    bool on = action == KeyAction.Shift && keys.Shift > 0 || action == KeyAction.Symbols && keys.SymbolsShown;
                    using (Theme.At(Edge + (row + 0.5f) * RowHeight)) DrawKey(g, row, i, KeyPlace(row, i), on ? Theme.Hover : Theme.Control, Theme.Text);
                }
            var hints = new List<string> { "{Cross} Type", "{L1} {R1} Left / right in text", "{R3} " + (KeySounds.On ? "Sound off" : "Sound on"), "{Circle} Close" };
            if (keys.Languages > 1) hints.Insert(2, "{Create} Language");
            const float Between = 26;
            float width = -Between;
            foreach (string h in hints) width += PadIcons.DrawLine(g, h, hint, Brushes.Transparent, -2000, -2000) + Between;
            float x = (PanelWidth - width) / 2;
            using (Theme.At(PanelHeight - HintHeight / 2)) foreach (string h in hints) x += PadIcons.DrawLine(g, h, hint, dim, x, PanelHeight - HintHeight / 2 - 1) + Between;
        }
        return picture;
    }

    static Brush Chosen(RectangleF key)
    {
        Color from = Theme.Primary, to = Theme.Readable(Theme.Fade(Theme.AccentPart) ?? from, Color.White, 4.5);
        return new LinearGradientBrush(new RectangleF(key.X - 1, key.Y, key.Width + 2, key.Height), from, to, LinearGradientMode.Horizontal);
    }

    static string Button(KeyAction action)
    {
        return action == KeyAction.Shift ? "L2" : action == KeyAction.Symbols ? "L3" : action == KeyAction.Space ? "Triangle" : action == KeyAction.Backspace ? "Square" : "R2";
    }

    string Word(KeyAction action)
    {
        if (action == KeyAction.Shift) return keys.Shift == 2 ? "CAPS" : "Shift";
        if (action == KeyAction.Symbols) return keys.SymbolsShown ? "ABC" : "#+=";
        return action == KeyAction.Space ? "Space" : action == KeyAction.Backspace ? "Delete" : "Enter";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            motion.Dispose();
            if (still != null) still.Dispose();
        }
        base.Dispose(disposing);
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(int thread);
}
