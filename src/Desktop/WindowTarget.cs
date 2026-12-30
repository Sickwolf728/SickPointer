namespace SickPointer;

internal sealed record WindowTarget(nint Handle, uint Pid, uint Tid, string Class, string Caption)
{
    internal static WindowTarget? Read(nint hwnd, bool allowOwn = false)
    {
        uint tid = Win.GetWindowThreadProcessId(hwnd, out var pid);
        if (tid == 0 || pid == 0 || (!allowOwn && pid == Environment.ProcessId) || Win.Root(hwnd) != hwnd
            || !Win.IsWindowVisible(hwnd) || !Win.IsWindowEnabled(hwnd) || Win.IsIconic(hwnd)
            || Win.Cloaked(hwnd) || !Win.ClientBounds(hwnd, out _)) return null;
        string cls = Win.Name(hwnd, true);
        if (cls is "Progman" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "WorkerW" or "#32768" or "tooltips_class32") return null;
        string title = Win.Name(hwnd).Trim();
        if (string.IsNullOrWhiteSpace(title)) return null;
        return new(hwnd, pid, tid, cls, title);
    }

    public override string ToString() => $"{Caption}  ·  {Pid}";

    internal bool Alive => Win.GetWindowThreadProcessId(Handle, out var pid) == Tid && pid == Pid && Win.SameClass(Handle, Class);
    internal bool Contains(nint h) => h != 0 && (h == Handle || Win.IsChild(Handle, h))
        && Win.GetWindowThreadProcessId(h, out uint pid) != 0 && pid == Pid;
    internal bool Available(out Rect rect)
    {
        rect = default;
        return Alive && Win.IsWindowEnabled(Handle) && Win.IsWindowVisible(Handle)
            && !Win.IsIconic(Handle) && !Win.Cloaked(Handle) && Win.ClientBounds(Handle, out rect);
    }
}

internal sealed class WindowLifetime : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate void EventProc(nint hook, uint ev, nint hwnd, int objectId, int child, uint thread, uint time);
    [DllImport("user32.dll", SetLastError = true)]
    static extern nint SetWinEventHook(uint from, uint to, nint module, EventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(nint handle);
    readonly EventProc callback;
    nint hook;
    internal WindowLifetime(WindowTarget target, Action gone)
    {
        callback = (_, _, h, obj, child, _, _) =>
        {
            if (hook != 0 && h == target.Handle && obj == 0 && child == 0) gone();
        };
        // EVENT_OBJECT_DESTROY only. No DLL injection into the target.
        hook = SetWinEventHook(0x8001, 0x8001, 0, callback, target.Pid, target.Tid, 0);
        if (hook == 0) throw new InvalidOperationException("无法监视窗口关闭状态，请重新选择。");
    }
    public void Dispose()
    {
        if (hook != 0) UnhookWinEvent(hook);
        hook = 0;
        GC.KeepAlive(callback);
    }
}
