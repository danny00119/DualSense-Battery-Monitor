// Controller profiles: which button does what while the controller is used as a mouse.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

// Profiles are saved with these names, so do not rename them.
enum PadAction
{
    None, LeftClick, RightClick, MiddleClick, ScrollUp, ScrollDown,
    PlayPause, Next, Previous, Back10, Forward10, VolumeUp, VolumeDown, MuteSound, FullScreen,
    Keyboard, Backspace, Enter, Escape, Space, Tab, Up, Down, Left, Right, LeftOrBack, RightOrForward, Back, Forward,
    LastWindow, Desktop, Settings, Zoom, PointerSize
}

enum StickUse { Nothing, Pointer, Scroll }

class Profile
{
    // For the lists to choose from, in the order of PadAction.
    public static readonly string[] Names =
    {
        "Nothing", "Left click", "Right click", "Middle click", "Scroll up", "Scroll down",
        "Play or pause", "Next track", "Previous track", "Back 10 s", "Forward 10 s", "Volume up", "Volume down", "Mute sound", "Full screen (F)",
        "Open keyboard", "Backspace", "Enter", "Escape", "Space", "Tab", "Arrow up", "Arrow down", "Arrow left", "Arrow right", "Left / browser back", "Right / forward", "Back", "Forward",
        "Switch apps (Alt+Tab)", "Show desktop", "Mouse settings", "Zoom screen", "Pointer size"
    };
    public static readonly string[] StickNames = { "Nothing", "Move pointer", "Scroll" };
    public const int Buttons = (int)PadButton.Mute + 1, LongestName = 24, LargestFile = 65536;

    public string Name, Id;            // Id = where it is saved; the two that come with the app have a word, the user's own a number
    public bool Media;                 // which of the two defaults it started from
    public StickUse LeftStick = StickUse.Pointer, RightStick = StickUse.Scroll;
    public readonly PadAction[] Actions = new PadAction[Buttons];

    public bool Own { get { return Id != "Default" && Id != "Multimedia"; } }

    static readonly Profile mouse = Make(false), media = Make(true);
    public Profile Start { get { return Media ? media : mouse; } }

    public static Profile Make(bool media)
    {
        var p = new Profile { Id = media ? "Multimedia" : "Default", Name = media ? "Multimedia" : "Default", Media = media };
        p.Set(PadButton.Triangle, PadAction.Keyboard, PadButton.L2, PadAction.ScrollDown, PadButton.R2, PadAction.ScrollUp, PadButton.Create, PadAction.Zoom, PadButton.PS, PadAction.Settings);
        if (media)
            p.Set(PadButton.Up, PadAction.VolumeUp, PadButton.Down, PadAction.VolumeDown, PadButton.Left, PadAction.Back10, PadButton.Right, PadAction.Forward10,
                PadButton.Cross, PadAction.PlayPause, PadButton.Circle, PadAction.MuteSound, PadButton.Square, PadAction.FullScreen, PadButton.L1, PadAction.Previous, PadButton.R1, PadAction.Next,
                PadButton.Options, PadAction.LastWindow, PadButton.R3, PadAction.LeftClick, PadButton.Touchpad, PadAction.LeftClick, PadButton.Mute, PadAction.PointerSize);
        else
            p.Set(PadButton.Up, PadAction.Up, PadButton.Down, PadAction.Down, PadButton.Left, PadAction.LeftOrBack, PadButton.Right, PadAction.RightOrForward,
                PadButton.Cross, PadAction.LeftClick, PadButton.Circle, PadAction.RightClick, PadButton.Square, PadAction.Backspace, PadButton.L1, PadAction.LeftClick, PadButton.R1, PadAction.RightClick,
                PadButton.Options, PadAction.Enter, PadButton.R3, PadAction.MiddleClick, PadButton.Touchpad, PadAction.MiddleClick, PadButton.Mute, PadAction.PointerSize);
        return p;
    }

    void Set(params object[] pairs)
    {
        for (int i = 0; i < pairs.Length; i += 2) Actions[(int)(PadButton)pairs[i]] = (PadAction)pairs[i + 1];
    }

    public PadAction this[PadButton b] { get { return Actions[(int)b]; } set { Actions[(int)b] = value; } }

    public bool Changed
    {
        get
        {
            if (LeftStick != Start.LeftStick || RightStick != Start.RightStick) return true;
            for (int i = 0; i < Buttons; i++) if (Actions[i] != Start.Actions[i]) return true;
            return false;
        }
    }

