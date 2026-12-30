using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using SickPointer;
using Point = System.Drawing.Point;

internal static partial class Checks
{
    // Only this test process gets the sample messages. Neither the physical
    // pointer nor the foreground is needed for the offscreen timing run.
    sealed class MotionFeed(Action<int> receive) : NativeWindow, IDisposable
    {
        const int Sample = 0x8021;
        internal void Start() => CreateHandle(new CreateParams { Parent = -3 });
        internal void SendSamples(int count, int rate, long[] sent)
        {
            nint hwnd = Handle;
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++)
            {
                long goal = start + (long)i * Stopwatch.Frequency / rate;
                // The synthetic HID source runs on a separate test thread.
                while (Stopwatch.GetTimestamp() < goal) Thread.SpinWait(96);
                sent[i] = Stopwatch.GetTimestamp();
                if (!Win.PostMessage(hwnd, Sample, i, 0)) throw new InvalidOperationException("Test message failed");
            }
        }
        protected override void WndProc(ref Message msg)
        {
            if (msg.Msg == Sample) { receive((int)msg.WParam); return; }
            base.WndProc(ref msg);
        }
        public void Dispose() => DestroyHandle();
    }

    static void Motion()
    {
        MotionOrdering();
        var styles = new CursorLibrary(new(CursorStore.UserDirectory)).Styles();
        Console.WriteLine($"Real offscreen layers, current styles {Path.GetExtension(styles[0].Main)} / {Path.GetExtension(styles[1].Main)}. Intervals measure software submissions, not monitor FPS.");
        foreach (var (rate, seats) in new[] { (125, 1), (1000, 1), (1000, 2), (8000, 2) })
            MotionRun(rate, seats, styles);
        RoutedMotion(styles);
        RoutedEdges(styles);
    }

    static void MotionRun(int rate, int seats, PointerStyle[] styles)
    {
        int count = rate;
        long[] sent = new long[count];
        int[] received = new int[seats];
        long[][] submitted = Enumerable.Range(0, seats).Select(_ => new long[count]).ToArray();
        List<double>[] gaps = Enumerable.Range(0, seats).Select(_ => new List<double>(count)).ToArray();
        using var first = new CursorSprite(0, styles[0]);
        using var second = new CursorSprite(1, styles[1]);
        CursorSprite[] sprites = [first, second];
        Point Tip(int seat, int n) => new(SystemInformation.VirtualScreen.Left - 800 - n % 503, -1300 - seat * 500);
        for (int seat = 0; seat < seats; seat++) sprites[seat].Draw(Tip(seat, 0), false, 96);
        var loop = new DispatcherFrame();
        static double Ms(long t) => 1000d * t / Stopwatch.Frequency;
        void Submit(Packet packet)
        {
            int s = (int)packet.Device - 1, begin = received[s], end = begin + packet.X;
            sprites[s].Draw(Tip(s, end), false, 96);
            long now = Stopwatch.GetTimestamp();
            if (begin > 0) gaps[s].Add(Ms(now - submitted[s][begin - 1]));
            Array.Fill(submitted[s], now, begin, packet.X);
            received[s] = end;
            if (received[0] == count && received[^1] == count) loop.Continue = false;
        }
        using var stream = new MotionStream(Submit);
        using var feed = new MotionFeed(i =>
        {
            for (int s = 0; s < seats; s++) stream.Accept(new Packet(s + 1, DeviceKind.Mouse, 1, 0));
        });
        feed.Start();
        var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
        var watch = Stopwatch.StartNew();
        timer.Tick += (_, _) =>
        {
            if (watch.ElapsedMilliseconds > 4000) loop.Continue = false;
        };
        timer.Start();
        var work = Task.Factory.StartNew(() => feed.SendSamples(count, rate, sent), TaskCreationOptions.LongRunning);
        Dispatcher.PushFrame(loop);
        timer.Stop();
        work.GetAwaiter().GetResult();
        for (int s = 0; s < seats; s++)
        {
            var frame = sprites[s].Displayed!;
            var expected = Tip(s, count);
            Check(received[s] == count && Win.GetWindowRect(sprites[s].Hwnd, out var pos)
                && pos.Left + frame.Tip.X == expected.X && pos.Top + frame.Tip.Y == expected.Y,
                $"{rate} Hz x {seats} seat {s + 1} all deltas and final native layer hotspot exact");
            var latencies = submitted[s].Select((t, i) => Ms(t - sent[i])).Order().ToArray();
            var intervals = gaps[s].Order().ToArray();
            Check(intervals.Length > 1 && latencies[0] >= 0, "motion advances independently of session maintenance");
            static double Q(double[] values, double fraction) => values[(int)((values.Length - 1) * fraction)];
            Console.WriteLine($"   {rate} x {seats} seat {s + 1}  updates={intervals.Length + 1}  gap median={Q(intervals, .5):F2} p95={Q(intervals, .95):F2} max={intervals[^1]:F2} ms  packet-to-layer median={Q(latencies, .5):F2} p95={Q(latencies, .95):F2} ms");
        }
    }
}
