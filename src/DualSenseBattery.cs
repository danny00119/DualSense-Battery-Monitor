// Shows the battery level of connected DualSense / DualSense Edge controllers (USB or Bluetooth).
// Build with build.bat (uses the C# compiler that ships with Windows).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

class BatteryInfo
{
    public string Id;             // Key when it is known, otherwise the device path
    public string Name;
    public string Connection;
    public int Percent = -1;      // the reported 10% step: 0 (under 10%), 10, 20 ... 100; -1 = could not be read
    public string PercentText { get { return Percent < 0 ? "--" : Percent == 0 ? "<10%" : Percent + "%"; } }
    public string State = "";
    public bool Charging;
    public int Level;             // 0-10, as the controller reports it
    public string Fault;          // charging problem reported by the controller
    public string Key;            // stays the same over USB and Bluetooth, so history can be kept
    public bool Edge;
}

class PadDevice
{
    public string Path, Name, Connection;
    public bool Bluetooth, Edge;
    public int InputLength, OutputLength;
}

static class DualSense
{
    const ushort SonyVid = 0x054C;
    const ushort DualSensePid = 0x0CE6;
    const ushort EdgePid = 0x0DF2;

    const string UnknownKey = "unknown";
    static readonly Dictionary<string, string> keys = new Dictionary<string, string>();   // device path -> Key

    public static List<PadDevice> Find()
    {
        var result = new List<PadDevice>();
        foreach (string path in Native.HidPaths())
        {
            ushort pid;
            int input, output;
            // Opened without read access first, so other devices are only identified, never read.
            using (SafeFileHandle h = Native.Open(path, 0, 0))
            {
                if (h.IsInvalid || !Native.Identify(h, SonyVid, out pid, out input, out output)) continue;
            }
            if (pid != DualSensePid && pid != EdgePid) continue;

            // USB input reports are 64 bytes; Bluetooth ones are longer.
            bool bluetooth = input > 64;
            result.Add(new PadDevice
            {
                Path = path, InputLength = input, OutputLength = output, Bluetooth = bluetooth, Edge = pid == EdgePid,
                Name = pid == EdgePid ? "DualSense Edge" : "DualSense",
                Connection = bluetooth ? "Bluetooth" : "USB"
            });
        }
        return result;
    }

    public static List<BatteryInfo> ReadAll()
    {
        var result = new List<BatteryInfo>();
        List<PadDevice> found = Find();
        foreach (string path in new List<string>(keys.Keys))
            if (!found.Exists(d => d.Path == path)) keys.Remove(path);
        foreach (PadDevice d in found)
        {
            var info = new BatteryInfo { Id = d.Path, Name = d.Name, Connection = d.Connection, Edge = d.Edge };
            try { ReadBattery(d.Path, d.InputLength, d.Bluetooth, info); }
            catch (Exception ex) { info.State = ex.Message; }
            result.Add(info);
        }
        return Merge(result);
    }

    // A controller on a cable while still paired over Bluetooth shows up as two devices. Show it once.
    public static List<BatteryInfo> Merge(List<BatteryInfo> all)
    {
        var result = new List<BatteryInfo>();
        foreach (BatteryInfo c in all)
        {
            bool known = c.Key != null && c.Key != UnknownKey;
            if (known) c.Id = c.Key;
            int i = known ? result.FindIndex(x => x.Key == c.Key) : -1;
            if (i < 0) { result.Add(c); continue; }
            BatteryInfo other = result[i];
            // Keep the one that could be read; if both could, the cable, as it knows best about charging.
            bool better = (c.Percent >= 0) != (other.Percent >= 0) ? c.Percent >= 0 : c.Connection == "USB";
            if (better) result[i] = c;
            if (c.Connection != other.Connection) result[i].Connection = "USB + Bluetooth";
        }
        return result;
    }

    public static SafeFileHandle OpenForReading(string path)
    {
        SafeFileHandle h = Native.Open(path, Native.GenericRead | Native.GenericWrite, Native.Overlapped);
        return h.IsInvalid ? Native.Open(path, Native.GenericRead, Native.Overlapped) : h;
    }

    // Over Bluetooth the controller starts with short reports that have no battery data.
    // Reading feature report 0x05 makes it switch to the full ones.
    public static void RequestFullReports(SafeFileHandle h) { Feature(h, 0x05, 41); }

    static byte[] Feature(SafeFileHandle h, byte id, int minimum)
    {
        var data = new byte[Math.Max(minimum, Native.FeatureLength(h))];
        data[0] = id;
        return Native.HidD_GetFeature(h, data, data.Length) ? data : null;
    }

    // The controller's own hardware address (feature report 0x09), the same on USB and Bluetooth.
    static string GetKey(SafeFileHandle h, string path)
    {
        string key;
        if (keys.TryGetValue(path, out key)) return key;
        byte[] data = Feature(h, 0x09, 20);
        if (data == null) return UnknownKey;
        key = BitConverter.ToString(data, 1, 6).Replace("-", "");
        keys[path] = key;
        return key;
    }

    static void ReadBattery(string path, int reportLength, bool bluetooth, BatteryInfo info)
    {
        keys.TryGetValue(path, out info.Key);   // known from an earlier reading, even if it cannot be opened now
        SafeFileHandle h = OpenForReading(path);
        if (h.IsInvalid) { info.State = "In use by another program"; return; }

        using (h)
        using (var stream = new FileStream(h, FileAccess.Read, reportLength, true))
        {
            info.Key = GetKey(h, path);
            var buffer = new byte[reportLength];
            bool requestedFullReports = false;
            for (int attempt = 0; attempt < 60; attempt++)
            {
                int count = ReadWithTimeout(stream, h, buffer, 1000);
                if (count <= 0) { info.State = "No response from controller"; return; }

                if (!bluetooth && buffer[0] == 0x01 && count > 53) { Decode(buffer[53], info); return; }
                if (bluetooth && buffer[0] == 0x31 && count > 54) { Decode(buffer[54], info); return; }

                if (bluetooth && !requestedFullReports) { RequestFullReports(h); requestedFullReports = true; }
            }
            info.State = "No battery data received";
        }
    }

