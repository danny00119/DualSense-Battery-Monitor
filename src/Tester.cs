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

class TesterForm : Form
{
    const float K = 0.66f;             // picture scale: image pixels to window units
    const int PicX = 20, PicY = 74;
    static readonly Color Blue = Color.FromArgb(70, 190, 255), Green = Color.FromArgb(80, 200, 120), Orange = Color.FromArgb(240, 175, 60),
        Red = Color.FromArgb(235, 80, 80), Grey = Color.FromArgb(165, 170, 182);

    readonly PadLink link = new PadLink();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 33 };
    readonly float scale;
    readonly Bitmap picture;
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
        BackColor = Color.FromArgb(24, 26, 32);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        DoubleBuffered = true;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(S(900), S(640));
        Font = new Font("Arial", 14 * scale, GraphicsUnit.Pixel);
        small = new Font("Arial", 13, GraphicsUnit.Pixel);
        normal = new Font("Arial", 15, GraphicsUnit.Pixel);

        // Scaled once here, because doing it on every frame would be slow.
        using (var original = new Bitmap(typeof(TesterForm).Assembly.GetManifestResourceStream("controller.png")))
        {
            picture = new Bitmap((int)(original.Width * K * scale), (int)(original.Height * K * scale));
            using (Graphics g = Graphics.FromImage(picture))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(original, 0, 0, picture.Width, picture.Height);
            }
        }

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

    void AddButton(string text, EventHandler click)
    {
        var b = new SmoothButton { Text = text, FlatStyle = FlatStyle.Flat, ForeColor = Color.White, BackColor = Color.FromArgb(36, 39, 48) };
        b.FlatAppearance.BorderColor = Color.FromArgb(85, 90, 102);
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
        picture.Dispose(); small.Dispose(); normal.Dispose();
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
        Graphics g = e.Graphics;
        g.DrawImageUnscaled(picture, S(PicX), S(PicY));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.ScaleTransform(scale, scale);

        PadState s = link.State;
        PadDevice d = link.Device;
        int seen = link.WithSeen(x => x.Buttons);
        using (var grey = new SolidBrush(Grey))
            g.DrawString(d == null ? "No controller found. Connect it by USB or Bluetooth." : d.Name + "  \u00B7  " + d.Connection, normal, d == null ? grey : Brushes.White, 20, 14);
        g.DrawString("Outputs", normal, Brushes.White, 658, 34);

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
        using (var back = new SolidBrush(Color.FromArgb(50, 54, 64))) g.FillRectangle(back, x, 52, 120, 12);
        using (var fill = new SolidBrush(Blue)) g.FillRectangle(fill, x, 52, 120 * value / 255f, 12);
        if (tested) using (var pen = new Pen(Green, 2)) g.DrawRectangle(pen, x, 52, 120, 12);
        g.DrawString(name, small, Brushes.White, x - 26, 48);
        g.DrawString(value * 100 / 255 + "%", small, Brushes.White, x + 124, 48);
    }

    void DrawStick(Graphics g, float imageX, float dx, float dy)
    {
        float cx = X(imageX) + dx * 24, cy = Y(516) + dy * 24, r = 25;
        using (var fill = new SolidBrush(Color.FromArgb(200, 20, 30, 50))) g.FillEllipse(fill, cx - r, cy - r, 2 * r, 2 * r);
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

        using (var color = new SolidBrush(messageColor)) g.DrawString(message, normal, color, new RectangleF(20, 496, 620, 24));
        using (var grey = new SolidBrush(Grey))
        using (var green = new SolidBrush(Green))
        {
            if (missing.Count == 0) g.DrawString("All 23 inputs work.", normal, green, 20, 520);
            else
            {
                g.DrawString("Inputs working: " + (total - missing.Count) + " of " + total, normal, Brushes.White, 20, 520);
                g.DrawString("Still to try: " + string.Join(", ", missing.ToArray()), small, grey, new RectangleF(20, 542, 620, 56));
            }
            if (s != null)
            {
                bool headphones = (s.Jack & 1) != 0, mic = (s.Jack & 2) != 0;
                g.DrawString(string.Format(System.Globalization.CultureInfo.InvariantCulture, "Left stick {0:0}, {1:0}    Right stick {2:0}, {3:0}    Tilt {4:0.0}, {5:0.0}, {6:0.0} g    Headset: {7}",
                    Axis(s.LX) * 100, Axis(s.LY) * 100, Axis(s.RX) * 100, Axis(s.RY) * 100,
                    s.Accel[0] / 8192f, s.Accel[1] / 8192f, s.Accel[2] / 8192f,
                    headphones ? (mic ? "with microphone" : "headphones") : "none"), small, grey, 20, 606);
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
