// The "Test controller" window: shows every input live on a picture of the controller and tries its outputs.
// Report layouts follow the Linux driver (hid-playstation.c). Trigger effects follow Nielk1's published notes.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

// One moment of controller input.
class PadState
{
    public byte LX, LY, RX, RY, L2, R2, TriggerRight, TriggerLeft, Jack;
    public int Buttons;                          // one bit per PadButton
    public short[] Gyro = new short[3], Accel = new short[3];
    public bool[] Touching = new bool[2];
    public Point[] Touch = new Point[2];         // 0-1919, 0-1079

    // o = where the shared part of the report starts: 1 for USB, 2 for Bluetooth.
    public static PadState Parse(byte[] b, int o)
    {
        var s = new PadState
        {
            LX = b[o], LY = b[o + 1], RX = b[o + 2], RY = b[o + 3], L2 = b[o + 4], R2 = b[o + 5],
            TriggerRight = b[o + 41], TriggerLeft = b[o + 42], Jack = b[o + 53]
        };
        int hat = b[o + 7] & 15;                 // 0 = up, then clockwise; 8 = released
        if (hat == 7 || hat == 0 || hat == 1) s.Buttons |= 1 << (int)PadButton.Up;
        if (hat >= 1 && hat <= 3) s.Buttons |= 1 << (int)PadButton.Right;
        if (hat >= 3 && hat <= 5) s.Buttons |= 1 << (int)PadButton.Down;
        if (hat >= 5 && hat <= 7) s.Buttons |= 1 << (int)PadButton.Left;
        s.Buttons |= (b[o + 7] >> 4) << (int)PadButton.Square;
        s.Buttons |= b[o + 8] << (int)PadButton.L1;
        s.Buttons |= (b[o + 9] & 7) << (int)PadButton.PS;
        for (int i = 0; i < 3; i++)
        {
            s.Gyro[i] = BitConverter.ToInt16(b, o + 15 + i * 2);
            s.Accel[i] = BitConverter.ToInt16(b, o + 21 + i * 2);
        }
        for (int i = 0; i < 2; i++)
        {
            int t = o + 32 + i * 4;
            s.Touching[i] = (b[t] & 0x80) == 0;
            s.Touch[i] = new Point(b[t + 1] | (b[t + 2] & 15) << 8, b[t + 2] >> 4 | b[t + 3] << 4);
        }
        return s;
    }
}

// The order matches the bits in the controller's report.
enum PadButton { Up, Right, Down, Left, Square, Cross, Circle, Triangle, L1, R1, L2, R2, Create, Options, L3, R3, PS, Touchpad, Mute }

// Everything seen since the test started. Filled by the reading thread so quick taps are never missed.
class PadSeen
{
    public int Buttons;
    public bool Touch, Motion;
    public byte[] Min = { 255, 255, 255, 255 }, Max = new byte[4];

    public void Add(PadState s)
    {
        Buttons |= s.Buttons;
        Touch |= s.Touching[0];
        foreach (short g in s.Gyro) Motion |= Math.Abs((int)g) > 4000;
        byte[] axes = { s.LX, s.LY, s.RX, s.RY };
        for (int i = 0; i < 4; i++) { Min[i] = Math.Min(Min[i], axes[i]); Max[i] = Math.Max(Max[i], axes[i]); }
    }

    public bool FullRange(int firstAxis)
    {
        for (int i = firstAxis; i < firstAxis + 2; i++) if (Min[i] > 12 || Max[i] < 243) return false;
        return true;
    }
}

// Live connection to the first controller found. Reconnects by itself.
class PadLink : IDisposable
{
    readonly object gate = new object();
    readonly BlockingCollection<byte[]> outbox = new BlockingCollection<byte[]>();
    readonly Thread writerThread;
    PadState state;
    PadSeen seen = new PadSeen();
    PadDevice device;
    volatile bool stopping;
    int sequence;
    public volatile string OutputError;

    public PadLink()
    {
        new Thread(ReadLoop) { IsBackground = true }.Start();
        writerThread = new Thread(WriteLoop) { IsBackground = true };
        writerThread.Start();
    }

    public PadState State { get { lock (gate) return state; } }
    public PadDevice Device { get { lock (gate) return device; } }
    public T WithSeen<T>(Func<PadSeen, T> read) { lock (gate) return read(seen); }
    public void ResetSeen() { lock (gate) seen = new PadSeen(); }

    void ReadLoop()
    {
        while (!stopping)
        {
            try
            {
                List<PadDevice> found = DualSense.Find();
                if (found.Count > 0) ReadFrom(found[0]);
            }
            catch (Exception) { }   // unplugged while reading: look for it again
            lock (gate) { state = null; device = null; }
            for (int i = 0; i < 10 && !stopping; i++) Thread.Sleep(100);
        }
    }