    public static int ReadWithTimeout(FileStream stream, SafeFileHandle h, byte[] buffer, int milliseconds)
    {
        IAsyncResult pending = stream.BeginRead(buffer, 0, buffer.Length, null, null);
        bool finished = pending.AsyncWaitHandle.WaitOne(milliseconds);
        if (!finished) Native.CancelIoEx(h, IntPtr.Zero);
        try { return stream.EndRead(pending); }
        catch (OperationCanceledException) { return 0; }
        catch (IOException) { return 0; }
    }

    // Low 4 bits: level 0-10. High 4 bits: charging state.
    static void Decode(byte status, BatteryInfo info)
    {
        int level = Math.Min(status & 0x0F, 10);
        info.Level = level;
        int percent = level * 10;
        switch (status >> 4)
        {
            case 0x0: info.Percent = percent; info.State = "On battery"; break;
            case 0x1: info.Percent = percent; info.State = "Charging"; info.Charging = true; break;
            case 0x2: info.Percent = 100; info.Charging = true; info.State = "Fully charged"; break;
            case 0xA:
                info.State = "Not charging: voltage or temperature";
                info.Fault = "Battery voltage or temperature is out of range. Unplug it and let it reach room temperature.";
                break;
            case 0xB:
                info.State = "Not charging: temperature";
                info.Fault = "The battery is too hot or too cold. Charge it between 10 and 30 \u00B0C.";
                break;
            default:
                info.State = "Charging error";
                info.Fault = "The controller reports a charging error. Try another cable and USB port.";
                break;
        }
    }
}

static class Native
{
    public const uint GenericRead = 0x80000000, GenericWrite = 0x40000000, Overlapped = 0x40000000;

    [StructLayout(LayoutKind.Sequential)]
    struct InterfaceData { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    struct Attributes { public int Size; public ushort Vid, Pid, Version; }

    [StructLayout(LayoutKind.Sequential)]
    struct Caps
    {
        public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)] public ushort[] Rest;
    }

    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref Attributes a);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, out Caps caps);
    [DllImport("hid.dll")] public static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buffer, int length);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SetupDiGetClassDevsW(ref Guid g, IntPtr enumerator, IntPtr parent, int flags);
    [DllImport("setupapi.dll")]
    static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid g, int index, ref InterfaceData data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
    static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref InterfaceData data, IntPtr detail, int size, out int needed, IntPtr info);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string path, uint access, int share, IntPtr sec, int mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool WriteFile(SafeFileHandle h, byte[] data, int count, out int written, IntPtr overlapped);
    [DllImport("kernel32.dll")] public static extern bool CancelIoEx(SafeFileHandle h, IntPtr overlapped);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr window, int message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int processId);

    public static SafeFileHandle Open(string path, uint access, uint flags)
    {
        return CreateFileW(path, access, 3 /* share read+write */, IntPtr.Zero, 3 /* open existing */, flags, IntPtr.Zero);
    }

    public static List<string> HidPaths()
    {
        var paths = new List<string>();
        Guid hid;
        HidD_GetHidGuid(out hid);
        IntPtr set = SetupDiGetClassDevsW(ref hid, IntPtr.Zero, IntPtr.Zero, 0x12 /* present + interfaces */);
        if (set == new IntPtr(-1)) return paths;
        try
        {
            var data = new InterfaceData { Size = Marshal.SizeOf(typeof(InterfaceData)) };
            for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hid, i, ref data); i++)
            {
                int size;
                SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out size, IntPtr.Zero);
                if (size <= 0) continue;
                IntPtr detail = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetailW(set, ref data, detail, size, out size, IntPtr.Zero))
                        paths.Add(Marshal.PtrToStringUni(new IntPtr(detail.ToInt64() + 4)));
                }
                finally { Marshal.FreeHGlobal(detail); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return paths;
    }

    public static bool Identify(SafeFileHandle h, ushort vid, out ushort pid, out int inputLength, out int outputLength)
    {
        pid = 0; inputLength = outputLength = 0;
        var a = new Attributes { Size = Marshal.SizeOf(typeof(Attributes)) };
        if (!HidD_GetAttributes(h, ref a) || a.Vid != vid) return false;
        pid = a.Pid;
        Caps caps;
        if (!GetCaps(h, out caps)) return false;
        inputLength = caps.InputLength;
        outputLength = caps.OutputLength;
        return inputLength > 0;
    }

    public static int FeatureLength(SafeFileHandle h)
    {
        Caps caps;
        return GetCaps(h, out caps) ? caps.FeatureLength : 0;
    }

    static bool GetCaps(SafeFileHandle h, out Caps caps)
    {
        caps = new Caps();
        IntPtr data;
        if (!HidD_GetPreparsedData(h, out data)) return false;
        try { return HidP_GetCaps(data, out caps) == 0x00110000; }
        finally { HidD_FreePreparsedData(data); }
    }
}

// Decides when a low-battery alert is due: once when the chosen level is reached, and once more under 10%.
class LowBatteryAlerts
{
    const int LastWarning = 0;   // the step under 10%
    readonly Dictionary<string, int> alerted = new Dictionary<string, int>();

    public void Reset() { alerted.Clear(); }

