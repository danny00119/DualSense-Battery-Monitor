// The help window, and the first-time bubble that points to the "?" button.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

class HelpForm : SoftForm, IFills
{
    static readonly string[,] Sections =
    {
        { "If something is not working",
          "No controller found: connect it by cable, or pair it in the Windows Bluetooth settings and press the PS button.\n\n" +
          "An older game does not recognise the controller over Bluetooth: turn monitoring off, then reconnect the controller.\n\n" +
          "Found a bug? Report it on the app's GitHub page. Write which controller and Windows version you have, and whether you use Bluetooth or a cable. You need a free GitHub account, and the report is public." },
        { "The percentage is approximate",
          "The controller only reports its charge in 10% steps, so no app can read the exact number.\n\n" +
          "60% means the real charge is somewhere between 60% and 69%. Under 10% the app shows <10%.\n\n" +
          "A jump such as 70% to 60% is normal. It means the controller has just reported a new step." },
        { "Estimated play time left",
          "Until the app has timed one full 10% drop, it assumes 9 hours per full charge. After that it uses your controller's own drain rate.\n\n" +
          "Strong vibration, trigger effects and the speaker use more power, so the time changes with the game." },
        { "Drain rate",
          "How much charge is used per hour. About 8-17% per hour is normal for a DualSense.\n\n" +
          "\"Earlier\" means the number comes from a previous session.\n\n" +
          "To time a full 10% drop, keep the app open and the controller connected without the cable. Charging or disconnecting starts the timing again." },
        { "Battery health",
          "Appears after five timed 10% drops. It is a guide based on how long a full charge lasts, because the controller does not report its battery's real capacity.\n\n" +
          "Good: 6 hours or more.\nBelow normal: under 6 hours.\nWorn: under about 5 hours.\n\n" +
          "The DualSense Edge has a smaller battery, so its limits are lower. After fitting a new battery, choose \"Reset battery history\" in the tray menu." },
        { "Alerts",
          "You get a pop-up with a sound when the battery reaches the level you chose, and again under 10%.\n\n" +
          "The app also warns you about sudden drops, unusually fast drain, slow charging, charging faults and a worn battery.\n\n" +
          "Games in exclusive full screen can hide the pop-up. You will still hear the sound." },
        { "Running in the background",
          "When \"Minimize to system tray\" is on, the X and minimize buttons hide the window and the app keeps running next to the clock, where its icon shows the percentage. " +
          "When it is off, or the tray icon is turned off, X closes the app completely and you get no battery alerts. Minimize then uses the taskbar.\n\n" +
          // NOTE: add this back if the keyboard shortcut is turned on again (ShortcutEnabled in DualSenseBattery.cs):
          // "The on/off shortcut turns battery monitoring on or off from anywhere. To change it, click the shortcut and press the new keys."
          "Click that icon to open the window. Right-click it, or the window itself, for more options or to exit.\n\n" +
          "\"Tray icon colour\" sets the icon's colour while the battery is fine. It still turns orange at 40%, red at 20% and blue while charging.\n\n" +
          "\"Dynamic\" follows the percentage, from red at 20% and lower to green when full. The battery in the app has the same colours. Colourblind mode, in Customize, uses blue, yellow and dark orange for the battery, the tray icon and the warnings. The tray icon is then light grey while charging." +
#if !STORE
          "\n\n\"Desktop icon\" and \"Start Menu\" add a shortcut to the app. A tick shows that it is there, and another click removes it. \"Pin to Taskbar\" shows how to pin the app, because Windows does not let apps do that themselves." +
#endif
          "" },
        { "Testing the controller",
          "\"Test controller\" shows every button, stick and touch live, and lets you try the vibration, triggers and lights.\n\n" +
          "The left side vibrates more strongly than the right. That is how the standard vibration mode works, not a fault.\n\n" +
          "Close Steam and games first, because they can control the vibration and lights at the same time." },
        { "Controller profiles",
          "A profile decides what each button does while the controller is a mouse. \"Default\" is for using the PC. \"Multimedia\" is for films, videos and music. Hold the Create button (left of the touchpad) for half a second to go to the next profile. A message shows which one is on now, and the controls overlay changes with it if it is open.\n\nIn multimedia mode a small bar with the main buttons comes at the top of the screen for 5 seconds, and again when you press one of them. Pressing only the left stick in (L3) shows or hides it. \"Media bar in multimedia mode\" in the menu of the tray icon turns it off.\n\n" +
          "In multimedia mode, the Options button (right of the touchpad) goes through your open apps, like Alt + Tab. Press it again for the next one, or move with the D-pad. Cross opens the marked app, or wait a moment and it opens by itself. Circle cancels. In other profiles, give a button \"Switch apps (Alt+Tab)\" for this.\n\nTo change a button, click \"Edit profiles\" in the mouse settings. Both profiles can be changed, and \"New profile\" makes one of your own, starting as a copy of the one in use. The arrow next to a changed button puts it back, and \"Reset Defaults\" puts back all of them. Export saves a profile as a file, and Import opens one.\n\n" +
          "Play, pause, next, previous and the 10 second jumps go straight to the player, without clicking or typing on the page. The program in front goes first, then what is playing, then what you used last. " +
          "A few websites do not allow this. Full screen works the same way, and also needs no click. It presses the full screen button of the player on the page, or the F key if there is none. In the Spotify app it opens and closes its own full screen. This needs Spotify to be in English." },
        { "Using the controller as a mouse",
          "Turn on \"Use controller as mouse\". It is off each time the app starts.\n\n" +
          "Click \"Settings\" next to the switch for the full list of controls, and to change the speed of the pointer, the touchpad and the scrolling.\n\n" +
          "To type, click where the text should go, then press Triangle to open the keyboard. Move from key to key with the D-pad or the left stick and press Cross to type. " +
          "Square deletes, Triangle is space, R2 is Enter, L2 is Shift (twice for capitals only), L3 shows the symbols, and L1 and R1 go left and right in the text you have typed (the mouse pointer still moves with the touchpad). Create changes the language, if Windows has more than one keyboard language. Circle closes the keyboard, and then the buttons work as before. " +
          "The keyboard gets larger with the controls overlay size, and the mouse settings have a volume bar, an on/off button and four different sounds for it. Pressing the right stick in (R3) while the keyboard is open also turns them on or off. In a web browser, left and right go back and forward instead.\n\n" +
          "If you are far from the screen, press Create (the small button left of the touchpad) to make everything bigger. The picture follows the pointer. Press it again for even bigger, and once more for normal. " +
          "The mute button, below the PS button, changes only the size of the pointer. You can set that in the same settings too. Both go back to normal when you turn the mouse off.\n\n" +
          "To see the controls over your other apps, press Ctrl + Shift + F1, or press both sticks in together (L3 + R3) on the controller. Do the same to hide them. They are only shown while the mouse is on. " +
          "While this controls overlay is open, press up or down on the D-pad to make it larger or smaller, for example to read it from a couch. You can also set its size in the same settings. You can change the keyboard shortcut in the same settings. " +
          "\"Grid\", next to \"Edit profiles\", draws lines between the controls, there and in the overlay, so each row is easier to follow. The overlay cannot appear over games in exclusive full screen.\n\n" +
          "The PS button opens and closes the mouse settings. Steam also reacts to that button. While the controller is used as a mouse, the app sends Steam back if it comes to the front. To stop it completely, turn off \"Guide button focuses Steam\" in Steam's settings, under Controller, and restart Steam. To keep the button for Steam while the mouse is off, turn on \"PS button opens Steam while mouse is off\" in the menu of the tray icon.\n\n" +
          "Turn the mouse off before a game, so the controller stops moving the pointer and clicking.\n\n" +
          "Windows does not let it click in programs that run as administrator. If Steam also moves the pointer, turn off the desktop layout in Steam's controller settings." },
        { "Customizing the app",
          "Click \"Customize\" to change the theme, the accent colour and the size of the app, and to choose which battery details are shown.\n\nDefault 1, Default 2, Vice 1 and Vice 2 are coloured like a controller. \"Grips\" is the colour of the main cards, \"Middle\" of the background and \"Touchpad\" of the cards at the top. These themes stay as they are. To change one, choose \"Make a copy\", or start from \"Custom\". Then click \"Grips\", \"Middle\" or \"Touchpad\" to choose your own colour, or a second colour that it fades into. To delete a copy, click the x next to its name in the list of themes, or \"Delete this copy\" at the end of it. The accent colour can fade too, which shows on buttons, switches and sliders. \"Reset\" brings the theme's own colours back. Text turns light or dark by itself, so it stays readable. While \"Accent colour\" is \"Theme colour\", switches and buttons take the colours that you chose for the middle. \"Outlines\" puts a line around the buttons or around the text on them, in any colour and in three widths. The controller in the test window gets the same colours. Your colours are saved for each theme.\n\nYou can also drag the edges or corners of the main window to resize it, or let it fill the screen with the square button at its top. The settings then open next to the battery.\n\n" +
          "With \"Everything in one window\" on, the settings, this help and the controller test open next to each other inside the main window. The arrow at the top of each one gives it its own window.\n\n" +
          "Compact mode shows only the percentage and the battery in a small window. Turn it on there, or with the \"Compact\" button at the top. " +
          "Drag it where you want it. Double-click it to open the full window again, or right-click it for the menu." }
#if STORE || PUBLIC
        , { "About and privacy",
          "This is an independent, unofficial app. It is not affiliated with, endorsed by or sponsored by Sony Interactive Entertainment. " +
          "DualSense and PlayStation are trademarks of Sony Interactive Entertainment Inc. and are used here only to say which controllers the app works with.\n\n" +
          "The app sends nothing over the internet. Its links only open web pages in your browser. It keeps your settings, your controller's hardware address and its battery history on this PC only. " +
#if STORE
          "Uninstalling the app removes them." },
#else
          "To remove them, turn off \"Start with Windows\", click \"Desktop icon\" and \"Start Menu\" if they have a tick, exit the app, then delete the registry key HKEY_CURRENT_USER\\Software\\SofaPad." },
#endif
        { "Open source licence",
          "The trigger effects are based on work by John \"Nielk1\" Klein, used under the MIT License:\n\n" +
          "Copyright (c) 2021-2022 John \"Nielk1\" Klein\n\n" +
          "Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the \"Software\"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:\n\n" +
          "The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.\n\n" +
          "THE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE." }
#endif
    };

    readonly float scale;

    readonly Font heading, body;
    int built;

    public HelpForm(float scale, Icon icon)
    {
        this.scale = scale;
        Text = "Help";
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size((int)(460 * scale), (int)(560 * scale));
        AutoScroll = true;
        KeyPreview = true;
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };

        heading = new Font("Arial", 17 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        body = new Font("Arial", 14 * scale, GraphicsUnit.Pixel);
        Disposed += delegate { heading.Dispose(); body.Dispose(); };
        Build((int)(460 * scale));
        AutoScrollMargin = new Size(0, (int)(12 * scale));
    }

    public void Fill(int width, int height) { if (width != built) Build(width); }

    void Build(int wide)
    {
        built = wide;
        SuspendLayout();
        AutoScrollPosition = Point.Empty;
        while (Controls.Count > 0) Controls[0].Dispose();
        int width = wide - (int)(76 * scale), y = (int)(12 * scale);
        for (int i = 0; i < Sections.GetLength(0); i++)
        {
            var card = new SoftPanel(scale) { Location = new Point((int)(12 * scale), y) };
            int inside = AddText(card, Sections[i, 0], heading, () => Theme.Heading, (int)(14 * scale), width) + (int)(6 * scale);
            inside = AddText(card, Sections[i, 1], body, () => Theme.Text, inside, width) + (int)(14 * scale);
            if (i == 0) inside = AddBugLink(card, inside - (int)(6 * scale)) + (int)(12 * scale);
            card.Size = new Size(wide - (int)(44 * scale), inside);
            Controls.Add(card);
            y = card.Bottom + (int)(10 * scale);
        }
        ResumeLayout();
    }

    int AddBugLink(Control card, int y)
    {
        var link = new SmoothLink { Text = "Report a bug", TextAlign = ContentAlignment.MiddleLeft, LinkBehavior = LinkBehavior.HoverUnderline, Font = body };
        link.Bounds = new Rectangle((int)(14 * scale), y, (int)(110 * scale), (int)(24 * scale));
        link.LinkClicked += delegate { App.OpenPage(App.BugsUrl, this); };
        card.Controls.Add(link);
        return link.Bottom;
    }

    int AddText(Control card, string text, Font font, Func<Color> color, int y, int width)
    {
        var label = new SmoothLabel { Text = text, Font = font, Ink = color, AutoSize = true, MaximumSize = new Size(width, 0), Location = new Point((int)(14 * scale), y), UseMnemonic = false };
        card.Controls.Add(label);
        return y + label.GetPreferredSize(new Size(width, 0)).Height;
    }
}

