// The colours of the app, and the base classes for windows that use them.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

enum ThemeChoice { System, Light, Dark, Default1, Default2, Vice1, Vice2, Custom }   // the user's copies come after these

// A controller has three areas, and so does the app: the grips are the main cards, the dark part in the middle
// is the window behind them, and the touchpad is the cards at the top.
enum Area { Main, Middle, Top }

// For a control on a card that is only drawn, and is not a SoftPanel. Used as its Tag.
class CardSpot
{
    public readonly Area Area;
    public readonly Func<Rectangle> Bounds;   // of the card, in the control's parent
    public CardSpot(Area area, Func<Rectangle> bounds) { Area = area; Bounds = bounds; }
}

// All colours used on one area. Text on light grips is dark, and text on the dark middle is light.
class Palette
{
    public bool Dark;
    public Color CardEnd;   // at the bottom of a card that fades, otherwise the same as Card
    public Color Window, Card, Control, Hover, Border, Text, Dim, Accent, Primary, Heading, Track, Good, Warn, Bad, Link, Key, KeyEdge;
}

// A line around buttons, or around the letters on them.
class Outline
{
    public static readonly string[] Widths = { "Thin", "Medium", "Thick" };
    public bool On;
    public int Width = 1;    // index in Widths
    public Color? Color;     // null = chosen automatically
}

static class Theme
{
    public static readonly string[] Names = { "System default", "Light", "Dark", "Default 1", "Default 2", "Vice 1", "Vice 2", "Custom" };   // same order as ThemeChoice

    // The built-in themes cannot be changed. The user can change Custom, and copies that can be made of every theme.
    public class CopiedTheme
    {
        public string Name;
        public int[] Colors;   // like a row of "originals"; "Reset" goes back to these
    }
    const int Slots = 24;
    public static readonly CopiedTheme[] Copies = new CopiedTheme[Slots];   // by ThemeChoice, null = no such theme

    public static bool Exists(ThemeChoice t) { return t >= 0 && (int)t < Slots && ((int)t < Names.Length || Copies[(int)t] != null); }
    public static bool IsCopy(ThemeChoice t) { return (int)t >= Names.Length; }
    public static bool CanEdit { get { return choice >= ThemeChoice.Custom; } }
    public static string NameOf(ThemeChoice t) { return IsCopy(t) ? Copies[(int)t].Name : Names[(int)t]; }

    public static List<ThemeChoice> All
    {
        get
        {
            var all = new List<ThemeChoice>();
            for (ThemeChoice t = 0; (int)t < Slots; t++) if (Exists(t)) all.Add(t);
            return all;
        }
    }

    // Returns the new theme, which looks the same, or null when there is no room for more.
    public static ThemeChoice? MakeCopy(ThemeChoice source)
    {
        int slot = Names.Length;
        while (slot < Slots && Copies[slot] != null) slot++;
        if (slot == Slots) return null;
        var colors = new int[AllParts];
        ThemeChoice was = choice;
        choice = source;
        SetColors();
        for (int part = 0; part < FadeOf; part++)
        {
            Color color = part == AccentPart ? UsedAccent : IsController ? Part(part) : part == 1 ? palettes[0].Window : palettes[0].Card;
            colors[part] = color.ToArgb() & 0xFFFFFF;
            colors[FadeOf + part] = Fade(part) == null ? -1 : Fade(part).Value.ToArgb() & 0xFFFFFF;
        }
        choice = was;
        SetColors();
        string name = IsCopy(source) ? NameOf(source) : NameOf(source) + " copy", unique = name;
        for (int i = 2; All.Exists(t => NameOf(t) == unique); i++) unique = System.Text.RegularExpressions.Regex.Replace(name, @" \d+$", "") + " " + i;
        Copies[slot] = new CopiedTheme { Name = unique, Colors = colors };
        return (ThemeChoice)slot;
    }

    static int[] Row { get { return IsCopy(choice) ? Copies[(int)choice].Colors : originals[choice - ThemeChoice.Default1]; } }

    public static float Dpi = 1;   // how much Windows enlarges everything: 1.5 when it is set to 150%
    public static readonly Color DefaultAccent = Color.FromArgb(80, 150, 255);
    public static event Action Changed;
    static ThemeChoice choice = ThemeChoice.System;
    static bool lastDark = true;
    static Color baseAccent = DefaultAccent, bottom;