    public void Reset()
    {
        LeftStick = Start.LeftStick;
        RightStick = Start.RightStick;
        Array.Copy(Start.Actions, Actions, Buttons);
    }

    public Profile Copy(string name, string id)
    {
        var p = new Profile { Name = name, Id = id, Media = Media, LeftStick = LeftStick, RightStick = RightStick };
        Array.Copy(Actions, p.Actions, Buttons);
        return p;
    }

    // ---- As text, for saving and for files ----

    public string ToText()
    {
        var t = new StringBuilder("DualSense controller profile 1\r\n");
        t.Append("Name=").Append(Name).Append("\r\nBasedOn=").Append(Media ? "Multimedia" : "Default");
        t.Append("\r\nLeftStick=").Append(LeftStick).Append("\r\nRightStick=").Append(RightStick).Append("\r\n");
        for (int i = 0; i < Buttons; i++) t.Append((PadButton)i).Append('=').Append(Actions[i]).Append("\r\n");
        return t.ToString();
    }

    // Null if it is not a profile. It can only hold functions from the list above, so a file from someone else is harmless.
    public static Profile Parse(string text, string id)
    {
        if (text == null || !text.TrimStart('\uFEFF').StartsWith("DualSense controller profile ")) return null;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in text.Split('\r', '\n'))
        {
            int at = line.IndexOf('=');
            if (at > 0) values[line.Substring(0, at).Trim()] = line.Substring(at + 1).Trim();
        }
        string v;
        Profile p = Make(values.TryGetValue("BasedOn", out v) && v == "Multimedia");
        p.Id = id;
        p.Name = CleanName(values.TryGetValue("Name", out v) ? v : "");
        p.LeftStick = Read(values, "LeftStick", p.LeftStick);
        p.RightStick = Read(values, "RightStick", p.RightStick);
        for (int i = 0; i < Buttons; i++) p.Actions[i] = Read(values, ((PadButton)i).ToString(), p.Actions[i]);
        return p;
    }

    static T Read<T>(Dictionary<string, string> values, string name, T normal) where T : struct
    {
        string v;
        T result;
        return values.TryGetValue(name, out v) && Enum.TryParse(v, out result) && Enum.IsDefined(typeof(T), result) ? result : normal;
    }

    public static string CleanName(string name)
    {
        var clean = new StringBuilder();
        foreach (char c in name) if (!char.IsControl(c) && clean.Length < LongestName) clean.Append(c);
        string s = clean.ToString().Trim();
        return s == "" ? "My profile" : s;
    }
}

// All profiles of the user, saved in the registry next to the other settings.
class ProfileList
{
    public readonly List<Profile> All = new List<Profile>();
    public Profile Current;

    static string Key { get { return Settings.AppPath + @"\Profiles"; } }

    public ProfileList()
    {
        string current = "";
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key))
        {
            All.Add(k == null ? Profile.Make(false) : Profile.Parse(k.GetValue("Default") as string, "Default") ?? Profile.Make(false));
            All.Add(k == null ? Profile.Make(true) : Profile.Parse(k.GetValue("Multimedia") as string, "Multimedia") ?? Profile.Make(true));
            All[0].Name = All[0].Id;
            All[1].Name = All[1].Id;
            All[0].Media = false;
            All[1].Media = true;
            if (k != null)
            {
                var own = new List<int>();
                int n;
                foreach (string id in k.GetValueNames()) if (int.TryParse(id, out n)) own.Add(n);
                own.Sort();
                foreach (int id in own)
                {
                    Profile p = Profile.Parse(k.GetValue(id.ToString()) as string, id.ToString());
                    if (p != null) All.Add(p);
                }
                current = k.GetValue("Current") as string;
            }
        }
        Current = All.Find(p => p.Id == current) ?? All[0];
    }

    public void Save(Profile p) { using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Key)) k.SetValue(p.Id, p.ToText()); }

    public void Choose(Profile p)
    {
        Current = p;
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Key)) k.SetValue("Current", p.Id);
    }

    public void Add(Profile p)
    {
        int id = 1;
        while (All.Exists(x => x.Id == id.ToString())) id++;
        p = p.Copy(FreeName(p.Name, null), id.ToString());
        All.Add(p);
        Save(p);
        Choose(p);
    }

    public void Delete(Profile p)
    {
        if (!p.Own) return;
        All.Remove(p);
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Key)) k.DeleteValue(p.Id, false);
        if (Current == p) Choose(All[0]);
    }

    public string FreeName(string name, Profile except)
    {
        name = Profile.CleanName(name);
        string result = name;
        for (int n = 2; All.Exists(x => x != except && string.Equals(x.Name, result, StringComparison.CurrentCultureIgnoreCase)); n++)
        {
            string end = " " + n;
            result = name.Substring(0, Math.Min(name.Length, Profile.LongestName - end.Length)) + end;
        }
        return result;
    }

    public void Export(Profile p, string file) { File.WriteAllText(file, p.ToText(), Encoding.UTF8); }

    public bool Import(string file)
    {
        if (new FileInfo(file).Length > Profile.LargestFile) return false;
        Profile p = Profile.Parse(File.ReadAllText(file), "");
        if (p == null) return false;
        Add(p);
        return true;
    }
}

