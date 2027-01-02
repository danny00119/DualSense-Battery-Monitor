// "Use controller as mouse": moves the pointer, clicks, scrolls and types with the keyboard in Keyboard.cs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Win32;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// Turns controller input into mouse and keyboard actions. What the actions do is left to the class below.
abstract class PadMapper
{
    const double DeadZone = 0.15, PixelsPerSecond = 1500, NotchesPerSecond = 14;
    const double TriggerSlowest = 1, TriggerFastest = 30;   // scroll notches per second
    const int TriggerSlack = 12;
    const double RepeatDelay = 0.4, RepeatEvery = 0.06, KeyRepeatEvery = 0.12, DeleteRepeatEvery = 0.07, SizeRepeatEvery = 0.08;
    const double StickClickWait = 0.12;   // R3 is a middle click, unless L3 is pressed in right after it

    // Touchpad. It is 1920 units wide and 1080 high.
    const int TapSlack = 20, ClickSlack = 40;      // how far a finger may slide and still count as a tap or a press
    const double TapTime = 0.25, TapDragWait = 0.18;
    const int GestureStart = 40, UnitsPerNotch = 70;
    enum Gesture { None, Scroll, Zoom }

    const double ButtonScroll = 10, SeekRepeatEvery = 0.3;
    const double HoldTime = 0.5;          // Create goes to the next profile when it is held this long
    const int BothSticks = 1 << (int)PadButton.L3 | 1 << (int)PadButton.R3;

    static readonly Dictionary<PadAction, ushort> keys = new Dictionary<PadAction, ushort>
    {
        { PadAction.Up, 0x26 }, { PadAction.Down, 0x28 }, { PadAction.Left, 0x25 }, { PadAction.Right, 0x27 }, { PadAction.LeftOrBack, 0x25 }, { PadAction.RightOrForward, 0x27 },
        { PadAction.Backspace, 0x08 }, { PadAction.Enter, 0x0D }, { PadAction.Escape, 0x1B }, { PadAction.Space, 0x20 }, { PadAction.Tab, 0x09 },
        { PadAction.Back, 0xA6 }, { PadAction.Forward, 0xA7 }, { PadAction.VolumeUp, 0xAF }, { PadAction.VolumeDown, 0xAE }, { PadAction.MuteSound, 0xAD }
    };

    protected enum MouseKey { Left, Right, Middle }
    protected abstract void Move(int x, int y);
    protected abstract void Scroll(int notches, bool sideways);
    protected abstract void Zoom(int steps);
    protected abstract void Press(MouseKey button, bool down);
    protected abstract void Tap(ushort key);
    protected abstract void TapWith(ushort held, ushort key);   // such as Alt + Tab
    protected abstract void UseMedia(PadAction action);
    protected virtual void OpenSwitcher() { }              // Windows' list of the open apps, which stays open until one is chosen
    protected virtual bool SwitcherOpen() { return false; }
    protected virtual void UseFullScreen() { Tap(0x46); }   // F, the key that players on websites use
    protected abstract void NextProfile();
    protected abstract void ToggleKeyboard();
    protected virtual void UsedMedia(PadAction action) { }   // a button was pressed in a multimedia profile
    protected abstract bool KeyboardOpen();
    protected abstract void UseKeyboard(KeyAction action);
    protected abstract bool GoInBrowser(bool forward);   // false = the app in front is not a browser
    protected abstract void ToggleSettings();
    protected abstract void NextPointerSize();
    protected abstract void NextZoom();
    protected abstract void ToggleOverlay();
    protected abstract void ResizeList(int direction);   // 1 = larger, -1 = smaller

    public MouseSpeed Speed = new MouseSpeed();
    public volatile Profile Map = Profile.Make(false);

    public volatile bool ListShown;
    bool sticksDone, wentOnce, typing, stickLocked;
    int typedBefore, stickWay;     // while typing: the buttons before, and where the left stick points
    KeyAction? typeRepeating;
    double typeTime;
    readonly bool[] holdWaiting = new bool[2];   // PS, Create
    readonly double[] holdTime = new double[2];
    readonly bool[] stickWaiting = new bool[2], stickHeld = new bool[2];   // L3, R3
    readonly double[] stickTime = new double[2];
    int rawBefore;
    double sizeTime;

    bool leftDown, rightDown, middleDown;
    double moveX, moveY, scrollX, scrollY, repeatTime;
    int ignored = -1;          // buttons that were already held when input started; they count once released
    int before;
    PadButton? repeating;

    readonly bool[] wasTouching = new bool[2];
    readonly Point[] lastTouch = new Point[2], touchStart = new Point[2];
    int mostFingers;           // in the current touch; 0 = not touching
    bool touchMoved, touchClicked, tapHeld, tapDrag, tapAgain, rightTap;
    double touchTime, tapLeft, touchScrollX, touchScrollY, zoom, lastApart;
    Gesture gesture;

    // Lets go of everything, for example when the controller disconnects in the middle of a drag.
    public void Release()
    {
        if (leftDown) Press(MouseKey.Left, false);
        if (rightDown) Press(MouseKey.Right, false);
        if (middleDown) Press(MouseKey.Middle, false);
        leftDown = rightDown = middleDown = tapHeld = tapDrag = tapAgain = rightTap = wasTouching[0] = wasTouching[1] = false;
        stickWaiting[0] = stickWaiting[1] = stickHeld[0] = stickHeld[1] = typing = holdWaiting[0] = holdWaiting[1] = false;
        mostFingers = 0;
        moveX = moveY = scrollX = scrollY = 0;
        repeating = null;
        picking = false;
        ignored = -1;
        before = rawBefore = 0;
    }