    // For each controller theme: grips, middle, touchpad and accent, and then the colour that each of them fades into (-1 = no fade).
    // Only plain colours are used. Do not add logos, pictures or artwork here.
    public const int AccentPart = 3, FadeOf = 4, AllParts = 8;   // FadeOf + 1 is the fade of part 1
    public static readonly Color NoFade = Color.FromArgb(0, 0, 0, 1);   // the user turned off a fade that the theme has
    static readonly int[][] originals =
    {
        new[] { 0xD6D9E2, 0x1A2030, 0xE8EAF1, 0x3A62E8, -1, -1, -1, -1 },
        new[] { 0x1E1E20, 0x0E0E10, 0x2B2B2E, 0x4468F0, -1, -1, -1, -1 },
        new[] { 0xFFFFFF, 0xBE62C6, 0xFFFFFF, 0x9758BE, 0xF7A8D0, 0x5146B0, 0x8674A8, -1 },
        new[] { 0x1C2322, 0x0F558E, 0x2C3634, 0x1E93D5, -1, 0x482D60, -1, -1 },
        new[] { 0x23262F, 0x181A21, 0x2C303B, 0x5096FF, -1, -1, -1, -1 }   // Custom, before the user changes it
    };
    static readonly Color?[,] changes = new Color?[Slots, AllParts];   // by the user

    static readonly Palette[] palettes = new Palette[3];
    [ThreadStatic] static Area area;   // the one that is being drawn now; the main cards when nothing else is said
    const int Rows = 24;
    static readonly Palette[][] fades = new Palette[3][];   // for cards that fade: the colours at each height, from top to bottom. Otherwise null.
    [ThreadStatic] static int row;                          // 0 = the whole card, otherwise one of the heights
    [ThreadStatic] static float cardTop, cardHeight;        // the card that is being drawn on, for At and Ink
    static Palette Now { get { return row == 0 || fades[(int)area] == null ? palettes[(int)area] : fades[(int)area][row - 1]; } }

    public static bool Dark { get { return Now.Dark; } }
    public static Color Window { get { return Now.Window; } }
    public static Color Card { get { return Now.Card; } }
    public static Color Control { get { return Now.Control; } }
    public static Color Hover { get { return Now.Hover; } }
    public static Color Border { get { return Now.Border; } }
    public static Color Text { get { return Now.Text; } }
    public static Color Dim { get { return Now.Dim; } }
    public static Color Accent { get { return Now.Accent; } }
    public static Color Primary { get { return Now.Primary; } }
    public static Color Heading { get { return Now.Heading; } }
    public static Color Track { get { return Now.Track; } }
    public static Color Good { get { return Now.Good; } }
    public static Color Warn { get { return Now.Warn; } }
    public static Color Bad { get { return Now.Bad; } }
    public static Color Link { get { return Now.Link; } }
    public static Color Key { get { return Now.Key; } }
    public static Color KeyEdge { get { return Now.KeyEdge; } }

    static Theme() { SetColors(); }

    // "using (Theme.In(...))" gives the colours of that area until its end.
    public struct Scope : IDisposable
    {
        readonly Area area;
        readonly int row;
        readonly float top, height;
        public Scope(Area a, int r, float t, float h)
        {
            area = Theme.area; row = Theme.row; top = cardTop; height = cardHeight;
            Theme.area = a; Theme.row = r; cardTop = t; cardHeight = h;
        }
        public void Dispose() { Theme.area = area; Theme.row = row; cardTop = top; cardHeight = height; }
    }

    public static Scope In(Area a) { return new Scope(a, 0, 0, 0); }

    // The colours at the height of a control. "scale" is what it multiplies its own sizes with, if it then uses At or Ink.
    public static Scope In(Control c, float scale = 1)
    {
        Area a;
        int above, height;
        FindCard(c, out a, out above, out height);
        bool whole = height == 0 || c is SoftPanel;
        return new Scope(a, whole ? 0 : RowAt((above + c.Height / 2f) / height), -above / scale, height / scale);
    }

    // For a card that is drawn with DrawCard.
    public static Scope InCard(float top, float height) { return new Scope(area, 0, top, height); }

    // The colours at one height of the card.
    public static Scope At(float y) { return new Scope(area, cardHeight <= 0 ? row : RowAt((y - cardTop) / cardHeight), cardTop, cardHeight); }

    static int RowAt(float down) { return 1 + Math.Max(0, Math.Min(Rows - 1, (int)(down * Rows))); }

