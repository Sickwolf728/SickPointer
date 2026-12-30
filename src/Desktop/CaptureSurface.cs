namespace SickPointer;

// The near-transparent foreground window is used only during an explicit
// physical session. No desktop-wide hooks or cursor clipping.
internal sealed class CaptureSurface : Forms.Form
{
    readonly DeviceRouter router;
    readonly Action<string> stop;
    readonly MotionStream motion;
    bool active;
    long bothSince;
    nint bothDevice;
    readonly Dictionary<nint, int> chords = [];
    readonly Rect span;

    internal CaptureSurface(DeviceRouter router, Action<string> stop)
    {
        this.router = router;
        motion = new MotionStream(p =>
        {
            // A trailing packet can wake after deactivation or shutdown.
            if (active && Win.GetForegroundWindow() == Handle) router.Accept(p);
        });
        this.stop = stop;
        AutoScaleMode = Forms.AutoScaleMode.None;
        StartPosition = Forms.FormStartPosition.Manual;
        FormBorderStyle = Forms.FormBorderStyle.None;
        ShowInTaskbar = false;
        BackColor = Drawing.Color.Black;
        Opacity = 1.0 / 255;
        TopMost = true;
        Text = T("WorkspaceTitle");
        span = Forms.SystemInformation.VirtualScreen;
        Bounds = span;
    }

    protected override Forms.CreateParams CreateParams
    {
        get { var p = base.CreateParams; p.ExStyle |= Win.ExToolWindow; return p; }
    }
    internal void StartReceiving()
    {
        Show();
        Win.SetWindowPos(Handle, -1, span.X, span.Y, span.Width, span.Height, Win.Show);
        Activate();
        if (Win.GetForegroundWindow() != Handle)
            throw new InvalidOperationException(T("WorkspaceFocus"));
        if (!Win.GetWindowRect(Handle, out var got) || got.Bounds != span)
            throw new InvalidOperationException(T("WorkspaceCoverage"));
        if (!RawDevices.Workspace(Handle)) throw new InvalidOperationException(T("RegisterFailed"));
        active = true;
        Win.SetCursor(0);
    }
    // Session maintenance only. The mouse path never waits for this clock.
    internal void Tick()
    {
        if (!active) return;
        long now = Environment.TickCount64;
        if (bothSince != 0 && now - bothSince >= 1200) { stop(T("MouseExit")); return; }
        router.TickKeys(now);
    }
    internal void Accept(Packet p)
    {
        if (!active || Win.GetForegroundWindow() != Handle) return;
        if (p.Kind == DeviceKind.Keyboard && !p.IsUp && p.Vk is 27 or 123)
        { stop(T("WorkspaceExit")); return; }
        if (!router.Assigned(p.Device)) return;
        if (p.Kind == DeviceKind.Mouse && (p.Flags & 15) != 0)
        {
            var buttons = chords.GetValueOrDefault(p.Device);
            if ((p.Flags & 1) != 0) buttons |= 1;
            if ((p.Flags & 2) != 0) buttons &= ~1;
            if ((p.Flags & 4) != 0) buttons |= 2;
            if ((p.Flags & 8) != 0) buttons &= ~2;
            chords[p.Device] = buttons;
            if (buttons == 3) { bothSince = Environment.TickCount64; bothDevice = p.Device; }
            else if (bothDevice == p.Device) bothSince = 0;
        }
        if (p.Kind == DeviceKind.Mouse && p.Flags == 0)
        {
            motion.Accept(p);
            return;
        }
        motion.Flush();
        if (active && Win.GetForegroundWindow() == Handle) router.Accept(p);
    }
    protected override void WndProc(ref Forms.Message m)
    {
        if (active)
        {
            if (m.Msg == 0x20) { Win.SetCursor(0); m.Result = 1; return; }
            if (m.Msg == Win.Input && (m.WParam & 255) == 0)
            {
                if (RawDevices.Read(m.LParam) is { } p) Accept(p);
            }
            if (m.Msg == Win.KeyDown && m.WParam is 27 or 123) stop(T("WorkspaceExit"));
            if (m.Msg == Win.DeviceChange && m.WParam == 2 && router.Assigned(m.LParam)) stop(T("DeviceDisconnected"));
            if (m.Msg is 0x1C or 0x06 && (m.WParam & 65535) == 0) stop(T("FocusLost"));
            if (m.Msg is Win.DisplayChange or 0x02E0) stop(T("DisplayChanged"));
            if (m.Msg == 0x10) { stop(T("WorkspaceExit")); return; }
        }
        base.WndProc(ref m); // DefWindowProc releases foreground WM_INPUT resources.
    }
    internal void StopReceiving()
    {
        active = false;
        motion.Dispose();
    }
    internal void End()
    {
        StopReceiving();
        RawDevices.Clear();
        Hide();
        Dispose();
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) motion?.Dispose();
        base.Dispose(disposing);
    }
}
