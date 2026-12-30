namespace SickPointer;

internal static class Win
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    internal static void DarkCaption(nint window)
    {
        int enabled = 1;
        DwmSetWindowAttribute(window, 20, ref enabled, sizeof(int));
    }
    internal const int Input = 0xFF, DeviceChange = 0xFE, Hotkey = 0x312, DisplayChange = 0x7E;
    internal const uint MouseMove = 0x200, LDown = 0x201, LUp = 0x202, LDbl = 0x203,
        RDown = 0x204, RUp = 0x205, RDbl = 0x206, MDown = 0x207, MUp = 0x208, MDbl = 0x209,
        Wheel = 0x20A, HWheel = 0x20E, KeyDown = 0x100, KeyUp = 0x101, Char = 0x102,
        CancelMode = 0x1F, MouseLeave = 0x2a3, Close = 0x10;
    internal const int ExLayered = 0x80000, ExToolWindow = 0x80, ExNoActivate = 0x8000000, ExTransparent = 0x20;
    internal const uint NoActivate = 0x10, NoSize = 1, NoMove = 2, NoZOrder = 4, Show = 0x40, NoOwnerZOrder = 0x200;
    internal static nint Pack(int x, int y) => unchecked((nint)((y << 16) | (x & 65535)));
    internal static int Low(nint xy) => unchecked((short)(long)xy);
    internal static int High(nint xy) => unchecked((short)((long)xy >> 16));

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRect
    {
        internal int Left, Top, Right, Bottom;
        internal readonly Rect Bounds => Rect.FromLTRB(Left, Top, Right, Bottom);
    }

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] internal static extern nint SetWindowLongPtr(nint h, int index, nint value);
    [DllImport("user32.dll")] internal static extern bool IsWindow(nint h);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] internal static extern bool IsWindowEnabled(nint h);
    [DllImport("user32.dll")] internal static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] internal static extern bool ShowWindow(nint h, int command);
    [DllImport("user32.dll")] internal static extern bool IsChild(nint parent, nint child);
    [DllImport("user32.dll")] internal static extern nint GetAncestor(nint h, int flags);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] internal static extern nint WindowFromPoint(Point p);
    [DllImport("user32.dll")] internal static extern nint ChildWindowFromPointEx(nint parent, Point p, uint flags);
    [DllImport("user32.dll")] internal static extern nint GetTopWindow(nint parent);
    [DllImport("user32.dll")] internal static extern nint GetWindow(nint h, uint cmd);
    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] internal static extern nuint GetClassLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] internal static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll")] internal static extern bool GetClientRect(nint h, out NativeRect r);
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(nint h, out NativeRect r);
    [DllImport("user32.dll")] internal static extern bool ScreenToClient(nint h, ref Point p);
    [DllImport("user32.dll")] internal static extern bool ClientToScreen(nint h, ref Point p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetWindowText(nint h, StringBuilder t, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetClassName(nint h, StringBuilder t, int count);
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern int ReadClassName(nint h, [Out] char[] buffer, int capacity);
    [DllImport("user32.dll")] static extern nint MonitorFromPoint(Point pt, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern bool PostMessage(nint h, uint msg, nint wp, nint lp);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(nint h, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] internal static extern nint SetCursor(nint h);
    [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(nint h);
    [DllImport("user32.dll")] internal static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] internal static extern uint GetDoubleClickTime();
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint h, uint attr, out int value, int cb);
    internal static bool Cloaked(nint h) => DwmGetWindowAttribute(h, 14, out int value, 4) == 0 && value != 0;

    internal static string Name(nint h, bool cls = false)
    {
        var b = new StringBuilder(220);
        if (cls) GetClassName(h, b, b.Capacity); else GetWindowText(h, b, b.Capacity);
        return b.ToString();
    }
    [ThreadStatic] static char[]? classBuffer;
    internal static bool SameClass(nint h, string expected)
    {
        char[] buffer = classBuffer ??= new char[220];
        int length = ReadClassName(h, buffer, buffer.Length);
        return length > 0 && buffer.AsSpan(0, length).SequenceEqual(expected);
    }
    internal static nint Root(nint h) => GetAncestor(h, 2);
    internal static bool ClientBounds(nint h, out Rect bounds)
    {
        bounds = default;
        var zero = Point.Empty;
        if (!GetClientRect(h, out var rc) || !ClientToScreen(h, ref zero)) return false;
        bounds = new Rect(zero, rc.Bounds.Size);
        return bounds.Width is > 0 and <= 32767 && bounds.Height is > 0 and <= 32767;
    }

    // Stop on a repeated handle if the live z-order changes during enumeration.
    internal static IEnumerable<nint> TopLevels()
    {
        var seen = new HashSet<nint>();
        for (nint h = GetTopWindow(0); h != 0 && seen.Add(h); h = GetWindow(h, 2))
            if (IsWindowVisible(h) && !IsIconic(h)) yield return h;
    }

    // Keep ordinary movement allocation-free. On unusually long walks,
    // detect cycles rather than rejecting a target because of its depth.
    internal struct WindowWalk
    {
        int steps;
        HashSet<nint>? seen;
        internal bool Visit(nint window) => window != 0 &&
            (++steps <= 2048 || (seen ??= []).Add(window));
    }

    internal static bool VisibleAt(nint target, Point p, HashSet<nint> ignored)
    {
        // A foreground capture surface can be above the target windows. Ignore
        // our own surfaces only. Unknown overlapping rectangles fail closed.
        if (MonitorFromPoint(p, 0) == 0) return false;
        var walk = new WindowWalk();
        for (nint h = GetTopWindow(0); walk.Visit(h); h = GetWindow(h, 2))
        {
            if (ignored.Contains(h) || !IsWindowVisible(h) || IsIconic(h)) continue;
            if (!GetWindowRect(h, out var r) || !r.Bounds.Contains(p) || Cloaked(h)) continue;
            if (h == target) return true;
            // Click-through layered windows do not participate in hit testing.
            if ((GetWindowLongPtr(h, -20).ToInt64() & (ExLayered | ExTransparent)) != (ExLayered | ExTransparent))
                return false;
        }
        return false;
    }

    internal static nint ChildAt(nint root, Point screen)
    {
        nint h = root;
        for (int i = 0; i < 24; ++i)
        {
            Point p = screen;
            if (!ScreenToClient(h, ref p)) return 0;
            nint next = ChildWindowFromPointEx(h, p, 1 | 4);
            if (next == 0 || next == h) break;
            if (!IsWindowEnabled(next)) return 0;
            h = next;
        }
        return h;
    }
}