    public void Step(PadState s, double seconds)
    {
        Profile map = Map;
        if (typing != KeyboardOpen())
        {
            // The buttons do something else now, so the ones that are held only count once they are let go.
            typing = !typing;
            ignored = s.Buttons;
            stickLocked = true;
            typedBefore = stickWay = 0;
            typeRepeating = null;
            repeating = null;
            stickWaiting[0] = stickWaiting[1] = holdWaiting[0] = holdWaiting[1] = false;
        }
        ignored &= s.Buttons;
        int now = s.Buttons & ~ignored, pressed = now & ~rawBefore;
        rawBefore = now;

        // Both sticks pressed in together show or hide the list.
        if ((now & BothSticks) == BothSticks)
        {
            if (!sticksDone) ToggleOverlay();
            sticksDone = true;
            stickWaiting[0] = stickWaiting[1] = stickHeld[0] = stickHeld[1] = false;
            before &= ~BothSticks;
            StepClicks(map, before);
            return;
        }
        sticksDone = false;
        bool rightStickIn = Has(now, PadButton.R3), leftStickIn = Has(now, PadButton.L3);
        now = StickButton(0, PadButton.L3, now, pressed, seconds);
        now = StickButton(1, PadButton.R3, now, pressed, seconds);
        now = ProfileButton(0, PadButton.PS, now, pressed, seconds);
        now = ProfileButton(1, PadButton.Create, now, pressed, seconds);   // also without PS, because Steam reacts to that one

        pressed = now & ~before;
        before = now;

        // Up and down change the size of the list while it is on screen, instead of what they do otherwise.
        const int UpDown = 1 << (int)PadButton.Up | 1 << (int)PadButton.Down;
        if (ListShown && !typing)
        {
            StepSize(now & UpDown, pressed & UpDown, seconds);
            now &= ~UpDown;
            pressed &= ~UpDown;
        }

        if (typing)
        {
            const int Others = 1 << (int)PadButton.PS | 1 << (int)PadButton.Mute | 1 << (int)PadButton.Touchpad;   // these keep what they do
            StepTyping(s, now & ~Others, seconds);
            now &= Others;
            pressed &= Others;
        }

        if (picking) StepPicking(s, map, ref now, ref pressed, seconds);

        StepTouchpad(s, Has(now, PadButton.Touchpad), Has(pressed, PadButton.Touchpad), seconds);
        StepClicks(map, now);
        StepActions(map, now, pressed, seconds);

        double scrollingX = 0, scrollingY = 0;
        if (!typing) UseStick(map.LeftStick, s.LX, s.LY, leftStickIn, seconds, ref scrollingX, ref scrollingY);
        UseStick(map.RightStick, s.RX, s.RY, rightStickIn, seconds, ref scrollingX, ref scrollingY);
        int dx = Whole(ref moveX), dy = Whole(ref moveY);
        if (dx != 0 || dy != 0) Move(dx, dy);

        for (int i = 0; i < Profile.Buttons; i++)
        {
            int way = map.Actions[i] == PadAction.ScrollUp ? 1 : map.Actions[i] == PadAction.ScrollDown ? -1 : 0;
            if (way == 0) continue;
            scrollingY += way * (typing && !Has(now, (PadButton)i) ? 0 : (PadButton)i == PadButton.L2 ? Trigger(s.L2) : (PadButton)i == PadButton.R2 ? Trigger(s.R2) : Has(now, (PadButton)i) ? ButtonScroll : 0);
        }
        if (scrollingX == 0 && scrollingY == 0) scrollX = scrollY = 0;
        scrollY += scrollingY * seconds * Speed.Scroll / 100;
        scrollX += scrollingX * seconds * Speed.Scroll / 100;
        int notches = Whole(ref scrollY), side = Whole(ref scrollX);
        if (notches != 0) Scroll(notches, false);
        if (side != 0) Scroll(side, true);
    }

    void UseStick(StickUse use, byte rawX, byte rawY, bool pressedIn, double seconds, ref double scrollingX, ref double scrollingY)
    {
        double x, y;
        Stick(rawX, rawY, out x, out y);
        if (use == StickUse.Pointer)
        {
            moveX += x * PixelsPerSecond * seconds * Speed.Stick / 100;
            moveY += y * PixelsPerSecond * seconds * Speed.Stick / 100;
        }
        else if (use == StickUse.Scroll && !pressedIn)   // pressing the stick in also tilts it a little
        {
            // Only the stronger direction, so scrolling down does not drift sideways.
            if (Math.Abs(y) >= Math.Abs(x)) scrollingY -= y * NotchesPerSecond; else scrollingX += x * NotchesPerSecond;
        }
    }

    // Mouse buttons are held for as long as the buttons on the controller.
    void StepClicks(Profile map, int now)
    {
        bool left = tapHeld, right = rightTap, middle = false;
        for (int i = 0; i < Profile.Buttons; i++)
        {
            if (!Has(now, (PadButton)i)) continue;
            left |= map.Actions[i] == PadAction.LeftClick;
            right |= map.Actions[i] == PadAction.RightClick;
            middle |= map.Actions[i] == PadAction.MiddleClick;
        }
        if (left != leftDown) Press(MouseKey.Left, leftDown = left);
        if (right != rightDown) Press(MouseKey.Right, rightDown = right);
        if (middle != middleDown) Press(MouseKey.Middle, middleDown = middle);
    }