    public List<BatteryInfo> Check(List<BatteryInfo> controllers, int threshold)
    {
        // Forget disconnected controllers, so one that is still low alerts again when it comes back.
        foreach (string id in new List<string>(alerted.Keys))
            if (!controllers.Exists(c => c.Id == id)) alerted.Remove(id);

        var due = new List<BatteryInfo>();
        foreach (BatteryInfo c in controllers)
        {
            if (c.Percent < 0) continue;
            // The 10% margin stops repeated alerts when the reading flickers between two steps.
            if (c.Charging || c.Percent > threshold + 10) { alerted.Remove(c.Id); continue; }
            int last;
            bool before = alerted.TryGetValue(c.Id, out last);
            if (c.Percent <= threshold && (!before || (last > LastWarning && c.Percent <= LastWarning)))
            {
                alerted[c.Id] = c.Percent;
                due.Add(c);
            }
        }
        return due;
    }
}

// Names that differ between the normal app and the Microsoft Store version (built by Store\build-store.bat with STORE defined)
// or the public download on GitHub (built with PUBLIC defined).
static class App
{
#if STORE || PUBLIC
    public const string Name = "DualSense Controller Info App", Id = "ControllerInfo";
#else
    public const string Name = "DualSense Battery", Id = "DualSenseBattery";
#endif

    // Your Ko-fi page, for example "https://ko-fi.com/yourname". The "Support me" link is hidden while this is empty.
    // Store rule 10.8.2: donations must be voluntary, and donors must not get anything extra in the app.
    public static string SupportUrl = "https://ko-fi.com/danny001";
}

static class Settings
{
    public static string AppPath = @"Software\" + App.Id;   // not const, so tests can use another place
    static string AppKey { get { return @"HKEY_CURRENT_USER\" + AppPath; } }
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static string RunName = App.Id;

    static int Get(string name, int fallback)
    {
        object value = Registry.GetValue(AppKey, name, fallback);
        return value is int ? (int)value : fallback;
    }

    public static bool Monitoring
    {
        get { return Get("Monitoring", 1) != 0; }
        set { Registry.SetValue(AppKey, "Monitoring", value ? 1 : 0); }
    }
    public static bool CloseToTray
    {
        get { return Get("CloseToTray", 1) != 0; }
        set { Registry.SetValue(AppKey, "CloseToTray", value ? 1 : 0); }
    }
    public static bool HelpSeen
    {
        get { return Get("HelpSeen", 0) != 0; }
        set { Registry.SetValue(AppKey, "HelpSeen", value ? 1 : 0); }
    }
    public static int Threshold
    {
        get { return Math.Max(10, Get("Threshold", 10) / 10 * 10); }   // earlier versions saved 5, 15, 25 or 35
        set { Registry.SetValue(AppKey, "Threshold", value); }
    }
    public static Color TrayColor   // while on battery with a good charge
    {
        get { return Color.FromArgb(Get("TrayColor", MainForm.DefaultTrayColor.ToArgb())); }
        set { Registry.SetValue(AppKey, "TrayColor", value.ToArgb()); }
    }
    public static Keys Hotkey
    {
        get { return (Keys)Get("Hotkey", (int)(Keys.Control | Keys.Alt | Keys.B)); }
        set { Registry.SetValue(AppKey, "Hotkey", (int)value); }
    }
    // Battery history, one entry per controller
    static string ControllerKey(string key) { return AppKey + @"\Controllers\" + key; }
    public static string LoadSteps(string key) { return Registry.GetValue(ControllerKey(key), "StepMinutes", "") as string ?? ""; }
    public static void SaveSteps(string key, string steps) { Registry.SetValue(ControllerKey(key), "StepMinutes", steps); }
    public static DateTime LoadHealthAlert(string key)
    {
        object value = Registry.GetValue(ControllerKey(key), "LastHealthAlert", 0L);
        return value is long ? new DateTime((long)value, DateTimeKind.Utc) : DateTime.MinValue;
    }
    public static void SaveHealthAlert(string key, DateTime time) { Registry.SetValue(ControllerKey(key), "LastHealthAlert", time.Ticks, RegistryValueKind.QWord); }

    public static bool StartWithWindows
#if STORE
    {
        get { return StoreStartup.IsOn; }   // Store apps have to use Windows' own startup list
        set { StoreStartup.Set(value); }
    }
#else
    {
        get { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(RunName) != null; }
        set
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (value) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\" --tray");
                else k.DeleteValue(RunName, false);
            }
        }
    }
#endif
}

#if !STORE   // Store apps are started from the Start menu, not from an exe a shortcut could point to
static class DesktopShortcut
{
    public static string File = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), App.Name + ".lnk");

    public static bool Exists { get { return System.IO.File.Exists(File); } }

    public static void Create()
    {
        var link = (IShellLinkW)new ShellLink();
        link.SetPath(Application.ExecutablePath);
        link.SetWorkingDirectory(Path.GetDirectoryName(Application.ExecutablePath));
        ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(File, true);
    }

    public static void Delete() { System.IO.File.Delete(File); }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLink { }

    // The methods must stay in this order; the unused ones only hold their place.
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath(); void GetIDList(); void SetIDList(); void GetDescription(); void SetDescription(); void GetWorkingDirectory();
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments(); void SetArguments(); void GetHotkey(); void SetHotkey(); void GetShowCmd(); void SetShowCmd();
        void GetIconLocation(); void SetIconLocation(); void SetRelativePath(); void Resolve();
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
#endif