    void ReadFrom(PadDevice d)
    {
        SafeFileHandle h = DualSense.OpenForReading(d.Path);
        if (h.IsInvalid) return;
        using (h)
        using (var stream = new FileStream(h, FileAccess.Read, d.InputLength, true))
        {
            var buffer = new byte[d.InputLength];
            bool asked = false;
            while (!stopping)
            {
                int count = DualSense.ReadWithTimeout(stream, h, buffer, 1500);
                if (count <= 0) return;
                bool full = buffer[0] == (d.Bluetooth ? 0x31 : 0x01) && count >= 64;
                if (full)
                {
                    PadState s = PadState.Parse(buffer, d.Bluetooth ? 2 : 1);
                    lock (gate) { state = s; device = d; seen.Add(s); }
                }
                else if (d.Bluetooth && !asked) { DualSense.RequestFullReports(h); asked = true; }
            }
        }
    }

    // ---- Outputs. "data" is the 47-byte part that USB and Bluetooth reports share. ----

    public void Send(byte[] data) { if (!outbox.IsAddingCompleted) outbox.Add(data); }

    void WriteLoop()
    {
        SafeFileHandle h = null;
        string openPath = null;
        foreach (byte[] data in outbox.GetConsumingEnumerable())
        {
            PadDevice d = Device;
            if (d == null) { OutputError = "No controller connected"; continue; }
            if (h == null || openPath != d.Path || h.IsInvalid)
            {
                if (h != null) h.Dispose();
                h = Native.Open(d.Path, Native.GenericWrite, 0);
                openPath = d.Path;
            }
            byte[] report = BuildReport(data, d.Bluetooth, sequence++, d.OutputLength);
            int written;
            if (!h.IsInvalid && Native.WriteFile(h, report, report.Length, out written, IntPtr.Zero)) OutputError = null;
            else
            {
                OutputError = "The controller did not accept the command";
                h.Dispose();
                h = null;
            }
        }
        if (h != null) h.Dispose();
    }

    public static byte[] BuildReport(byte[] data, bool bluetooth, int sequence, int length)
    {
        var report = new byte[Math.Max(length, bluetooth ? 78 : 48)];
        if (!bluetooth)
        {
            report[0] = 0x02;
            Array.Copy(data, 0, report, 1, data.Length);
            return report;
        }
        report[0] = 0x31;
        report[1] = (byte)((sequence & 15) << 4);
        report[2] = 0x10;
        Array.Copy(data, 0, report, 3, data.Length);
        BitConverter.GetBytes(Crc(report, 74)).CopyTo(report, 74);
        return report;
    }

    static uint Crc(byte[] data, int count)
    {
        uint crc = CrcStep(0xFFFFFFFF, 0xA2);   // 0xA2 marks an output report
        for (int i = 0; i < count; i++) crc = CrcStep(crc, data[i]);
        return ~crc;
    }

    static uint CrcStep(uint crc, byte value)
    {
        crc ^= value;
        for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
        return crc;
    }

    // Sends what is still queued, then lets go of the controller.
    public void Dispose()
    {
        outbox.CompleteAdding();
        writerThread.Join(1000);
        stopping = true;
    }
}

// The 47-byte commands for each output.
static class PadOutput
{
    public static byte[] Rumble(byte strong, byte light)
    {
        var d = new byte[47];
        d[0] = 0x03; d[2] = light; d[3] = strong;
        return d;
    }

    public static byte[] LightSetup()   // needed once on Bluetooth before the light bar can be changed
    {
        var d = new byte[47];
        d[38] = 0x02; d[41] = 0x02;
        return d;
    }

    public static byte[] Light(Color c)
    {
        var d = new byte[47];
        d[1] = 0x04; d[44] = c.R; d[45] = c.G; d[46] = c.B;
        return d;
    }

    public static byte[] PlayerLights(int mask)
    {
        var d = new byte[47];
        d[1] = 0x10; d[43] = (byte)mask;
        return d;
    }

    public static byte[] MicLight(bool on)
    {
        var d = new byte[47];
        d[1] = 0x01; d[8] = (byte)(on ? 1 : 0);
        return d;
    }

    // The same 11-byte effect goes to the right trigger (byte 10) and the left one (byte 21).
    public static byte[] Triggers(params byte[] effect)
    {
        var d = new byte[47];
        d[0] = 0x0C;
        effect.CopyTo(d, 10);
        effect.CopyTo(d, 21);
        return d;
    }

    public static readonly byte[] TriggerOff = { 0x05 };
    public static readonly byte[] TriggerClick = { 0x25, 0x44, 0x00, 0x07 };   // resist from zone 2, snap at zone 6
    public static readonly byte[] TriggerResist = Zones(0x21, 2, 7, 0);
    public static readonly byte[] TriggerVibrate = Zones(0x26, 1, 6, 25);