    // Notches per second: slow for a light press, fast when pressed all the way.
    static double Trigger(byte raw)
    {
        if (raw <= TriggerSlack) return 0;
        double pressure = (raw - TriggerSlack) / (255.0 - TriggerSlack);
        return TriggerSlowest + (TriggerFastest - TriggerSlowest) * pressure * pressure;
    }

    // A stick that is pressed in counts a moment later, unless the other one is pressed in too.
    int StickButton(int stick, PadButton b, int now, int pressed, double seconds)
    {
        bool down = Has(now, b), counts = false;
        if (Has(pressed, b)) { stickWaiting[stick] = true; stickTime[stick] = 0; }
        else if (stickWaiting[stick])
        {
            stickTime[stick] += seconds;
            if (!down) { stickWaiting[stick] = false; counts = true; }   // a short press: once
            else if (stickTime[stick] >= StickClickWait) { stickWaiting[stick] = false; stickHeld[stick] = true; }
        }
        if (!down) stickHeld[stick] = false;
        return counts || stickHeld[stick] ? now | 1 << (int)b : now & ~(1 << (int)b);
    }

    // Holding Create goes to the next profile, and holding PS does nothing here, because it turns the controller off.
    // So a short press only counts when it is let go.
    int ProfileButton(int which, PadButton b, int now, int pressed, double seconds)
    {
        int bit = 1 << (int)b;
        bool counts = false;
        if ((pressed & bit) != 0) { holdWaiting[which] = true; holdTime[which] = 0; }
        else if (holdWaiting[which])
        {
            holdTime[which] += seconds;
            if ((now & bit) == 0) { holdWaiting[which] = false; counts = true; }
            else if (holdTime[which] >= HoldTime) { holdWaiting[which] = false; if (b == PadButton.Create) NextProfile(); }
        }
        return counts ? now | bit : now & ~bit;
    }

    const double PickWait = 2.5, SwitcherWait = 1;   // seconds without input until the marked app is opened; for the list to appear
    bool picking, pickSeen;
    double pickTime;
    int pickLater;      // presses that came before the list was there

    // While the list of open apps is on screen: the same button goes to the next app, the D-pad moves, Cross opens, Circle cancels.
    // Left alone for a moment, the marked app opens by itself. The pointer works too, so an app can also be clicked.
    void StepPicking(PadState s, Profile map, ref int now, ref int pressed, double seconds)
    {
        bool open = SwitcherOpen();
        pickTime += seconds;
        if (!open && (pickSeen || pickTime > SwitcherWait))
        {
            picking = false;
            ignored |= now;   // what is still held counts again once it is let go
            now = pressed = 0;
            return;
        }
        int next = 0, click = 0;
        for (int i = 0; i < Profile.Buttons; i++)
        {
            if (map.Actions[i] == PadAction.LastWindow) next |= 1 << i;
            if (map.Actions[i] == PadAction.LeftClick && i > (int)PadButton.Left && i != (int)PadButton.Cross && i != (int)PadButton.Circle) click |= 1 << i;
        }
        if ((pressed & next) != 0) pickLater++;
        if (open)
        {
            pickSeen = true;
            double x, y;
            Stick(s.LX, s.LY, out x, out y);
            if (now != 0 || x != 0 || y != 0 || s.Touching[0]) pickTime = 0;
            for (; pickLater > 0; pickLater--) Tap(0x09);
            for (PadButton b = PadButton.Up; b <= PadButton.Left; b++)
                if (Has(pressed, b) && (next & 1 << (int)b) == 0) Tap((ushort)(b == PadButton.Up ? 0x26 : b == PadButton.Down ? 0x28 : b == PadButton.Left ? 0x25 : 0x27));
            if (Has(pressed, PadButton.Circle) && !Has(next, PadButton.Circle)) Tap(0x1B);
            else if (Has(pressed, PadButton.Cross) && !Has(next, PadButton.Cross) || pickTime >= PickWait) { Tap(0x0D); pickTime = 0; }
        }
        now &= click;
        pressed &= click;
    }

    void StepSize(int now, int pressed, double seconds)
    {
        if (now == 0) return;
        if (pressed != 0) sizeTime = -RepeatDelay;
        else
        {
            sizeTime += seconds;
            if (sizeTime < 0) return;
            sizeTime -= SizeRepeatEvery;
        }
        ResizeList(Has(now, PadButton.Up) ? 1 : -1);
    }

    void StepActions(Profile map, int now, int pressed, double seconds)
    {
        for (int i = 0; i < Profile.Buttons; i++)
        {
            var b = (PadButton)i;
            if (!Has(pressed, b)) continue;
            wentOnce = false;
            Do(map.Actions[i]);
            if (map.Media) UsedMedia(map.Actions[i]);
            repeating = Repeats(map.Actions[i]) && !wentOnce ? b : (PadButton?)null;
            repeatTime = -RepeatDelay;
        }
        if (pressed != 0 || repeating == null) return;
        PadButton r = repeating.Value;
        if (!Has(now, r)) { repeating = null; return; }
        repeatTime += seconds;
        if (repeatTime < 0) return;
        Do(map[r]);
        if (map.Media) UsedMedia(map[r]);
        repeatTime -= map[r] == PadAction.Back10 || map[r] == PadAction.Forward10 ? SeekRepeatEvery : RepeatEvery;
    }