class ToggleSwitch : CheckBox
{
    public ToggleSwitch() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Parent.BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int h = Height - 5, w = Width - 5;
        using (var path = new GraphicsPath())
        using (var fill = new SolidBrush(Checked ? Color.FromArgb(70, 150, 255) : Color.FromArgb(85, 90, 102)))
        {
            path.AddArc(2, 2, h, h, 90, 180);
            path.AddArc(2 + w - h, 2, h, h, 270, 180);
            path.CloseFigure();
            g.FillPath(fill, path);
            if (Focused && ShowFocusCues) g.DrawPath(Pens.White, path);
        }
        g.FillEllipse(Brushes.White, Checked ? w - h + 5 : 5, 5, h - 6, h - 6);
    }
}

// Alert shown in the corner of the screen. Never takes keyboard focus away from a game.
class Popup : Form
{
    static Popup current;
    static readonly Queue<Action> waiting = new Queue<Action>();   // alerts are shown one after another

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            p.ExStyle |= 0x08000000 | 0x80 | 0x8;   // no-activate, tool window, topmost
            return p;
        }
    }

    public static void Show(string title, string text, Color accent, int seconds, float scale)
    {
        Popup old = current;
        current = new Popup(title, text, accent, seconds, scale);
        current.Show();
        if (old != null) old.Close();
    }

    public static void Alert(string title, string text, Color accent, float scale)
    {
        Action show = delegate { System.Media.SystemSounds.Exclamation.Play(); Show(title, text, accent, 10, scale); };
        if (current == null) show();
        else waiting.Enqueue(show);
    }

    Popup(string title, string text, Color accent, int seconds, float scale)
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(36, 39, 48);
        DoubleBuffered = true;
        Size = new Size((int)(360 * scale), (int)(96 * scale));
        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(area.Right - Width - 16, area.Bottom - Height - 16);

        var titleFont = new Font("Arial", 17, FontStyle.Bold, GraphicsUnit.Pixel);
        var textFont = new Font("Arial", 14, GraphicsUnit.Pixel);
        Paint += (s, e) =>
        {
            e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            e.Graphics.ScaleTransform(scale, scale);
            using (var bar = new SolidBrush(accent)) e.Graphics.FillRectangle(bar, 0, 0, 6, 96);
            e.Graphics.DrawString(title, titleFont, Brushes.White, 18, 14);
            e.Graphics.DrawString(text, textFont, Brushes.Gainsboro, new RectangleF(18, 42, 334, 48));
        };
        var timer = new System.Windows.Forms.Timer { Interval = seconds * 1000 };
        timer.Tick += delegate { Close(); };
        timer.Start();
        Click += delegate { Close(); };
        FormClosed += delegate
        {
            timer.Dispose(); titleFont.Dispose(); textFont.Dispose();
            if (current != this) return;   // replaced by a newer one
            current = null;
            if (waiting.Count > 0) waiting.Dequeue()();
        };
    }
}

class MainForm : Form
{
    public static readonly int ShowMessage = Native.RegisterWindowMessageW(App.Id + ".Show");

    // NOTE: The on/off keyboard shortcut (Ctrl+Alt+B by default) was removed from the app on purpose, but its code is kept.
    // To bring it back, change this to true and rebuild with build.bat. That registers the shortcut again and shows its
    // row in the window. Also add the shortcut back to the help text (see the note in Help.cs).
    // The code it controls: the "On/off shortcut" row below, WM_HOTKEY in WndProc, the "Shortcut" section and Settings.Hotkey.
    static readonly bool ShortcutEnabled = false;

    const int EmptyHeight = 130, RowHeight = 236, HotkeyId = 1;
#if STORE
    const int Rows = 5;
#else
    const int Rows = 6;   // one more for "Desktop shortcut"
    readonly ToggleSwitch desktopSwitch;
#endif
    static readonly int SettingsHeight = 64 + 43 * (ShortcutEnabled ? Rows + 1 : Rows);
    static readonly Color Blue = Color.FromArgb(70, 150, 255), Red = Color.FromArgb(235, 80, 80), Grey = Color.FromArgb(165, 170, 182);

    List<BatteryInfo> controllers;   // null until the first reading finishes
    readonly Dictionary<string, BatteryTracker> trackers = new Dictionary<string, BatteryTracker>();
    TesterForm tester;
    HelpForm help;
    Bubble bubble;
    readonly HelpButton helpButton;
    readonly LowBatteryAlerts alerts = new LowBatteryAlerts();
    readonly AutoResetEvent wake = new AutoResetEvent(false);
    readonly float scale;
    readonly Panel panel;
    readonly ToggleSwitch monitorSwitch, startupSwitch, closeSwitch;
    readonly SmoothList thresholdBox, colorBox;

    public static readonly Color DefaultTrayColor = Color.FromArgb(21, 115, 60);
    static readonly string[] TrayColorNames = { "Dark green", "Teal", "Purple", "Pink", "Grey", "Black", "Custom..." };
    static readonly Color[] TrayColors = { DefaultTrayColor, Color.FromArgb(15, 110, 115), Color.FromArgb(110, 60, 180), Color.FromArgb(185, 40, 115), Color.FromArgb(85, 90, 102), Color.FromArgb(20, 20, 24) };
    Color trayColor;
    readonly Button hotkeyButton;
    readonly NotifyIcon tray;
    readonly ToolStripMenuItem trayMonitor;
    Icon currentIcon;
    Keys hotkey;
    bool hotkeyActive, capturing, startHidden;
    volatile bool monitoring, windowVisible;