// The window where profiles are made and changed.
class ProfileForm : SoftForm, IFills
{
    public const int Wide = 800, High = 594;
    public const string NewItem = "+ New profile";   // the last one in the lists of profiles
    static readonly PadButton[] buttons =
    {
        PadButton.Up, PadButton.Down, PadButton.Left, PadButton.Right, PadButton.L1, PadButton.L2, PadButton.R1, PadButton.R2, PadButton.L3,
        PadButton.R3, PadButton.Cross, PadButton.Circle, PadButton.Square, PadButton.Triangle, PadButton.Create, PadButton.Options, PadButton.PS, PadButton.Touchpad, PadButton.Mute
    };

    public Func<string, bool> Ask;     // replaced in tests
    readonly float scale;
    readonly ProfileList profiles;
    readonly Action changed;
    readonly SoftPanel top, grid;
    readonly SmoothList list;
    readonly TextBox name;
    readonly SmoothButton delete, reset;
    readonly SmoothLabel note;
    readonly Dictionary<PadButton, SmoothList> lists = new Dictionary<PadButton, SmoothList>();
    readonly Dictionary<PadButton, BackButton> backs = new Dictionary<PadButton, BackButton>();
    SmoothList leftStick, rightStick;
    BackButton leftBack, rightBack;
    bool loading;

    // "changed" is called after another profile was chosen and after any change to it.
    public ProfileForm(float scale, Icon icon, ProfileList profiles, Action changed)
    {
        this.scale = scale;
        this.profiles = profiles;
        this.changed = changed;
        Ask = text => MessageBox.Show(TopLevelControl, text, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        Text = "Controller profiles";
        Icon = icon;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScroll = true;
        KeyPreview = true;
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        Font = new Font("Arial", 14 * scale, GraphicsUnit.Pixel);

        top = new SoftPanel(scale) { Area = Area.Top, Bounds = new Rectangle(S(12), S(12), S(776), S(98)) };
        Controls.Add(top);
        Label("Profile", 16, 14, 60);
        list = new SmoothList { AccessibleName = "Profile", Bounds = new Rectangle(S(80), S(14), S(190), S(30)) };
        list.SelectionChangeCommitted += delegate 
        {
            if (list.SelectedIndex == profiles.All.Count) { NewProfile(); return; }
            profiles.Choose(profiles.All[list.SelectedIndex]);
            ShowProfile();
            changed();
        };
        top.Controls.Add(list);
        Button("New profile", 282, 14, 108, delegate { NewProfile(); }).Primary = true;
        delete = Button("Delete", 398, 14, 70, delegate { DeleteProfile(); });
        Button("Import", 476, 14, 74, delegate { Import(); });
        Button("Export", 558, 14, 74, delegate { Export(); });
        reset = Button("Reset Defaults", 640, 14, 120, delegate { ResetAll(); });

        Label("Name", 16, 54, 60);
        name = new TextBox { AccessibleName = "Name of the profile", MaxLength = Profile.LongestName, BorderStyle = BorderStyle.FixedSingle, Bounds = new Rectangle(S(80), S(57), S(190), S(26)) };
        name.Leave += delegate { Rename(); };
        name.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Rename(); } };
        top.Controls.Add(name);
        note = new SmoothLabel { Ink = () => Theme.Dim, TextAlign = ContentAlignment.MiddleLeft, Bounds = new Rectangle(S(282), S(54), S(480), S(30)) };
        top.Controls.Add(note);

