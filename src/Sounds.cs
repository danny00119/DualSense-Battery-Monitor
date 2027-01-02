// The sounds of the controller keyboard: soft notes that swell in and fade away in a small room. All of them are calculated here from plain sine waves. No recordings are used, and nothing is copied from anywhere.
using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

enum KeySound { Move, Caret, Press, Space, Delete, Enter, Switch, Open, Close }

static class KeySounds
{
    public static volatile bool On = true;
    public static volatile int Volume = 50;   // in percent

    public static volatile int Style;         // one of Styles
    public static readonly string[] Styles = { "1 Warm", "2 Deep", "3 Light", "Combined" };

    public const int Rate = 44100;
    const int Voices = 14;         // this many can sound at the same time
    const int Linger = 3000;       // milliseconds without a sound after which the sound device is let go

    class Request { public KeySound Sound; public double Side, Pitch; }
    class Voice { public IntPtr Device, Header, Data; }

    static readonly BlockingCollection<Request> waiting = new BlockingCollection<Request>();
    static readonly Voice[] voices = new Voice[Voices];
    static int next;

    static KeySounds()
    {
        // On its own thread, so typing never waits for the sound device.
        new Thread(Loop) { IsBackground = true }.Start();
    }

    // "side" is -1 for the left end of the keyboard and 1 for the right end.
    public static void Play(KeySound sound, double side = 0, double pitch = 1)
    {
        if (On && Volume > 0 && waiting.Count < 4) waiting.Add(new Request { Sound = sound, Side = side, Pitch = pitch });
    }

    static void Loop()
    {
        while (true)
        {
            Request r;
            if (!waiting.TryTake(out r, Linger)) { LetGo(); r = waiting.Take(); }
            // The loudness is not even, because ears are not either.
            Start(Make(Style, r.Sound, r.Side, r.Pitch, Math.Pow(Volume / 100.0, 1.6)));
        }
    }

    // All notes are from one scale, so they sound good together when they overlap. Moving sounds higher on the upper rows.
    const double A3 = 220, D4 = 293.66, FSharp4 = 369.99, A4 = 440, B4 = 493.88, D5 = 587.33, E5 = 659.26, FSharp5 = 739.99, A5 = 880;
    static readonly double[] rows = { FSharp5, E5, D5, B4, A4 };
    public static double RowPitch(int row) { return rows[row] / D5; }

    // The character of all sounds: how high, how gently they start, how much of the room is heard, and how loud.
    class Character { public double Height, Gentle, Room, Loud; }
    static readonly Character[][] characters =
    {
        new[] { new Character { Height = 1, Gentle = 1, Room = 0.42, Loud = 1 } },
        new[] { new Character { Height = 0.749154, Gentle = 1.35, Room = 0.5, Loud = 1 } },
        new[] { new Character { Height = 1.33484, Gentle = 1, Room = 0.6, Loud = 1 } },
        // All three at once. Here the deep and the light one are a whole octave away, so the three blend into one sound.
        new[] { new Character { Height = 1, Gentle = 1, Room = 0.42, Loud = 0.7 }, new Character { Height = 0.5, Gentle = 1.35, Room = 0.5, Loud = 0.55 }, new Character { Height = 2, Gentle = 1, Room = 0.6, Loud = 0.28 } }
    };

    struct Note { public double Start, Pitch, Length, Loud, Attack; }   // times in seconds

    static Note N(double start, double pitch, double length, double loud, double attack)
    {
        return new Note { Start = start, Pitch = pitch, Length = length, Loud = loud, Attack = attack };
    }

    static Note[] Notes(KeySound sound)
    {
        switch (sound)
        {
            case KeySound.Move: return new[] { N(0, D5, 0.20, 0.055, 0.016) };
            case KeySound.Caret: return new[] { N(0, B4, 0.20, 0.055, 0.016) };
            case KeySound.Press: return new[] { N(0, A4, 0.34, 0.120, 0.014), N(0.012, A5, 0.24, 0.035, 0.022) };
            case KeySound.Space: return new[] { N(0, D4, 0.40, 0.140, 0.018), N(0.012, A4, 0.28, 0.040, 0.026) };
            case KeySound.Delete: return new[] { N(0, FSharp4, 0.28, 0.100, 0.018), N(0.060, D4, 0.32, 0.080, 0.024) };
            case KeySound.Enter: return new[] { N(0, D5, 0.45, 0.085, 0.018), N(0.100, A5, 0.65, 0.075, 0.026), N(0, D4, 0.50, 0.060, 0.024) };
            case KeySound.Switch: return new[] { N(0, B4, 0.28, 0.070, 0.016), N(0.080, E5, 0.38, 0.065, 0.022) };
            case KeySound.Open: return new[] { N(0, D4, 1.10, 0.090, 0.120), N(0.090, A4, 1.05, 0.075, 0.110), N(0.180, D5, 1.00, 0.060, 0.100), N(0.270, FSharp5, 0.95, 0.045, 0.100) };
            default: return new[] { N(0, D5, 0.60, 0.060, 0.050), N(0.080, A4, 0.65, 0.070, 0.060), N(0.160, D4, 0.75, 0.085, 0.070), N(0.160, A3, 0.70, 0.050, 0.080) };
        }
    }