    public MainForm(bool startHidden)
    {
        this.startHidden = startHidden;
        monitoring = Settings.Monitoring;
        hotkey = Settings.Hotkey;
        using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
        Text = App.Name;
        Icon = new Icon(typeof(MainForm).Assembly.GetManifestResourceStream("app.ico"));
        BackColor = Color.FromArgb(24, 26, 32);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        DoubleBuffered = true;
        KeyPreview = true;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Arial", 14 * scale, GraphicsUnit.Pixel);

        panel = new Panel { BackColor = Color.FromArgb(32, 35, 43), Size = new Size(S(360), S(SettingsHeight)) };
        Controls.Add(panel);

        monitorSwitch = new ToggleSwitch { Checked = monitoring, AccessibleName = "Battery monitoring" };
        monitorSwitch.CheckedChanged += delegate { SetMonitoring(monitorSwitch.Checked); };
        AddRow(0, "Battery monitoring", monitorSwitch, 50, 28);

        startupSwitch = new ToggleSwitch { Checked = Settings.StartWithWindows, AccessibleName = "Start with Windows" };
#if STORE
        startupSwitch.CheckedChanged += delegate
        {
            if (startupSwitch.Checked == Settings.StartWithWindows) return;
            Settings.StartWithWindows = startupSwitch.Checked;
            if (startupSwitch.Checked == Settings.StartWithWindows) return;
            // Windows doesn't let an app turn itself back on after the user has turned it off in Windows.
            MessageBox.Show("Windows did not allow this change.\nOpen Windows Settings > Apps > Startup and switch " + App.Name + " there.",
                App.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            startupSwitch.Checked = Settings.StartWithWindows;
        };
#else
        if (startupSwitch.Checked) Settings.StartWithWindows = true;   // refresh the path in case the exe was moved
        startupSwitch.CheckedChanged += delegate { Settings.StartWithWindows = startupSwitch.Checked; };
#endif
        AddRow(1, "Start with Windows", startupSwitch, 50, 28);

        closeSwitch = new ToggleSwitch { Checked = Settings.CloseToTray, AccessibleName = "Minimize to system tray" };
        closeSwitch.CheckedChanged += delegate { Settings.CloseToTray = closeSwitch.Checked; };
        AddRow(2, "Minimize to system tray", closeSwitch, 50, 28);

        // The controller only reports these steps, so other values would behave the same as one of them.
        thresholdBox = new SmoothList(S(20)) { AccessibleName = "Low battery alert level" };
        foreach (int t in new[] { 10, 20, 30, 40 }) thresholdBox.Items.Add(t + "%");
        thresholdBox.SelectedItem = Settings.Threshold + "%";
        if (thresholdBox.SelectedIndex < 0) thresholdBox.SelectedItem = "10%";
        thresholdBox.SelectedIndexChanged += delegate { Settings.Threshold = Threshold; alerts.Reset(); wake.Set(); };
        AddRow(3, "Low battery alert at", thresholdBox, 70, 28);

        trayColor = Settings.TrayColor;
        colorBox = new SmoothList(S(20)) { AccessibleName = "Tray icon colour" };
        colorBox.ItemColor = i => i < TrayColors.Length ? TrayColors[i] : trayColor;
        colorBox.Items.AddRange(TrayColorNames);
        SelectTrayColor();
        colorBox.SelectionChangeCommitted += delegate { ChangeTrayColor(); };
        AddRow(4, "Tray icon colour", colorBox, 130, 28);

#if !STORE
        desktopSwitch = new ToggleSwitch { Checked = DesktopShortcut.Exists, AccessibleName = "Desktop shortcut" };
        if (desktopSwitch.Checked) SetDesktopShortcut(true);   // refresh the path in case the exe was moved
        desktopSwitch.CheckedChanged += delegate { SetDesktopShortcut(desktopSwitch.Checked); };
        AddRow(5, "Desktop shortcut", desktopSwitch, 50, 28);
#endif

        hotkeyButton = new SmoothButton { FlatStyle = FlatStyle.Flat, ForeColor = Color.White };
        hotkeyButton.FlatAppearance.BorderColor = Color.FromArgb(85, 90, 102);
        hotkeyButton.Click += delegate { StartCapture(); };
        if (ShortcutEnabled) AddRow(Rows, "On/off shortcut", hotkeyButton, 180, 32);

        var testButton = new SmoothButton { Text = "Test controller", FlatStyle = FlatStyle.Flat, ForeColor = Color.White, BackColor = Color.FromArgb(45, 95, 165) };
        testButton.FlatAppearance.BorderSize = 0;
        testButton.Bounds = new Rectangle(S(16), S(SettingsHeight - 50), S(328), S(36));
        testButton.Click += delegate { ShowTester(); };
        panel.Controls.Add(testButton);

        if (App.SupportUrl != "")
        {
            var support = new SmoothLink
            {
                Text = "Support me on Ko-fi", TextAlign = ContentAlignment.MiddleCenter, LinkBehavior = LinkBehavior.HoverUnderline,
                LinkColor = Color.FromArgb(255, 145, 140), ActiveLinkColor = Color.White,
                Bounds = new Rectangle(S(80), S(SettingsHeight - 8), S(200), S(24))
            };
            support.LinkClicked += delegate { OpenSupportPage(); };
            panel.Height += S(26);
            panel.Controls.Add(support);
        }

        helpButton = new HelpButton { Bounds = new Rectangle(S(326), S(8), S(24), S(24)) };
        helpButton.Click += delegate { ShowHelp(); };
        Controls.Add(helpButton);

        trayMonitor = new ToolStripMenuItem("Battery monitoring", null, delegate { monitorSwitch.Checked = !monitorSwitch.Checked; });
        var menu = new ContextMenuStrip { Renderer = new SmoothMenuRenderer(), Font = new Font("Arial", 9) };
        menu.Items.Add("Open", null, delegate { ShowWindow(); });
        menu.Items.Add(trayMonitor);
        menu.Items.Add("Test controller", null, delegate { ShowTester(); });
        menu.Items.Add("Help", null, delegate { ShowWindow(); ShowHelp(); });
        menu.Items.Add("Reset battery history", null, delegate { ResetHistory(); });
        menu.Items.Add("Show a test alert", null, delegate { ShowLowAlert("DualSense", Threshold + "%", "This is a test."); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, delegate { Application.Exit(); });
        tray = new NotifyIcon { ContextMenuStrip = menu };
        tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };

        RefreshDisplay();
        tray.Visible = true;
        IntPtr handle = Handle;   // create it now: the shortcut and Poll need it even while hidden
        if (ShortcutEnabled)
        {
            hotkeyActive = RegisterHotkey(hotkey);
            UpdateHotkeyText();
        }
        new Thread(Poll) { IsBackground = true }.Start();
    }

    int S(int value) { return (int)(value * scale); }
    int Threshold { get { return int.Parse(((string)thresholdBox.SelectedItem).TrimEnd('%')); } }

    void AddRow(int row, string text, Control control, int width, int height)
    {
        int centre = 28 + row * 43;
        panel.Controls.Add(new SmoothLabel
        {
            Text = text, ForeColor = Color.Gainsboro, TextAlign = ContentAlignment.MiddleLeft,
            Bounds = new Rectangle(S(16), S(centre - 14), S(322 - width), S(28))
        });
        control.Size = new Size(S(width), S(height));
        control.Location = new Point(S(344) - control.Width, S(centre) - control.Height / 2);
        panel.Controls.Add(control);
    }

#if !STORE
    void SetDesktopShortcut(bool on)
    {
        if (!on && !DesktopShortcut.Exists) return;
        try { if (on) DesktopShortcut.Create(); else DesktopShortcut.Delete(); }
        catch (Exception ex)
        {
            if (!Visible) return;   // only refreshing at startup
            MessageBox.Show("Could not change the desktop shortcut.\n" + ex.Message, App.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            desktopSwitch.Checked = DesktopShortcut.Exists;
        }
    }
#endif

    // ---- Window and tray ----

    protected override void SetVisibleCore(bool value)
    {
        if (startHidden) { startHidden = false; value = false; }   // started with --tray
        base.SetVisibleCore(value);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        windowVisible = Visible;
        if (!Visible) return;
        wake.Set();
#if !STORE
        desktopSwitch.Checked = DesktopShortcut.Exists;   // it may have been deleted from the desktop
#endif
        if (!Settings.HelpSeen && bubble == null) ShowBubble();
    }

    void ShowWindow()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    // Shown each time the window opens until it is clicked or the help has been opened once.
    void ShowBubble()
    {
        bubble = new Bubble(helpButton, "Click the ? to learn how the app works, such as why the percentage is approximate.", scale);
        bubble.Click += delegate { CloseBubble(); };
        Controls.Add(bubble);
        bubble.BringToFront();
    }

    void CloseBubble()
    {
        Settings.HelpSeen = true;
        if (bubble == null) return;
        bubble.Dispose();
        bubble = null;
    }

    void ShowHelp()
    {
        CloseBubble();
        if (help == null || help.IsDisposed)
        {
            help = new HelpForm(scale, Icon);
            help.Show(this);
        }
        help.Activate();
    }

    void ShowTester()
    {
        if (tester == null || tester.IsDisposed) tester = new TesterForm(scale, Icon);
        tester.Show();
        tester.WindowState = FormWindowState.Normal;
        tester.Activate();
    }

    void OpenSupportPage()
    {
        try { System.Diagnostics.Process.Start(App.SupportUrl); }
        catch (Exception) { MessageBox.Show("Could not open your browser. The address is:\n" + App.SupportUrl, App.Name); }
    }

    void ResetHistory()
    {
        if (MessageBox.Show("Forget the measured drain rate and battery health?\nDo this after fitting a new battery.", App.Name,
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        foreach (BatteryTracker t in trackers.Values) t.ClearHistory();
        Invalidate();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // The X button hides the window or exits, as the switch says. "Exit" in the tray menu always exits.
        if (e.CloseReason == CloseReason.UserClosing && closeSwitch.Checked) { e.Cancel = true; CancelCapture(); Hide(); }
        else { if (tester != null) tester.Close(); tray.Visible = false; Native.UnregisterHotKey(Handle, HotkeyId); }
        base.OnFormClosing(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312 /* WM_HOTKEY */ && m.WParam.ToInt32() == HotkeyId)
        {
            monitorSwitch.Checked = !monitorSwitch.Checked;
            Popup.Show(App.Name, "Monitoring is " + (monitoring ? "on" : "off"), monitoring ? Blue : Color.Gray, 3, scale);
        }
        else if (m.Msg == ShowMessage) ShowWindow();
        base.WndProc(ref m);
    }

    // ---- Battery ----

    void SetMonitoring(bool on)
    {
        monitoring = on;
        Settings.Monitoring = on;
        controllers = null;
        alerts.Reset();
        RefreshDisplay();
        wake.Set();
    }

    void Poll()
    {
        while (true)
        {
            if (monitoring)
            {
                List<BatteryInfo> found = DualSense.ReadAll();
                try { BeginInvoke((Action)delegate { OnReading(found); }); }
                catch (InvalidOperationException) { return; }   // app is closing
            }
            wake.WaitOne(!monitoring ? Timeout.Infinite : windowVisible ? 3000 : 20000);
        }
    }

    void OnReading(List<BatteryInfo> found)
    {
        if (!monitoring) return;   // switched off while the reading was in progress
        controllers = found;
        var health = new List<Alert>();
        foreach (BatteryInfo c in found)
        {
            BatteryTracker tracker = Tracker(c);
            if (tracker != null) tracker.Update(c, DateTime.UtcNow, health);
        }
        RefreshDisplay();
        foreach (BatteryInfo c in alerts.Check(found, Threshold))
        {
            BatteryTracker tracker = Tracker(c);
            ShowLowAlert(c.Name, c.PercentText, tracker == null || tracker.Rate <= 0 ? "" : "Play time left: " + tracker.PlayTime(DateTime.UtcNow) + ".");
        }
        foreach (Alert a in health) Popup.Alert(a.Title, a.Text, Color.FromArgb(240, 175, 60), scale);
    }

    BatteryTracker Tracker(BatteryInfo c)
    {
        if (c.Key == null) return null;
        BatteryTracker tracker;
        if (!trackers.TryGetValue(c.Key, out tracker)) trackers[c.Key] = tracker = new BatteryTracker(c.Key, c.Edge);
        return tracker;
    }

    void ShowLowAlert(string name, string percent, string timeLeft)
    {
        Popup.Alert("Controller battery low: " + percent, name + " needs charging. " + timeLeft, Red, scale);
    }

    static Color LevelColor(BatteryInfo c)
    {
        return c.Percent < 0 ? Color.Gray
            : c.Charging ? Blue
            : c.Percent <= 20 ? Red
            : c.Percent <= 40 ? Color.FromArgb(240, 175, 60)
            : Color.FromArgb(80, 200, 120);
    }

    // Darker than LevelColor, so the white number on the tray icon is easy to read.
    Color TrayIconColor(BatteryInfo c)
    {
        return c == null || c.Percent < 0 ? Color.FromArgb(85, 90, 102)
            : c.Charging ? Color.FromArgb(25, 95, 195)
            : c.Percent <= 20 ? Color.FromArgb(190, 35, 35)
            : c.Percent <= 40 ? Color.FromArgb(165, 85, 0)
            : trayColor;
    }

    void SelectTrayColor()
    {
        int i = Array.FindIndex(TrayColors, x => x.ToArgb() == trayColor.ToArgb());
        colorBox.SelectedIndex = i >= 0 ? i : TrayColors.Length;   // the last item is "Custom..."
    }

    void ChangeTrayColor()
    {
        if (colorBox.SelectedIndex < TrayColors.Length) trayColor = TrayColors[colorBox.SelectedIndex];
        else
            using (var dialog = new ColorDialog { Color = trayColor, FullOpen = true })
                if (dialog.ShowDialog(this) == DialogResult.OK) trayColor = Color.FromArgb(255, dialog.Color);
        Settings.TrayColor = trayColor;
        SelectTrayColor();
        colorBox.Invalidate();
        RefreshDisplay();
    }

    void RefreshDisplay()
    {
        int top = controllers == null || controllers.Count == 0 ? S(EmptyHeight) : S(RowHeight) * controllers.Count;
        ClientSize = new Size(S(360), top + panel.Height);
        panel.Top = top;
        Invalidate();

        trayMonitor.Checked = monitoring;
        BatteryInfo first = controllers != null && controllers.Count > 0 ? controllers[0] : null;
        string tip = !monitoring ? "DualSense: monitoring off"
            : first == null ? "DualSense: not connected"
            : first.Name + ": " + (first.Percent < 0 ? "unknown" : first.PercentText) + ", " + first.State;
        tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;

        Icon old = currentIcon;
        currentIcon = DrawIcon(first == null || first.Percent < 0 ? "-" : first.PercentText.TrimEnd('%'), TrayIconColor(first));
        tray.Icon = currentIcon;
        if (old != null) { Native.DestroyIcon(old.Handle); old.Dispose(); }
    }

    static Icon DrawIcon(string text, Color color)
    {
        using (var bitmap = new Bitmap(32, 32))
        using (Graphics g = Graphics.FromImage(bitmap))
        using (var back = new SolidBrush(color))
        using (var font = new Font("Arial", text.Length > 2 ? 17 : 23, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var centre = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.FillRectangle(back, 0, 0, 32, 32);
            // Black text if the user picks a light colour
            bool light = color.R * 0.299 + color.G * 0.587 + color.B * 0.114 > 150;
            g.DrawString(text, font, light ? Brushes.Black : Brushes.White, new RectangleF(-8, 0, 48, 33), centre);
            return Icon.FromHandle(bitmap.GetHicon());
        }
    }

    // ---- Shortcut ----

    bool RegisterHotkey(Keys keys)
    {
        uint modifiers = 0x4000;   // no repeat while held
        if ((keys & Keys.Alt) != 0) modifiers |= 1;
        if ((keys & Keys.Control) != 0) modifiers |= 2;
        if ((keys & Keys.Shift) != 0) modifiers |= 4;
        return Native.RegisterHotKey(Handle, HotkeyId, modifiers, (uint)(keys & Keys.KeyCode));
    }

    // Two modifiers, or an F-key: anything less would take over keys used for typing or by other programs.
    public static bool IsUsableHotkey(Keys keys)
    {
        Keys key = keys & Keys.KeyCode;
        if (keys == (Keys.Alt | Keys.F4)) return false;
        if (key >= Keys.F1 && key <= Keys.F24) return true;
        int count = ((keys & Keys.Control) != 0 ? 1 : 0) + ((keys & Keys.Alt) != 0 ? 1 : 0) + ((keys & Keys.Shift) != 0 ? 1 : 0);
        return count >= 2;
    }

    public static string HotkeyName(Keys keys)
    {
        Keys key = keys & Keys.KeyCode;
        string name = key >= Keys.D0 && key <= Keys.D9 ? ((int)(key - Keys.D0)).ToString() : key.ToString();
        return ((keys & Keys.Control) != 0 ? "Ctrl + " : "") + ((keys & Keys.Alt) != 0 ? "Alt + " : "")
            + ((keys & Keys.Shift) != 0 ? "Shift + " : "") + name;
    }

    void UpdateHotkeyText() { hotkeyButton.Text = HotkeyName(hotkey) + (hotkeyActive ? "" : " (in use)"); }

    void StartCapture()
    {
        capturing = true;
        Native.UnregisterHotKey(Handle, HotkeyId);
        hotkeyButton.Text = "Press new keys...";
    }

    void CancelCapture()
    {
        if (!capturing) return;
        capturing = false;
        hotkeyActive = RegisterHotkey(hotkey);
        UpdateHotkeyText();
    }

    protected override void OnDeactivate(EventArgs e) { CancelCapture(); base.OnDeactivate(e); }

    protected override bool ProcessCmdKey(ref Message msg, Keys keys)
    {
        if (!capturing) return base.ProcessCmdKey(ref msg, keys);
        Keys key = keys & Keys.KeyCode;
        if (key == Keys.Escape) { CancelCapture(); return true; }
        if (key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu || key == Keys.LWin || key == Keys.RWin) return true;
        TrySetHotkey(keys);
        return true;
    }

    void TrySetHotkey(Keys keys)
    {
        if (!IsUsableHotkey(keys)) { hotkeyButton.Text = "Use Ctrl+Alt+key"; return; }
        if (!RegisterHotkey(keys)) { hotkeyButton.Text = "In use, try another"; return; }
        hotkey = keys;
        hotkeyActive = true;
        capturing = false;
        Settings.Hotkey = keys;
        UpdateHotkeyText();
    }

    // ---- Drawing ----

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.ScaleTransform(scale, scale);
        using (var title = new Font("Arial", 15, GraphicsUnit.Pixel))
        using (var big = new Font("Arial", 42, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var grey = new SolidBrush(Grey))
        {
            if (controllers == null || controllers.Count == 0)
            {
                string message = !monitoring ? "Monitoring is off"
                    : controllers == null ? "Looking for a controller..."
                    : "No DualSense found.\nConnect it by USB or Bluetooth.";
                using (var centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(message, title, grey, new RectangleF(0, 0, 360, EmptyHeight), centre);
                return;
            }

            for (int i = 0; i < controllers.Count; i++)
            {
                BatteryInfo c = controllers[i];
                int y = i * RowHeight;
                g.DrawString(c.Name + "  \u00B7  " + c.Connection, title, grey, 18, y + 14);
                g.DrawString(c.PercentText, big, Brushes.White, 12, y + 34);
                g.DrawString(c.State, title, grey, 20, y + 94);

                // Battery outline, tip and fill
                using (var pen = new Pen(Grey, 3)) g.DrawRectangle(pen, 200, y + 38, 126, 48);
                g.FillRectangle(grey, 329, y + 52, 6, 20);
                if (c.Percent >= 0)
                    using (var fill = new SolidBrush(LevelColor(c)))
                        g.FillRectangle(fill, 205, y + 43, 116 * Math.Max(c.Percent, 5) / 100f, 38);

                BatteryTracker tracker = Tracker(c);
                if (tracker == null) continue;
                Health health = tracker.GetHealth();
                Brush healthColor = health == Health.Good ? Brushes.LightGreen : health == Health.BelowNormal ? Brushes.Orange
                    : health == Health.Worn ? Brushes.Salmon : Brushes.White;
                DrawStat(g, y + 126, "Estimated play time left:", tracker.PlayTime(DateTime.UtcNow), Brushes.White, grey);
                DrawStat(g, y + 152, "Drain rate", tracker.DrainRate, Brushes.White, grey);
                DrawStat(g, y + 178, "Battery health", tracker.HealthText, healthColor, grey);
                using (var note = new Font("Arial", 12, GraphicsUnit.Pixel)) g.DrawString(tracker.HealthNote, note, grey, 20, y + 206);
            }
        }
    }

    static void DrawStat(Graphics g, int y, string label, string value, Brush valueColor, Brush labelColor)
    {
        using (var font = new Font("Arial", 14, GraphicsUnit.Pixel))
        using (var right = new StringFormat { Alignment = StringAlignment.Far })
        {
            g.DrawString(label, font, labelColor, 19, y);
            g.DrawString(value, font, valueColor, new RectangleF(120, y, 224, 20), right);
        }
    }
}

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // "DualSenseBattery.exe --print > out.txt" writes one reading as text instead of opening a window.
        if (Array.IndexOf(args, "--print") >= 0)
        {
            List<BatteryInfo> all = DualSense.ReadAll();
            if (all.Count == 0) Console.WriteLine("No DualSense found");
            foreach (BatteryInfo c in all)
                Console.WriteLine("{0} ({1}): {2} - {3}", c.Name, c.Connection, c.Percent < 0 ? "unknown" : c.PercentText, c.State);
            return;
        }

        bool tray = Array.IndexOf(args, "--tray") >= 0;   // used by "Start with Windows"
#if STORE
        tray |= StoreStartup.StartedByWindows;
#endif
        bool first;
        using (var mutex = new Mutex(true, @"Local\" + App.Id, out first))
        {
            if (!first)
            {
                // Already running: bring that window up instead of starting a second copy.
                Native.AllowSetForegroundWindow(-1);
                if (!tray) Native.PostMessageW(new IntPtr(0xFFFF), MainForm.ShowMessage, IntPtr.Zero, IntPtr.Zero);
                return;
            }
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.Run(new MainForm(tray));
        }
    }
}
