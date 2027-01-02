// Plays, pauses, skips and seeks by asking the player itself through Windows (the same way the media buttons of Windows do).
// Nothing is clicked or typed, so a page with invisible links over its video cannot catch it.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;
using Windows.Foundation;
using Windows.Media.Control;
using Cursor = System.Windows.Forms.Cursor;
using Point = System.Drawing.Point;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Playback = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

// Spotify has no key for its full screen, so its own button is pressed, the way a screen reader does it.
// The pointer does not move. The names are those of the English Spotify.
static class SpotifyView
{
    // Opens full screen, or leaves it.
    public static bool Switch(IntPtr window)
    {
        AutomationElement app = AutomationElement.FromHandle(window);
        // A Spotify that was just started only lists its buttons after it was asked once.
        for (int i = 0; i < 12; i++)
        {
            if (Press(app, "Exit full screen") || Press(app, "Enter full screen")) return true;
            Thread.Sleep(150);
        }
        return false;
    }

    // Plays or pauses with its own button. For a Spotify that has not played anything yet, which Windows does not list as a player.
    public static bool Play(IntPtr window)
    {
        AutomationElement app = AutomationElement.FromHandle(window), best = null;
        var box = app.Current.BoundingRectangle;
        double lowest = 0;
        foreach (string name in new[] { "Play", "Pause" })
            foreach (AutomationElement button in app.FindAll(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button), new PropertyCondition(AutomationElement.NameProperty, name), new PropertyCondition(AutomationElement.IsOffscreenProperty, false))))
            {
                // The one of the player: at the bottom, in the middle. Lists have some too.
                var at = button.Current.BoundingRectangle;
                if (Math.Abs(at.Left + at.Width / 2 - box.Left - box.Width / 2) > box.Width * 0.06 || at.Top < box.Bottom - box.Height * 0.2 || at.Top <= lowest) continue;
                lowest = at.Top;
                best = button;
            }
        object press;
        if (best == null || !best.TryGetCurrentPattern(InvokePattern.Pattern, out press)) return false;
        ((InvokePattern)press).Invoke();
        return true;
    }

    // There can be two: one in the large Now Playing view, which goes back to that view afterwards, and one at the bottom right.
    static bool Press(AutomationElement app, string name)
    {
        object press;
        AutomationElement other = null;
        foreach (AutomationElement button in app.FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button), new PropertyCondition(AutomationElement.NameProperty, name, PropertyConditionFlags.IgnoreCase))))
        {
            if (!button.TryGetCurrentPattern(InvokePattern.Pattern, out press)) { other = button; continue; }
            ((InvokePattern)press).Invoke();
            return true;
        }
        if (other == null || !other.TryGetCurrentPattern(TogglePattern.Pattern, out press)) return false;
        ((TogglePattern)press).Toggle();
        return true;
    }
}

// The player on the page that a web browser shows. Its own full screen button is pressed, so the page needs no click first.
static class PageView
{
    static readonly Regex names = new Regex(@"^\W*((enter|exit|toggle|view|leave|open|close|non|go) ?-?)*(full ?-?screen)|цял екран", RegexOptions.IgnoreCase);

    static readonly Regex start = new Regex(@"^\W*(play|play video|пусни|възпроизвеждане)\W*$", RegexOptions.IgnoreCase);

    public static bool HasPlayer(IntPtr window)
    {
        try { return Button(window) != null; }
        catch (Exception) { return false; }   // it was just closed
    }

    // A film that has not been started yet: the page only shows a large play button, and Windows does not know the player.
    public static bool Start(IntPtr window)
    {
        AutomationElement best = null;
        double largest = 0;
        foreach (AutomationElement b in Buttons(window))
        {
            if (names.IsMatch(b.Cached.Name)) return false;   // it has its other buttons, so it was started
            var at = b.Cached.BoundingRectangle;
            if (!start.IsMatch(b.Cached.Name) || b.Cached.IsOffscreen || at.IsEmpty || at.Height < 44 || at.Width * at.Height <= largest) continue;
            largest = at.Width * at.Height;
            best = b;
        }
        return best != null && Press(best);
    }