    static bool Repeats(PadAction a)
    {
        return a >= PadAction.Up && a <= PadAction.RightOrForward || a == PadAction.Backspace || a == PadAction.VolumeUp || a == PadAction.VolumeDown || a == PadAction.Back10 || a == PadAction.Forward10;
    }

    static readonly Dictionary<PadButton, KeyAction> typingKeys = new Dictionary<PadButton, KeyAction>
    {
        { PadButton.Left, KeyAction.Left }, { PadButton.Right, KeyAction.Right }, { PadButton.Up, KeyAction.Up }, { PadButton.Down, KeyAction.Down },
        { PadButton.Cross, KeyAction.Press }, { PadButton.Square, KeyAction.Backspace }, { PadButton.Triangle, KeyAction.Space }, { PadButton.Circle, KeyAction.Close },
        { PadButton.L1, KeyAction.CaretLeft }, { PadButton.R1, KeyAction.CaretRight }, { PadButton.L2, KeyAction.Shift }, { PadButton.R2, KeyAction.Enter },
        { PadButton.Options, KeyAction.Enter }, { PadButton.L3, KeyAction.Symbols }, { PadButton.R3, KeyAction.Sound }, { PadButton.Create, KeyAction.Language }
    };

    // While the keyboard is open, in every profile. The left stick chooses keys like the D-pad.
    void StepTyping(PadState s, int now, double seconds)
    {
        now |= StickWay(s);
        int pressed = now & ~typedBefore;
        typedBefore = now;
        foreach (var k in typingKeys)
        {
            if (!Has(pressed, k.Key)) continue;
            UseKeyboard(k.Value);
            typeRepeating = k.Value <= KeyAction.Down || k.Value == KeyAction.Backspace || k.Value == KeyAction.CaretLeft || k.Value == KeyAction.CaretRight ? k.Value : (KeyAction?)null;
            typeTime = -RepeatDelay;
        }
        if (pressed != 0 || typeRepeating == null) return;
        bool held = false;
        foreach (var k in typingKeys) held |= k.Value == typeRepeating && Has(now, k.Key);
        if (!held) { typeRepeating = null; return; }
        typeTime += seconds;
        if (typeTime < 0) return;
        UseKeyboard(typeRepeating.Value);
        typeTime -= typeRepeating == KeyAction.Backspace ? DeleteRepeatEvery : KeyRepeatEvery;
    }

    // The D-pad button that the left stick stands for, or 0. It has to come back further than it went out, so it does not flicker.
    int StickWay(PadState s)
    {
        double x = (s.LX - 127.5) / 127.5, y = (s.LY - 127.5) / 127.5, far = Math.Max(Math.Abs(x), Math.Abs(y));
        if (far < 0.35) { stickLocked = false; return stickWay = 0; }
        if (stickLocked || far < 0.6) return stickWay;
        bool flat = stickWay == (1 << (int)PadButton.Left) || stickWay == (1 << (int)PadButton.Right);
        bool sideways = Math.Abs(x) * (flat ? 1.3 : stickWay != 0 ? 0.77 : 1) > Math.Abs(y);
        return stickWay = 1 << (int)(sideways ? x < 0 ? PadButton.Left : PadButton.Right : y < 0 ? PadButton.Up : PadButton.Down);
    }

    void Do(PadAction action)
    {
        switch (action)
        {
            case PadAction.PlayPause: case PadAction.Next: case PadAction.Previous: case PadAction.Back10: case PadAction.Forward10: UseMedia(action); break;
            case PadAction.FullScreen: UseFullScreen(); break;
            case PadAction.Keyboard: ToggleKeyboard(); break;
            case PadAction.Settings: ToggleSettings(); break;
            case PadAction.PointerSize: NextPointerSize(); break;
            case PadAction.Zoom: NextZoom(); break;
            case PadAction.LastWindow: OpenSwitcher(); picking = true; pickSeen = false; pickTime = 0; pickLater = 0; break;
            case PadAction.Desktop: TapWith(0x5B, 0x44); break;      // Windows + D
            case PadAction.LeftOrBack: case PadAction.RightOrForward:
                if (GoInBrowser(action == PadAction.RightOrForward)) wentOnce = true;   // one page per press, however long it is held
                else Tap(keys[action]);
                break;
            default:
                ushort key;
                if (keys.TryGetValue(action, out key)) Tap(key);
                break;
        }
    }