        grid = new SoftPanel(scale) { Bounds = new Rectangle(S(12), S(122), S(776), S(460)) };
        Controls.Add(grid);
        leftStick = Row(0, "Left stick", "Left stick", Profile.StickNames, i => profiles.Current.LeftStick = (StickUse)i, () => (int)profiles.Current.Start.LeftStick, out leftBack);
        rightStick = Row(1, "Right stick", "Right stick", Profile.StickNames, i => profiles.Current.RightStick = (StickUse)i, () => (int)profiles.Current.Start.RightStick, out rightBack);
        for (int i = 0; i < buttons.Length; i++)
        {
            PadButton b = buttons[i];
            BackButton back;
            string text = b == PadButton.Touchpad ? "Touchpad press" : b == PadButton.L3 || b == PadButton.R3 ? b + " (stick press)" : b <= PadButton.Left ? "D-pad " + b.ToString().ToLower() : b == PadButton.PS ? "PS button" : b + "";
            lists[b] = Row(i + 2, PadIcons.Name(b), text, Profile.Names, v => profiles.Current[b] = (PadAction)v, () => (int)profiles.Current.Start[b], out back);
            backs[b] = back;
        }
        grid.Controls.Add(new SmoothLabel
        {
            Text = "The same in every profile: L3 + R3 together shows the controls, holding Create goes to the next profile, and while the keyboard is open the buttons do what it shows.",
            Ink = () => Theme.Dim, Bounds = new Rectangle(S(16), S(412), S(744), S(42))
        });
        ClientSize = new Size(S(Wide), S(High));
        ColorName();
        ShowProfile();
    }

    public void Fill(int width, int height)
    {
        Rectangle r = Spread.Natural(top);
        Spread.Card(top, new Rectangle(r.X, r.Y, width - 2 * r.X, r.Height), 0);
        r = Spread.Natural(grid);
        int middle = S(392);
        // Two columns. The lists get wider.
        Spread.Card(grid, new Rectangle(r.X, r.Y, width - 2 * r.X, Math.Max(r.Height, height - r.Y - S(16))), 0, (c, at, more) =>
        {
            if (at.Width > S(600)) { at.Width += more; return at; }
            if (at.X > middle) at.X += more / 2;
            if (c is SmoothList) at.Width += more / 2;
            else if (c is BackButton) at.X += more / 2;
            return at;
        });
    }

    int S(int value) { return (int)(value * scale); }

    void Label(string text, int x, int y, int width)
    {
        top.Controls.Add(new SmoothLabel { Text = text, TextAlign = ContentAlignment.MiddleLeft, Bounds = new Rectangle(S(x), S(y), S(width), S(30)) });
    }

    SmoothButton Button(string text, int x, int y, int width, EventHandler click)
    {
        var b = new SmoothButton { Text = text, Bounds = new Rectangle(S(x), S(y), S(width), S(30)) };
        b.Click += click;
        top.Controls.Add(b);
        return b;
    }

    // One control: its picture, its name, what it does, and an arrow that puts it back.
    SmoothList Row(int index, string icon, string text, string[] choices, Action<int> set, Func<int> start, out BackButton back)
    {
        int x = 16 + index / 11 * 384, y = 14 + index % 11 * 36;
        grid.Controls.Add(new IconView(scale, icon) { Bounds = new Rectangle(S(x), S(y), S(46), S(28)) });
        grid.Controls.Add(new SmoothLabel { Text = text, TextAlign = ContentAlignment.MiddleLeft, Bounds = new Rectangle(S(x + 48), S(y), S(118), S(28)) });
        var choice = new SmoothList { AccessibleName = text, Bounds = new Rectangle(S(x + 168), S(y), S(162), S(28)) };
        choice.Items.AddRange(choices);
        choice.SelectionChangeCommitted += delegate { set(choice.SelectedIndex); Edited(); };
        grid.Controls.Add(choice);
        back = new BackButton { AccessibleName = "Default for " + text, Bounds = new Rectangle(S(x + 335), S(y + 3), S(22), S(22)), Visible = false };
        back.Click += delegate { set(start()); Edited(); };
        grid.Controls.Add(back);
        return choice;
    }

    void Edited()
    {
        profiles.Save(profiles.Current);
        ShowProfile();
        changed();
    }

    // After another profile was chosen, here or with the controller.
    public void ShowProfile()
    {
        loading = true;
        Profile p = profiles.Current;
        list.Items.Clear();
        foreach (Profile x in profiles.All) list.Items.Add(x.Name);
        list.Items.Add(NewItem);
        list.SelectedIndex = -1;
        list.SelectedIndex = profiles.All.IndexOf(p);
        name.Text = p.Name;
        name.ReadOnly = !p.Own;
        delete.Enabled = p.Own;
        note.Text = p.Own ? "Type a name and choose what each button does. Changes save by themselves." : "\"New profile\" makes your own, starting as a copy of this one. Changes save by themselves.";
        leftStick.SelectedIndex = (int)p.LeftStick;
        rightStick.SelectedIndex = (int)p.RightStick;
        leftBack.Visible = p.LeftStick != p.Start.LeftStick;
        rightBack.Visible = p.RightStick != p.Start.RightStick;
        foreach (PadButton b in buttons)
        {
            lists[b].SelectedIndex = (int)p[b];
            backs[b].Visible = p[b] != p.Start[b];
        }
        reset.Enabled = p.Changed;
        reset.Invalidate();
        delete.Invalidate();
        loading = false;
    }

    // Starts as a copy of the profile in use. The name is ready to be typed.
    public void NewProfile()
    {
        Rename();
        profiles.Add(profiles.Current.Copy("My profile", ""));
        ShowProfile();
        changed();
        name.Focus();
        name.SelectAll();
    }

    void Rename()
    {
        Profile p = profiles.Current;
        if (loading || !p.Own || name.Text == p.Name) return;
        p.Name = profiles.FreeName(name.Text, p);
        Edited();
    }

    void DeleteProfile()
    {
        if (!profiles.Current.Own || !Ask("Delete the profile \"" + profiles.Current.Name + "\"? This cannot be undone.")) return;
        profiles.Delete(profiles.Current);
        ShowProfile();
        changed();
    }

    void ResetAll()
    {
        if (!profiles.Current.Changed || !Ask("Put all controls of \"" + profiles.Current.Name + "\" back to their defaults?")) return;
        profiles.Current.Reset();
        Edited();
    }

    void Export()
    {
        Rename();
        string file = profiles.Current.Name;
        foreach (char c in Path.GetInvalidFileNameChars()) file = file.Replace(c, '_');
        using (var d = new SaveFileDialog { Title = "Export profile", FileName = file, DefaultExt = "padprofile", Filter = "Controller profile|*.padprofile" })
            if (d.ShowDialog(TopLevelControl) == DialogResult.OK) Try(() => { profiles.Export(profiles.Current, d.FileName); return true; }, "The profile could not be saved there.");
    }

    void Import()
    {
        using (var d = new OpenFileDialog { Title = "Import profile", Filter = "Controller profile|*.padprofile|All files|*.*" })
            if (d.ShowDialog(TopLevelControl) == DialogResult.OK && Try(() => profiles.Import(d.FileName), "This file is not a controller profile.")) { ShowProfile(); changed(); }
    }

    bool Try(Func<bool> work, string problem)
    {
        try { if (work()) return true; }
        catch (IOException e) { problem += "\n" + e.Message; }
        catch (UnauthorizedAccessException e) { problem += "\n" + e.Message; }
        MessageBox.Show(TopLevelControl, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        return false;
    }

    void ColorName() { using (Theme.In(name)) { name.BackColor = Theme.Control; name.ForeColor = Theme.Text; } }
    protected override void ThemeChanged() { base.ThemeChanged(); if (name != null) ColorName(); }

    protected override void OnFormClosing(FormClosingEventArgs e) { Rename(); base.OnFormClosing(e); }
}

