// Makes things easier to see from a distance while the controller is used as a mouse: a larger pointer, and a zoomed screen.
// Both are temporary. Nothing in the user's Windows settings is changed.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

static class BigPointer
{
    public const int Normal = 100, Largest = 500;   // percent
    static readonly int[] steps = { 200, 300, 400 };
    static readonly string[] names = { "Arrow", "IBeam", "Wait", "Crosshair", "UpArrow", "SizeNWSE", "SizeNESW", "SizeWE", "SizeNS", "SizeAll", "No", "Hand", "AppStarting" };
    static readonly ushort[] ids = { 32512, 32513, 32514, 32515, 32516, 32642, 32643, 32644, 32645, 32646, 32648, 32649, 32650 };
    static readonly IntPtr[] own = new IntPtr[ids.Length];   // pointers without a file, such as the one for text, in their normal size
    static int current = Normal;

    // The hand of Windows. Cursors.Hand is a drawing of its own that always stays small.
    public static readonly Cursor Hand = new Cursor(LoadCursorW(IntPtr.Zero, new IntPtr(32649)));

    public static int Next(int percent)
    {
        foreach (int s in steps) if (s > percent) return s;
        return Normal;
    }

    // Gives Windows larger copies of the user's own pointers.
    public static void Set(int percent)
    {
        if (percent == current) return;
        if (percent <= Normal) { Reset(); return; }
        Settings.PointerChanged = true;   // so the next start can put it back if the app is stopped by force
        current = percent;
        int size = Math.Min(256, GetSystemMetrics(13) * percent / 100);
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Cursors"))
            for (int i = 0; i < ids.Length; i++)
            {
                string file = k == null ? null : k.GetValue(names[i]) as string;
                IntPtr cursor = string.IsNullOrEmpty(file) ? IntPtr.Zero : LoadImageW(IntPtr.Zero, Environment.ExpandEnvironmentVariables(file), 2, size, size, 0x10);
                if (cursor == IntPtr.Zero)
                {
                    if (own[i] == IntPtr.Zero) own[i] = CopyImage(LoadCursorW(IntPtr.Zero, new IntPtr(ids[i])), 2, 0, 0, 0);
                    cursor = CopyImage(own[i], 2, size, size, 0);
                }
                if (cursor != IntPtr.Zero) SetSystemCursor(cursor, ids[i]);   // Windows also frees it
            }
    }

    public static void Reset()
    {
        if (!Settings.PointerChanged) return;
        SystemParametersInfoW(0x57, 0, IntPtr.Zero, 0);   // load the user's own pointers again
        current = Normal;
        Settings.PointerChanged = false;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImageW(IntPtr module, string file, uint type, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern IntPtr LoadCursorW(IntPtr module, IntPtr id);
    [DllImport("user32.dll")] static extern IntPtr CopyImage(IntPtr image, uint type, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern bool SetSystemCursor(IntPtr cursor, uint id);
    [DllImport("user32.dll")] static extern bool SystemParametersInfoW(uint action, uint number, IntPtr data, uint flags);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
}

// Enlarges everything on the screen around the pointer. Has to be used from one thread.
class ScreenZoom
{
    static readonly double[] steps = { 1.5, 2 };
    double level = 1, goal = 1;
    bool started;
    Point last;
    Rectangle keyboard, text;   // empty while the view follows the pointer, and not the keyboard
    double viewX, viewY;        // the view while typing glides to its place
    bool gliding;

    public double Goal { get { return goal; } }

    public void Next()
    {
        foreach (double s in steps) if (s > goal + 0.01) { goal = s; return; }
        goal = 1;
    }

    // Called all the time: grows or shrinks smoothly and follows the pointer.
    public void Update(double seconds, KeyboardSpot typing)
    {
        if (goal == 1 && level == 1) return;
        Point at;
        if (typing != null) at = typing.Key;
        else if (!GetCursorPos(out at)) return;
        Rectangle area = typing == null ? Rectangle.Empty : typing.Area;
        Rectangle words = typing == null ? Rectangle.Empty : typing.Text;
        if (at == last && area == keyboard && words == text && level == goal && !gliding) return;
        last = at;
        keyboard = area;
        text = words;
        level += (goal - level) * Math.Min(1, seconds * 14);
        if (Math.Abs(goal - level) < 0.004) level = goal;
        if (!started) started = MagInitialize();
        Apply(at, seconds);
        if (level == 1) Stop();
    }

    void Apply(Point at, double seconds)
    {
        Point corner = Corner(at);
        gliding = false;
        if (!keyboard.IsEmpty)
        {
            double step = Math.Min(1, seconds * 12);
            viewX += (corner.X - viewX) * step;
            viewY += (corner.Y - viewY) * step;
            gliding = Math.Abs(corner.X - viewX) + Math.Abs(corner.Y - viewY) > 1;
            if (gliding) corner = new Point((int)viewX, (int)viewY);
        }
        if (!gliding) { viewX = corner.X; viewY = corner.Y; }
        MagSetFullscreenTransform((float)level, corner.X, corner.Y);
    }

    // A place p on the screen is shown at (p - corner) * level.
    Point Corner(Point at)
    {
        // What is under the pointer stays under it, so the edges of the screen can always be reached.
        if (keyboard.IsEmpty) return new Point((int)(at.X * (1 - 1 / level)), (int)(at.Y * (1 - 1 / level)));

        // While typing, the text and the keyboard are both in view.
        Rectangle screen = Screen.FromRectangle(keyboard).Bounds;
        double width = screen.Width / level, height = screen.Height / level;
        double x = Side(keyboard.Left, keyboard.Right, text.Left - width * 0.05, text.Right + width * 0.05, at.X, width, screen.Left, screen.Right);
        double y = Side(keyboard.Top, keyboard.Bottom, text.Top - 12, text.Bottom + 12, at.Y, height, screen.Top, screen.Bottom);
        return new Point((int)(x - screen.Left / level), (int)(y - screen.Top / level));
    }

    // Where a view of this size starts. If not everything fits, the chosen key is in it, and above all the text.
    static double Side(double from, double to, double textFrom, double textTo, double key, double size, double first, double last)
    {
        double least = Math.Min(from, textFrom), most = Math.Max(to, textTo), start = (least + most - size) / 2;
        if (most - least > size)
        {
            start = Math.Max(key + size * 0.08 - size, Math.Min(key - size * 0.08, start));
            start = Math.Max(textTo - size, Math.Min(textFrom, start));
        }
        return Math.Max(first, Math.Min(last - size, start));
    }

    public void Stop()
    {
        goal = level = 1;
        keyboard = Rectangle.Empty;
        gliding = false;
        if (!started) return;
        MagSetFullscreenTransform(1, 0, 0);
        MagUninitialize();
        started = false;
    }

    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
    [DllImport("magnification.dll")] static extern bool MagInitialize();
    [DllImport("magnification.dll")] static extern bool MagUninitialize();
    [DllImport("magnification.dll")] static extern bool MagSetFullscreenTransform(float level, int x, int y);
}