    // Works like a laptop touchpad. One finger moves, two fingers scroll or pinch, and short touches are clicks.
    void StepTouchpad(PadState s, bool clicked, bool justClicked, double seconds)
    {
        int fingers = (s.Touching[0] ? 1 : 0) + (s.Touching[1] ? 1 : 0);
        rightTap = false;
        if (tapAgain) { tapAgain = false; tapHeld = true; tapLeft = TapDragWait; }

        if (fingers == 0)
        {
            if (mostFingers > 0) EndTouch();
            else if (tapHeld && (tapLeft -= seconds) <= 0) tapHeld = false;
            wasTouching[0] = wasTouching[1] = false;
            return;
        }

        if (mostFingers == 0)   // a new touch
        {
            touchTime = 0;
            touchMoved = touchClicked = false;
            gesture = Gesture.None;
            tapDrag = tapHeld;   // tap, then touch again and slide: drag
        }
        mostFingers = Math.Max(mostFingers, fingers);
        if (mostFingers > 1) tapHeld = tapDrag = false;
        touchTime += seconds;
        touchClicked |= clicked;

        var step = new Point[2];
        for (int i = 0; i < 2; i++)
        {
            if (!s.Touching[i]) { wasTouching[i] = false; continue; }
            if (!wasTouching[i]) { lastTouch[i] = touchStart[i] = s.Touch[i]; wasTouching[i] = true; }
            if (justClicked) touchStart[i] = s.Touch[i];
            step[i] = new Point(s.Touch[i].X - lastTouch[i].X, s.Touch[i].Y - lastTouch[i].Y);
            lastTouch[i] = s.Touch[i];
        }
        if (justClicked) touchMoved = false;

        // A finger that only rests, taps or presses wobbles a little, so nothing moves until it really slides.
        if (!touchMoved)
        {
            touchMoved = Slid(0, clicked ? ClickSlack : TapSlack) || Slid(1, clicked ? ClickSlack : TapSlack);
            return;
        }

        if (clicked || mostFingers == 1)
        {
            // While pressing with one finger, another one can do the dragging.
            Point d = Length(step[0]) >= Length(step[1]) ? step[0] : step[1];
            moveX += d.X * Speed.Touchpad / 100.0;
            moveY += d.Y * Speed.Touchpad / 100.0;
        }
        else if (fingers == 2 && !touchClicked) StepTwoFingers(step);
        // One finger left after a two-finger gesture: ignored, so lifting them unevenly does not move the pointer.
    }

    void StepTwoFingers(Point[] step)
    {
        double apart = Distance(lastTouch[0], lastTouch[1]);
        if (gesture == Gesture.None)
        {
            double pinch = Math.Abs(apart - Distance(touchStart[0], touchStart[1]));
            double slide = Distance(Middle(lastTouch), Middle(touchStart));
            if (Math.Max(pinch, slide) < GestureStart) return;
            gesture = pinch > slide ? Gesture.Zoom : Gesture.Scroll;
            lastApart = apart;
            touchScrollX = touchScrollY = zoom = 0;
            return;
        }
        if (gesture == Gesture.Zoom)
        {
            zoom += (apart - lastApart) / UnitsPerNotch;
            lastApart = apart;
            int steps = Whole(ref zoom);
            if (steps != 0) Zoom(steps);
            return;
        }
        // The page follows the fingers, as Windows touchpads do by default.
        double x = (step[0].X + step[1].X) / 2.0, y = (step[0].Y + step[1].Y) / 2.0;
        double perNotch = UnitsPerNotch * 100.0 / Speed.Scroll;
        if (Math.Abs(y) >= Math.Abs(x)) touchScrollY += y / perNotch; else touchScrollX -= x / perNotch;
        int notches = Whole(ref touchScrollY), side = Whole(ref touchScrollX);
        if (notches != 0) Scroll(notches, false);
        if (side != 0) Scroll(side, true);
    }

    void EndTouch()
    {
        bool tap = touchTime <= TapTime && !touchMoved && !touchClicked;
        if (tap && mostFingers == 2) rightTap = true;
        else if (tap && tapDrag) { tapHeld = false; tapAgain = true; }   // second quick tap: a double-click
        else if (tap) { tapHeld = true; tapLeft = TapDragWait; }
        else tapHeld = false;                                            // end of a drag
        tapDrag = false;
        mostFingers = 0;
    }

    bool Slid(int finger, int slack)
    {
        return wasTouching[finger] && Distance(lastTouch[finger], touchStart[finger]) > slack;
    }

    static double Length(Point p) { return Math.Sqrt((double)p.X * p.X + (double)p.Y * p.Y); }
    static double Distance(Point a, Point b) { return Length(new Point(a.X - b.X, a.Y - b.Y)); }
    static Point Middle(Point[] p) { return new Point((p[0].X + p[1].X) / 2, (p[0].Y + p[1].Y) / 2); }

    protected static bool Has(int buttons, PadButton b) { return (buttons >> (int)b & 1) != 0; }

    static int Whole(ref double value)
    {
        int whole = (int)value;
        value -= whole;
        return whole;
    }

    // -1 to 1 each way: nothing in the centre, then slow for small tilts and fast for large ones.
    static void Stick(byte rawX, byte rawY, out double x, out double y)
    {
        x = (rawX - 127.5) / 127.5;
        y = (rawY - 127.5) / 127.5;
        double tilt = Math.Sqrt(x * x + y * y);
        if (tilt < DeadZone) { x = y = 0; return; }
        double strength = Math.Min(1, (tilt - DeadZone) / (1 - DeadZone));
        x *= strength * strength / tilt;
        y *= strength * strength / tilt;
    }
}

// Reads the controller, and sends real mouse and keyboard input to Windows while it exists.
// Steam comes to the front when the PS button is pressed ("Guide button focuses Steam" in its settings). It reads the controller
// itself, so the button cannot be hidden from it. Instead, a Steam window that appears right after the button was pressed is
// minimized again, and the window that was in front before gets the focus back. Windows of Steam that were already open stay.
class SteamWatch
{
    const double Wait = 3;   // seconds after the button was let go

    bool wasDown;
    volatile bool down, allowed, running;
    HashSet<IntPtr> open;    // the windows that were on screen before
    IntPtr front;

    public void Allow() { allowed = true; }

    public void Watch(bool pressed)
    {
        bool starts = pressed && !wasDown;
        wasDown = down = pressed;
        if (!starts) return;
        allowed = false;
        if (running) { again = true; return; }
        open = new HashSet<IntPtr>(OnScreen());
        front = GetForegroundWindow();
        running = true;
        new Thread(Undo) { IsBackground = true }.Start();   // looking for Steam takes a moment, and the pointer should keep moving
    }
    volatile bool again;