    // For text that takes up a large part of a card: everywhere the colour that is right for that height.
    public static Brush Ink(Func<Color> color)
    {
        if (fades[(int)area] == null || cardHeight <= 0) return new SolidBrush(color());
        var blend = new ColorBlend(2 * Rows) { Colors = new Color[2 * Rows], Positions = new float[2 * Rows] };
        for (int i = 0; i < Rows; i++)
        {
            using (new Scope(area, i + 1, cardTop, cardHeight)) blend.Colors[2 * i] = blend.Colors[2 * i + 1] = color();
            blend.Positions[2 * i] = i / (float)Rows;
            blend.Positions[2 * i + 1] = i == Rows - 1 ? 1 : (i + 0.999f) / Rows;
        }
        Brush down = Down(cardTop, cardHeight, Color.Black, Color.White);
        ((LinearGradientBrush)down).InterpolationColors = blend;
        return down;
    }

    // One line of text, all of it in the colour that is right for its middle.
    public static void DrawLine(Graphics g, string text, Font font, Func<Color> color, float x, float y)
    {
        using (At(y + font.Height / 2f)) using (var ink = new SolidBrush(color())) g.DrawString(text, font, ink, x, y);
    }

    public static void DrawLineRight(Graphics g, string text, Font font, Func<Color> color, float right, float y)
    {
        using (At(y + font.Height / 2f)) using (var ink = new SolidBrush(color()))
        using (var format = new StringFormat { Alignment = StringAlignment.Far }) g.DrawString(text, font, ink, right, y, format);
    }

    // The card that a control is on, and how far below the top of it the control starts. Without a card the height is 0.
    // Anything else can have its area as its Tag.
    static void FindCard(Control c, out Area a, out int above, out int height)
    {
        above = height = 0;
        for (; c != null; c = c.Parent)
        {
            var card = c as SoftPanel;
            if (card != null) { a = card.Area; height = card.Height; return; }
            var spot = c.Tag as CardSpot;
            if (spot != null) { a = spot.Area; Rectangle r = spot.Bounds(); above += c.Top - r.Top; height = r.Height; return; }
            if (c.Tag is Area) { a = (Area)c.Tag; above = 0; return; }
            above += c.Top;
        }
        a = Area.Middle;
        above = 0;
    }

    public static bool IsController { get { return choice >= ThemeChoice.Default1; } }

    public static ThemeChoice Choice
    {
        get { return choice; }
        set
        {
            bool other = value != choice && (value >= ThemeChoice.Default1 || choice >= ThemeChoice.Default1);
            choice = value;
            if (other) Apply(); else Update();
        }
    }

    // Called after a new choice, and when Windows reports that its settings have changed.
    public static void Update()
    {
        if (!IsController && IsDark() != lastDark) Apply();
    }

    static bool IsDark() { return choice == ThemeChoice.Dark || choice == ThemeChoice.System && WindowsIsDark(); }

    static void Apply()
    {
        SetColors();
        if (Changed != null) Changed();
    }

    static Color Original(int part) { return Color.FromArgb(255, Color.FromArgb(Row[part])); }

    // One colour of the controller theme in use: 0 grips, 1 middle, 2 touchpad, 3 accent.
    public static Color Part(int part) { return changes[(int)choice, part] ?? Original(part); }

    // What a part fades into, or null when it has one colour.
    public static Color? Fade(int part)
    {
        if (!IsController) return null;
        Color? own = changes[(int)choice, FadeOf + part];
        if (own != null) return own.Value.A == 0 ? null : own;
        return Row[FadeOf + part] == -1 ? (Color?)null : Original(FadeOf + part);
    }

    public static Color PartAt(int part, double t)
    {
        t = Math.Max(0, Math.Min(1, t));
        return part == 0 || part == 2 ? CardAt(Part(part), Fade(part) ?? Part(part), t) : Mix(Part(part), Fade(part) ?? Part(part), t);
    }

    // The fade of a card. The lighter colour takes up more of it, the more the two differ. An even fade from white to black looks grey and heavy.
    static Color CardAt(Color from, Color to, double t)
    {
        double lighter = Light(from) - Light(to), bend = 1 + 0.9 * Math.Abs(lighter);
        return Mix(from, to, lighter >= 0 ? Math.Pow(t, bend) : 1 - Math.Pow(1 - t, bend));
    }

    public static bool IsChanged { get { for (int i = 0; i < AllParts; i++) if (changes[(int)choice, i] != null) return true; return false; } }