    // Each trigger has 10 zones: one "active" bit and a 3-bit strength per zone.
    static byte[] Zones(byte mode, int from, uint strength, byte frequency)
    {
        uint active = 0, force = 0;
        for (int i = from; i < 10; i++) { active |= 1u << i; force |= strength << 3 * i; }
        return new[] { mode, (byte)active, (byte)(active >> 8), (byte)force, (byte)(force >> 8), (byte)(force >> 16), (byte)(force >> 24), (byte)0, (byte)0, frequency, (byte)0 };
    }
}

class TesterForm : SoftForm
{
    const float K = 0.66f;             // picture scale: image pixels to window units
    const int PicX = 20, PicY = 74;
    static Color Blue { get { return Theme.Accent; } }
    static Color Green { get { return Theme.Good; } }
    static Color Orange { get { return Theme.Warn; } }
    static Color Red { get { return Theme.Bad; } }
    static Color Grey { get { return Theme.Dim; } }

    readonly PadLink link = new PadLink();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 33 };
    readonly float scale;
    Bitmap picture, behind;   // "behind" is its shadow and edge, which make it stand out from the card
    readonly Font small, normal;
    int nextY = 66;
    DateTime rumbleEnds = DateTime.MaxValue;
    bool lightReady, micLight;
    int lightIndex, playerIndex;
    string message = "Press every button, circle both sticks and touch the touchpad.";
    Color messageColor = Grey;

    // Drift check: wait a second for the sticks to settle, then average two seconds.
    DateTime driftStart = DateTime.MinValue;
    readonly List<float[]> driftSamples = new List<float[]>();

    public TesterForm(float scale, Icon icon)
    {
        this.scale = scale;
        Icon = icon;
        Text = "Test controller";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        DoubleBuffered = true;
        Tag = Area.Main;   // it draws its own cards
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(S(900), S(640));
        Font = new Font("Arial", 14 * scale, GraphicsUnit.Pixel);
        small = new Font("Arial", 13, GraphicsUnit.Pixel);
        normal = new Font("Arial", 15, GraphicsUnit.Pixel);

        // Scaled once here, because doing it on every frame would be slow.
        LoadPicture();

        // In its standard rumble mode the controller itself makes the left side deep and strong and the right side light and fast.
        AddButton("Rumble: left (deep)", delegate { Rumble(255, 0, "deep, strong rumble on the left"); });
        AddButton("Rumble: right (light)", delegate { Rumble(0, 255, "lighter, faster buzz on the right"); });
        AddButton("Rumble: both sides", delegate { Rumble(255, 255, "deep rumble on the left and a buzz on the right"); });
        nextY += 12;
        AddButton("Triggers: resistance", delegate { Triggers(PadOutput.TriggerResist, "Pull L2 and R2: they should push back."); });
        AddButton("Triggers: click", delegate { Triggers(PadOutput.TriggerClick, "Pull L2 and R2: they should snap like a gun trigger."); });
        AddButton("Triggers: vibration", delegate { Triggers(PadOutput.TriggerVibrate, "Hold L2 and R2: they should vibrate."); });
        AddButton("Triggers: normal", delegate { Triggers(PadOutput.TriggerOff, "L2 and R2 should move freely again."); });
        nextY += 12;
        AddButton("Change light bar colour", delegate { NextLight(); });
        AddButton("Change player lights", delegate { NextPlayerLights(); });
        AddButton("Microphone light on/off", delegate { micLight = !micLight; Send(PadOutput.MicLight(micLight), "The mute button light should be " + (micLight ? "on." : "off.")); });
        nextY += 12;
        AddButton("Check stick drift", delegate { StartDriftCheck(); });
        AddButton("Reset everything", delegate { ResetEverything(); });

        timer.Tick += delegate { Tick(); };
        timer.Start();
    }

    int S(float v) { return (int)(v * scale); }

    protected override void ThemeChanged() { messageColor = Theme.Dim; LoadPicture(); base.ThemeChanged(); }

    void LoadPicture()
    {
        if (picture != null) picture.Dispose();
        using (var original = new Bitmap(typeof(TesterForm).Assembly.GetManifestResourceStream("controller.png")))
        {
            if (Theme.IsController) PadPaint.Apply(original);
            picture = new Bitmap((int)(original.Width * K * scale), (int)(original.Height * K * scale));
            using (Graphics g = Graphics.FromImage(picture))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(original, 0, 0, picture.Width, picture.Height);
            }
        }
        if (behind != null) behind.Dispose();
        using (Theme.In(Area.Main)) using (Theme.InCard(8 - PicY, 624)) behind = PadShadow.Make(picture, scale);
    }

    void AddButton(string text, EventHandler click)
    {
        var b = new SmoothButton { Text = text, Tag = new CardSpot(Area.Main, () => new Rectangle(S(652), S(8), S(240), S(624))) };
        b.Bounds = new Rectangle(S(660), S(nextY), S(220), S(34));
        b.Click += click;
        Controls.Add(b);
        nextY += 42;
    }

    void Say(string text, Color color) { message = text; messageColor = color; }

    void Send(byte[] data, string expected)
    {
        if (link.Device == null) { Say("Connect a controller first.", Orange); return; }
        link.Send(data);
        Say(expected, Blue);
    }

    void Rumble(byte strong, byte light, string what)
    {
        Send(PadOutput.Rumble(strong, light), "You should feel a " + what + ".");
        rumbleEnds = DateTime.UtcNow.AddSeconds(1);
    }

    void Triggers(byte[] effect, string expected) { Send(PadOutput.Triggers(effect), expected); }

    void NextLight()
    {
        Color[] colors = { Color.Red, Color.Lime, Color.Blue, Color.White };
        string[] names = { "red", "green", "blue", "white" };
        if (!lightReady) { link.Send(PadOutput.LightSetup()); lightReady = true; }
        Send(PadOutput.Light(colors[lightIndex]), "The light bar should be " + names[lightIndex] + ".");
        lightIndex = (lightIndex + 1) % colors.Length;
    }

    void NextPlayerLights()
    {
        int[] masks = { 0x04, 0x0A, 0x15, 0x1B, 0x1F, 0x00 };   // 1, 2, 3, 4, 5 lights, then none
        int count = (playerIndex + 1) % 6;
        Send(PadOutput.PlayerLights(masks[playerIndex]), "Lights on under the touchpad: " + count + ".");
        playerIndex = (playerIndex + 1) % masks.Length;
    }

    // Puts the outputs this window may have changed back to normal.
    void ResetOutputs()
    {
        rumbleEnds = DateTime.MaxValue;
        micLight = false;
        lightIndex = playerIndex = 0;
        if (link.Device == null) return;
        link.Send(PadOutput.Rumble(0, 0));
        link.Send(PadOutput.Triggers(PadOutput.TriggerOff));
        link.Send(PadOutput.MicLight(false));
        link.Send(PadOutput.PlayerLights(0));
        if (lightReady) link.Send(PadOutput.Light(Color.Blue));   // only if the colour was changed here
    }

    void ResetEverything()
    {
        ResetOutputs();
        driftStart = DateTime.MinValue;
        link.ResetSeen();
        Say("Everything is reset. Press every button, circle both sticks and touch the touchpad.", Green);
    }

    void StartDriftCheck()
    {
        if (link.Device == null) { Say("Connect a controller first.", Orange); return; }
        driftSamples.Clear();
        driftStart = DateTime.UtcNow;
        Say("Let go of both sticks...", Blue);
    }

    void Tick()
    {
        DateTime now = DateTime.UtcNow;
        PadState s = link.State;
        if (s == null) lightReady = false;   // set the light bar up again after reconnecting
        if (now > rumbleEnds) { rumbleEnds = DateTime.MaxValue; link.Send(PadOutput.Rumble(0, 0)); }
        if (link.OutputError != null) Say(link.OutputError + ".", Red);

        if (driftStart != DateTime.MinValue)
        {
            double seconds = (now - driftStart).TotalSeconds;
            if (seconds > 1 && s != null) driftSamples.Add(new[] { Axis(s.LX), Axis(s.LY), Axis(s.RX), Axis(s.RY) });
            if (seconds > 3)
            {
                driftStart = DateTime.MinValue;
                Color color;
                string result = DriftResult(driftSamples, out color);
                Say(result, color);
            }
        }
        Invalidate();
    }

    static float Axis(byte value) { return Math.Max(-1f, (value - 128) / 127f); }

    public static string DriftResult(List<float[]> samples, out Color color)
    {
        color = Orange;
        if (samples.Count < 10) return "Not enough data. Try again.";
        var offset = new double[2];
        for (int stick = 0; stick < 2; stick++)
        {
            double x = 0, y = 0;
            float minX = 1, maxX = -1, minY = 1, maxY = -1;
            foreach (float[] a in samples)
            {
                float sx = a[stick * 2], sy = a[stick * 2 + 1];
                x += sx; y += sy;
                minX = Math.Min(minX, sx); maxX = Math.Max(maxX, sx);
                minY = Math.Min(minY, sy); maxY = Math.Max(maxY, sy);
            }
            if (maxX - minX > 0.15f || maxY - minY > 0.15f) return "A stick moved during the check. Let go of both and try again.";
            offset[stick] = Math.Sqrt(x * x + y * y) / samples.Count * 100;
        }
        double worst = Math.Max(offset[0], offset[1]);
        string numbers = string.Format("Off centre: left {0:0}%, right {1:0}%. ", offset[0], offset[1]);
        if (worst <= 5) { color = Green; return numbers + "No drift."; }
        if (worst <= 12) return numbers + "Slight. Most games' dead zones hide this.";
        color = Red;
        return numbers + "This is stick drift.";
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        timer.Dispose();
        ResetOutputs();   // leave the controller the way it normally is
        link.Dispose();
        picture.Dispose(); behind.Dispose(); small.Dispose(); normal.Dispose();
        base.OnFormClosed(e);
    }

    // ---- Drawing. Positions are pixels in the original 1024x1024 image. ----

    static float X(float imageX) { return PicX + (imageX - 50) * K; }
    static float Y(float imageY) { return PicY + (imageY - 200) * K; }

    static RectangleF Box(float cx, float cy, float w, float h) { return new RectangleF(X(cx - w / 2), Y(cy - h / 2), w * K, h * K); }

    static readonly Dictionary<PadButton, RectangleF> Spots = new Dictionary<PadButton, RectangleF>
    {
        { PadButton.Up, Box(216, 337, 58, 62) }, { PadButton.Down, Box(216, 434, 58, 62) },
        { PadButton.Left, Box(169, 385, 64, 56) }, { PadButton.Right, Box(266, 385, 64, 56) },
        { PadButton.Triangle, Box(806, 317, 66, 66) }, { PadButton.Circle, Box(873, 385, 66, 66) },
        { PadButton.Cross, Box(806, 452, 66, 66) }, { PadButton.Square, Box(739, 385, 66, 66) },
        { PadButton.Create, Box(291, 284, 32, 48) }, { PadButton.Options, Box(733, 284, 32, 48) },
        { PadButton.PS, Box(512, 510, 66, 56) }, { PadButton.Mute, Box(512, 566, 52, 20) },
        { PadButton.L1, Box(219, 229, 128, 34) }, { PadButton.R1, Box(805, 229, 128, 34) },
        { PadButton.Touchpad, Box(512, 316, 340, 190) },
        { PadButton.L3, Box(363, 516, 130, 130) }, { PadButton.R3, Box(661, 516, 130, 130) }
    };

    static bool Has(int mask, PadButton b) { return (mask & 1 << (int)b) != 0; }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (Theme.In(this))
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(scale, scale);
            Theme.DrawCard(g, 8, 8, 636, 624);
            Theme.DrawCard(g, 652, 8, 240, 624);
            using (Theme.InCard(8, 624)) DrawAll(g);
        }
    }

    void DrawAll(Graphics g)
    {
        {
            g.ResetTransform();
            g.DrawImageUnscaled(behind, S(PicX) - (behind.Width - picture.Width) / 2, S(PicY) - (behind.Height - picture.Height) / 2);
            g.DrawImageUnscaled(picture, S(PicX), S(PicY));
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.ScaleTransform(scale, scale);

            PadState s = link.State;
            PadDevice d = link.Device;
            int seen = link.WithSeen(x => x.Buttons);
            using (Brush text = Theme.Ink(() => Theme.Text))
            using (Brush grey = Theme.Ink(() => Grey))
            {
                g.DrawString(d == null ? "No controller found. Connect it by USB or Bluetooth." : d.Name + "  \u00B7  " + d.Connection, normal, d == null ? grey : text, 20, 18);
                g.DrawString("Outputs", normal, text, 658, 24);
            }

            foreach (KeyValuePair<PadButton, RectangleF> spot in Spots)
            {
                bool down = s != null && Has(s.Buttons, spot.Key);
                if (!down && !Has(seen, spot.Key)) continue;
                using (GraphicsPath path = Rounded(spot.Value))
                {
                    if (down) using (var fill = new SolidBrush(Color.FromArgb(150, Blue))) g.FillPath(fill, path);
                    using (var pen = new Pen(down ? Blue : Green, 2.5f)) g.DrawPath(pen, path);
                }
            }

            DrawTrigger(g, "L2", s == null ? 0 : s.L2, 90, Has(seen, PadButton.L2));
            DrawTrigger(g, "R2", s == null ? 0 : s.R2, 440, Has(seen, PadButton.R2));
            if (s != null)
            {
                DrawStick(g, 363, Axis(s.LX), Axis(s.LY));
                DrawStick(g, 661, Axis(s.RX), Axis(s.RY));
                for (int i = 0; i < 2; i++)
                    if (s.Touching[i])
                    {
                        float tx = X(342 + s.Touch[i].X / 1919f * 340), ty = Y(221 + s.Touch[i].Y / 1079f * 190);
                        using (var dot = new SolidBrush(i == 0 ? Blue : Orange)) g.FillEllipse(dot, tx - 9, ty - 9, 18, 18);
                    }
            }
            DrawSummary(g, s, seen);
        }
    }

    static GraphicsPath Rounded(RectangleF r)
    {
        float d = Math.Min(16, Math.Min(r.Width, r.Height));
        if (Math.Abs(r.Width - r.Height) < 1) d = r.Width;   // square boxes mark round buttons
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    void DrawTrigger(Graphics g, string name, int value, int x, bool tested)
    {
        using (Theme.At(58))
        using (var back = new SolidBrush(Theme.Control))
        using (GraphicsPath bar = PadIcons.Box(x, 52, 120, 12, 12, 12))
        {
            g.FillPath(back, bar);
            if (value > 0)
                using (GraphicsPath part = PadIcons.Box(x, 52, Math.Max(12, 120 * value / 255f), 12, 12, 12))
                using (var fill = new SolidBrush(Blue)) g.FillPath(fill, part);
            if (tested) using (var pen = new Pen(Green, 2)) g.DrawPath(pen, bar);
        }
        Theme.DrawLine(g, name, small, () => Theme.Text, x - 26, 49);
        Theme.DrawLine(g, value * 100 / 255 + "%", small, () => Theme.Text, x + 124, 49);
    }

    void DrawStick(Graphics g, float imageX, float dx, float dy)
    {
        float cx = X(imageX) + dx * 24, cy = Y(516) + dy * 24, r = 25;
        using (var fill = new SolidBrush(Color.FromArgb(200, Theme.IsController ? Theme.Mix(Theme.WindowAt(0.5), Color.Black, 0.5) : Color.FromArgb(20, 30, 50)))) g.FillEllipse(fill, cx - r, cy - r, 2 * r, 2 * r);
        using (var pen = new Pen(Blue, 3)) g.DrawEllipse(pen, cx - r, cy - r, 2 * r, 2 * r);
    }

    void DrawSummary(Graphics g, PadState s, int seen)
    {
        var missing = new List<string>();
        foreach (PadButton b in Enum.GetValues(typeof(PadButton))) if (!Has(seen, b)) missing.Add(ButtonName(b));
        if (!link.WithSeen(x => x.FullRange(0))) missing.Add("left stick full circle");
        if (!link.WithSeen(x => x.FullRange(2))) missing.Add("right stick full circle");
        if (!link.WithSeen(x => x.Touch)) missing.Add("touching the touchpad");
        if (!link.WithSeen(x => x.Motion)) missing.Add("turning the controller");
        const int total = 23;

        using (Theme.At(506)) using (var color = new SolidBrush(Theme.Readable(messageColor, Theme.Card, 4))) g.DrawString(message, normal, color, new RectangleF(20, 496, 620, 24));
        using (Brush grey = Theme.Ink(() => Grey))
        {
            if (missing.Count == 0) Theme.DrawLine(g, "All 23 inputs work.", normal, () => Green, 20, 520);
            else
            {
                Theme.DrawLine(g, "Inputs working: " + (total - missing.Count) + " of " + total, normal, () => Theme.Text, 20, 520);
                g.DrawString("Still to try: " + string.Join(", ", missing.ToArray()), small, grey, new RectangleF(20, 542, 620, 56));
            }
            if (s != null)
            {
                bool headphones = (s.Jack & 1) != 0, mic = (s.Jack & 2) != 0;
                Theme.DrawLine(g, string.Format(System.Globalization.CultureInfo.InvariantCulture, "Left stick {0:0}, {1:0}    Right stick {2:0}, {3:0}    Tilt {4:0.0}, {5:0.0}, {6:0.0} g    Headset: {7}",
                    Axis(s.LX) * 100, Axis(s.LY) * 100, Axis(s.RX) * 100, Axis(s.RY) * 100,
                    s.Accel[0] / 8192f, s.Accel[1] / 8192f, s.Accel[2] / 8192f,
                    headphones ? (mic ? "with microphone" : "headphones") : "none"), small, () => Grey, 20, 606);
            }
        }
    }

    static string ButtonName(PadButton b)
    {
        switch (b)
        {
            case PadButton.Up: return "D-pad up";
            case PadButton.Down: return "D-pad down";
            case PadButton.Left: return "D-pad left";
            case PadButton.Right: return "D-pad right";
            case PadButton.L3: return "L3 (press left stick)";
            case PadButton.R3: return "R3 (press right stick)";
            case PadButton.Touchpad: return "touchpad click";
            case PadButton.PS: return "PS button";
            case PadButton.Mute: return "mute button";
            default: return b.ToString();
        }
    }
}