    public static bool Press(IntPtr window)
    {
        AutomationElement button = Button(window);
        return button != null && Press(button);
    }

    static bool Press(AutomationElement button)
    {
        object press;
        if (button.TryGetCurrentPattern(InvokePattern.Pattern, out press)) ((InvokePattern)press).Invoke();
        else if (button.TryGetCurrentPattern(TogglePattern.Pattern, out press)) ((TogglePattern)press).Toggle();
        else return false;
        return true;
    }

    // While a film plays, its buttons are hidden until the pointer moves over it. So the pointer goes there for a moment and comes back.
    public static bool ShowAndPress(IntPtr window)
    {
        AutomationElement player = Player(window);
        if (player == null) return false;
        var at = player.Current.BoundingRectangle;
        Point before = Cursor.Position;
        bool over = at.Contains(before.X, before.Y), done = false;
        Point middle = over ? before : new Point((int)(at.Left + at.Width / 2), (int)(at.Top + at.Height / 2));
        for (int i = 0; i < 12 && !done; i++)
        {
            Cursor.Position = new Point(middle.X + (i % 2 == 0 ? 3 : 0), middle.Y);
            Thread.Sleep(50);
            done = Press(window);
        }
        Cursor.Position = before;
        if (!done) player.SetFocus();   // so the F key reaches it
        return done;
    }

    // The players on many pages are a page inside the page.
    static AutomationElement Player(IntPtr window)
    {
        AutomationElement best = null;
        double largest = 0;
        bool first = true;
        foreach (AutomationElement page in AutomationElement.FromHandle(window).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document)))
        {
            var at = page.Current.BoundingRectangle;
            bool outer = first;
            first = false;
            if (outer) { best = page; continue; }   // only if there is no other
            if (at.IsEmpty || page.Current.IsOffscreen || at.Height < 150 || at.Width * at.Height < largest) continue;
            largest = at.Width * at.Height;
            best = page;
        }
        return best;
    }

    static AutomationElement Button(IntPtr window)
    {
        foreach (AutomationElement b in Buttons(window)) if (names.IsMatch(b.Cached.Name)) return b;
        return null;
    }

    // Only inside the page: the browser has buttons of its own.
    static IEnumerable<AutomationElement> Buttons(IntPtr window)
    {
        AutomationElement page = AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));
        if (page == null) return new AutomationElement[0];
        var ask = new CacheRequest();
        ask.Add(AutomationElement.NameProperty);
        ask.Add(AutomationElement.BoundingRectangleProperty);
        ask.Add(AutomationElement.IsOffscreenProperty);
        using (ask.Activate()) return page.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)).Cast<AutomationElement>();
    }
}

// Needs Windows 10 1809. On older ones using this class throws, and the caller sends the media keys instead.
static class Media
{
    static readonly object one = new object();
    static GlobalSystemMediaTransportControlsSessionManager manager;
    static string last;             // the player used last, so the same button also starts it again
    static DateTime lastTime, soughtAt;
    static TimeSpan sought;

    // The player that the buttons are for. Null = no player has told Windows about itself.
    public static string Target(string front, Func<bool> shown, bool onlyPlaying = false)
    {
        lock (one)
        {
            if (manager == null) manager = Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
            Session s = Choose(manager.GetSessions(), front, shown);
            return s == null || onlyPlaying && s.GetPlaybackInfo().PlaybackStatus != Playback.Playing ? null : s.SourceAppUserModelId;
        }
    }

    // "front" is the program in front, and "shown" tells if it has a player on screen: a browser can also have one in another tab.
    public static bool IsPlaying(string front)
    {
        lock (one)
        {
            if (manager == null) manager = Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
            return manager.GetSessions().Any(s => Belongs(s.SourceAppUserModelId, front) && s.GetPlaybackInfo().PlaybackStatus == Playback.Playing);
        }
    }

