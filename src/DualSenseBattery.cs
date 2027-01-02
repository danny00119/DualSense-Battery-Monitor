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

#if !STORE && !PUBLIC   // those versions get their number from their own files
[assembly: System.Reflection.AssemblyTitle("DualSense Utility")]
[assembly: System.Reflection.AssemblyProduct("DualSense Utility")]
[assembly: System.Reflection.AssemblyVersion("5.8.0.0")]
#endif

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
    // Windows normally only lets the app in front do this. Joining that app's input for a moment allows it.
    public static void BringToFront(IntPtr window)
    {
        if (SetForegroundWindow(window) && GetForegroundWindow() == window) return;
        uint other = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero), own = GetCurrentThreadId();
        bool joined = other != 0 && other != own && AttachThreadInput(own, other, true);
        BringWindowToTop(window);
        SetForegroundWindow(window);
        if (joined) AttachThreadInput(own, other, false);
    }

    [StructLayout(LayoutKind.Sequential)] public struct Box { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr target, int flags);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr window);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr process);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint from, uint to, bool join);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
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
#if STORE
    public const string Name = "SofaPad Remote", Id = "SofaPad";   // "SofaPad" alone was taken in the Store
#elif PUBLIC
    public const string Name = "SofaPad", Id = "SofaPad";
#else
    // The Id stays the same when the name changes: the settings, the profiles and "Start with Windows" are saved under it.
    public const string Name = "DualSense Utility", Id = "DualSenseBattery";