    public static Color? GetChange(ThemeChoice theme, int part) { return changes[(int)theme, part]; }

    // null = back to the original
    public static void SetChange(ThemeChoice theme, int part, Color? color)
    {
        changes[(int)theme, part] = color;
        if (theme == choice) Apply();
    }

    public static readonly Outline ButtonLine = new Outline(), TextLine = new Outline();
    public static void OutlineChanged() { if (Changed != null) Changed(); }

    public static void DrawButtonLine(Graphics g, Control c, float corner)
    {
        if (!ButtonLine.On) return;
        float width = new[] { 1f, 1.9f, 3f }[ButtonLine.Width] * Math.Max(0.8f, c.Height / 30f), edge = 0.5f + width / 2;
        using (GraphicsPath p = PadIcons.Box(edge, edge, c.Width - 2 - width, c.Height - 2 - width, Math.Min(corner, c.Height - 2 - width), Math.Min(corner, c.Height - 2 - width)))
        using (var pen = new Pen(ButtonLine.Color ?? Text, width)) g.DrawPath(pen, p);
    }

    // The text of a button, with its outline when that is on.
    public static void Write(Graphics g, string text, Font font, Color ink, RectangleF place, StringFormat format)
    {
        using (var fill = new SolidBrush(ink))
        {
            if (!TextLine.On) { g.DrawString(text, font, fill, place, format); return; }
            Color line = TextLine.Color ?? (Light(ink) > 0.18 ? Color.FromArgb(20, 22, 28) : Color.White);
            using (var p = new GraphicsPath())
            using (var pen = new Pen(line, new[] { 1.6f, 2.8f, 4.2f }[TextLine.Width] * font.Size / 14) { LineJoin = LineJoin.Round })
            {
                p.AddString(text, font.FontFamily, (int)font.Style, font.Size, place, format);
                g.DrawPath(pen, p);
                g.FillPath(fill, p);
            }
        }
    }

    // While the user has changed the colours of a theme but has not chosen an accent, the accent follows: it is taken from
    // the middle, or else from the touchpad. Not from the grips, because most buttons are on those. -1 = the theme's own accent.
    static int followed = -1;

    static int FindFollowed()
    {
        if (!IsController || changes[(int)choice, AccentPart] != null || Fade(AccentPart) != null) return -1;
        bool changed = false;
        for (int i = 0; i < AllParts; i++) changed |= i % FadeOf != AccentPart && changes[(int)choice, i] != null;
        if (!changed) return Fade(1) != null ? 1 : -1;
        foreach (int part in new[] { 1, 2 }) if (Colourful(Part(part)) || Colourful(Fade(part) ?? Color.Black)) return part;
        return -1;
    }