// A soft shadow and a thin edge in the shape of the controller, a little larger than its picture. Without them
// a light controller can hardly be seen on a light card, and a dark one on a dark card.
static class PadShadow
{
    public static Bitmap Make(Bitmap picture, float scale)
    {
        int room = (int)(14 * scale), width = picture.Width + 2 * room, height = picture.Height + 2 * room, down = (int)(5 * scale);
        var shape = new float[width * height];
        var pixels = new int[picture.Width * picture.Height];
        var all = new Rectangle(0, 0, picture.Width, picture.Height);
        System.Drawing.Imaging.BitmapData data = picture.LockBits(all, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        picture.UnlockBits(data);
        for (int y = 0; y < picture.Height; y++)
            for (int x = 0; x < picture.Width; x++) shape[(y + room) * width + x + room] = (pixels[y * picture.Width + x] >> 24 & 255) / 255f;
        float[] edge = Blur(shape, width, height, Math.Max(1, (int)Math.Round(scale))), shadow = Blur(shape, width, height, (int)(4 * scale));

        var result = new int[width * height];
        for (int y = 0; y < height; y++)
        {
            Color line, shade;
            double dark;
            using (Theme.At((y - room) / scale))
            {
                // On a light card it takes a little of the background's colour, so it does not look dirty.
                line = Theme.Dark ? Theme.Mix(Theme.Card, Color.White, 0.5) : Theme.Mix(Theme.WindowAt((y - room) / (double)picture.Height), Color.FromArgb(30, 24, 40), 0.55);
                shade = Theme.Dark ? Color.Black : line;
                dark = Theme.Dark ? 0.6 : 0.5;
            }
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                double s = y < down ? 0 : shadow[i - down * width] * dark, e = Math.Min(1, edge[i] * 3.5) * 0.8, a = e + s * (1 - e);
                if (a > 0.004) result[i] = Color.FromArgb((int)(a * 255), Theme.Mix(shade, line, e / a)).ToArgb();
            }
        }
        var b = new Bitmap(width, height);
        data = b.LockBits(new Rectangle(0, 0, width, height), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        System.Runtime.InteropServices.Marshal.Copy(result, 0, data.Scan0, result.Length);
        b.UnlockBits(data);
        return b;
    }

    // The average of the pixels around each one, sideways and then down, three times: that looks like a real soft shadow.
    static float[] Blur(float[] from, int width, int height, int size)
    {
        float[] now = from;
        for (int pass = 0; pass < 6; pass++)
        {
            bool across = pass % 2 == 0;
            int lines = across ? height : width, length = across ? width : height, step = across ? 1 : width, next = across ? width : 1;
            var to = new float[now.Length];
            for (int l = 0; l < lines; l++)
            {
                float sum = 0;
                for (int i = -size; i < length; i++)
                {
                    if (i + size < length) sum += now[l * next + (i + size) * step];
                    if (i - size - 1 >= 0) sum -= now[l * next + (i - size - 1) * step];
                    if (i >= 0) to[l * next + i * step] = sum / (2 * size + 1);
                }
            }
            now = to;
        }
        return now;
    }
}

// Gives the picture of the controller the colours of the theme: grips, middle, touchpad and lights.
// Each pixel keeps its light and shade, so soft edges stay soft. All positions are for a picture of 925 x 630.
static class PadPaint
{
    public static void Apply(Bitmap picture)
    {
        int width = picture.Width, height = picture.Height;
        var all = new Rectangle(0, 0, width, height);
        System.Drawing.Imaging.BitmapData data = picture.LockBits(all, System.Drawing.Imaging.ImageLockMode.ReadWrite, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        var pixels = new int[width * height];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        var accents = new Color[width];   // it fades from left to right, the rest from top to bottom
        for (int x = 0; x < width; x++) accents[x] = Theme.Fade(Theme.AccentPart) == null ? Theme.UsedAccent : Theme.PartAt(Theme.AccentPart, (x - 180) / 560.0);
        var hues = Array.ConvertAll(accents, a => a.GetHue());
        var strengths = Array.ConvertAll(accents, a => Strength(a));
        // Lights that are too much like the middle become paler, so the sticks and the button between them can still be seen.
        for (int x = 0; x < width; x++)
            for (int i = 0; i < 12 && Theme.Contrast(FromHue(hues[x], strengths[x], 1), Theme.WindowAt(0.35)) < 3; i++) strengths[x] *= 0.85f;
        for (int y = 0; y < height; y++)
        {
            Color middle = Theme.WindowAt((y - 200) / 230.0), grip = Theme.PartAt(0, y / 600.0);
            double bright = Lightness(grip);
            bool lightGrips = bright > 0.5;
            Color grips = Visible(grip), pad = Visible(Theme.PartAt(2, (y - 15) / 200.0));
            // Lines and buttons on the grips: dark on light ones and lighter on dark ones.
            Color detail = Theme.Mix(Theme.Mix(grips, Color.White, 0.2), Color.FromArgb(22, 28, 44), bright);
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                Color c = Color.FromArgb(pixels[i]);
                if (c.A == 0) continue;
                float value = Math.Max(c.R, Math.Max(c.G, c.B)) / 255f, color = Strength(c), light = (0.3f * c.R + 0.59f * c.G + 0.11f * c.B) / 255f;
                Color plain = Plain(x, y, light, grips, middle, pad, detail, lightGrips);
                double lit = Step(0.25, 0.45, value) * Step(0.35, 0.6, color);
                double own = OwnColor(x, y);
                if (own > 0) plain = Theme.Mix(Plain(x, y, 0.37f - 0.17f * y / 630, grips, middle, pad, detail, lightGrips), c, own);
                else if (lit > 0) plain = Theme.Mix(plain, FromHue(hues[x], Math.Min(1, strengths[x] * color / 0.85f), value), lit);
                pixels[i] = Color.FromArgb(c.A, plain).ToArgb();
            }
        }
        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        picture.UnlockBits(data);
    }

#if PUBLIC || STORE
    // The app's own drawing (Store\Art.cs): a dark body, a darker touchpad, and buttons that are darker still.
    static Color Plain(int x, int y, float light, Color grips, Color middle, Color pad, Color detail, bool lightGrips)
    {
        if (x > 292 && x < 633 && y > 20 && y < 212) return pad;
        double body = 0.37 - 0.17 * y / 630, part = light / body;
        bool inside = Inside(x, y);
        Color shell = Shade(Theme.Mix(grips, middle, Middle(x, y)), 1.06 - 0.16 * y / 630);
        if (part > 1.25) return Theme.Mix(shell, lightGrips ? Color.FromArgb(120, 126, 142) : Color.White, Step(1.25, 2, part) * 0.45);   // the outline
        return Theme.Mix(inside ? Shade(middle, 0.5) : detail, shell, Step(0.5, 0.85, part));
    }