    void Undo()
    {
        try
        {
            HashSet<int> steam = Programs();
            if (steam.Count == 0 || IsSteam(front, steam)) return;   // the user is already in Steam
            var clock = Stopwatch.StartNew();
            double sentBack = -1;
            int own = Process.GetCurrentProcess().Id;
            while (!allowed && clock.Elapsed.TotalSeconds < Wait)
            {
                if (down || again) { again = false; sentBack -= clock.Elapsed.TotalSeconds; clock.Restart(); }
                IntPtr now = GetForegroundWindow();
                int id;
                GetWindowThreadProcessId(now, out id);
                // For a moment after Steam was sent back, Windows may pick another window by itself. Only this app's own windows count then.
                bool settled = clock.Elapsed.TotalSeconds > sentBack + 0.5;
                if (now != IntPtr.Zero && !steam.Contains(id) && (settled || id == own)) front = now;   // for example this app's settings, which the button opens
                else if (now != front) { Native.BringToFront(front); if (steam.Contains(id)) sentBack = clock.Elapsed.TotalSeconds; }
                foreach (IntPtr w in OnScreen())
                    if (!open.Contains(w) && IsSteam(w, steam)) { ShowWindowAsync(w, 7 /* minimize, and leave the focus alone */); sentBack = clock.Elapsed.TotalSeconds; }
                Thread.Sleep(15);
            }
        }
        catch (Exception) { }   // a program ended while it was looked at
        finally { running = false; }
    }

    public static IntPtr Front { get { return GetForegroundWindow(); } }

    public static HashSet<int> Programs()
    {
        var steam = new HashSet<int>();
        foreach (string name in new[] { "steam", "steamwebhelper" })
            foreach (Process p in Process.GetProcessesByName(name)) using (p) steam.Add(p.Id);
        return steam;
    }

    // The one on top, when there are more.
    public static IntPtr MainWindow(HashSet<int> steam)
    {
        foreach (IntPtr w in OnScreen()) if (GetWindowTextLengthW(w) > 0 && IsSteam(w, steam)) return w;
        return IntPtr.Zero;
    }

    public static bool IsSteam(IntPtr window, HashSet<int> steam)
    {
        int id;
        GetWindowThreadProcessId(window, out id);
        return steam.Contains(id);
    }

    static List<IntPtr> OnScreen()
    {
        var list = new List<IntPtr>();
        EnumWindows((w, x) => { if (IsWindowVisible(w) && !IsIconic(w)) list.Add(w); return true; }, IntPtr.Zero);
        return list;
    }

    delegate bool EachWindow(IntPtr window, IntPtr extra);
    [DllImport("user32.dll")] static extern bool EnumWindows(EachWindow each, IntPtr extra);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern int GetWindowTextLengthW(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window, int how);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int process);
}

// While the controller is not used as a mouse: a short press of the PS button opens Steam, if Steam is running. This is for when
// "Guide button focuses Steam" is off in Steam, which is the only way to keep Steam from reacting to the button in mouse mode.
class SteamButton : IDisposable
{
    const double ShortPress = 1;   // in seconds; holding the button longer is for turning the controller off

    readonly PadLink link;
    readonly Action open;
    volatile bool stopping;
    bool wasDown = true;           // a button that is already held when this starts does not count
    double held = ShortPress;

    public SteamButton(bool listen = true, Action action = null)
    {
        open = action ?? OpenSteam;
        if (!listen) return;
        link = new PadLink();
        new Thread(Loop) { IsBackground = true }.Start();
    }

    public void Dispose()
    {
        stopping = true;
        if (link != null) link.Dispose();
    }

    void Loop()
    {
        var clock = Stopwatch.StartNew();
        while (!stopping)
        {
            Thread.Sleep(15);
            double seconds = clock.Elapsed.TotalSeconds;
            clock.Restart();
            PadState s = link.State;
            if (s == null) { wasDown = true; held = ShortPress; }
            else Step((s.Buttons >> (int)PadButton.PS & 1) != 0, seconds);
        }
    }

    public void Step(bool down, double seconds)
    {
        if (down && !wasDown) held = 0;
        else if (down) held += seconds;
        else if (wasDown && held < ShortPress && !stopping) open();
        wasDown = down;
    }

    static void OpenSteam()
    {
        try
        {
            var steam = SteamWatch.Programs();
            // In a game from Steam the button belongs to the game and the Steam overlay.
            if (steam.Count == 0 || SteamWatch.IsSteam(SteamWatch.Front, steam) || Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "RunningAppID", 0) as int? > 0) return;
            using (Process.Start("steam://open/main")) { }
            // Windows may only let it blink in the taskbar, because this app is in the background.
            for (int i = 0; i < 40; i++)
            {
                Thread.Sleep(50);
                if (SteamWatch.IsSteam(SteamWatch.Front, steam)) return;
                if (i < 8) continue;
                IntPtr window = SteamWatch.MainWindow(steam);
                if (window != IntPtr.Zero) Native.BringToFront(window);
            }
        }
        catch (Exception) { }   // Steam was just closed
    }
}

class PadMouse : PadMapper, IDisposable
{
    public readonly SteamWatch Steam = new SteamWatch();
    readonly PadLink link = new PadLink();
    readonly Thread thread;
    readonly Action onOverlay, onPointer, onSettings;
    public Action OnProfile, OnKeyboard;
    public Action<KeyAction> OnKey;
    public Action<PadAction> OnMedia;
    public volatile KeyboardSpot Keyboard;   // null while it is closed
    readonly ScreenZoom zoomed = new ScreenZoom();
    readonly Action<int> onResize;
    volatile bool stopping;
    public volatile bool Suspended;   // while the test window is open, buttons should only be tested