    static bool Colourful(Color c) { return Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) >= 60; }

    // The accent that is really used. It only differs from CurrentAccent when it follows a colour that the user changed.
    public static Color UsedAccent
    {
        get
        {
            bool changed = false;
            for (int i = 0; i < AllParts && IsController; i++) changed |= changes[(int)choice, i] != null;
            return followed >= 0 && changed ? PartAt(followed, 0.35) : CurrentAccent;
        }
    }

    // The accent that the theme came with.
    public static Color NormalAccent { get { return IsController ? Original(AccentPart) : DefaultAccent; } }

    // The accent colour in use. It is made lighter or darker where it would be hard to see.
    public static Color CurrentAccent { get { return IsController ? Part(AccentPart) : baseAccent; } }

    // The user's choice for the themes that are not a controller.
    public static Color BaseAccent
    {
        get { return baseAccent; }
        set
        {
            if (value.ToArgb() == baseAccent.ToArgb()) return;
            baseAccent = value;
            Apply();
        }
    }

    // True when the window behind the cards changes from one colour to another.
    public static bool Blends { get { return bottom.ToArgb() != Window.ToArgb(); } }

    public static bool CardsFade { get { return Fade(0) != null || Fade(2) != null; } }

    static Brush Down(float top, float height, Color from, Color to)
    {
        return new LinearGradientBrush(new RectangleF(0, top - 1, 10, height + 2), from, to, LinearGradientMode.Vertical);
    }

    public static Brush CardFill(float top, float height, int alpha = 255)
    {
        Color from = Color.FromArgb(alpha, Card), to = Color.FromArgb(alpha, Now.CardEnd);
        return from == to ? new SolidBrush(from) : CardDown(top, height, from, to, alpha);
    }

    static Brush CardDown(float top, float height, Color from, Color to, int alpha)
    {
        const int Steps = 24;
        var blend = new ColorBlend(Steps + 1) { Colors = new Color[Steps + 1], Positions = new float[Steps + 1] };
        for (int i = 0; i <= Steps; i++)
        {
            blend.Positions[i] = i / (float)Steps;
            blend.Colors[i] = Color.FromArgb(alpha, CardAt(from, to, i / (double)Steps));
        }
        Brush down = Down(top, height, from, to);
        ((LinearGradientBrush)down).InterpolationColors = blend;
        return down;
    }

    // The piece of the card, or of the window, that is behind a control.
    public static void PaintBehind(Graphics g, Control c)
    {
        Area a;
        int above, height;
        FindCard(c, out a, out above, out height);
        if (height == 0) { PaintWindow(g, c); return; }
        using (In(a))
        {
            if (Card == Now.CardEnd) { g.Clear(Card); return; }
            using (Brush fill = CardDown(-above, height, Card, Now.CardEnd, 255)) g.FillRectangle(fill, c.ClientRectangle);
        }
    }

    // Every part of a window paints its own piece, so together they look like one background.
    public static void PaintWindow(Graphics g, Control c)
    {
        if (!Blends) { g.Clear(Window); return; }
        Control whole = c.TopLevelControl ?? c;
        int above = c == whole ? 0 : whole.PointToClient(c.PointToScreen(Point.Empty)).Y;
        using (var fill = new LinearGradientBrush(new Rectangle(0, -above - 1, 10, whole.ClientSize.Height + 2), Window, bottom, LinearGradientMode.Vertical))
            g.FillRectangle(fill, c.ClientRectangle);
    }

    // Blue, yellow and dark orange instead of green, orange and red. They also differ in brightness, for every kind of colour blindness.
    public static bool ColorBlind
    {
        get { return colorBlind; }
        set
        {
            if (value == colorBlind) return;
            colorBlind = value;
            SetColors();
            if (Changed != null) Changed();
        }
    }
    static bool colorBlind;

    static double Light(Color c)
    {
        Func<int, double> f = v => { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); };
        return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B);
    }

    public static double Contrast(Color a, Color b)
    {
        double x = Light(a), y = Light(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    // Moves a colour towards black or white until it stands out enough from the other one.
    public static Color Readable(Color c, Color against, double enough) { return Readable(c, against, enough, Light(against) <= 0.18); }

    static Color Readable(Color c, Color against, double enough, bool lighter)
    {
        int goal = lighter ? 255 : 0;
        for (int i = 0; i < 40 && Contrast(c, against) < enough; i++)
            c = Color.FromArgb(c.R + (goal - c.R) / 12 + Math.Sign(goal - c.R), c.G + (goal - c.G) / 12 + Math.Sign(goal - c.G), c.B + (goal - c.B) / 12 + Math.Sign(goal - c.B));
        return c;
    }

    static bool WindowsIsDark()
    {
        object light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
        return light is int && (int)light == 0;
    }

    // In a theme whose background blends, or that the user has changed, buttons, switches and sliders take the colour that is behind them at their height.
    // Not when the user has chosen an accent colour.
    public static bool Flows { get { return followed >= 0; } }

    // The accent colour for a switch or a slider, from left to right when it fades.
    public static Brush AccentFill(Control c, float width, int alpha = 255)
    {
        Color from = Color.FromArgb(alpha, AccentFor(c));
        if (Fade(AccentPart) == null) return new SolidBrush(from);
        return new LinearGradientBrush(new RectangleF(-1, 0, width + 2, 10), from, Color.FromArgb(alpha, Readable(Fade(AccentPart).Value, Card, Enough)), LinearGradientMode.Horizontal);
    }

    public static Color WindowAt(double down) { return Mix(Window, bottom, Math.Max(0, Math.Min(1, down))); }

    // "enough" is how much it must stand out from the card.
    public static Color FlowAt(Control c, float y, double enough)
    {
        Control whole = c.TopLevelControl ?? c;
        int above = c == whole ? 0 : whole.PointToClient(c.PointToScreen(Point.Empty)).Y;
        Color color = PartAt(followed, (above + y) / Math.Max(1, whole.ClientSize.Height));
        // On a dark card it gets brighter first, which keeps it colourful. Mixing it with white would make it grey.
        for (int i = 0; i < 12 && Dark && Contrast(color, Card) < enough && Math.Max(color.R, Math.Max(color.G, color.B)) < 236; i++)
            color = Color.FromArgb(Math.Min(255, color.R * 108 / 100), Math.Min(255, color.G * 108 / 100), Math.Min(255, color.B * 108 / 100));
        return Readable(color, Card, enough);
    }

    public static Color AccentFor(Control c) { return Flows ? FlowAt(c, c.Height / 2f, Enough) : Readable(CurrentAccentFor(), Card, Enough); }

    static Color CurrentAccentFor() { return Colourful(Card) ? UsedAccent : Accent; }

    // On a colourful card the colour itself already stands out, so it does not have to become pale or dark as well.
    static double Enough { get { return Colourful(Card) ? 1.7 : 3; } }

    // The colour of a button. "strong" is for the important ones with white text.
    public static Brush ButtonFill(Control c, bool strong, bool lit)
    {
        Func<Color, Color> final = x => strong ? (lit ? System.Windows.Forms.ControlPaint.Light(x, 0.25f) : x) : Mix(lit ? Hover : Control, x, 0.18);
        if (strong && Fade(AccentPart) != null)
            return new LinearGradientBrush(new Rectangle(-1, 0, c.Width + 2, 10), final(Primary), final(Readable(Fade(AccentPart).Value, Color.White, 4.5)), LinearGradientMode.Horizontal);
        if (!Flows) return new SolidBrush(strong ? final(Primary) : lit ? Hover : Control);
        return new LinearGradientBrush(new Rectangle(0, -1, 10, c.Height + 2), final(FlowAt(c, 0, 2.4)), final(FlowAt(c, c.Height, 2.4)), LinearGradientMode.Vertical);
    }

    public static Color Mix(Color a, Color b, double t)
    {
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    static void SetColors()
    {
        lastDark = IsDark();
        if (IsController)
        {
            Color window = Part(1);
            bottom = Fade(1) ?? window;
            followed = FindFollowed();
            SetCard(Area.Main, Part(0), Fade(0), window);
            SetCard(Area.Middle, window, null, window);   // the titles on it are at the top
            SetCard(Area.Top, Part(2), Fade(2), window);
            return;
        }
        followed = -1;
        palettes[0] = palettes[1] = palettes[2] = Standard(lastDark);
        fades[0] = fades[1] = fades[2] = null;
        bottom = palettes[0].Window;
    }

    // Everything else follows from the colour of the card, so it can be read on any colour that the user picks.
    // A fade always goes all the way to the chosen colour. Text is light or dark on the whole card when that can be read
    // everywhere on it. Otherwise it changes where the card becomes too light or too dark for it.
    static void SetCard(Area a, Color start, Color? fade, Color window)
    {
        fades[(int)a] = null;
        if (fade == null || fade.Value.ToArgb() == start.ToArgb()) { palettes[(int)a] = ForCard(start, window); return; }
        double white = 21, black = 21;
        for (int i = 0; i <= Rows; i++)
        {
            Color at = CardAt(start, fade.Value, i / (double)Rows);
            white = Math.Min(white, Contrast(Color.White, at));
            black = Math.Min(black, Contrast(Color.Black, at));
        }
        bool? light = Math.Max(white, black) < 3.5 ? (bool?)null : white > black;
        var rows = new Palette[Rows];
        for (int i = 0; i < Rows; i++) rows[i] = ForCard(CardAt(start, fade.Value, (i + 0.5) / Rows), window, light);
        Palette whole = ForCard(CardAt(start, fade.Value, 0.5), window, light);
        whole.Card = start;
        whole.CardEnd = fade.Value;
        palettes[(int)a] = whole;
        fades[(int)a] = rows;
    }

    static Palette ForCard(Color card, Color window, bool? lightText = null)
    {
        Color white = Color.FromArgb(240, 242, 247), black = Color.FromArgb(32, 36, 46), accent = UsedAccent;
        bool dark = lightText ?? Contrast(Color.White, card) > Contrast(Color.Black, card);
        Color text = Readable(dark ? white : black, card, 7, dark);
        Palette p = Standard(dark);
        p.Window = window;
        p.Card = p.CardEnd = card;
        p.Text = text;
        p.Control = Mix(card, text, 0.11);
        p.Hover = Mix(card, text, 0.19);
        p.Border = Mix(card, text, 0.12);
        p.Dim = Readable(Mix(text, card, 0.3), card, 4.5, dark);
        p.Track = Mix(card, text, 0.3);
        p.Key = Mix(card, text, 0.08);
        p.KeyEdge = Mix(card, text, 0.5);
        p.Accent = Readable(accent, card, 3.2, dark);
        p.Primary = Readable(accent, Color.White, 4.5);
        p.Heading = Readable(accent, card, 5, dark);
        p.Good = Readable(p.Good, card, 3, dark);
        p.Warn = Readable(p.Warn, card, 3, dark);
        p.Bad = Readable(p.Bad, card, 3, dark);
        p.Link = Readable(p.Link, card, 4.5, dark);
        return p;
    }

    static Palette Standard(bool isDark)
    {
        Func<int, int, Color> pick = (dark, light) => Color.FromArgb(255, Color.FromArgb(isDark ? dark : light));
        var p = new Palette
        {
            Dark = isDark,
            Window = pick(0x181A21, 0xF0F2F7), Card = pick(0x23262F, 0xFFFFFF), Control = pick(0x343945, 0xE9ECF3), Hover = pick(0x424857, 0xDCE1EB),
            Border = pick(0x343946, 0xDFE3EC), Text = pick(0xF0F2F7, 0x20242E), Dim = pick(0xAAB0BF, 0x5A6172),
            Accent = pick(0x5096FF, 0x2D73E6), Primary = pick(0x326ED2, 0x2D69D7), Heading = pick(0x6EBEFF, 0x1964CD), Track = pick(0x535A6B, 0xBCC3D0),
            Good = pick(0x5FD28C, 0x14874B), Warn = pick(0xF5B950, 0xA55F00), Bad = pick(0xF56969, 0xC82D2D),
            Link = pick(0xFF9691, 0xC33C3C), Key = pick(0x383D4B, 0xEDF0F6), KeyEdge = pick(0x8289A0, 0x8C94A8)
        };
        p.CardEnd = p.Card;
        if (baseAccent.ToArgb() != DefaultAccent.ToArgb())
        {
            p.Accent = Readable(baseAccent, p.Card, 3.2);
            p.Primary = Readable(baseAccent, Color.White, 4.5);
            p.Heading = Readable(baseAccent, p.Card, 5);
        }
        if (colorBlind)
        {
            p.Good = pick(0x56A8F0, 0x1F6FC4);
            p.Warn = pick(0xFFE08A, 0xB88300);
            p.Bad = pick(0xE0621A, 0x7A2400);
        }
        return p;
    }

    // A soft shadow, made of a few faint outlines.
    public static void Shadow(Graphics g, float x, float y, float w, float h, float corner, int size)
    {
        for (int i = size; i > 0; i--)
            using (GraphicsPath p = PadIcons.Box(x - i, y - i + 2, w + 2 * i, h + 2 * i, corner + 2 * i, corner + 2 * i))
            using (var b = new SolidBrush(Color.FromArgb(Dark ? 11 : 6, 0, 0, 0))) g.FillPath(b, p);
    }

    public static void DrawCard(Graphics g, float x, float y, float w, float h)
    {
        using (GraphicsPath p = PadIcons.Box(x + 0.5f, y + 0.5f, w - 1, h - 1, 24, 24))
        using (Brush fill = CardFill(y, h))
        using (var edge = new Pen(Border)) { g.FillPath(fill, p); g.DrawPath(edge, p); }
    }
}

// A normal window that follows the theme, including its title bar.
class SoftForm : Form
{
    public SoftForm()
    {
        BackColor = Theme.Window;
        Theme.Changed += ThemeChanged;
    }

    protected virtual void ThemeChanged()
    {
        BackColor = Theme.Window;
        foreach (Control c in Controls) Recolor(c);
        if (IsHandleCreated) ColorTitleBar();
        Invalidate(true);
    }

    static void Recolor(Control c)
    {
        var card = c as SoftPanel;
        if (card != null) card.Recolor();
        foreach (Control inside in c.Controls) if (!(inside is Form)) Recolor(inside);
    }

    // The background of some themes changes from top to bottom.
    protected override void OnPaintBackground(PaintEventArgs e) { if (Theme.Blends) Theme.PaintWindow(e.Graphics, this); else base.OnPaintBackground(e); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); if (Theme.Blends) Invalidate(true); }
    protected override void OnScroll(ScrollEventArgs e) { base.OnScroll(e); if (Theme.Blends) Invalidate(true); }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); if (Theme.Blends) Invalidate(true); }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ColorTitleBar();
    }

    void ColorTitleBar()
    {
        bool isDark;
        using (Theme.In(Area.Middle)) isDark = Theme.Dark;
        int dark = isDark ? 1 : 0;
        try
        {
            if (DwmSetWindowAttribute(Handle, 20, ref dark, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref dark, 4);   // 19 on older Windows 10
            SetWindowTheme(Handle, isDark ? "DarkMode_Explorer" : "Explorer", null);   // scroll bar
        }
        catch (Exception) { return; }   // not available on this Windows
        if (!Visible) return;
        // Windows only repaints the title bar when the window becomes active or inactive.
        int active = ActiveForm == this ? 1 : 0;
        SendMessage(Handle, 0x86, new IntPtr(1 - active), IntPtr.Zero);
        SendMessage(Handle, 0x86, new IntPtr(active), IntPtr.Zero);
    }

    protected override void Dispose(bool disposing)
    {
        Theme.Changed -= ThemeChanged;
        base.Dispose(disposing);
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window, string name, string list);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);
}