#endif

    // Your Ko-fi page, for example "https://ko-fi.com/yourname". The "Support me" link is hidden while this is empty.
    // Store rule 10.8.2: donations must be voluntary, and donors must not get anything extra in the app.
    public static string SupportUrl = "https://ko-fi.com/danny001";

    // Where people report bugs (the link in Help).
    public const string BugsUrl = "https://github.com/danny00119/SofaPad/issues";

    public static void OpenPage(string url, IWin32Window owner)
    {
        try { System.Diagnostics.Process.Start(url); }
        catch (Exception) { MessageBox.Show(owner, "Could not open your browser. The address is:\n" + url, Name); }
    }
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
    public static bool Grid
    {
        get { return Get("Grid", 0) != 0; }
        set { Registry.SetValue(AppKey, "Grid", value ? 1 : 0); }
    }
    public static bool ColorBlind
    {
        get { return Get("ColorBlind", 0) != 0; }
        set { Registry.SetValue(AppKey, "ColorBlind", value ? 1 : 0); }
    }
    public static Color TrayColor   // while on battery with a good charge
    {
        get { return Color.FromArgb(Get("TrayColor", MainForm.DefaultTrayColor.ToArgb())); }
        set { Registry.SetValue(AppKey, "TrayColor", value.ToArgb()); }
    }
    static int GetSpeed(string name) { return Math.Max(MouseSpeed.Slowest, Math.Min(MouseSpeed.Fastest, Get(name, MouseSpeed.Normal))); }
    public static MouseSpeed LoadMouseSpeed()
    {
        return new MouseSpeed { Stick = GetSpeed("MouseStickSpeed"), Touchpad = GetSpeed("MouseTouchpadSpeed"), Scroll = GetSpeed("MouseScrollSpeed"),
            Pointer = Math.Max(BigPointer.Normal, Math.Min(BigPointer.Largest, Get("MousePointerSize", 200))) };
    }
    public static void SaveMouseSpeed(MouseSpeed s)
    {
        Registry.SetValue(AppKey, "MouseStickSpeed", s.Stick);
        Registry.SetValue(AppKey, "MouseTouchpadSpeed", s.Touchpad);
        Registry.SetValue(AppKey, "MouseScrollSpeed", s.Scroll);
        Registry.SetValue(AppKey, "MousePointerSize", s.Pointer);
    }
    public static bool PointerChanged
    {
        get { return Get("PointerChanged", 0) != 0; }
        set { Registry.SetValue(AppKey, "PointerChanged", value ? 1 : 0); }
    }
    public static Keys Hotkey
    {
        get { return (Keys)Get("Hotkey", (int)(Keys.Control | Keys.Alt | Keys.B)); }
        set { Registry.SetValue(AppKey, "Hotkey", (int)value); }
    }
    public static bool TrayIcon
    {
        get { return Get("TrayIcon", 1) != 0; }
        set { Registry.SetValue(AppKey, "TrayIcon", value ? 1 : 0); }
    }
    public static ThemeChoice Theme
    {
        get { int t = Get("Theme", 0); return global::Theme.Exists((ThemeChoice)t) ? (ThemeChoice)t : ThemeChoice.System; }
        set { Registry.SetValue(AppKey, "Theme", (int)value); }
    }
    static string ColorName(ThemeChoice theme, int part) { return "Theme" + theme + (part >= global::Theme.FadeOf ? "Fade" : "") + (part % global::Theme.FadeOf == 0 ? "Grips" : part % global::Theme.FadeOf == 1 ? "Middle" : part % global::Theme.FadeOf == 2 ? "Touchpad" : "Accent"); }
    public static void LoadOutline(string name, Outline line)
    {
        line.On = Get(name, 0) != 0;
        line.Width = Math.Max(0, Math.Min(Outline.Widths.Length - 1, Get(name + "Width", 1)));
        int color = Get(name + "Color", 0);   // 0 = automatic
        line.Color = color == 0 ? (Color?)null : Color.FromArgb(255, Color.FromArgb(color));
    }

    public static void SaveOutline(string name, Outline line)
    {
        Registry.SetValue(AppKey, name, line.On ? 1 : 0);
        Registry.SetValue(AppKey, name + "Width", line.Width);
        Registry.SetValue(AppKey, name + "Color", line.Color == null ? 0 : line.Color.Value.ToArgb());
    }

    // Up to version 4.9.1 there was a theme called "My theme" with the same number as Custom now. Its colours are now those of Vice 1.
    static void RemoveMyTheme()
    {
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AppPath, true))
        {
            if (key == null) return;
            bool found = false;
            foreach (string name in key.GetValueNames()) if (name.StartsWith("ThemeMine")) { key.DeleteValue(name, false); found = true; }
            if (found && Get("Theme", 0) == 7) Theme = ThemeChoice.Vice1;
        }
    }

    // The user's copies of themes: the name, and then the colours to go back to with "Reset".
    public static void SaveThemeCopy(ThemeChoice t)
    {
        global::Theme.CopiedTheme copy = global::Theme.Copies[(int)t];
        Registry.SetValue(AppKey, "ThemeCopy" + (int)t, copy.Name + "|" + string.Join(",", Array.ConvertAll(copy.Colors, c => c.ToString())));
    }

    public static void DeleteThemeCopy(ThemeChoice t)
    {
        for (int part = 0; part < global::Theme.AllParts; part++) { SaveThemeColor(t, part, null); global::Theme.SetChange(t, part, null); }
        global::Theme.Copies[(int)t] = null;
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AppPath, true)) if (key != null) key.DeleteValue("ThemeCopy" + (int)t, false);
    }

    static void LoadThemeCopies()
    {
        for (int t = global::Theme.Names.Length; t < global::Theme.Copies.Length; t++)
        {
            string[] saved = (Registry.GetValue(AppKey, "ThemeCopy" + t, "") as string ?? "").Split('|');
            var colors = new List<int>();
            int color;
            if (saved.Length == 2) foreach (string c in saved[1].Split(',')) if (int.TryParse(c, out color)) colors.Add(color);
            global::Theme.Copies[t] = colors.Count == global::Theme.AllParts ? new global::Theme.CopiedTheme { Name = saved[0], Colors = colors.ToArray() } : null;
        }
    }

    public static void LoadThemeColors()
    {
        RemoveMyTheme();
        LoadThemeCopies();
        foreach (ThemeChoice t in global::Theme.All.FindAll(x => x >= ThemeChoice.Default1))
            for (int part = 0; part < global::Theme.AllParts; part++)
            {
                int color = Get(ColorName(t, part), 0);   // a saved colour is never 0, because it is not see-through
                global::Theme.SetChange(t, part, color == 0 ? (Color?)null : color == global::Theme.NoFade.ToArgb() ? global::Theme.NoFade : Color.FromArgb(255, Color.FromArgb(color)));
            }
        // Before version 5 the built-in themes could be changed. Such a theme becomes a copy, and the original comes back.
        for (ThemeChoice t = ThemeChoice.Default1; t < ThemeChoice.Custom; t++)
        {
            bool changed = false;
            for (int part = 0; part < global::Theme.AllParts; part++) changed |= global::Theme.GetChange(t, part) != null;
            ThemeChoice? copy = changed ? global::Theme.MakeCopy(t) : null;
            if (copy == null) continue;
            SaveThemeCopy(copy.Value);
            if (Theme == t) Theme = copy.Value;
            for (int part = 0; part < global::Theme.AllParts; part++) { SaveThemeColor(t, part, null); global::Theme.SetChange(t, part, null); }
        }
    }
    public static void SaveThemeColor(ThemeChoice theme, int part, Color? color)
    {
        if (color != null) { Registry.SetValue(AppKey, ColorName(theme, part), color.Value.ToArgb()); return; }
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AppPath, true)) if (key != null) key.DeleteValue(ColorName(theme, part), false);
    }
    public static Color Accent
    {
        get { return Color.FromArgb(255, Color.FromArgb(Get("Accent", global::Theme.DefaultAccent.ToArgb()))); }
        set { Registry.SetValue(AppKey, "Accent", value.ToArgb()); }
    }
    static int GetLimited(string name, int normal, int least, int most) { return Math.Max(least, Math.Min(most, Get(name, normal))); }
    public static Look LoadLook()
    {
        return new Look
        {
            Size = GetLimited("AppSize", 100, Look.Smallest, Look.Largest),
            PlayTime = Get("ShowPlayTime", 1) != 0, DrainRate = Get("ShowDrainRate", 1) != 0, Health = Get("ShowHealth", 1) != 0,
            Compact = Get("Compact", 0) != 0, CompactOnTop = Get("CompactOnTop", 1) != 0, Panes = Get("Panes", 1) != 0,
            CompactSize = GetLimited("CompactSize", 100, CompactForm.Smallest, CompactForm.Largest), CompactOpacity = GetLimited("CompactOpacity", 100, 30, 100)
        };
    }
    public static void SaveLook(Look l)
    {
        Registry.SetValue(AppKey, "AppSize", l.Size);
        Registry.SetValue(AppKey, "ShowPlayTime", l.PlayTime ? 1 : 0);
        Registry.SetValue(AppKey, "ShowDrainRate", l.DrainRate ? 1 : 0);
        Registry.SetValue(AppKey, "ShowHealth", l.Health ? 1 : 0);
        Registry.SetValue(AppKey, "Compact", l.Compact ? 1 : 0);
        Registry.SetValue(AppKey, "CompactOnTop", l.CompactOnTop ? 1 : 0);
        Registry.SetValue(AppKey, "Panes", l.Panes ? 1 : 0);
        Registry.SetValue(AppKey, "CompactSize", l.CompactSize);
        Registry.SetValue(AppKey, "CompactOpacity", l.CompactOpacity);
    }
    public static Point? CompactPlace
    {
        get { int x = Get("CompactX", int.MinValue), y = Get("CompactY", int.MinValue); return x == int.MinValue || y == int.MinValue ? (Point?)null : new Point(x, y); }
        set { Registry.SetValue(AppKey, "CompactX", value.Value.X); Registry.SetValue(AppKey, "CompactY", value.Value.Y); }
    }
    public static int OverlaySize
    {
        get { return Math.Max(ControlsOverlay.Smallest, Math.Min(1000, Get("OverlaySize", ControlsOverlay.Normal))); }
        set { Registry.SetValue(AppKey, "OverlaySize", value); }
    }
    public static bool MediaBar
    {
        get { return Get("MediaBar", 1) != 0; }
        set { Registry.SetValue(AppKey, "MediaBar", value ? 1 : 0); }
    }
    public static bool PSOpensSteam
    {
        get { return Get("PSOpensSteam", 0) != 0; }
        set { Registry.SetValue(AppKey, "PSOpensSteam", value ? 1 : 0); }
    }
    public static bool KeyboardSounds
    {
        get { return Get("KeyboardSounds", 1) != 0; }
        set { Registry.SetValue(AppKey, "KeyboardSounds", value ? 1 : 0); }
    }
    public static int KeyboardStyle
    {
        get { return Math.Max(0, Math.Min(KeySounds.Styles.Length - 1, Get("KeyboardStyle", 0))); }
        set { Registry.SetValue(AppKey, "KeyboardStyle", value); }
    }
    public static int KeyboardVolume
    {
        get { return Math.Max(0, Math.Min(100, Get("KeyboardVolume", 50))); }
        set { Registry.SetValue(AppKey, "KeyboardVolume", value); }
    }
    public static Keys OverlayHotkey
    {
        get { return (Keys)Get("OverlayHotkey", (int)(Keys.Control | Keys.Shift | Keys.F1)); }
        set { Registry.SetValue(AppKey, "OverlayHotkey", (int)value); }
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
static class Shortcuts
{
    public static string Desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), App.Name + ".lnk");
    public static string Start = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), App.Name + ".lnk");
    public static string TaskbarFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

    public static void Create(string file)
    {
        var link = (IShellLinkW)new ShellLink();
        link.SetPath(Application.ExecutablePath);
        link.SetWorkingDirectory(Path.GetDirectoryName(Application.ExecutablePath));
        ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(file, true);
    }

    // The app was called "DualSense Battery" before. Its own shortcut gets the new name.
    // Its exe was DualSenseBattery.exe, in the same folder as dsu.exe is now.
    public static void TakeNewName(string file)
    {
        string old = Path.Combine(Path.GetDirectoryName(file), "DualSense Battery.lnk");
        try
        {
            if (!File.Exists(old)) return;
            string target = Target(old), before = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "DualSenseBattery.exe");
            if (!string.Equals(target, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase) && !string.Equals(target, before, StringComparison.OrdinalIgnoreCase)) return;
            if (File.Exists(file)) File.Delete(old); else File.Move(old, file);   // Refresh then points it to this exe
        }
        catch (Exception) { }   // the old one still works
    }

    // After the exe was moved.
    public static void Refresh(string file)
    {
        try { if (File.Exists(file) && !string.Equals(Target(file), Application.ExecutablePath, StringComparison.OrdinalIgnoreCase)) Create(file); }
        catch (Exception) { }   // it still works as before
    }

    static string Target(string file)
    {
        var link = (IShellLinkW)new ShellLink();
        ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Load(file, 0);
        var path = new System.Text.StringBuilder(1024);
        link.GetPath(path, path.Capacity, IntPtr.Zero, 0);
        return path.ToString();
    }

    // Windows keeps a shortcut in a folder for everything that is pinned to the taskbar.
    public static bool Pinned
    {
        get
        {
            try
            {
                foreach (string file in Directory.GetFiles(TaskbarFolder, "*.lnk"))
                    if (string.Equals(Target(file), Application.ExecutablePath, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch (Exception) { }   // no such folder
            return false;
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLink { }

    // The methods must stay in this order; the unused ones only hold their place.
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder file, int size, IntPtr data, uint how); void GetIDList(); void SetIDList(); void GetDescription(); void SetDescription(); void GetWorkingDirectory();
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string folder);
        void GetArguments(); void SetArguments(); void GetHotkey(); void SetHotkey(); void GetShowCmd(); void SetShowCmd();
        void GetIconLocation(); void SetIconLocation(); void SetRelativePath(); void Resolve();
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
#endif

// Alert shown in the corner of the screen. Never takes keyboard focus away from a game.
class Popup : FloatingForm
{
    const int Edge = 12;   // room for the shadow
    static Popup current;
    static readonly Queue<Action> waiting = new Queue<Action>();   // alerts are shown one after another

    public static void Show(string title, string text, Color accent, int seconds, float scale, string iconLine = null)
    {
        using (Bitmap b = Draw(title, text, accent, scale, iconLine)) Show(new Popup(title, b, Screen.PrimaryScreen.WorkingArea, seconds));
    }

    // Only tells which profile is on now. On the screen where the pointer is.
    public static void ShowProfile(string name, Color accent, int seconds, float scale)
    {
        string title = "Profile: " + name;
        using (Bitmap b = Draw(title, "", accent, scale, null)) Show(new Popup(title, b, Screen.FromPoint(MousePosition).WorkingArea, seconds));
    }

    static void Show(Popup next)
    {
        Popup old = current;
        current = next;
        current.Fade(true);
        if (old != null) old.Close();
    }

    public static void Alert(string title, string text, Color accent, float scale)
    {
        Action show = delegate { System.Media.SystemSounds.Exclamation.Play(); Show(title, text, accent, 10, scale); };
        if (current == null) show();
        else waiting.Enqueue(show);
    }

    protected override void FadedOut() { Close(); }

    Popup(string title, Bitmap picture, Rectangle area, int seconds)
    {
        Text = title;
        SetPicture(picture);
        place = new Point(area.Right - pictureSize.Width - 4, area.Bottom - pictureSize.Height - 4);

        var timer = new System.Windows.Forms.Timer { Interval = seconds * 1000 };
        timer.Tick += delegate { timer.Stop(); Fade(false); };
        timer.Start();
        Click += delegate { Fade(false); };
        FormClosed += delegate
        {
            timer.Dispose();
            if (current != this) return;   // replaced by a newer one
            current = null;
            if (waiting.Count > 0) waiting.Dequeue()();
        };
    }

    static Bitmap Draw(string title, string text, Color accent, float scale, string iconLine)
    {
        const int textWidth = 318;
        int width = 360;   // smaller when there is only a title or an icon line
        using (var titleFont = new Font("Arial", 17, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var textFont = new Font("Arial", 14, GraphicsUnit.Pixel))
        {
            float textHeight = 0;
            using (var measure = new Bitmap(1, 1))
            using (Graphics g = Graphics.FromImage(measure)) 
            {
                if (text != "") textHeight = g.MeasureString(text, textFont, textWidth).Height;
                else width = (int)Math.Max(g.MeasureString(title, titleFont).Width, iconLine == null ? 0 : PadIcons.DrawLine(g, iconLine, textFont, Brushes.White, 0, 0)) + (iconLine == null ? 56 : 44);
            }
            bool only = text == "" && iconLine == null;   // just a title: in the middle of the card
            int height = (title == "" ? 12 : 40) + (text == "" ? 0 : Math.Max(38, (int)textHeight + 20)) + (iconLine == null ? 0 : 32);
            var b = new Bitmap((int)((width + 2 * Edge) * scale), (int)((height + 2 * Edge) * scale), System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(b))
            using (var bar = new SolidBrush(accent))
            using (Theme.InCard(0, height))
            using (Brush strong = Theme.Ink(() => Theme.Text))
            using (Brush soft = Theme.Ink(() => Theme.Dim))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                g.ScaleTransform(scale, scale);
                g.TranslateTransform(Edge, Edge);
                Theme.Shadow(g, 0, 0, width, height, 24, 9);
                Theme.DrawCard(g, 0, 0, width, height);
                using (GraphicsPath p = PadIcons.Box(13, 12, 5, height - 24, 5, 5)) g.FillPath(bar, p);
                g.DrawString(title, titleFont, strong, 28, only ? height / 2f - 9.3f : 15);   // 9.3 = from its top to the middle of the capitals
                g.DrawString(text, textFont, soft, new RectangleF(29, 42, textWidth, textHeight + 4));
                if (iconLine != null) using (Theme.At(height - 22)) PadIcons.DrawLine(g, iconLine, textFont, strong, 28, height - 22);
            }
            return b;
        }
    }
}

class MainForm : SoftForm
{
    public static readonly int ShowMessage = Native.RegisterWindowMessageW(App.Id + ".Show");

    // NOTE: The on/off keyboard shortcut (Ctrl+Alt+B by default) was removed from the app on purpose, but its code is kept.
    // To bring it back, change this to true and rebuild with build.bat. That registers the shortcut again and shows its
    // row in the window. Also add the shortcut back to the help text (see the note in Help.cs).
    // The code it controls: the "On/off shortcut" row below, WM_HOTKEY in WndProc, the "Shortcut" section and Settings.Hotkey.
    static readonly bool ShortcutEnabled = false;

    const int EmptyHeight = 130, Margin16 = 16, Gap = 12, RowPitch = 36, HotkeyId = 1, OverlayHotkeyId = 2;
#if STORE
    const int Rows = 7;
#else
    const int Rows = 8;   // one more for the shortcuts
    ShortcutButton desktopButton, startButton, pinButton;
    System.Windows.Forms.Timer pinTimer;
#endif
    static readonly int SettingsHeight = 104 + RowPitch * (ShortcutEnabled ? Rows + 1 : Rows);
    static Color Blue { get { return Theme.Accent; } }
    static Color Red { get { return Theme.Bad; } }
    static Color Grey { get { return Theme.Dim; } }

    List<BatteryInfo> controllers;   // null until the first reading finishes
    readonly Dictionary<string, BatteryTracker> trackers = new Dictionary<string, BatteryTracker>();
    TesterForm tester;
    MouseForm mouseWindow;
    bool exiting;
    ControlsOverlay overlay;
    int overlaySize = Settings.OverlaySize;
    Keys overlayHotkey = Settings.OverlayHotkey;
    bool overlayHotkeyActive;
    readonly MouseSpeed mouseSpeed = Settings.LoadMouseSpeed();   // shared with the mouse, so changes work at once
    readonly ProfileList profiles = new ProfileList();
    ProfileForm profileWindow;
    KeyboardForm keyboard;
    PadMouse mouse;   // exists while "Use controller as mouse" is on
    HelpForm help;
    Bubble bubble;
    HelpButton helpButton;
    CompactButton compactButton;
    CustomizeForm customize;
    CompactForm compact;         // exists in compact mode
    readonly Look look = Settings.LoadLook();
    readonly LowBatteryAlerts alerts = new LowBatteryAlerts();
    readonly AutoResetEvent wake = new AutoResetEvent(false);
    float scale;
    SoftPanel panel;
    ToggleSwitch monitorSwitch, startupSwitch, traySwitch, closeSwitch, mouseSwitch;
    SmoothList thresholdBox, colorBox;

    public static readonly Color DefaultTrayColor = Color.FromArgb(21, 115, 60);
    static readonly string[] TrayColorNames = { "Dynamic", "Dark green", "Teal", "Purple", "Pink", "Grey", "Black", "Custom..." };
    static readonly Color Dynamic = Color.FromArgb(0);   // stands for a colour that follows the percentage
    static readonly Color[] TrayColors = { Dynamic, DefaultTrayColor, Color.FromArgb(15, 110, 115), Color.FromArgb(110, 60, 180), Color.FromArgb(185, 40, 115), Color.FromArgb(85, 90, 102), Color.FromArgb(20, 20, 24) };
    Color trayColor;
    bool wasColorBlind;
    Button hotkeyButton;
    readonly NotifyIcon tray;
    readonly ToolStripMenuItem trayMonitor, trayMouse, trayCompact;
    Icon currentIcon;
    Keys hotkey;
    bool hotkeyActive, capturing, startHidden;
    volatile bool monitoring, windowVisible;

    public MainForm(bool startHidden)
    {
        this.startHidden = startHidden;
        BigPointer.Reset();   // in case the app was stopped by force last time
        Settings.LoadThemeColors();
        Settings.LoadOutline("ButtonLine", global::Theme.ButtonLine);
        Settings.LoadOutline("TextLine", global::Theme.TextLine);
        Theme.Choice = Settings.Theme;
        Theme.BaseAccent = Settings.Accent;
        Theme.ColorBlind = wasColorBlind = Settings.ColorBlind;
        ControlList.Grid = Settings.Grid;
        monitoring = Settings.Monitoring;
        hotkey = Settings.Hotkey;
        using (Graphics g = CreateGraphics()) Theme.Dpi = g.DpiX / 96f;
        Text = App.Name;
        Icon = new Icon(typeof(MainForm).Assembly.GetManifestResourceStream("app.ico"));
        FormBorderStyle = FormBorderStyle.Sizable;
        SizeGripStyle = SizeGripStyle.Hide;
        DoubleBuffered = true;
        KeyPreview = true;
        StartPosition = FormStartPosition.CenterScreen;
        BuildControls();

        trayMonitor = new ToolStripMenuItem("Battery monitoring", null, delegate { monitorSwitch.Checked = !monitorSwitch.Checked; });
        var menu = new SoftMenu { Font = new Font("Arial", 9) };
        menu.Items.Add("Open", null, delegate { ShowWindow(); });
        menu.Items.Add(trayMonitor);
        trayMouse = new ToolStripMenuItem("Use controller as mouse", null, delegate { mouseSwitch.Checked = !mouseSwitch.Checked; });
        menu.Items.Add(trayMouse);
        trayCompact = new ToolStripMenuItem("Compact mode", null, delegate { SetCompact(compact == null); });
        menu.Items.Add(trayCompact);
        menu.Items.Add("Customize", null, delegate { ShowCustomize(); });
        menu.Items.Add("Show controls on screen", null, delegate { ToggleOverlay(); });
        menu.Items.Add("Mouse speed and controls", null, delegate { ShowMouseWindow(); });
        traySteam = new ToolStripMenuItem("PS button opens Steam while mouse is off", null, delegate { Settings.PSOpensSteam = !Settings.PSOpensSteam; UpdateSteamButton(); });
        menu.Items.Add(traySteam);
        var trayBar = new ToolStripMenuItem("Media bar in multimedia mode") { Checked = Settings.MediaBar };
        trayBar.Click += delegate { trayBar.Checked = Settings.MediaBar = !Settings.MediaBar; if (trayBar.Checked) ShowMediaBar(PadAction.None); else HideMediaBar(); };
        menu.Items.Add(trayBar);
        menu.Items.Add("Test controller", null, delegate { ShowTester(); });
        menu.Items.Add("Help", null, delegate { if (compact == null) ShowWindow(); ShowHelp(); });
        menu.Items.Add("Reset battery history", null, delegate { ResetHistory(); });
        menu.Items.Add("Show a test alert", null, delegate { ShowLowAlert("DualSense", Threshold + "%", "This is a test."); });
        menu.Items.Add(new ToolStripSeparator());
        // Not Application.Exit: that fails when closing one window also closes another.
        menu.Items.Add("Exit", null, delegate { exiting = true; Close(); });
        tray = new NotifyIcon { ContextMenuStrip = menu };
        ContextMenuStrip = menu;   // also on a right-click in the window, for when the tray icon is off
        tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };

        UpdateSteamButton();
        RefreshDisplay();
        tray.Visible = traySwitch.Checked;
        if (look.Compact) this.startHidden = true;   // the small window is shown instead
        else if (this.startHidden && !traySwitch.Checked)
        {
            // Started with Windows, but without an icon to open it from: use the taskbar instead.
            this.startHidden = false;
            WindowState = FormWindowState.Minimized;
        }
        IntPtr handle = Handle;   // create it now: the shortcut and Poll need it even while hidden
        overlayHotkeyActive = RegisterHotkey(OverlayHotkeyId, overlayHotkey);
        if (ShortcutEnabled)
        {
            hotkeyActive = RegisterHotkey(HotkeyId, hotkey);
            UpdateHotkeyText();
        }
        if (look.Compact) BeginInvoke((Action)delegate { SetCompact(true); });
        new Thread(Poll) { IsBackground = true }.Start();
    }

    // ---- Size and layout ----
    // The main part is on the left and the panes are next to it. All of it has one scale.

    readonly List<Pane> panes = new List<Pane>();
    bool filled;                 // the size of the window is given (the whole screen, or a half), so the content is fitted into it
    bool placing, minimized, maximized, leaving;
    Size natural;                // the size of the window when it follows its content
    Point origin;                // where the content starts

    int CardsHigh { get { return controllers == null || controllers.Count == 0 ? EmptyHeight + Gap : (CardHeight + Gap) * controllers.Count; } }
    int PanelHigh { get { return SettingsHeight + (App.SupportUrl == "" ? 0 : 26); } }

    Size Units(IEnumerable<PaneKind> kinds)
    {
        int wide = 360 + 2 * Margin16, high = 2 * Margin16 + CardsHigh + PanelHigh;
        foreach (PaneKind k in kinds) { wide += Pane.Wide(k); high = Math.Max(high, Pane.High(k)); }
        return new Size(wide, high);
    }

    Size Units() { return Units(panes.ConvertAll(p => p.Kind)); }

    float LargestScale(Size units)
    {
        if (filled) return Math.Min(ClientSize.Width / (float)units.Width, ClientSize.Height / (float)units.Height);
        Rectangle area = (IsHandleCreated ? Screen.FromControl(this) : Screen.PrimaryScreen).WorkingArea;
        return Math.Min((area.Height - 40 * Theme.Dpi) / units.Height, (area.Width - 16 * Theme.Dpi) / units.Width);
    }

    // The chosen size, or less if the window would not fit on the screen.
    float FittingScale()
    {
        Size units = Units();
        if (filled) return Math.Min(LargestScale(units), Theme.Dpi * look.Size / 100);   // "App size" works there too
        units.Height = Math.Max(units.Height, 3 * Margin16 - 4 + FullCard + PanelHigh);   // so it does not change when a controller connects
        return Math.Min(Theme.Dpi * look.Size / 100, LargestScale(units));
    }

    // For the separate windows and pop-ups, which do not grow with the main window.
    float WindowScale
    {
        get
        {
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            return Math.Min(Theme.Dpi * look.Size / 100, Math.Min((area.Height - 40 * Theme.Dpi) / (3 * Margin16 - 4 + FullCard + PanelHigh), area.Width / 920f));
        }
    }

    // Puts everything in its place. Rebuilds it first when the scale has changed.
    void Arrange()
    {
        if (preview != null || placing || minimized) return;   // not while the user is dragging the edge
        placing = true;
        Point before = origin;
        bool rebuilt = Math.Abs(FittingScale() / scale - 1) > 0.002;
        if (rebuilt) Rebuild();
        Size units = Units(), content = new Size(S(units.Width), S(units.Height));
        if (!filled && (ClientSize != content || natural != content))
        {
            ClientSize = natural = content;
            if (Visible) KeepOnScreen();
        }
        origin = filled && panes.Count == 0 ? new Point(Math.Max(0, (ClientSize.Width - content.Width) / 2), 0) : Point.Empty;
        // Shorter parts are spread out, so nothing stays empty below them or next to them.
        int high = filled ? ClientSize.Height : content.Height, top = S(Margin16 + CardsHigh);
        Spread.Card(panel, new Rectangle(origin.X + S(Margin16), top, S(360), Math.Max(Spread.Natural(panel).Height, high - top - S(Margin16))), 0);
        helpButton.Location = new Point(origin.X + S(Margin16 + 324), origin.Y + S(Margin16 + 11));
        compactButton.Location = new Point(origin.X + S(Margin16 + 219), origin.Y + S(Margin16 + 9));
        int x = 360 + 2 * Margin16;
        int left = S(x), spare = Math.Max(0, ClientSize.Width - content.Width), wide = units.Width - x;
        for (int i = 0; i < panes.Count; i++)
        {
            int width = S(Pane.Wide(panes[i].Kind)) + spare * Pane.Wide(panes[i].Kind) / wide;
            if (i == panes.Count - 1) width = ClientSize.Width - left;
            float test = Pane.TesterScale(new Size(width, high), scale);
            if (panes[i].Kind == PaneKind.Tester && Math.Abs(panes[i].ContentScale / test - 1) > 0.01f) Replace(i, test);
            panes[i].Place(new Rectangle(left, 0, width, high));
            left += width;
        }
        placing = false;
        if (bubble != null && (rebuilt || origin != before)) { bubble.Dispose(); ShowBubble(); }
        Invalidate();
    }

    readonly List<PaneKind> waiting = new List<PaneKind>();   // made room for another pane

    // Whether these panes fit without making the text smaller than the chosen size. One alone may go down to 100%.
    bool Readable(params PaneKind[] kinds)
    {
        float least = Theme.Dpi * (kinds.Length > 1 ? look.Size : Math.Min(100, look.Size)) / 100;
        least = Math.Min(least, LargestScale(Units(new PaneKind[0])));   // a size that is too tall even without panes
        return LargestScale(Units(kinds)) >= least * 0.98f;
    }

    void ReturnWaiting()
    {
        while (waiting.Count > 0 && Visible && !minimized)
        {
            PaneKind kind = waiting[waiting.Count - 1];
            List<PaneKind> kinds = panes.ConvertAll(p => p.Kind);
            kinds.Add(kind);
            if (Find(kind) == null && !Readable(kinds.ToArray())) return;
            waiting.RemoveAt(waiting.Count - 1);
            if (Find(kind) != null) continue;
            panes.Insert(0, NewPane(kind));
            Arrange();
        }
    }

    readonly List<PaneKind> added = new List<PaneKind>();   // opened by filling the screen, not by the user

    bool arranged;   // the panes are still the ones chosen here for the whole screen

    static readonly PaneKind[][] sets =
    {
        new[] { PaneKind.Customize, PaneKind.Mouse, PaneKind.Help }, new[] { PaneKind.Customize, PaneKind.Mouse }, new[] { PaneKind.Customize, PaneKind.Help }, new[] { PaneKind.Mouse }, new[] { PaneKind.Customize }
    };

    // The whole screen has room for the settings, so they are opened next to the battery: as many as fit at the chosen size.
    void FillScreen()
    {
        if (!look.Panes || !maximized || panes.Count > 0) return;
        ShowSet(Array.Find(sets, s => Readable(s)));
    }

    void ShowSet(PaneKind[] set)
    {
        if (set == null) return;
        foreach (Pane p in panes.ToArray())
            if (Array.IndexOf(set, p.Kind) < 0) Discard(p);
        foreach (PaneKind kind in set)
        {
            if (FindPane(kind) != null) continue;
            if (Find(kind) != null) Find(kind).Close();   // it was a separate window
            panes.Add(NewPane(kind));
            if (!added.Contains(kind)) added.Add(kind);
        }
        panes.Sort((a, c) => Array.IndexOf(set, a.Kind) - Array.IndexOf(set, c.Kind));
        arranged = true;
        Arrange();
    }

    // Without the things that happen when the user closes one.
    void Discard(Pane p)
    {
        panes.Remove(p);
        p.Content.Close();
        p.Dispose();
    }

    // After a new size was chosen: as many panes as fit at that size. The one with the list of sizes always stays.
    void FitPanes()
    {
        if (arranged && maximized) { ShowSet(Array.Find(sets, s => s[0] == PaneKind.Customize && (s.Length == 1 || Readable(s)))); return; }
        while (panes.Count > 1 && !Readable(panes.ConvertAll(p => p.Kind).ToArray()))
        {
            Pane p = panes.Find(x => x.Kind != PaneKind.Customize);
            if (p.Kind != PaneKind.Tester) waiting.Add(p.Kind);
            Discard(p);
        }
        ReturnWaiting();
    }

    void RemoveAdded()
    {
        foreach (PaneKind kind in added)
        {
            Pane p = FindPane(kind);
            if (p != null) Discard(p);
        }
        added.Clear();
        waiting.Clear();
        arranged = false;
    }

    void Rebuild()
    {
        BuildControls();
        for (int i = 0; i < panes.Count; i++) Replace(i, scale);
    }

    void Replace(int i, float contentScale)
    {
        Pane old = panes[i];
        panes[i] = null;       // so closing it is not taken for the user's wish
        old.Content.Close();
        old.Dispose();
        panes[i] = NewPane(old.Kind, contentScale);
    }

    void KeepOnScreen()
    {
        Rectangle area = Screen.FromControl(this).WorkingArea;
        Location = new Point(Math.Max(area.Left - 7, Math.Min(Left, area.Right + 7 - Width)), Math.Max(area.Top, Math.Min(Top, area.Bottom + 7 - Height)));
    }

    // ---- Settings, help and test: as panes or as separate windows ----

    Form Find(PaneKind kind)
    {
        Form f = kind == PaneKind.Mouse ? mouseWindow : kind == PaneKind.Customize ? customize : kind == PaneKind.Help ? help : kind == PaneKind.Profiles ? profileWindow : (Form)tester;
        return f == null || f.IsDisposed ? null : f;
    }

    Pane FindPane(PaneKind kind) { return panes.Find(p => p != null && p.Kind == kind); }

    Form Create(PaneKind kind, float scale)
    {
        if (kind == PaneKind.Mouse)
            {
                mouseWindow = new MouseForm(scale, Icon, profiles, ProfileChanged, EditProfiles, mouseSpeed, delegate { Settings.SaveMouseSpeed(mouseSpeed); ShowPointer(); }, overlaySize, SetOverlaySize,
                ToggleOverlay, () => HotkeyName(overlayHotkey) + (overlayHotkeyActive ? "" : " (in use)"), SetOverlayHotkey) { SwitchSound = SwitchKeyboardSound };
                return mouseWindow;
            }
        if (kind == PaneKind.Customize)
            return customize = new CustomizeForm(scale, Icon, look, delegate { Settings.SaveLook(look); RefreshDisplay(); },
                delegate { Settings.SaveLook(look); BeginInvoke((Action)ChooseSize); }, SetCompact, delegate { Settings.SaveLook(look); BeginInvoke((Action)MovePanes); });
        if (kind == PaneKind.Help) return help = new HelpForm(scale, Icon);
        if (kind == PaneKind.Profiles) return profileWindow = new ProfileForm(scale, Icon, profiles, ProfileChanged);
        tester = new TesterForm(scale, Icon);
        tester.FormClosed += delegate { if (mouse != null) mouse.Suspended = false; tester = null; UpdateSteamButton(); };
        if (keyboard != null) keyboard.CloseKeyboard();
        if (mouse != null) mouse.Suspended = true;   // buttons should only be tested, not click things
        UpdateSteamButton();
        return tester;
    }

    Pane NewPane(PaneKind kind) { return NewPane(kind, scale); }

    Pane NewPane(PaneKind kind, float contentScale)
    {
        Form content = Create(kind, contentScale);
        var pane = new Pane(kind, content, scale, contentScale, () => BeginInvoke((Action)delegate { PopOut(kind); }));
        content.FormClosed += delegate { if (!leaving && panes.Contains(pane)) BeginInvoke((Action)delegate { arranged = false; RemovePane(pane); ReturnWaiting(); }); };
        Controls.Add(pane);
        return pane;
    }

    void RemovePane(Pane pane)
    {
        if (!panes.Remove(pane)) return;
        if (!pane.Content.IsDisposed) pane.Content.Close();
        pane.Dispose();
        Arrange();
    }

    void CloseTesterPane()
    {
        Pane p = FindPane(PaneKind.Tester);   // it would keep the controller's mouse off while it cannot be seen
        if (p != null) p.Content.Close();
    }

    void PopOut(PaneKind kind)
    {
        Pane p = FindPane(kind);
        if (p != null) RemovePane(p);
        Open(kind, true);
    }

    void Open(PaneKind kind, bool separate = false)
    {
        Form f = Find(kind);
        if (f != null)
        {
            if (FindPane(kind) != null) { ShowWindow(); f.Select(); return; }
            f.Show();
            f.WindowState = FormWindowState.Normal;
            f.Activate();
        }
        else if (separate || !look.Panes || !Visible || minimized || !Readable(kind))   // or too little room
        {
            f = Create(kind, WindowScale);
            if (kind == PaneKind.Help && Visible) f.Show(this); else f.Show();
            f.Activate();
        }
        else
        {
            // The text does not get smaller: the pane that was opened first makes room, and comes back when this one is closed.
            waiting.Remove(kind);
            added.Remove(kind);
            arranged = false;
            while (panes.Count > 0)
            {
                List<PaneKind> kinds = panes.ConvertAll(p => p.Kind);
                kinds.Add(kind);
                if (Readable(kinds.ToArray()) && !(filled && kinds.Contains(PaneKind.Tester))) break;   // the test fills the screen on its own
                Pane first = panes[0];
                if (first.Kind != PaneKind.Tester) waiting.Add(first.Kind);
                panes.RemoveAt(0);
                first.Content.Close();
                first.Dispose();
            }
            panes.Add(NewPane(kind));
            Arrange();
            FindPane(kind).Content.Select();
        }
    }

    // After "Everything in one window" was switched.
    void MovePanes()
    {
        waiting.Clear();
        var open = new List<PaneKind>();
        foreach (PaneKind kind in new[] { PaneKind.Mouse, PaneKind.Profiles, PaneKind.Help, PaneKind.Tester, PaneKind.Customize })
            if (Find(kind) != null) open.Add(kind);
        foreach (PaneKind kind in open)
        {
            Pane p = FindPane(kind);
            if (p != null) RemovePane(p); else Find(kind).Close();
        }
        foreach (PaneKind kind in open) Open(kind);
    }

    // A size chosen from the list. The window keeps filling the screen if it did.
    void ChooseSize()
    {
        FitPanes();
        ChangeSize();
    }

    // ---- Resizing with the mouse ----
    // The window keeps its shape. While dragging, a picture of it is stretched. The real controls are rebuilt at the end.

    SizePreview preview;
    float previewScale, unitsWide, unitsHigh;

    void StepResize(ref Message m)
    {
        if (preview == null)
        {
            CancelCapture();
            unitsWide = Units().Width;
            unitsHigh = Units().Height;
            preview = new SizePreview(TakePicture()) { Dock = DockStyle.Fill };
            Controls.Add(preview);
            preview.BringToFront();
            filled = maximized = false;
        }
        var r = (Native.Box)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(Native.Box));
        int edge = m.WParam.ToInt32(), frameX = Width - ClientSize.Width, frameY = Height - ClientSize.Height;   // 1 left, 2 right, 3 top, 6 bottom, others are corners
        bool left = edge == 1 || edge == 4 || edge == 7, top = edge == 3 || edge == 4 || edge == 5;
        float byWidth = (r.Right - r.Left - frameX) / unitsWide, byHeight = (r.Bottom - r.Top - frameY) / unitsHigh;
        float wanted = edge <= 2 ? byWidth : edge == 3 || edge == 6 ? byHeight : Math.Max(byWidth, byHeight);
        previewScale = Math.Max(Theme.Dpi * Look.Smallest / 100, Math.Min(LargestScale(Units()), wanted));
        int width = (int)(unitsWide * previewScale) + frameX, height = (int)(unitsHigh * previewScale) + frameY;
        if (left) r.Left = r.Right - width; else r.Right = r.Left + width;
        if (top) r.Top = r.Bottom - height; else r.Bottom = r.Top + height;
        System.Runtime.InteropServices.Marshal.StructureToPtr(r, m.LParam, false);
        m.Result = new IntPtr(1);
    }

    void EndResize()
    {
        look.Size = Math.Max(Look.Smallest, Math.Min(Look.Largest, (int)Math.Round(previewScale / Theme.Dpi * 100)));
        Settings.SaveLook(look);
        SizePreview old = preview;
        preview = null;
        ChangeSize();
        old.Dispose();
        Activate();   // the other windows were opened again in front of it
    }

    // Of the content, without the empty space around it.
    Bitmap TakePicture()
    {
        using (var all = new Bitmap(ClientSize.Width, ClientSize.Height))
        {
            using (Graphics g = Graphics.FromImage(all))
            {
                IntPtr dc = g.GetHdc();
                Native.PrintWindow(Handle, dc, 3);   // only the inside, exactly as it is on the screen
                g.ReleaseHdc(dc);
            }
            var part = new Rectangle(origin.X, origin.Y, S(Units().Width), S(Units().Height));
            part.Intersect(new Rectangle(Point.Empty, all.Size));
            return all.Clone(part, all.PixelFormat);
        }
    }

    // Also called again after the size was changed.
    void BuildControls()
    {
        ControlList.Map = profiles.Current;
        scale = FittingScale();
        Font = new Font("Arial", 14 * scale, GraphicsUnit.Pixel);
        if (panel != null) { panel.Dispose(); helpButton.Dispose(); compactButton.Dispose(); }

        panel = new SoftPanel(scale) { Size = new Size(S(360), S(SettingsHeight)) };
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
        AddRow(3, "Minimize to system tray", closeSwitch, 50, 28);

        traySwitch = new ToggleSwitch { Checked = Settings.TrayIcon, AccessibleName = "Show tray icon" };
        traySwitch.CheckedChanged += delegate
        {
            Settings.TrayIcon = tray.Visible = traySwitch.Checked;
            closeSwitch.Enabled = traySwitch.Checked;   // without the icon there is nothing to minimize to
        };
        closeSwitch.Enabled = traySwitch.Checked;
        AddRow(2, "Show tray icon", traySwitch, 50, 28);

        // The controller only reports these steps, so other values would behave the same as one of them.
        thresholdBox = new SmoothList { AccessibleName = "Low battery alert level" };
        foreach (int t in new[] { 10, 20, 30, 40 }) thresholdBox.Items.Add(t + "%");
        thresholdBox.SelectedItem = Settings.Threshold + "%";
        if (thresholdBox.SelectedIndex < 0) thresholdBox.SelectedItem = "10%";
        thresholdBox.SelectedIndexChanged += delegate { Settings.Threshold = Threshold; alerts.Reset(); wake.Set(); };
        AddRow(4, "Low battery alert at", thresholdBox, 70, 28);

        trayColor = Settings.TrayColor;
        colorBox = new SmoothList { AccessibleName = "Tray icon colour" };
        colorBox.PaletteItem = 0;
        colorBox.ItemColor = i => i == 0 || i >= TrayColors.Length && trayColor.A == 0 ? LevelSteps(TrayPercent) : i < TrayColors.Length ? TrayColors[i] : trayColor;
        colorBox.Items.AddRange(TrayColorNames);
        SelectTrayColor();
        colorBox.SelectionChangeCommitted += delegate { ChangeTrayColor(); };
        colorBox.Bounds = new Rectangle(traySwitch.Left - S(140), traySwitch.Top, S(130), S(28));
        panel.Controls.Add(colorBox);
        colorBox.BringToFront();

        var customizeButton = new PaletteButton { Text = "Customize", AccessibleName = "Customize the look and size" };
        customizeButton.Click += delegate { ShowCustomize(); };
        AddRow(5, "Look and size", customizeButton, 126, 34);

        // Always off when the app starts, so the controller never moves the pointer unexpectedly.
        mouseSwitch = new ToggleSwitch { Checked = mouse != null, AccessibleName = "Use controller as mouse" };
        mouseSwitch.CheckedChanged += delegate { SetMouse(mouseSwitch.Checked); };
        AddRow(6, "Use controller as mouse", mouseSwitch, 50, 28);
        var mouseButton = new SmoothButton { Text = "Settings", AccessibleName = "Mouse speed and controls" };
        mouseButton.Bounds = new Rectangle(mouseSwitch.Left - S(84), mouseSwitch.Top, S(74), S(28));
        mouseButton.Click += delegate { ShowMouseWindow(); };
        panel.Controls.Add(mouseButton);
        mouseButton.BringToFront();

#if !STORE
        int shortcutsTop = S(28 + 7 * RowPitch - 14);
        desktopButton = new ShortcutButton { Text = "Desktop icon", Bounds = new Rectangle(S(16), shortcutsTop, S(110), S(28)) };
        desktopButton.Click += delegate { SwitchShortcut(Shortcuts.Desktop, "the desktop"); };
        startButton = new ShortcutButton { Text = "Start Menu", Bounds = new Rectangle(S(131), shortcutsTop, S(104), S(28)) };
        startButton.Click += delegate { SwitchShortcut(Shortcuts.Start, "the Start menu"); };
        pinButton = new ShortcutButton { Text = "Pin to Taskbar", Bounds = new Rectangle(S(240), shortcutsTop, S(104), S(28)) };
        pinButton.Click += delegate { ShowPinning(); };
        panel.Controls.Add(desktopButton);
        panel.Controls.Add(startButton);
        panel.Controls.Add(pinButton);
        ShowShortcuts();
#endif

        hotkeyButton = new SmoothButton();
        hotkeyButton.Click += delegate { StartCapture(); };
        if (ShortcutEnabled) AddRow(Rows, "On/off shortcut", hotkeyButton, 180, 32);

        var hint = new SticksHint(scale) { Bounds = new Rectangle(S(16), S(SettingsHeight - 92), S(328), S(36)) };
        hint.Click += delegate { ToggleOverlay(); };
        panel.Controls.Add(hint);

        var testButton = new SmoothButton { Text = "Test controller", Primary = true };
        testButton.Bounds = new Rectangle(S(16), S(SettingsHeight - 50), S(328), S(36));
        testButton.Click += delegate { ShowTester(); };
        panel.Controls.Add(testButton);

        if (App.SupportUrl != "")
        {
            var support = new SmoothLink
            {
                Text = "Support me on Ko-fi", TextAlign = ContentAlignment.MiddleCenter, LinkBehavior = LinkBehavior.HoverUnderline,
                Bounds = new Rectangle(S(80), S(SettingsHeight - 8), S(200), S(24))
            };
            support.LinkClicked += delegate { App.OpenPage(App.SupportUrl, this); };
            panel.Height += S(26);
            panel.Controls.Add(support);
        }

        // Taken from the program itself, so it is always the real version.
        var versionFont = new Font("Arial", 12 * scale, GraphicsUnit.Pixel);
        var version = new SmoothLabel
        {
            Text = "v" + typeof(MainForm).Assembly.GetName().Version.ToString(3), Font = versionFont, Ink = () => Theme.Dim,
            TextAlign = ContentAlignment.MiddleLeft, Bounds = new Rectangle(S(14), panel.Height - S(32), S(62), S(22))
        };
        version.Disposed += delegate { versionFont.Dispose(); };
        panel.Controls.Add(version);

        var batteryCard = new CardSpot(Area.Top, () => new Rectangle(origin.X + S(Margin16), origin.Y + S(Margin16), S(360), S(controllers == null || controllers.Count == 0 ? EmptyHeight : CardHeight)));
        helpButton = new HelpButton { Tag = batteryCard, Bounds = new Rectangle(S(Margin16 + 324), S(Margin16 + 11), S(24), S(24)) };
        helpButton.Click += delegate { ShowHelp(); };
        Controls.Add(helpButton);
        compactButton = new CompactButton { Tag = batteryCard, Bounds = new Rectangle(S(Margin16 + 219), S(Margin16 + 9), S(97), S(28)) };
        compactButton.Click += delegate { SetCompact(true); };
        Controls.Add(compactButton);
        if (ShortcutEnabled) UpdateHotkeyText();
    }

    int S(int value) { return (int)(value * scale); }
    int Threshold { get { return int.Parse(((string)thresholdBox.SelectedItem).TrimEnd('%')); } }

    void AddRow(int row, string text, Control control, int width, int height)
    {
        panel.AddRow(text, control, 28 + row * RowPitch, width, height);
    }

#if !STORE
    void ShowShortcuts()
    {
        Shortcuts.TakeNewName(Shortcuts.Desktop);
        Shortcuts.TakeNewName(Shortcuts.Start);
        Shortcuts.Refresh(Shortcuts.Desktop);
        Shortcuts.Refresh(Shortcuts.Start);
        desktopButton.On = File.Exists(Shortcuts.Desktop);
        startButton.On = File.Exists(Shortcuts.Start);
        pinButton.On = Shortcuts.Pinned;
    }

    void SwitchShortcut(string file, string place)
    {
        try
        {
            bool there = File.Exists(file);
            if (there) File.Delete(file); else Shortcuts.Create(file);
            Popup.Show(there ? "Removed from " + place : "Added to " + place, "", Blue, 3, WindowScale);
        }
        catch (Exception ex) { MessageBox.Show("Could not change the shortcut.\n" + ex.Message, App.Name, MessageBoxButtons.OK, MessageBoxIcon.Information); }
        ShowShortcuts();
    }

    // Windows lets only the user pin something, so this shows how and waits until it is done.
    void ShowPinning()
    {
        bool pinned = Shortcuts.Pinned;
        Popup.Show(pinned ? "Already on the taskbar" : "One click left", "Right-click the " + App.Name + " icon on the taskbar and choose \"" + (pinned ? "Unpin from taskbar" : "Pin to taskbar") + "\"."
            + (pinned ? "" : " Windows does not let apps do this themselves."), Blue, 12, WindowScale);
        if (pinTimer != null) pinTimer.Dispose();
        int left = 90;
        var timer = pinTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        timer.Tick += delegate
        {
            bool now = Shortcuts.Pinned;
            if (now == pinned && --left > 0) return;
            timer.Dispose();
            if (now == pinned) return;
            ShowShortcuts();
            Popup.Show(now ? "Pinned to the taskbar" : "Removed from the taskbar", "", Blue, 3, WindowScale);
        };
        timer.Start();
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
        windowVisible = Visible || compact != null;
        if (!Visible) { CloseTesterPane(); return; }
        wake.Set();
#if !STORE
        ShowShortcuts();   // one may have been deleted
#endif
        if (!Settings.HelpSeen && bubble == null) ShowBubble();
    }

    // True when closing or minimizing should leave only the tray icon.
    bool ToTray { get { return closeSwitch != null && tray != null && closeSwitch.Checked && traySwitch.Checked; } }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (panel == null || placing || preview != null) return;
        bool wasMinimized = minimized, wasMaximized = maximized;
        minimized = WindowState == FormWindowState.Minimized;
        if (minimized)
        {
            CloseTesterPane();
            if (!ToTray) return;
            CancelCapture();
            Hide();
            return;
        }
        maximized = WindowState == FormWindowState.Maximized;
        if (maximized)
        {
            filled = true;
            if (!wasMaximized) BeginInvoke((Action)FillScreen);
        }
        else if (wasMaximized)
        {
            // Windows gives it its old size again after this, and the panes may have changed in the meantime.
            BeginInvoke((Action)delegate { if (!maximized) { filled = false; RemoveAdded(); } Arrange(); });
            return;
        }
        // Any other size was given by Windows, for example half of the screen.
        else if (!wasMinimized) filled = Math.Abs(ClientSize.Width - natural.Width) > 2 || Math.Abs(ClientSize.Height - natural.Height) > 2;
        Arrange();
    }

    void SetCompact(bool on)
    {
        if (on == (compact != null)) return;
        look.Compact = on;
        Settings.SaveLook(look);
        if (on)
        {
            CancelCapture();
            compact = new CompactForm(look, Icon, tray.ContextMenuStrip, ShowWindow);
            compact.Display(Batteries());
            compact.Start();
            Hide();
        }
        else
        {
            compact.FadeAway();
            compact = null;
            ShowWindow();
        }
        windowVisible = Visible || compact != null;
        wake.Set();
        trayCompact.Checked = on;
        if (customize != null && !customize.IsDisposed) customize.ShowCompact(on);
    }

    // What the small window shows: one row per controller.
    List<BatteryPicture> Batteries()
    {
        var rows = new List<BatteryPicture>();
        if (controllers != null)
            foreach (BatteryInfo c in controllers)
                rows.Add(new BatteryPicture { Text = c.Percent < 0 ? "?" : c.PercentText, Percent = c.Percent, Color = TopLevelColor(c), Charging = c.Charging });
        if (rows.Count == 0) rows.Add(new BatteryPicture { Text = monitoring ? "\u2013" : "Off", Percent = -1 });
        return rows;
    }

    void ShowCustomize() { Open(PaneKind.Customize); }

    void ChangeSize()
    {
        Arrange();
        // The separate windows are drawn for one size, so they are opened again.
        foreach (PaneKind kind in new[] { PaneKind.Mouse, PaneKind.Profiles, PaneKind.Help, PaneKind.Customize })
        {
            Form f = Find(kind);
            if (f == null || FindPane(kind) != null) continue;
            Point at = f.Location;
            f.Close();
            Open(kind, true);
            f = Find(kind);
            Rectangle area = Screen.FromPoint(at).WorkingArea;
            f.Location = new Point(Math.Max(area.Left, Math.Min(at.X, area.Right - f.Width)), Math.Max(area.Top, Math.Min(at.Y, area.Bottom - f.Height)));
        }
    }

    void ShowWindow()
    {
        if (compact != null) { SetCompact(false); return; }   // comes back here
        Show();
        if (WindowState == FormWindowState.Minimized) Native.ShowWindow(Handle, 9);   // back to what it was: normal or the whole screen
        Activate();
    }

    // Shown each time the window opens until it is clicked or the help has been opened once.
    void ShowBubble()
    {
        bubble = new Bubble(helpButton, "Click the ? to learn how the app works, such as why the percentage is approximate.", scale) { Tag = helpButton.Tag };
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
        Open(PaneKind.Help);
    }

    void ShowTester() { Open(PaneKind.Tester); }

    // With the PS button on the controller.
    void ToggleMouseWindow()
    {
        if (mouse == null) return;
        IntPtr front = Native.GetForegroundWindow();
        Form f = Find(PaneKind.Mouse);
        Pane pane = FindPane(PaneKind.Mouse);
        if (f != null && front == (pane != null ? Handle : f.Handle)) { f.Close(); return; }
        if (front == Handle) { Open(PaneKind.Mouse); return; }
        // From another app, only the settings come to the front, not the whole window.
        if (pane != null) PopOut(PaneKind.Mouse); else Open(PaneKind.Mouse, true);
        Native.BringToFront(mouseWindow.Handle);
    }

    void ShowMouseWindow() { Open(PaneKind.Mouse); }

    void SetOverlaySize(int percent)
    {
        if (percent == overlaySize) return;
        overlaySize = percent;
        Settings.OverlaySize = percent;
        RefreshOverlay();
    }

    // With the D-pad, while the list is on screen.
    void ResizeOverlay(int direction)
    {
        if (overlay == null || !overlay.Showing) return;
        int largest = ControlsOverlay.Largest(Theme.Dpi, overlay.ShownOn);
        SetOverlaySize(Math.Max(ControlsOverlay.Smallest, Math.Min(largest, Math.Min(overlaySize, largest) + direction * 5)));
        if (mouseWindow != null && !mouseWindow.IsDisposed) mouseWindow.ShowListSize(overlaySize);
    }

    void ToggleOverlay()
    {
        if (mouse == null)
        {
            Popup.Show("Remote mode is off", "Turn on \"Use controller as mouse\" to see the controls.", Color.Gray, 4, WindowScale);
            return;
        }
        if (overlay == null) overlay = new ControlsOverlay();
        overlay.Toggle(Theme.Dpi, overlaySize, OverlayHint);
        mouse.ListShown = overlay.Showing;
        if (overlay.Showing) HideMediaBar();
    }

    void ToggleKeyboard()
    {
        if (mouse == null) return;
        if (keyboard == null)
        {
            keyboard = new KeyboardForm { SwitchSound = SwitchKeyboardSound };
            KeySounds.On = Settings.KeyboardSounds;
            KeySounds.Volume = Settings.KeyboardVolume;
            KeySounds.Style = Settings.KeyboardStyle;
            keyboard.Zoom = () => mouse == null ? 1 : mouse.Zoomed;
            keyboard.Changed = delegate { if (mouse != null) mouse.Keyboard = keyboard.Spot; };
        }
        keyboard.Toggle(overlaySize);
    }

    // With R3, or the button in the mouse settings.
    void SwitchKeyboardSound()
    {
        Settings.KeyboardSounds = KeySounds.On = !Settings.KeyboardSounds;
        if (keyboard != null) keyboard.Refresh(overlaySize);
        if (mouseWindow != null && !mouseWindow.IsDisposed) mouseWindow.ShowSound();
    }

    string OverlayHint
    {
        get
        {
            return "Hide: press L3 + R3" + (overlayHotkeyActive ? " or " + HotkeyName(overlayHotkey) : "");
        }
    }

    void RefreshOverlay()
    {
        if (overlay != null) overlay.Refresh(Theme.Dpi, overlaySize, OverlayHint);
        if (keyboard != null) keyboard.Refresh(overlaySize);
    }

    bool SetOverlayHotkey(Keys keys)
    {
        Native.UnregisterHotKey(Handle, OverlayHotkeyId);
        if (!RegisterHotkey(OverlayHotkeyId, keys))
        {
            overlayHotkeyActive = RegisterHotkey(OverlayHotkeyId, overlayHotkey);   // keep the old one
            return false;
        }
        overlayHotkey = keys;
        overlayHotkeyActive = true;
        Settings.OverlayHotkey = keys;
        return true;
    }

    // Only switched on and off in the app. While it is off, the app does not react to the controller's buttons at all.
    // From the mouse settings. Opens where those are: inside this window or as a window of its own.
    void EditProfiles(bool makeNew)
    {
        Open(PaneKind.Profiles, FindPane(PaneKind.Mouse) == null);
        if (makeNew) profileWindow.NewProfile();
    }

    // Another profile, or a change to the one in use.
    void ProfileChanged()
    {
        ControlList.Map = profiles.Current;
        if (mouse != null) mouse.Map = profiles.Current;
        if (Find(PaneKind.Mouse) != null) mouseWindow.ShowProfile();
        RefreshOverlay();
        if (!profiles.Current.Media) HideMediaBar();
        else if (barProfile != profiles.Current) ShowMediaBar(PadAction.None);   // not after every change in the profile window
        barProfile = profiles.Current;
    }

    MediaBar mediaBar;
    Profile barProfile;

    // When multimedia mode starts, and when a button is pressed in it. Not for pointing and scrolling, and not over the full list.
    void ShowMediaBar(PadAction used)
    {
        if (mouse == null || !profiles.Current.Media || !Settings.MediaBar || overlay != null && overlay.Showing) return;
        if (used >= PadAction.LeftClick && used <= PadAction.ScrollDown || used == PadAction.Keyboard || used == PadAction.Settings || used == PadAction.Zoom || used == PadAction.LastWindow || used == PadAction.PointerSize) return;
        if (mediaBar == null) mediaBar = new MediaBar();
        mediaBar.Open(profiles.Current, overlaySize, used);
    }

    void HideMediaBar() { if (mediaBar != null) mediaBar.Away(); }

    // With the controller: the Create button was held.
    void NextProfile()
    {
        profiles.Choose(profiles.All[(profiles.All.IndexOf(profiles.Current) + 1) % profiles.All.Count]);
        ProfileChanged();
        if (Find(PaneKind.Profiles) != null) profileWindow.ShowProfile();
        Popup.ShowProfile(profiles.Current.Name, Blue, 5, WindowScale * 1.25f);   // larger, to be read from a couch
    }

    void ShowPointer()
    {
        if (mouse != null) BigPointer.Set(mouseSpeed.Pointer);
        else BigPointer.Reset();
    }

    // With the mute button on the controller.
    void NextPointerSize()
    {
        if (mouse == null) return;
        mouseSpeed.Pointer = BigPointer.Next(mouseSpeed.Pointer);
        Settings.SaveMouseSpeed(mouseSpeed);
        ShowPointer();
        if (mouseWindow != null && !mouseWindow.IsDisposed) mouseWindow.ShowPointerSize(mouseSpeed.Pointer);
    }

    SteamButton steamButton;
    ToolStripMenuItem traySteam;

    // It only listens while the mouse is off, and not while the test window is open.
    void UpdateSteamButton()
    {
        traySteam.Checked = Settings.PSOpensSteam;
        bool on = Settings.PSOpensSteam && mouse == null && !leaving && (tester == null || tester.IsDisposed);
        if (on == (steamButton != null)) return;
        if (on) steamButton = new SteamButton();
        else { steamButton.Dispose(); steamButton = null; }
    }

    void SetMouse(bool on)
    {
        trayMouse.Checked = on;
        if (on)
        {
            mouse = new PadMouse(mouseSpeed, () => BeginInvoke((Action)delegate { if (mouse != null) ToggleOverlay(); }),
                direction => BeginInvoke((Action)delegate { ResizeOverlay(direction); }), () => BeginInvoke((Action)NextPointerSize), () => BeginInvoke((Action)ToggleMouseWindow));
            mouse.OnProfile = () => BeginInvoke((Action)NextProfile);
            mouse.OnKeyboard = () => BeginInvoke((Action)ToggleKeyboard);
            mouse.OnKey = key => BeginInvoke((Action)delegate { if (keyboard != null) keyboard.Do(key); });
            mouse.OnMedia = used => BeginInvoke((Action)delegate
            {
                if (used == PadAction.None && mediaBar != null && mediaBar.Showing) HideMediaBar(); else ShowMediaBar(used);
            });
            mouse.Map = profiles.Current;
            ShowPointer();
            ShowMediaBar(PadAction.None);
            barProfile = profiles.Current;
            mouse.Suspended = tester != null && !tester.IsDisposed;
            UpdateSteamButton();
            Popup.Show("Remote mode is on", "", Blue, 6, WindowScale, PadIcons.SticksHint);
            return;
        }
        if (keyboard != null) keyboard.CloseKeyboard();
        if (overlay != null && overlay.Showing) ToggleOverlay();   // the list is only shown while the mouse is on
        mouse.Dispose();
        mouse = null;
        HideMediaBar();
        UpdateSteamButton();
        ShowPointer();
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
        if (e.CloseReason == CloseReason.UserClosing && ToTray && !exiting) { e.Cancel = true; CancelCapture(); Hide(); }
        else { leaving = true; if (tester != null) tester.Close(); if (mouse != null) mouse.Dispose(); UpdateSteamButton(); BigPointer.Reset(); tray.Visible = false; Native.UnregisterHotKey(Handle, HotkeyId); Native.UnregisterHotKey(Handle, OverlayHotkeyId); if (overlay != null) overlay.Dispose(); if (mediaBar != null) mediaBar.Dispose(); if (keyboard != null) keyboard.Dispose(); if (compact != null) compact.Dispose(); }
        base.OnFormClosing(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312 /* WM_HOTKEY */ && m.WParam.ToInt32() == HotkeyId)
        {
            monitorSwitch.Checked = !monitorSwitch.Checked;
            Popup.Show(App.Name, "Monitoring is " + (monitoring ? "on" : "off"), monitoring ? Blue : Color.Gray, 3, WindowScale);
        }
        else if (m.Msg == 0x0312 && m.WParam.ToInt32() == OverlayHotkeyId) ToggleOverlay();
        else if (m.Msg == ShowMessage) ShowWindow();
        else if (m.Msg == 0x0214 /* WM_SIZING */) { StepResize(ref m); return; }
        else if (m.Msg == 0x0232 /* WM_EXITSIZEMOVE */ && preview != null) EndResize();
        else if (m.Msg == 0x1A) Theme.Update();   // a Windows setting changed, perhaps its light or dark mode
        base.WndProc(ref m);
    }

    protected override void ThemeChanged()
    {
        base.ThemeChanged();
        RefreshOverlay();
        if (compact != null) compact.Display(Batteries());
        foreach (Pane p in panes) p.ShowTheme();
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
        foreach (Alert a in health) Popup.Alert(a.Title, a.Text, Theme.Warn, WindowScale);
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
        Popup.Alert("Controller battery low: " + percent, name + " needs charging. " + timeLeft, Red, WindowScale);
    }

    // For compact mode, which looks like the battery card.
    static Color TopLevelColor(BatteryInfo c) { using (Theme.In(Area.Top)) return LevelColor(c); }

    static Color LevelColor(BatteryInfo c)
    {
        return c.Percent < 0 ? Color.Gray
            : !Theme.ColorBlind ? Theme.Readable(c.Charging ? ChargingColor : LevelSteps(c.Percent), Theme.Card, 1.6)   // the same as "Dynamic" on the tray icon
            : c.Charging ? Theme.Good   // the lightning bolt shows that it is charging
            : c.Percent <= 20 ? Theme.Bad
            : c.Percent <= 40 ? Theme.Warn
            : Theme.Good;
    }

    static readonly Color ChargingColor = Color.FromArgb(25, 95, 195);

    // Dark enough for the white number on the tray icon.
    Color TrayIconColor(BatteryInfo c)
    {
        return c == null || c.Percent < 0 ? Color.FromArgb(85, 90, 102)
            : c.Charging ? (Theme.ColorBlind ? Color.FromArgb(232, 234, 240) : ChargingColor)
            : trayColor.A == 0 ? LevelSteps(c.Percent)
            : c.Percent <= 20 ? (Theme.ColorBlind ? LevelSteps(10) : Color.FromArgb(190, 35, 35))
            : c.Percent <= 40 ? (Theme.ColorBlind ? LevelSteps(40) : Color.FromArgb(165, 85, 0))
            : trayColor;
    }

    int TrayPercent { get { return controllers != null && controllers.Count > 0 && controllers[0].Percent >= 0 ? controllers[0].Percent : 100; } }

    // The colours of "Dynamic" at 0, 20, 40, 60, 80 and 100%. Everything between is mixed.
    // Without colourblind mode, 20% and lower are one darker red, which is still clearly red.
    static readonly Color LowRed = Color.FromArgb(190, 18, 26);
    static readonly Color[] steps = { LowRed, Color.FromArgb(195, 45, 20), Color.FromArgb(190, 90, 0), Color.FromArgb(140, 110, 0), Color.FromArgb(75, 120, 15), Color.FromArgb(10, 115, 65) };
    static readonly Color[] blindSteps = { Color.FromArgb(110, 30, 0), Color.FromArgb(185, 75, 0), Color.FromArgb(255, 200, 70), Color.FromArgb(190, 215, 240), Color.FromArgb(75, 145, 225), Color.FromArgb(10, 70, 160) };

    static Color LevelSteps(int percent)
    {
        if (percent <= 20 && !Theme.ColorBlind) return LowRed;
        Color[] list = Theme.ColorBlind ? blindSteps : steps;
        int i = Math.Min(Math.Max(0, percent) / 20, list.Length - 2);
        float t = Math.Min(1, percent / 20f - i);
        Color a = list[i], b = list[i + 1];
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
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
            using (var dialog = new ColorDialog { Color = trayColor.A == 0 ? DefaultTrayColor : trayColor, FullOpen = true })
                if (dialog.ShowDialog(this) == DialogResult.OK) trayColor = Color.FromArgb(255, dialog.Color);
        Settings.TrayColor = trayColor;
        SelectTrayColor();
        colorBox.Invalidate();
        RefreshDisplay();
    }

    // Of the battery card. Hidden details make it smaller.
    const int FullCard = 236;
    int CardHeight { get { return FullCard - (look.PlayTime ? 0 : 26) - (look.DrainRate ? 0 : 26) - (look.Health ? 0 : 50); } }

    void RefreshDisplay()
    {
        if (wasColorBlind != Theme.ColorBlind)
        {
            wasColorBlind = Theme.ColorBlind;
            if (wasColorBlind && trayColor == DefaultTrayColor)   // green is hard to tell from the low battery colours
            {
                Settings.TrayColor = trayColor = Dynamic;
                SelectTrayColor();
            }
        }
        colorBox.Invalidate();
        Arrange();
        if (compact != null) compact.Display(Batteries());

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
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath shape = PadIcons.Box(0, 0, 31.5f, 31.5f, 14, 14)) g.FillPath(back, shape);
            bool light = Theme.Contrast(color, Color.Black) > Theme.Contrast(color, Color.White) * 1.4;   // black text on a light colour
            g.DrawString(text, font, light ? Brushes.Black : Brushes.White, new RectangleF(-8, 0, 48, 33), centre);
            return Icon.FromHandle(bitmap.GetHicon());
        }
    }

    // ---- Shortcut ----

    bool RegisterHotkey(int id, Keys keys)
    {
        uint modifiers = 0x4000;   // no repeat while held
        if ((keys & Keys.Alt) != 0) modifiers |= 1;
        if ((keys & Keys.Control) != 0) modifiers |= 2;
        if ((keys & Keys.Shift) != 0) modifiers |= 4;
        return Native.RegisterHotKey(Handle, id, modifiers, (uint)(keys & Keys.KeyCode));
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
        hotkeyActive = RegisterHotkey(HotkeyId, hotkey);
        UpdateHotkeyText();
    }

    protected override void OnDeactivate(EventArgs e) { CancelCapture(); if (Find(PaneKind.Mouse) != null) mouseWindow.StopCapture(); base.OnDeactivate(e); }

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
        if (!RegisterHotkey(HotkeyId, keys)) { hotkeyButton.Text = "In use, try another"; return; }
        hotkey = keys;
        hotkeyActive = true;
        capturing = false;
        Settings.Hotkey = keys;
        UpdateHotkeyText();
    }

    // ---- Drawing ----

    protected override void OnPaint(PaintEventArgs e)
    {
        using (Theme.In(Area.Top))
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.TranslateTransform(origin.X, origin.Y);
            g.ScaleTransform(scale, scale);
            g.TranslateTransform(Margin16, Margin16);
            using (var title = new Font("Arial", 15, GraphicsUnit.Pixel))
            using (var big = new Font("Arial", 42, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                if (controllers == null || controllers.Count == 0)
                {
                    Theme.DrawCard(g, 0, 0, 360, EmptyHeight);
                    string message = !monitoring ? "Monitoring is off"
                        : controllers == null ? "Looking for a controller..."
                        : "No DualSense found.\nConnect it by USB or Bluetooth.";
                    using (Theme.InCard(0, EmptyHeight))
                    using (Theme.At(EmptyHeight / 2f))
                    using (var grey = new SolidBrush(Grey))
                    using (var centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(message, title, grey, new RectangleF(0, 0, 360, EmptyHeight), centre);
                    return;
                }

                for (int i = 0; i < controllers.Count; i++)
                {
                    BatteryInfo c = controllers[i];
                    int y = i * (CardHeight + Gap);
                    Theme.DrawCard(g, 0, y, 360, CardHeight);
                    using (Theme.InCard(y, CardHeight))
                    {
                        Func<Color> text = () => Theme.Text, grey = () => Grey;
                        string name = c.Name + "  \u00B7  " + c.Connection;
                        float fits = Math.Min(1, 198 / g.MeasureString(name, title).Width);   // "DualSense Edge" is long, and the compact button is next to it
                        using (var smaller = new Font("Arial", 15 * fits, GraphicsUnit.Pixel)) Theme.DrawLine(g, name, smaller, grey, 18, y + 14 + (1 - fits) * 9);
                        Theme.DrawLine(g, c.PercentText, big, text, 12, y + 36);
                        Theme.DrawLine(g, c.State, title, grey, 20, y + 94);

                        using (Theme.At(y + 67)) new BatteryPicture { Percent = c.Percent, Color = LevelColor(c), Charging = c.Charging }.DrawBattery(g, 204, y + 44, 46);

                        BatteryTracker tracker = Tracker(c);
                        if (tracker == null) continue;
                        Health health = tracker.GetHealth();
                        int line = y + 126;
                        if (look.PlayTime) { DrawStat(g, line, "Estimated play time left:", tracker.PlayTime(DateTime.UtcNow), text, grey); line += 26; }
                        if (look.DrainRate) { DrawStat(g, line, "Drain rate", tracker.DrainRate, text, grey); line += 26; }
                        if (!look.Health) continue;
                        DrawStat(g, line, "Battery health", tracker.HealthText, () => health == Health.Good ? Theme.Good : health == Health.BelowNormal ? Theme.Warn : health == Health.Worn ? Theme.Bad : Theme.Text, grey);
                        using (var note = new Font("Arial", 12, GraphicsUnit.Pixel)) Theme.DrawLine(g, tracker.HealthNote, note, grey, 20, line + 28);
                    }
                }
            }
        }
    }

    static void DrawStat(Graphics g, int y, string label, string value, Func<Color> valueColor, Func<Color> labelColor)
    {
        using (var font = new Font("Arial", 14, GraphicsUnit.Pixel))
        {
            Theme.DrawLine(g, label, font, labelColor, 19, y);
            Theme.DrawLineRight(g, value, font, valueColor, 344, y);
        }
    }
}

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // "dsu.exe --print > out.txt" writes one reading as text instead of opening a window.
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