    public PadMouse(MouseSpeed speed, Action onOverlay, Action<int> onResize, Action onPointer, Action onSettings)
    {
        this.onSettings = onSettings;
        this.onPointer = onPointer;
        this.onResize = onResize;
        this.onOverlay = onOverlay;
        Speed = speed;
        thread = new Thread(Loop) { IsBackground = true };
        thread.Start();
    }

    public void Dispose()
    {
        stopping = true;
        Steam.Allow();   // with the mouse off, the PS button is for Steam again
        thread.Join(500);   // so a held mouse button is let go before the app exits
        link.Dispose();
    }

    void Loop()
    {
        timeBeginPeriod(1);   // without this Windows only wakes the loop about 60 times a second, which looks jerky
        try
        {
            var clock = Stopwatch.StartNew();
            double last = 0;
            bool active = false;
            while (!stopping)
            {
                Thread.Sleep(8);
                double now = clock.Elapsed.TotalSeconds;
                double seconds = Math.Min(now - last, 0.05);   // no jump after the PC was busy or asleep
                last = now;
                PadState s = Suspended ? null : link.State;
                if (s != null) { Steam.Watch(Has(s.Buttons, PadButton.PS)); Step(s, seconds); active = true; }
                else if (active) { Release(); zoomed.Stop(); active = false; if (Keyboard != null) OnKey(KeyAction.Close); }   // the controller is off: it could not zoom out any more
                zoomed.Update(seconds, Keyboard);
            }
            Release();
        }
        finally { zoomed.Stop(); timeEndPeriod(1); }
    }

    protected override void Move(int x, int y) { Send(0x0001, x, y, 0); }
    protected override void Scroll(int notches, bool sideways) { Send(sideways ? 0x1000u : 0x0800u, 0, 0, notches * 120); }

    protected override void Zoom(int steps)   // Ctrl + wheel, which most programs use for zooming
    {
        Key(0x11, false);
        Send(0x0800, 0, 0, steps * 120);
        Key(0x11, true);
    }

    protected override void Press(MouseKey button, bool down)
    {
        // Left and right are physical buttons here, so they follow the "switch primary button" setting in Windows.
        if (down) Steam.Allow();   // the user may be clicking on Steam
        if (button == MouseKey.Left) Send(down ? 0x0002u : 0x0004u, 0, 0, 0);
        else if (button == MouseKey.Right) Send(down ? 0x0008u : 0x0010u, 0, 0, 0);
        else Send(down ? 0x0020u : 0x0040u, 0, 0, 0);
    }

    protected override void Tap(ushort key) { TapKey(key); }
    protected override void TapWith(ushort held, ushort key) { Key(held, false); Tap(key); Key(held, true); }
    // Ctrl + Alt + Tab: the same list as Alt + Tab, but no key has to be held for it.
    protected override void OpenSwitcher() { Key(0x11, false); Key(0x12, false); Tap(0x09); Key(0x12, true); Key(0x11, true); }

    // By the kind of window in front: Windows 10, Windows 11, and the plain list of older versions.
    protected override bool SwitcherOpen()
    {
        var name = new StringBuilder(64);
        GetClassName(GetForegroundWindow(), name, name.Capacity);
        string kind = name.ToString();
        return kind == "MultitaskingViewFrame" || kind == "XamlExplorerHostIslandWindow" || kind == "#32771" || kind == "TaskSwitcherWnd";
    }

    protected override void NextProfile() { if (OnProfile != null) OnProfile(); }