    // 0 on the grips, 1 in the middle, with a soft edge.
    static double Middle(int x, int y) { return y < 213 ? 0 : Step(-1.5, 1.5, Math.Min(x, 925 - x) - Edge(y) - 12); }

    // The four round buttons have their own colours.
    static double OwnColor(int x, int y)
    {
        double most = 0;
        foreach (Point p in new[] { new Point(756, 117), new Point(689, 185), new Point(823, 185), new Point(756, 252) })
            most = Math.Max(most, 1 - Step(28.5, 31, Math.Sqrt((x - p.X) * (x - p.X) + (y - p.Y) * (y - p.Y))));
        return most;
    }
#else
    static Color Plain(int x, int y, float light, Color grips, Color middle, Color pad, Color detail, bool lightGrips)
    {
        bool inside = Inside(x, y);
        double side = Math.Min(x, 925 - x);
        bool touchpad = y < 216 && side > 274 + (y - 30) * 0.14;
        Color bright = Shade(touchpad ? pad : grips, 0.35 + 0.7 * light);
        Color dark = inside ? Shade(middle, Math.Min(2, 0.45 + light * 4.5)) : Shade(detail, 0.8 + light * 1.4);
        return Theme.Mix(dark, bright, Step(0.24, 0.8, light));
    }