// The picture of one button.
class IconView : Control
{
    readonly float scale;
    readonly string icon;

    public IconView(float scale, string icon)
    {
        this.scale = scale;
        this.icon = icon;
        TabStop = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    protected override void OnPaintBackground(PaintEventArgs e) { if (Theme.CardsFade) Theme.PaintBehind(e.Graphics, this); else base.OnPaintBackground(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        using (Theme.In(this))
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TextRenderingHint = TextRenderingHint.AntiAlias;
            e.Graphics.ScaleTransform(scale, scale);
            PadIcons.Draw(e.Graphics, icon, 0, 1);
        }
    }
}

// A round arrow: back to the default.
class BackButton : HelpButton
{
    protected override void DrawSymbol(Graphics g, Brush ink)
    {
        float h = Height, r = h * 0.2f, c = (h - 1) / 2;
        using (var pen = new Pen(ink, h / 13f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            g.DrawArc(pen, c - r, c - r, 2 * r, 2 * r, 200, -290);
            float x = c - r * 0.94f, y = c + r * 0.34f - r * 0.68f;
            g.DrawLines(pen, new[] { new PointF(x - r * 0.1f, y - r * 0.95f), new PointF(x, y), new PointF(x + r * 0.95f, y - r * 0.1f) });
        }
    }
}
