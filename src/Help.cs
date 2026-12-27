// The help window, and the first-time bubble that points to the "?" button.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

class HelpForm : Form
{
    static readonly string[,] Sections =
    {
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
          "When \"Minimize to system tray\" is on, the X button hides the window and the app keeps running next to the clock, where its icon shows the percentage. " +
          "When it is off, X closes the app completely and you get no battery alerts.\n\n" +
          // NOTE: add this back if the keyboard shortcut is turned on again (ShortcutEnabled in DualSenseBattery.cs):
          // "The on/off shortcut turns battery monitoring on or off from anywhere. To change it, click the shortcut and press the new keys."
          "Click that icon to open the window. Right-click it for more options, or to exit.\n\n" +
          "\"Tray icon colour\" sets the icon's colour while the battery is fine. It still turns orange at 40%, red at 20% and blue while charging." +
#if !STORE
          "\n\n\"Desktop shortcut\" puts a shortcut to the app on your desktop. Turning it off removes that shortcut." +
#endif
          "" },
        { "Testing the controller",
          "\"Test controller\" shows every button, stick and touch live, and lets you try the vibration, triggers and lights.\n\n" +
          "The left side vibrates more strongly than the right. That is how the standard vibration mode works, not a fault.\n\n" +
          "Close Steam and games first, because they can control the vibration and lights at the same time." },
        { "If something is not working",
          "No controller found: connect it by cable, or pair it in the Windows Bluetooth settings and press the PS button.\n\n" +
          "An older game does not recognise the controller over Bluetooth: turn monitoring off, then reconnect the controller." }
#if STORE || PUBLIC
        , { "About and privacy",
          "This is an independent, unofficial app. It is not affiliated with, endorsed by or sponsored by Sony Interactive Entertainment. " +
          "DualSense and PlayStation are trademarks of Sony Interactive Entertainment Inc. and are used here only to say which controllers the app works with.\n\n" +
          "The app sends nothing over the internet. A support link, if shown, only opens a web page in your browser. It keeps your settings, your controller's hardware address and its battery history on this PC only. " +
#if STORE
          "Uninstalling the app removes them." },
#else
          "To remove them, turn off \"Start with Windows\" and \"Desktop shortcut\", exit the app, then delete the registry key HKEY_CURRENT_USER\\Software\\ControllerInfo." },
#endif
        { "Open source licence",
          "The trigger effects are based on work by John \"Nielk1\" Klein, used under the MIT License:\n\n" +
          "Copyright (c) 2021-2022 John \"Nielk1\" Klein\n\n" +
          "Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the \"Software\"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:\n\n" +
          "The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.\n\n" +
          "THE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE." }
#endif
    };

    public HelpForm(float scale, Icon icon)
    {
        Text = "Help";
        Icon = icon;
        BackColor = Color.FromArgb(24, 26, 32);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size((int)(460 * scale), (int)(560 * scale));
        AutoScroll = true;
        KeyPreview = true;
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };

        var heading = new Font("Arial", 17 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        var body = new Font("Arial", 14 * scale, GraphicsUnit.Pixel);
        Disposed += delegate { heading.Dispose(); body.Dispose(); };
        int left = (int)(20 * scale), width = (int)(405 * scale), y = (int)(16 * scale);
        for (int i = 0; i < Sections.GetLength(0); i++)
        {
            y = AddText(Sections[i, 0], heading, Color.FromArgb(70, 190, 255), left, y, width) + (int)(6 * scale);
            y = AddText(Sections[i, 1], body, Color.Gainsboro, left, y, width) + (int)(22 * scale);
        }
    }

    int AddText(string text, Font font, Color color, int x, int y, int width)
    {
        var label = new SmoothLabel { Text = text, Font = font, ForeColor = color, AutoSize = true, MaximumSize = new Size(width, 0), Location = new Point(x, y), UseMnemonic = false };
        Controls.Add(label);
        return y + label.GetPreferredSize(new Size(width, 0)).Height;
    }
}

class HelpButton : Button
{
    public HelpButton()
    {
        AccessibleName = "Help";
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        MouseEnter += delegate { Invalidate(); };
        MouseLeave += delegate { Invalidate(); };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Parent.BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        bool lit = Focused && ShowFocusCues || ClientRectangle.Contains(PointToClient(MousePosition));
        using (var fill = new SolidBrush(lit ? Color.FromArgb(70, 150, 255) : Color.FromArgb(60, 65, 78))) g.FillEllipse(fill, 1, 1, Width - 3, Height - 3);
        using (var font = new Font("Arial", Height * 0.62f, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            g.DrawString("?", font, Brushes.White, new RectangleF(0, 0, Width - 1, Height), centre);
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
        BackColor = Color.FromArgb(70, 150, 255);
        ForeColor = Color.White;
        Cursor = Cursors.Hand;
        Size = new Size((int)(250 * scale), (int)(98 * scale));
        Location = new Point(target.Right - Width + (int)(4 * scale), target.Bottom + (int)(2 * scale));
        arrowX = target.Left + target.Width / 2f - Left;
        using (GraphicsPath shape = Shape()) Region = new Region(shape);
    }

    GraphicsPath Shape()
    {
        float top = ArrowHeight * scale, d = 14 * scale, a = 9 * scale;
        var p = new GraphicsPath();
        p.AddArc(0, top, d, d, 180, 90);
        p.AddLine(arrowX - a, top, arrowX, 0);
        p.AddLine(arrowX, 0, arrowX + a, top);
        p.AddArc(Width - d, top, d, d, 270, 90);
        p.AddArc(Width - d, Height - d, d, d, 0, 90);
        p.AddArc(0, Height - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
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
