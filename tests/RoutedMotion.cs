using System.Diagnostics;
using System.Windows.Threading;
using SickPointer;
using Point = System.Drawing.Point;

internal static partial class Checks
{
    static void MotionOrdering()
    {
        var events = new List<Packet>();
        using var stream = new MotionStream(events.Add);
        stream.Accept(new(1, 0, 1, 2));
        stream.Accept(new(2, 0, 3, 4));
        Check(events.Count == 2 && events[0].Device == 1 && events[1].Device == 2,
            "both first movements are synchronous without a timer or cross-seat throttle");
        for (int i = 0; i < 100; i++)
        {
            stream.Accept(new(1, 0, 2, -3));
            stream.Accept(new(2, 0, -5, 1));
        }
        stream.Flush();
        Check(events.Where(p => p.Device == 1).Sum(p => p.Y) == -298 &&
              events.Where(p => p.Device == 2).Sum(p => p.X) == -497,
            "button boundary flush preserves both devices' signed deltas");
        stream.Accept(new(1, 0, 32000, 15000, Motion: 1));
        stream.Accept(new(1, 0, 32600, 17000, Motion: 1));
        stream.Accept(new(1, 0, 3, -1));
        stream.Flush();
        Check(events[^2] is { Motion: 1, X: 32600, Y: 17000 } && events[^1] is { Motion: 0, X: 3, Y: -1 },
            "absolute reports replace earlier positions before relative motion resumes");
        events.Clear();
        stream.Accept(new(1, 0, 77, 1));
        stream.Accept(new(1, 0, 23, 1));
        WaitFor(() => events.Sum(p => p.X) == 100, 500, "tail without session clock");
        Check(events.Sum(p => p.Y) == 2, "trailing delta wakes without subsequent messages or clicks");
        stream.Accept(new(2, 0, 7, 0));
        stream.Accept(new(2, 0, 8, 0));
        int before = events.Count;
        stream.Dispose();
        stream.Accept(new(1, 0, 9, 0));
        Pump(22);
        Check(events.Count == before, "stopping cancels late packets and ignores subsequent input");
    }