    // 16 bit stereo.
    public static short[] Make(int style, KeySound sound, double side, double pitch, double volume)
    {
        Character[] parts = characters[style];
        var made = new double[parts.Length][];
        Parallel.For(0, parts.Length, i => made[i] = Make(parts[i], sound, side, pitch));
        int longest = 0;
        foreach (double[] part in made) longest = Math.Max(longest, part.Length);
        var all = new short[longest];
        for (int i = 0; i < longest; i++)
        {
            double sum = 0;
            foreach (double[] part in made) if (i < part.Length) sum += part[i];
            all[i] = Whole(volume * sum);
        }
        return all;
    }

    static double[] Make(Character how, KeySound sound, double side, double pitch)
    {
        double height = how.Height, gentle = how.Gentle, room = how.Room;
        Note[] notes = Notes(sound);
        double length = 0, pan = Math.Max(-1, Math.Min(1, side)) * 0.3;
        foreach (Note n in notes) length = Math.Max(length, n.Start + n.Length * gentle);
        int count = (int)((length + 0.8) * Rate), end = (int)(0.25 * Rate);
        var all = new double[2 * count];
        for (int ear = 0; ear < 2; ear++)
        {
            var dry = new double[count];
            double near = Math.Min(1, ear == 0 ? 1 - pan : 1 + pan);
            foreach (Note n in notes)
            {
                int start = (int)(n.Start * Rate), samples = (int)(n.Length * gentle * Rate);
                // Each ear hears it very slightly out of tune with the other, which makes it warm and wide.
                double turn = 2 * Math.PI * n.Pitch * pitch * height * (ear == 0 ? 0.9988 : 1.0012) / Rate;
                for (int i = 0; i < samples; i++)
                {
                    double part = i / (double)samples, rise = Math.Min(1, i / (n.Attack * gentle * Rate)), fall = 1 - part;
                    double level = 0.5 * (1 - Math.Cos(Math.PI * rise)) * Math.Exp(-3.2 * part) * fall * fall;   // swells in, and has no end that can be heard
                    dry[start + i] += n.Loud * near * level * (Math.Sin(turn * i) + 0.10 * fall * fall * Math.Sin(2 * turn * i));
                }
            }
            double[] wet = Room(dry, ear * 23);
            for (int i = 0; i < count; i++) all[2 * i + ear] = how.Loud * (dry[i] + room * wet[i]) * Math.Min(1, (count - 1 - i) / (double)end);
        }
        return all;
    }

    // A small soft room: many faint echoes that lose their brightness and run into each other.
    static double[] Room(double[] dry, int shift)
    {
        var wet = new double[dry.Length];
        foreach (int delay in new[] { 1116, 1277, 1422, 1617 })
        {
            var line = new double[delay + shift];
            double soft = 0;
            for (int i = 0, at = 0; i < dry.Length; i++, at = (at + 1) % line.Length)
            {
                double back = line[at];
                soft = back * 0.55 + soft * 0.45;
                line[at] = dry[i] + soft * 0.80;
                wet[i] += back * 0.5;
            }
        }
        foreach (int delay in new[] { 556, 341, 225 })
        {
            var line = new double[delay + shift];
            for (int i = 0, at = 0; i < dry.Length; i++, at = (at + 1) % line.Length)
            {
                double back = line[at], v = wet[i] + back * 0.5;
                line[at] = v;
                wet[i] = back - v * 0.5;
            }
        }
        return wet;
    }

    static short Whole(double v) { return (short)(Math.Max(-1, Math.Min(1, v)) * 32000); }

    static void Start(short[] sound)
    {
        next = (next + 1) % Voices;
        Voice v = voices[next];
        if (v == null)
        {
            var format = new WaveFormat { Tag = 1, Channels = 2, Rate = Rate, BytesPerSecond = Rate * 4, Block = 4, Bits = 16 };
            IntPtr device;
            if (waveOutOpen(out device, -1, ref format, IntPtr.Zero, IntPtr.Zero, 0) != 0) return;   // no speakers
            voices[next] = v = new Voice { Device = device };
        }
        Empty(v);
        v.Data = Marshal.AllocHGlobal(sound.Length * 2);
        Marshal.Copy(sound, 0, v.Data, sound.Length);
        v.Header = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WaveHeader)));
        Marshal.StructureToPtr(new WaveHeader { Data = v.Data, Length = sound.Length * 2 }, v.Header, false);
        waveOutPrepareHeader(v.Device, v.Header, Marshal.SizeOf(typeof(WaveHeader)));
        waveOutWrite(v.Device, v.Header, Marshal.SizeOf(typeof(WaveHeader)));
    }

    static void Empty(Voice v)
    {
        if (v.Header == IntPtr.Zero) return;
        waveOutReset(v.Device);   // stops it if it is still playing
        waveOutUnprepareHeader(v.Device, v.Header, Marshal.SizeOf(typeof(WaveHeader)));
        Marshal.FreeHGlobal(v.Header);
        Marshal.FreeHGlobal(v.Data);
        v.Header = v.Data = IntPtr.Zero;
    }

    static void LetGo()
    {
        for (int i = 0; i < Voices; i++)
        {
            if (voices[i] == null) continue;
            Empty(voices[i]);
            waveOutClose(voices[i].Device);
            voices[i] = null;
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)] struct WaveFormat { public short Tag, Channels; public int Rate, BytesPerSecond; public short Block, Bits, Extra; }
    [StructLayout(LayoutKind.Sequential)] struct WaveHeader { public IntPtr Data; public int Length, Recorded; public IntPtr User; public int Flags, Loops; public IntPtr Next, Reserved; }

    [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr device, int which, ref WaveFormat format, IntPtr callback, IntPtr instance, int flags);
    [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr device);
    [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr device);
}
