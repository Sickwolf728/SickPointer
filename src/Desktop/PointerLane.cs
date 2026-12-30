namespace SickPointer;

internal enum Button { Left = 1, Right = 2, Middle = 16 }
internal interface IPointerView : IDisposable
{
    nint Hwnd { get; }
    bool Automatic { get; }
    void Draw(Point screen, bool pressed, uint dpi, CursorRole role);
    void Hide();
}

internal sealed class PointerLane : IDisposable
{
    internal readonly WindowTarget Target;
    readonly IPointerView view;
    readonly bool practice;
    readonly HashSet<nint> ignored;
    nint held, hover, keyboard;
    nint roleWindow;
    CursorRole cachedRole;
    nint lastReceiver;
    Button lastButton;
    long lastTime;
    Point lastPoint;
    Point keyboardAnchor;
    uint dpi;
    double px, py;
    internal int Buttons { get; private set; }
    internal Point Position { get; private set; }
    internal Rect Bounds { get; private set; }
    internal Point ScreenPoint => new(Bounds.Left + Position.X, Bounds.Top + Position.Y);
    internal string Error { get; private set; } = "";
    internal bool Failed { get; private set; }
    internal bool Suspended { get; private set; }
    internal bool Disposed { get; private set; }
    internal long Count { get; private set; }
    readonly Dictionary<int, (nint H, nint L)> downKeys = new();

    internal PointerLane(WindowTarget target, IPointerView view, HashSet<nint> ignored, bool practice = false)
    {
        Target = target;
        this.view = view;
        this.practice = practice;
        this.ignored = ignored;
        ignored.Add(view.Hwnd);
        Refresh();
        SetPoint(Bounds.Width / 2, Bounds.Height / 2);
    }

    bool Refuse(string error, bool fatal = false)
    {
        Error = error;
        Failed |= fatal;
        return false;
    }

    internal bool Refresh()
    {
        if (Disposed || Failed) return false;
        if (!Target.Available(out Rect r))
        {
            Cancel();
            view.Hide();
            return Refuse(T("TargetGone"), true);
        }
        if (Bounds != r)
        {
            if (Buttons != 0) { Cancel(); return Refuse(T("DragWindowChanged"), true); }
            Bounds = r;
            dpi = Math.Max(Win.GetDpiForWindow(Target.Handle), 96);
            SetPoint(px, py);
        }
        // Pause while the user is interacting with the target or its UI thread.
        nint foreground = Win.GetForegroundWindow();
        uint thread = Win.GetWindowThreadProcessId(foreground, out _);
        if (foreground == Target.Handle || foreground == 0 || thread == Target.Tid)
        {
            Cancel();
            Suspended = true;
            view.Hide();
            return Refuse(T("ForegroundYield"));
        }
        Suspended = false;
        Error = "";
        return true;
    }

    void SetPoint(double x, double y)
    {
        px = Math.Clamp(x, 0, Math.Max(0, Bounds.Width - 1));
        py = Math.Clamp(y, 0, Math.Max(0, Bounds.Height - 1));
        Position = new Point((int)Math.Round(px), (int)Math.Round(py));
    }

    // Reuse the receiver just hit-tested for this movement. Periodic renders
    // re-check the role for a stationary pointer, including dynamic controls.
    void DrawAt(nint receiver, bool recheck = false)
    {
        var role = CursorRole.Arrow;
        if (view.Automatic)
        {
            if (practice && PracticePad.Counter(Bounds.Width, Bounds.Height).Contains(Position)) role = CursorRole.Hand;
            else
            {
                if (recheck || roleWindow != receiver)
                {
                    roleWindow = receiver;
                    cachedRole = CursorHitTest.For(receiver);
                }
                role = cachedRole;
            }
        }
        view.Draw(ScreenPoint, Buttons != 0, dpi, role);
    }

    internal void Render()
    {
        if (!Disposed && !Suspended && !Failed && Win.VisibleAt(Target.Handle, ScreenPoint, ignored))
            DrawAt(!view.Automatic || held != 0 ? held : Win.ChildAt(Target.Handle, ScreenPoint), true);
        else if (!Disposed) view.Hide();
    }

    bool Receiver(out nint h)
    {
        h = 0;
        if (!Win.VisibleAt(Target.Handle, ScreenPoint, ignored))
        {
            if (Buttons != 0) { Cancel(); return Refuse(T("DragObstructed"), true); }
            return Refuse(T("Obstructed"));
        }
        h = held != 0 ? held : Win.ChildAt(Target.Handle, ScreenPoint);
        if (!Target.Contains(h) || !Win.IsWindowEnabled(h) || !Win.IsWindowVisible(h))
            return Refuse(T("ControlUnavailable"), held != 0);
        return true;
    }
    bool Post(nint h, uint msg, nint w, nint l)
    {
        if (!Target.Contains(h) || !Win.PostMessage(h, msg, w, l))
            return Refuse(T("InputRejected"), true);
        Count++;
        return true;
    }
    bool Mouse(nint h, uint msg, int state)
    {
        Point p = ScreenPoint;
        if (!Win.ScreenToClient(h, ref p)) return Refuse(T("ControlMoved"), true);
        return Post(h, msg, state, Win.Pack(p.X, p.Y));
    }