class HelpButton : Button
{
    public HelpButton()
    {
        AccessibleName = "Help";
        Cursor = BigPointer.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        MouseEnter += delegate { Invalidate(); };
        MouseLeave += delegate { Invalidate(); };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (Theme.In(this))
        {
            Graphics g = e.Graphics;
            Theme.PaintBehind(g, this);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            bool lit = Focused && ShowFocusCues || ClientRectangle.Contains(PointToClient(MousePosition));
            using (var fill = new SolidBrush(lit ? Theme.Accent : Theme.Control)) g.FillEllipse(fill, 1, 1, Width - 3, Height - 3);
            Theme.DrawButtonLine(g, this, Height - 3);
            using (var ink = new SolidBrush(lit ? Color.White : Theme.Text)) DrawSymbol(g, ink);
        }
    }

    protected virtual void DrawSymbol(Graphics g, Brush ink)
    {
        using (var font = new Font("Arial", Height * 0.62f, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            g.DrawString("?", font, ink, new RectangleF(0, 0, Width - 1, Height), centre);
    }
}

// Switches to compact mode. A small battery and the word, in the accent colour, so it is easy to find.
class CompactButton : SmoothButton
{
    public CompactButton()
    {
        Text = "Compact";
        AccessibleName = "Compact mode";
        Primary = true;
    }

    protected override void DrawContent(Graphics g)
    {
        float h = Height * 0.36f, w = h * 1.7f, y = (Height - 1 - h) / 2, gap = Height * 0.16f;
        using (var format = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
        {
            float text = g.MeasureString(Text, Font, 1000, format).Width, x = (Width - 1 - w - h * 0.3f - gap - text) / 2;
            using (var pen = new Pen(Color.White, Height / 17f))
            using (GraphicsPath p = PadIcons.Box(x, y, w, h, h * 0.5f, h * 0.5f)) g.DrawPath(pen, p);
            g.FillRectangle(Brushes.White, x + w + h * 0.15f, y + h * 0.28f, h * 0.22f, h * 0.44f);
            Theme.Write(g, Text, Font, Color.White, new RectangleF(x + w + h * 0.3f + gap, 0, text + 4, Height + 1), format);
        }
    }
}

// Speech bubble inside the main window. Its arrow points up at a control; clicking it closes it.
class Bubble : Control
{
    const int ArrowHeight = 10;
    readonly float scale;
    readonly float arrowX;

    public Bubble(Control target, string text, float scale)
    {
        this.scale = scale;
        Text = text;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = BigPointer.Hand;
        Size = new Size((int)(250 * scale), (int)(98 * scale));
        Location = new Point(target.Right - Width + (int)(4 * scale), target.Bottom + (int)(2 * scale));
        arrowX = target.Left + target.Width / 2f - Left;
    }

    GraphicsPath Shape()
    {
        float top = ArrowHeight * scale, d = 22 * scale, a = 9 * scale;
        var p = new GraphicsPath();
        p.AddArc(0, top, d, d, 180, 90);
        p.AddLine(arrowX - a, top, arrowX, 0);
        p.AddLine(arrowX, 0, arrowX + a, top);
        p.AddArc(Width - 1 - d, top, d, d, 270, 90);
        p.AddArc(Width - 1 - d, Height - 1 - d, d, d, 0, 90);
        p.AddArc(0, Height - 1 - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (Theme.In(this))
        {
            Graphics g = e.Graphics;
            Theme.PaintBehind(g, this);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath shape = Shape())
            using (var fill = new SolidBrush(Theme.Primary)) g.FillPath(fill, shape);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.ScaleTransform(scale, scale);
            using (var title = new Font("Arial", 15, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var body = new Font("Arial", 13, GraphicsUnit.Pixel))
            {
                g.DrawString("New here?", title, Brushes.White, 12, 18);
                g.DrawString(Text, body, Brushes.White, new RectangleF(12, 40, 230, 54));
            }
        }
    }
}
