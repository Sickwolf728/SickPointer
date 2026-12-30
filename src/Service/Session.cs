using System.Windows.Threading;

namespace SickPointer;

internal enum RunMode { Demo, Pair, Link }

internal sealed class TargetBusyException() : InvalidOperationException(T("TargetBusy"));

internal sealed class Session : IDisposable
{
    readonly DispatcherTimer clock;
    readonly CursorLibrary library;
    readonly Action<string> stopped;
    readonly HashSet<nint> ignored;
    readonly List<IDisposable> watches = [];
    readonly Dictionary<int, PointerLane> lanes = [];
    CaptureSurface? surface;
    SessionBadge? badge;
    bool simultaneous;
    TraceDemo? demo;
    LocalPointer? pipe;
    CursorSprite? localSprite;
    internal void RefreshStyle(int seat) => localSprite?.ChangeStyle(seat, library.Style(seat));
    readonly Dispatcher ui;
    bool finished, stopping;
    internal string Endpoint => pipe?.Name ?? "";
    internal bool Connected => pipe?.Connected == true;
    internal KeyboardPointer? Keys => pipe?.Keys;
    internal bool BeginKeys(double speed) => pipe?.BeginKeys(speed) == true;
    internal void EndKeys() => pipe?.EndKeys();
    internal RunMode Mode { get; private set; }
    internal string Summary { get; private set; } = "";
    internal string Status
    {
        get
        {
            if (lanes.Count == 0) return "";
            if (Mode == RunMode.Pair) return T("MouseCount", lanes.Count);
            var lane = lanes.Values.First();
            if (lane.Suspended) return lane.Error;
            var position = $"({lane.Position.X}, {lane.Position.Y})";
            if (Mode == RunMode.Demo) return T("PracticingB") + position;
            return (Keys != null ? T("KeyboardControl") : Connected ? T("Connected") : T("Waiting")) + "    " + position;
        }
    }
    internal Session(Dispatcher ui, Action<string> stopped, CursorLibrary library, HashSet<nint>? ignored = null)
    {
        this.library = library;
        this.ignored = ignored ?? [];
        this.ui = ui; this.stopped = stopped;
        clock = new DispatcherTimer(DispatcherPriority.Input, ui) { Interval = TimeSpan.FromMilliseconds(16) };
        clock.Tick += Tick;
    }
    void Watch(WindowTarget target)
    {
        if (!target.Available(out _)) throw new InvalidOperationException(T("ChooseVisible"));
        // Only one mouse may control a given window at a time.
        var lease = new Mutex(false, $@"Local\SickPointer.Window.v1.{target.Pid}.{target.Handle}", out bool created);
        if (!created) { lease.Dispose(); throw new TargetBusyException(); }
        watches.Add(lease);
        watches.Add(new WindowLifetime(target, () => RequestStop(T("TargetClosed"))));
    }
    PointerLane Add(WindowTarget target, int index, bool practice = false)
    {
        Watch(target);
        var sprite = new CursorSprite(index, library.Style(index));
        try
        {
            var lane = new PointerLane(target, sprite, ignored, practice);
            lanes.Add(index, lane);
            if (index <= Seat.FirstLocal) localSprite = sprite;
            sprite.Prepare(Math.Max(96, Win.GetDpiForWindow(target.Handle)));
            return lane;
        }
        catch
        {
            if (!lanes.ContainsKey(index)) { ignored.Remove(sprite.Hwnd); sprite.Dispose(); }
            throw;
        }
    }
    internal void StartLink(WindowTarget target, int seat, bool practice = false)
    {
        Mode = RunMode.Link;
        pipe = new LocalPointer(Add(target, seat, practice), ui, practice);
        clock.Start();
    }
    internal void StartDemo(WindowTarget a, WindowTarget b)
    {
        Mode = RunMode.Demo;
        Watch(a);
        demo = new TraceDemo(Add(b, 1, true));
        clock.Start();
    }
    internal void StartPair(Dictionary<int, WindowTarget> targets, Dictionary<nint, int> routes,
        double speed, bool keyPointer, HashSet<int> practice)
    {
        Mode = RunMode.Pair;
        foreach (var (seat, target) in targets) Add(target, seat, practice.Contains(seat));
        var router = new DeviceRouter(routes, lanes, speed, keyPointer);
        surface = new CaptureSurface(router, RequestStop);
        ignored.Add(surface.Handle);
        badge = new SessionBadge(keyPointer, targets[0].Handle, lanes.Keys.ToArray());
        ignored.Add(badge.Handle);
        badge.Show();
        surface.StartReceiving();
        Win.SetWindowPos(badge.Handle, -1, 0, 0, 0, 0, Win.NoActivate | Win.NoMove | Win.NoSize | Win.Show);
        Tick(null, EventArgs.Empty);
        clock.Start();
    }

    void Tick(object? sender, EventArgs e)
    {
        if (stopping || finished) return;
        if (surface != null && Win.GetForegroundWindow() != surface.Handle)
        { RequestStop(T("InputRestored")); return; }
        if (pipe?.Error.Length > 0) { RequestStop(pipe.Error); return; }
        surface?.Tick();
        if (badge != null) simultaneous |= badge.Report(lanes) > 1;
        pipe?.Watch();
        Keys?.Tick(Environment.TickCount64);
        demo?.Tick();
        foreach (var lane in lanes.Values)
        {
            if (!lane.Refresh() && lane.Failed) { RequestStop(lane.Error); return; }
            lane.Render();
        }
    }
    internal void RequestStop(string why)
    {
        if (stopping || finished) return;
        stopping = true;
        surface?.StopReceiving();
        ui.BeginInvoke(DispatcherPriority.Send, new Action(() => { if (!finished) stopped(why); }));
    }
    public void Dispose()
    {
        if (finished) return;
        finished = true;
        clock.Stop();
        clock.Tick -= Tick;
        if (badge != null) { ignored.Remove(badge.Handle); badge.Dispose(); }
        if (surface != null) { ignored.Remove(surface.Handle); surface.End(); }
        pipe?.Dispose();
        foreach (var l in lanes.Values) l.Dispose();
        foreach (var w in watches) w.Dispose();
        if (Mode == RunMode.Pair && lanes.Count != 0)
            Summary = string.Join(" · ", lanes.Select(p => T("MouseClicks", Seat.Name(p.Key), p.Value.Count))) +
                (simultaneous ? T("Simultaneous") : "");
        lanes.Clear();
        watches.Clear();
    }
}