    // False = no player has told Windows about itself.
    public static bool Do(PadAction action, string front, Func<bool> shown)
    {
        lock (one)
        {
            if (manager == null) manager = Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
            Session s = Choose(manager.GetSessions(), front, shown);
            if (s == null) return false;
            var info = s.GetPlaybackInfo();
            if (s.SourceAppUserModelId != last) soughtAt = DateTime.MinValue;
            last = s.SourceAppUserModelId;
            lastTime = DateTime.UtcNow;
            switch (action)
            {
                case PadAction.PlayPause: return Wait(info.PlaybackStatus == Playback.Playing ? s.TryPauseAsync() : s.TryPlayAsync()) || Wait(s.TryTogglePlayPauseAsync());
                case PadAction.Next: if (info.Controls.IsNextEnabled) Wait(s.TrySkipNextAsync()); return true;
                case PadAction.Previous: if (info.Controls.IsPreviousEnabled) Wait(s.TrySkipPreviousAsync()); return true;
            }
            return info.Controls.IsPlaybackPositionEnabled && Seek(s, info.PlaybackStatus == Playback.Playing, action == PadAction.Forward10 ? 10 : -10);
        }
    }

    // First the program in front, then what is playing, then what was used last.
    static Session Choose(IEnumerable<Session> all, string front, Func<bool> shown)
    {
        List<Session> playing = all.Where(s => s.GetPlaybackInfo().PlaybackStatus == Playback.Playing).ToList();
        Session current = manager.GetCurrentSession();
        string now = current == null ? "" : current.SourceAppUserModelId;
        bool recent = (DateTime.UtcNow - lastTime).TotalMinutes < 30;
        Session mine = recent ? all.FirstOrDefault(s => s.SourceAppUserModelId == last) : null;
        Session own = playing.Find(s => Belongs(s.SourceAppUserModelId, front)) ?? all.FirstOrDefault(s => Belongs(s.SourceAppUserModelId, front));
        // A page without a player in front does not count, while music is playing behind it.
        if (own != null && (playing.Count == 0 || playing.Contains(own) || own == mine || shown())) return own;
        if (playing.Count > 0) return playing.Find(s => s.SourceAppUserModelId == now) ?? playing[0];
        return mine ?? current ?? all.FirstOrDefault();
    }

    public static bool Belongs(string id, string program)
    {
        if (program == "") return false;
        return id.IndexOf(program, StringComparison.OrdinalIgnoreCase) >= 0 || program == "firefox" && Regex.IsMatch(id, "^[0-9A-F]{15,16}$");   // Firefox uses a number
    }

    static bool Seek(Session s, bool playing, int seconds)
    {
        var line = s.GetTimelineProperties();
        if (line.EndTime <= line.StartTime) return false;
        TimeSpan at = line.Position;
        if (playing) at += DateTimeOffset.UtcNow - line.LastUpdatedTime;
        if ((DateTime.UtcNow - soughtAt).TotalSeconds < 1.5) at = sought;   // the player needs a moment to report its new place
        at += TimeSpan.FromSeconds(seconds);
        if (at > line.EndTime - TimeSpan.FromSeconds(1)) at = line.EndTime - TimeSpan.FromSeconds(1);
        if (at < line.StartTime) at = line.StartTime;
        sought = at;
        soughtAt = DateTime.UtcNow;
        return Wait(s.TryChangePlaybackPositionAsync(at.Ticks));
    }

    static T Wait<T>(IAsyncOperation<T> work)
    {
        for (int i = 0; i < 300 && work.Status == AsyncStatus.Started; i++) Thread.Sleep(5);
        return work.Status == AsyncStatus.Completed ? work.GetResults() : default(T);
    }
}