    // Players on the PC that do not tell Windows about themselves. They are in front, so they get their usual keys.
    static readonly HashSet<string> players = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "vlc", "mpv", "mpvnet", "mpc-hc", "mpc-hc64", "mpc-be", "mpc-be64", "potplayer", "potplayer64", "potplayermini", "potplayermini64", "smplayer", "kmplayer", "kmplayer64"
    };

    protected override void UseFullScreen()
    {
        IntPtr front = GetForegroundWindow();
        string program = FrontProgram();
        if (players.Contains(program)) { base.UseFullScreen(); return; }
        if (Interlocked.Exchange(ref switching, 1) == 1) return;   // still busy with the last press
        ThreadPool.QueueUserWorkItem(delegate
        {
            try { if (!SwitchFullScreen(front, program)) base.UseFullScreen(); }
            catch (Exception) { }   // the player was just closed
            finally { switching = 0; }
        });
    }

    // The player in front, or else the one that is playing. False = none was found.
    bool SwitchFullScreen(IntPtr front, string program)
    {
        if (IsSpotify(program)) return SpotifyView.Switch(front);
        if (browsers.Contains(program))
        {
            if (FillsScreen(front)) { Tap(0x1B); return true; }   // the buttons of a page are often hidden then, but Escape always works
            if (PageView.Press(front)) return true;
            if (Media.IsPlaying(program)) return PageView.ShowAndPress(front);
        }
        string id = null;
        try { id = Media.Target(program, () => false, browsers.Contains(program)); }
        catch (Exception) { }   // an older Windows
        if (id == null || Media.Belongs(id, program)) return false;
        foreach (Process p in Process.GetProcesses())
            using (p)
            {
                if (!Media.Belongs(id, p.ProcessName) || p.MainWindowHandle == IntPtr.Zero) continue;
                IntPtr window = p.MainWindowHandle;
                if (IsIconic(window)) Native.ShowWindow(window, 9);
                Native.BringToFront(window);
                return IsSpotify(p.ProcessName) ? SpotifyView.Switch(window) : browsers.Contains(p.ProcessName) && PageView.Press(window);
            }
        return false;
    }

    static bool IsSpotify(string program) { return string.Equals(program, "Spotify", StringComparison.OrdinalIgnoreCase); }

    static bool FillsScreen(IntPtr window)
    {
        Native.Box b;
        return GetWindowRect(window, out b) && System.Windows.Forms.Screen.FromHandle(window).Bounds == Rectangle.FromLTRB(b.Left, b.Top, b.Right, b.Bottom);
    }

    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Native.Box place);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    int switching;

    protected override void UseMedia(PadAction action)
    {
        string front = FrontProgram();
        IntPtr window = GetForegroundWindow();
        // Not on this thread: the player may take a moment to answer, and the pointer should keep moving.
        ThreadPool.QueueUserWorkItem(delegate
        {
            bool seek = action == PadAction.Back10 || action == PadAction.Forward10;
            ushort arrow = (ushort)(action == PadAction.Back10 ? 0x25 : 0x27);
            if (players.Contains(front))
            {
                if (seek) Tap(arrow);
                else if (action == PadAction.PlayPause) Tap(0x20);
                else Tap((ushort)(action == PadAction.Next ? 0xB0 : 0xB1));
                return;
            }
            bool done = false;
            try
            {
                done = IsSpotify(front) && action == PadAction.PlayPause && !Media.Belongs(Media.Target(front, () => true) ?? "", front) && SpotifyView.Play(window);
                done = done || action == PadAction.PlayPause && browsers.Contains(front) && !Media.IsPlaying(front) && PageView.Start(window);
                done = done || Media.Do(action, front, () => !browsers.Contains(front) || PageView.HasPlayer(window));
            }
            catch (Exception) { }   // an older Windows, or the player was just closed
            if (done) return;
            if (seek) Tap(arrow);
            else Tap((ushort)(action == PadAction.PlayPause ? 0xB3 : action == PadAction.Next ? 0xB0 : 0xB1));
        });
    }

    static string FrontProgram()
    {
        try
        {
            int id;
            GetWindowThreadProcessId(GetForegroundWindow(), out id);
            using (Process p = Process.GetProcessById(id)) return p.ProcessName;
        }
        catch (Exception) { return ""; }   // no window in front, or it just closed
    }

    static void Key(ushort key, bool up)
    {
        uint extended = key >= 0x25 && key <= 0x28 ? 1u : 0;
        var input = new Input[1];
        input[0].Type = 1;
        input[0].Data.Key = new KeyData { Key = key, Scan = (ushort)MapVirtualKeyW(key, 0), Flags = extended | (up ? 2u : 0) };
        SendInput(1, input, Marshal.SizeOf(typeof(Input)));
    }

    protected override bool KeyboardOpen() { return Keyboard != null; }
    protected override void UseKeyboard(KeyAction action) { if (OnKey != null) OnKey(action); }
    protected override void UsedMedia(PadAction action) { if (OnMedia != null) OnMedia(action); }
    protected override void ToggleKeyboard() { if (OnKeyboard != null) OnKeyboard(); }

    public static void TapKey(ushort key) { Key(key, false); Key(key, true); }

    // Types characters whatever keyboard language the program in front uses.
    public static void Type(string text)
    {
        foreach (char c in text)
        {
            var input = new Input[2];
            for (int i = 0; i < 2; i++)
            {
                input[i].Type = 1;
                input[i].Data.Key = new KeyData { Scan = c, Flags = i == 0 ? 4u : 6u };
            }
            SendInput(2, input, Marshal.SizeOf(typeof(Input)));
        }
    }

    static readonly HashSet<string> browsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "chromium", "iexplore", "librewolf", "waterfox", "floorp", "zen", "arc", "thorium", "duckduckgo"
    };

    protected override bool GoInBrowser(bool forward)
    {
        if (!browsers.Contains(FrontProgram())) return false;
        Tap((ushort)(forward ? 0xA7 : 0xA6));   // the "browser forward" and "browser back" keys
        return true;
    }

    protected override void ToggleSettings() { onSettings(); }
    protected override void NextPointerSize() { onPointer(); }
    protected override void NextZoom() { zoomed.Next(); }
    public double Zoomed { get { return zoomed.Goal; } }
    protected override void ToggleOverlay() { onOverlay(); }
    protected override void ResizeList(int direction) { onResize(direction); }

    static void Send(uint flags, int x, int y, int data)
    {
        var input = new Input[1];
        input[0].Data.Mouse = new MouseData { X = x, Y = y, Data = data, Flags = flags };
        SendInput(1, input, Marshal.SizeOf(typeof(Input)));
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder name, int longest);
    [StructLayout(LayoutKind.Sequential)] struct MouseData { public int X, Y, Data; public uint Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] struct KeyData { public ushort Key, Scan; public uint Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Explicit)] struct InputData { [FieldOffset(0)] public MouseData Mouse; [FieldOffset(0)] public KeyData Key; }
    [StructLayout(LayoutKind.Sequential)] struct Input { public int Type; public InputData Data; }

    [DllImport("user32.dll")] static extern uint SendInput(int count, Input[] inputs, int size);
    [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint code, uint type);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint milliseconds);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint milliseconds);
}