    internal bool Move(double x, double y, bool relative = false)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y)) return Refuse(T("InvalidPoint"));
        if (!Refresh()) return false;
        if (!relative && (x < 0 || y < 0 || x > Bounds.Width - 1 || y > Bounds.Height - 1))
            return Refuse(T("PointOutside"));
        SetPoint(relative ? px + x : x, relative ? py + y : y);
        if (!Receiver(out nint h)) { view.Hide(); return false; }
        if (hover != h && Target.Contains(hover)) Win.PostMessage(hover, Win.MouseLeave, 0, 0);
        hover = h;
        if (!Mouse(h, Win.MouseMove, Buttons)) { view.Hide(); return false; }
        DrawAt(h);
        return true;
    }

    internal bool Press(Button button)
    {
        if (!Refresh() || !Receiver(out nint h)) return false;
        if ((Buttons & (int)button) != 0) return Refuse(T("AlreadyDown"));
        var now = Environment.TickCount64;
        var p = ScreenPoint;
        bool dbl = lastReceiver == h && lastButton == button && now - lastTime <= Win.GetDoubleClickTime()
            && Math.Abs(p.X - lastPoint.X) <= Win.GetSystemMetricsForDpi(36, dpi) / 2
            && Math.Abs(p.Y - lastPoint.Y) <= Win.GetSystemMetricsForDpi(37, dpi) / 2
            && (Win.GetClassLongPtr(h, -26) & 8) != 0;
        uint code = button switch
        {
            Button.Left => dbl ? Win.LDbl : Win.LDown,
            Button.Right => dbl ? Win.RDbl : Win.RDown,
            _ => dbl ? Win.MDbl : Win.MDown
        };
        int state = Buttons | (int)button;
        if (!Mouse(h, code, state)) return false;
        held = h;
        Buttons = state;
        if (button == Button.Left)
        {
            if (keyboard != h) ReleaseKeys();
            keyboard = h;
            keyboardAnchor = Position;
        }
        lastReceiver = dbl ? 0 : h;
        lastButton = button;
        lastPoint = p;
        lastTime = now;
        return true;
    }
    static uint UpMessage(Button button) => button switch
    { Button.Left => Win.LUp, Button.Right => Win.RUp, _ => Win.MUp };

    internal bool Release(Button button)
    {
        if ((Buttons & (int)button) == 0) return Refuse(T("NotDown"));
        if (!Refresh() || !Receiver(out var h)) return false;
        int state = Buttons & ~(int)button;
        if (!Mouse(h, UpMessage(button), state)) return false;
        Buttons = state;
        if (Buttons == 0) held = 0;
        return true;
    }

    internal bool Click(Button b) => Press(b) && Release(b);

    internal bool Scroll(int delta, bool horizontal = false)
    {
        if (delta is 0 or > 32767 or < -32768) return Refuse(T("InvalidWheel"));
        if (!Refresh() || !Receiver(out var h)) return false;
        var p = ScreenPoint;
        return Post(h, horizontal ? Win.HWheel : Win.Wheel, Win.Pack(Buttons, delta), Win.Pack(p.X, p.Y));
    }

    // Only a bound physical keyboard in the foreground workspace
    // calls this. No API text injection, clipboard or key history.
    internal bool Key(Stroke s)
    {
        if (!Refresh()) return false;
        if (s.Up)
        {
            if (!downKeys.Remove(s.Vk, out var k) || !Target.Contains(k.H)) return true;
            return Post(k.H, Win.KeyUp, s.Vk, k.L | unchecked((int)0xc0000000));
        }
        if (!Target.Contains(keyboard) || !Win.IsWindowVisible(keyboard) || !Win.IsWindowEnabled(keyboard))
            return Refuse(T("ClickBeforeTyping"));
        var anchor = new Point(Bounds.Left + keyboardAnchor.X, Bounds.Top + keyboardAnchor.Y);
        if (!Bounds.Contains(anchor) || !Win.VisibleAt(Target.Handle, anchor, ignored) || Win.ChildAt(Target.Handle, anchor) != keyboard)
        {
            ReleaseKeys();
            keyboard = 0;
            return Refuse(T("ClickAgain"));
        }
        var lparam = (nint)(1 | (s.Scan << 16) | (s.Extended ? 1 << 24 : 0));
        if (s.Character != 0)
            return Post(keyboard, Win.Char, s.Character, lparam);
        if (!Post(keyboard, Win.KeyDown, s.Vk, lparam)) return false;
        downKeys[s.Vk] = (keyboard, lparam);
        return true;
    }
    void ReleaseKeys()
    {
        foreach (var (vk, k) in downKeys)
            if (Target.Contains(k.H)) Win.PostMessage(k.H, Win.KeyUp, vk, k.L | unchecked((int)0xc0000000));
        downKeys.Clear();
    }

    internal void Cancel()
    {
        // Avoid committing a pending click on disconnect: cancel first, then
        // release outside the original control. Never send to a new owner.
        if (Target.Alive)
        {
            ReleaseKeys();
            if (Target.Contains(held))
            {
                Win.PostMessage(held, Win.CancelMode, 0, 0);
                foreach (Button b in Enum.GetValues<Button>())
                    if ((Buttons & (int)b) != 0)
                    {
                        Buttons &= ~(int)b;
                        Win.PostMessage(held, UpMessage(b), Buttons, Win.Pack(-1, -1));
                    }
            }
            if (Target.Contains(hover)) Win.PostMessage(hover, Win.MouseLeave, 0, 0);
        }
        downKeys.Clear();
        Buttons = 0;
        held = hover = keyboard = lastReceiver = 0;
    }

    public void Dispose()
    {
        if (Disposed) return;
        Disposed = true;
        Cancel();
        ignored.Remove(view.Hwnd);
        view.Dispose();
    }
}