    static double OwnColor(int x, int y) { return 0; }
#endif

    // How far from the side the middle begins, a little outside its real edge.
    static double Edge(int y)
    {
        int[] down = { 0, 130, 150, 217, 270, 330, 400, 480, 630 }, from = { 262, 264, 272, 272, 215, 180, 145, 110, 60 };
        int i = 1;
        while (i < down.Length - 1 && y > down[i]) i++;
        return from[i - 1] + (from[i] - from[i - 1]) * (y - down[i - 1]) / (double)(down[i] - down[i - 1]);
    }

    static bool Inside(int x, int y) { return Math.Min(x, 925 - x) > Edge(y); }

    // 0 = dark, 1 = light, and smooth between them so a fade has no edge in it.
    static double Lightness(Color c) { return Step(4, 9, Theme.Contrast(c, Color.Black)); }

    // The cards behind the controller have the colour of the grips too, so it is made a little lighter than them.
    static Color Visible(Color c) { return Theme.Mix(c, Color.White, 0.13 + 0.47 * Lightness(c)); }

    static double Step(double from, double to, double x)
    {
        double t = Math.Max(0, Math.Min(1, (x - from) / (to - from)));
        return t * t * (3 - 2 * t);
    }

    static Color Shade(Color c, double by) { return Color.FromArgb((int)Math.Min(255, c.R * by), (int)Math.Min(255, c.G * by), (int)Math.Min(255, c.B * by)); }

    static float Strength(Color c)
    {
        int most = Math.Max(c.R, Math.Max(c.G, c.B)), least = Math.Min(c.R, Math.Min(c.G, c.B));
        return most == 0 ? 0 : (most - least) / (float)most;
    }

    public static Color FromHue(float hue, float strength, float value)
    {
        Func<int, int> part = n => { double k = (n + hue / 60) % 6; return (int)(255 * value * (1 - strength * Math.Max(0, Math.Min(1, Math.Min(k, 4 - k))))); };
        return Color.FromArgb(part(5), part(3), part(1));
    }
}