// A picture with soft edges over all other programs. It fades in and out and never takes the keyboard.
abstract class FloatingForm : Form
{
    protected virtual double FadeSeconds { get { return 0.22; } }
    protected virtual int Slide { get { return 14; } }   // it also rises slightly while it appears

    readonly Timer timer = new Timer { Interval = 10 };
    readonly Stopwatch clock = new Stopwatch();
    IntPtr picture, memory, before;
    protected Size pictureSize;
    protected Point place;
    protected double progress;       // 0 = hidden, 1 = fully shown
    protected bool showing, OnTop = true;
    protected double Strength = 1;   // below 1 = see-through

    protected FloatingForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        timer.Tick += delegate { Advance(); };
    }

    protected virtual bool ClickThrough { get { return false; } }
    protected virtual bool Activates { get { return false; } }
    protected virtual void FadedOut() { Hide(); }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            p.ExStyle |= 0x80000 | 0x80;   // layered, tool window
            if (OnTop) p.ExStyle |= 0x8;
            if (!Activates) p.ExStyle |= 0x08000000;
            if (ClickThrough) p.ExStyle |= 0x20;
            return p;
        }
    }

    // Starts a fade. During another fade, it turns around from where it is.
    protected void Fade(bool show)
    {
        showing = show;
        if (show && progress == 0)
        {
            Present();
            Show();
            SetOnTop(OnTop);
        }
        clock.Reset();
        clock.Start();
        timer.Start();
    }

    protected void SetOnTop(bool on)
    {
        OnTop = on;
        SetWindowPos(Handle, new IntPtr(on ? -1 : -2), 0, 0, 0, 0, 0x13);   // above other always-on-top windows, or a normal window
    }

    protected void SetPicture(Bitmap b)
    {
        FreePicture();
        picture = b.GetHbitmap(Color.FromArgb(0));   // kept, so each step of the fade is quick
        memory = CreateCompatibleDC(IntPtr.Zero);
        before = SelectObject(memory, picture);
        pictureSize = b.Size;
    }

    void FreePicture()
    {
        if (memory == IntPtr.Zero) return;
        SelectObject(memory, before);
        DeleteObject(picture);
        DeleteDC(memory);
        memory = picture = IntPtr.Zero;
    }

    void Advance()
    {
        double step = clock.Elapsed.TotalSeconds / FadeSeconds;
        clock.Reset();
        clock.Start();
        progress = Math.Max(0, Math.Min(1, progress + (showing ? step : -step)));
        Present();
        if (showing ? progress < 1 : progress > 0) return;
        timer.Stop();
        if (!showing) FadedOut();
    }

    // Gives Windows the picture with its soft edges and the current transparency.
    protected void Present()
    {
        double eased = progress * progress * (3 - 2 * progress);
        var at = new Point(place.X, place.Y + (int)Math.Round((1 - eased) * Slide));
        Point zero = Point.Empty;
        var blend = new Blend { Alpha = (byte)Math.Round(eased * Strength * 255), Format = 1 };
        UpdateLayeredWindow(Handle, IntPtr.Zero, ref at, ref pictureSize, memory, ref zero, 0, ref blend, 2);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        FreePicture();
        base.Dispose(disposing);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Blend { public byte Operation, Flags, Alpha, Format; }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point place, ref Size size, IntPtr source, ref Point from, int key, ref Blend blend, int flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr item);
}