    // Zero-alpha, click-through targets. Real Win32 WM_MOUSEMOVE delivery and
    // visibility checks on the current desktop, without taking the foreground.
    sealed class MotionTarget : Form
    {
        readonly bool cover;
        internal int LastX = -1, Moves;
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= Win.ExNoActivate | Win.ExToolWindow | Win.ExLayered;
                if (!cover) p.ExStyle |= Win.ExTransparent;
                return p;
            }
        }
        internal MotionTarget(int seat, bool cover = false, Screen? monitor = null)
        {
            this.cover = cover;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            Text = $"SICK Pointer test receiver {seat}";
            ShowInTaskbar = false;
            TopMost = true;
            Opacity = 0;
            var area = (monitor ?? Screen.PrimaryScreen!).WorkingArea;
            Bounds = new(area.Left + 15, area.Top + seat * 120 + 18, Math.Min(1100, area.Width - 30), 85);
            Show();
            Win.SetWindowPos(Handle, -1, 0, 0, 0, 0, Win.NoActivate | Win.NoMove | Win.NoSize);
        }
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == Win.MouseMove)
            {
                Moves++;
                LastX = Win.Low(message.LParam);
                return;
            }
            base.WndProc(ref message);
        }
    }

    sealed class OffsetView(int seat, PointerStyle style) : IPointerView
    {
        readonly CursorSprite sprite = new(seat, style);
        readonly Point delta = new(SystemInformation.VirtualScreen.Left - SystemInformation.VirtualScreen.Width - 2048,
            SystemInformation.VirtualScreen.Top - 1600 - 200 * seat);
        public bool Automatic => sprite.Automatic;
        public nint Hwnd => sprite.Hwnd;
        internal bool Anchored(Point p) => sprite.Displayed is { } frame && Win.GetWindowRect(Hwnd, out var r)
            && r.Left + frame.Tip.X == p.X + delta.X && r.Top + frame.Tip.Y == p.Y + delta.Y;
        public void Hide() => ((IPointerView)sprite).Hide();
        public void Dispose() => sprite.Dispose();
        public void Draw(Point screen, bool down, uint dpi, CursorRole role)
            => sprite.Draw(new(screen.X + delta.X, screen.Y + delta.Y), down, dpi, role);
    }

    static void RoutedMotion(PointerStyle[] styles)
    {
        var monitor = Screen.AllScreens.OrderBy(s => s.Primary).First();
        using var targetA = new MotionTarget(0, monitor: monitor);
        using var targetB = new MotionTarget(1, monitor: monitor);
        var ignored = new HashSet<nint>();
        var va = new OffsetView(0, styles[0]);
        var vb = new OffsetView(1, styles[1]);
        using var a = new PointerLane(WindowTarget.Read(targetA.Handle, true)!, va, ignored);
        using var b = new PointerLane(WindowTarget.Read(targetB.Handle, true)!, vb, ignored);
        var router = new DeviceRouter(new() { [10] = 0, [20] = 2 }, a, b, 1);
        int count = Math.Min(1000, a.Bounds.Width - 24);
        Check(count > 100 && a.Move(10, 12) && b.Move(10 + count, 12) && va.Anchored(a.ScreenPoint)
            && vb.Anchored(b.ScreenPoint), "both layer hotspots follow actual receiver coordinates before the first maintenance tick");
        var loop = new DispatcherFrame();
        long[] sent = new long[count];
        long[][] ready = [new long[count], new long[count]];
        int[] sums = new int[2];
        using var stream = new MotionStream(p =>
        {
            router.Accept(p);
            int s = p.Device == 10 ? 0 : 1;
            int size = Math.Abs(p.X);
            Array.Fill(ready[s], Stopwatch.GetTimestamp(), sums[s], size);
            sums[s] += size;
            if (sums[0] == count && sums[1] == count) loop.Continue = false;
        });
        using var feed = new MotionFeed(_ =>
        {
            stream.Accept(new(10, DeviceKind.Mouse, 1, 0));
            stream.Accept(new(20, DeviceKind.Mouse, -1, 0));
        });
        feed.Start();
        var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
        var watch = Stopwatch.StartNew();
        timer.Tick += (_, _) =>
        {
            a.Refresh(); b.Refresh(); a.Render(); b.Render();
            if (watch.ElapsedMilliseconds > 4000) loop.Continue = false;
        };
        timer.Start();
        var work = Task.Factory.StartNew(() => feed.SendSamples(count, 1000, sent), TaskCreationOptions.LongRunning);
        Dispatcher.PushFrame(loop);
        timer.Stop();
        work.GetAwaiter().GetResult();
        WaitFor(() => targetA.LastX == 10 + count && targetB.LastX == 10, 1200, $"window delivery {a.Error} {b.Error}");
        Check(a.Position.X == targetA.LastX && b.Position.X == targetB.LastX && va.Anchored(a.ScreenPoint) &&
            vb.Anchored(b.ScreenPoint) && a.Count == targetA.Moves && b.Count == targetB.Moves,
            "opposite 1 kHz motion through both real windows, WM_MOUSEMOVE counts and final hotspots match");
        Check(a.Count > 2 && b.Count > 2 && Win.GetForegroundWindow() != targetA.Handle &&
            Win.GetForegroundWindow() != targetB.Handle, "routing never activates either receiver");
        for (int s = 0; s < 2; s++)
        {
            var times = ready[s].Select((t, i) => (t - sent[i]) * 1000d / Stopwatch.Frequency).Order().ToArray();
            Console.WriteLine($"   Routed 1000 x 2 seat {s + 1} updates={(s == 0 ? a.Count : b.Count) - 1} packet-to-layer median={times[count / 2]:F2} p95={times[count * 95 / 100]:F2} ms");
        }
    }

    static void RoutedEdges(PointerStyle[] styles)
    {
        var monitor = Screen.AllScreens.OrderBy(s => s.Primary).First();
        var rect = monitor.WorkingArea;
        using var left = new Receiver(rect.Left + 15, rect.Top + 18, true);
        using var right = new Receiver(rect.Left + 355, rect.Top + 18, true);
        var ignored = new HashSet<nint>();
        var va = new OffsetView(0, styles[0]);
        var vb = new OffsetView(1, styles[1]);
        using var a = new PointerLane(left.Target, va, ignored);
        using var b = new PointerLane(right.Target, vb, ignored);
        var router = new DeviceRouter(new() { [10] = 0, [20] = 2 }, a, b, 1);
        using var stream = new MotionStream(router.Accept);
        bool movedA = a.Move(10, 15), movedB = b.Move(30, 10);
        Check(left.Target.Pid != right.Target.Pid && movedA && movedB,
            $"independent non-activating receivers in two other processes {a.Error} {b.Error}".TrimEnd());
        for (int i = 0; i < 80; i++)
        {
            stream.Accept(new(10, 0, 2, 0));
            stream.Accept(new(20, 0, 1, 1));
        }
        stream.Flush();
        router.Accept(new(10, 0, Flags: 1));
        router.Accept(new(20, 0, Flags: 1));
        try { WaitFor(() => left[0] == 1 && right[0] == 1); }
        catch (TimeoutException e)
        {
            throw new TimeoutException($"down A={a.Position} {a.Error} {a.Bounds} [{string.Join(',', left.Metrics)}] " +
                $"B={b.Position} {b.Error} {b.Bounds} [{string.Join(',', right.Metrics)}]", e);
        }
        Check(left[10] == 170 && left[11] == 15 && right[10] == 110 && right[11] == 90,
            "both button presses follow all previous movements");
        stream.Accept(new(10, 0, 0, 8));
        stream.Accept(new(20, 0, 7, 0));
        WaitFor(() => left[11] == 23 && right[10] == 117);
        Check(left[1] != 0 && right[1] != 0 && va.Anchored(a.ScreenPoint) && vb.Anchored(b.ScreenPoint),
            "two simultaneous drag tails reach their own hotspot without a frame timer");
        router.Accept(new(20, 0, Flags: 2));
        router.Accept(new(20, 0, Flags: 1024, Data: 120));
        WaitFor(() => right[0] == 0 && right[4] == 120);
        Check(left[0] == 1 && left[4] == 0, "wheel and release stay with B while A is dragging");
        using var cover = new MotionTarget(0, true, monitor);
        Check(!a.Move(175, 24) && a.Failed && !Win.IsWindowVisible(va.Hwnd),
            "live occlusion cancels A's drag and hides its sprite immediately");
        WaitFor(() => left[9] >= 1 && left[0] == 0);
        Check(!b.Failed && b.Move(123, 95) && vb.Anchored(b.ScreenPoint),
            "uncovered B lane remains independent during A cancellation");
        Check(Win.GetForegroundWindow() != left.Target.Handle && Win.GetForegroundWindow() != right.Target.Handle,
            "no foreground activation during cross-process drags");
    }
}
