using System.Drawing;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO;
using System.Text;
using System.Text.Json;
using System.IO.Pipes;
using System.Windows.Threading;
using System.Windows.Forms;
using SickPointer;
using Button = SickPointer.Button;
using Point = System.Drawing.Point;

internal static partial class Checks
{
    // Each receiver is a real Win32 top-level window in its own process with
    // a stock EDIT and BUTTON. Status travels in test window captions only.
    sealed class Probe : Form
    {
        int holds, steps, downs, ups, scroll, rclick, middle, doubles, clicks, releases;
        int X, Y;
        readonly TextBox input = new() { Bounds = new(12, 115, 150, 32), TabStop = false, MaxLength = 8 };
        readonly System.Windows.Forms.Button btn = new() { Bounds = new(177, 111, 94, 34), Text = "Test", TabStop = false };
        readonly System.Windows.Forms.Timer life = new() { Interval = 30000 };
        readonly bool transparent;
        bool ready;
        internal Probe(int x, int y, bool transparent)
        {
            this.transparent = transparent;
            if (transparent) Opacity = 0;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.FromArgb(15, 28, 40);
            Bounds = new Rectangle(x, y, 295, 165);
            btn.Click += (_, _) => { clicks++; Publish(); };
            input.TextChanged += (_, _) => Publish();
            Controls.Add(input); Controls.Add(btn);
            life.Tick += (_, _) => Close(); life.Start();
        }
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                if (transparent || !ready) p.ExStyle |= Win.ExNoActivate;
                if (transparent) p.ExStyle |= Win.ExLayered | Win.ExTransparent | Win.ExToolWindow;
                return p;
            }
        }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!transparent) Win.SetWindowLongPtr(Handle, -20, Win.GetWindowLongPtr(Handle, -20) & ~Win.ExNoActivate);
            // QA- is the parent process's readiness signal. Publish only after
            // initial layout, style changes and the first Show have completed.
            BeginInvoke(new Action(() =>
            {
                if (transparent)
                    Win.SetWindowPos(Handle, -1, 0, 0, 0, 0, Win.NoActivate | Win.NoMove | Win.NoSize);
                ready = true;
                Publish();
            }));
        }
        void Publish()
        {
            if (!ready) return;
            Text = $"QA-{holds},{steps},{downs},{ups},{scroll},{rclick},{middle},{doubles},{clicks},{releases},{X},{Y},{input.Text}";
        }
        protected override void WndProc(ref Message m)
        {
            if (input != null && m.Msg is >= 0x200 and <= 0x20E or 0x1F)
            {
                switch ((uint)m.Msg)
                {
                    case Win.MouseMove: X = Win.Low(m.LParam); Y = Win.High(m.LParam); if ((m.WParam & 1) != 0) steps++; break;
                    case Win.LDown: holds = 1; downs++; break;
                    case Win.LDbl: holds = 1; downs++; doubles++; break;
                    case Win.LUp: holds = 0; ups++; break;
                    case Win.RDown: case Win.RDbl: rclick++; break;
                    case Win.MDown: case Win.MDbl: middle++; break;
                    case Win.Wheel: scroll += Win.High(m.WParam); break;
                    case Win.CancelMode: releases++; holds = 0; break;
                }
                Publish();
                return;
            }
            base.WndProc(ref m);
        }
    }
    sealed class Receiver : IDisposable
    {
        readonly Process proc;
        internal readonly WindowTarget Target;
        internal Receiver(int x, int y, bool transparent = false)
        {
            string option = transparent ? "--transparent-receiver" : "--receiver";
            proc = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{option} {x} {y}") { UseShellExecute = false })!;
            WindowTarget? found = null;
            WaitFor(() =>
            {
                proc.Refresh();
                // Borderless test forms can have a hidden owner (not MainWindowHandle).
                foreach (var h in Win.TopLevels())
                    if (Win.GetWindowThreadProcessId(h, out var pid) > 0 && pid == proc.Id && Win.Name(h).StartsWith("QA-"))
                        if ((found = WindowTarget.Read(h)) != null) return true;
                return false;
            }, 5000, "receiver startup");
            Target = found!;
        }
        internal string[] Metrics
        {
            get
            {
                // The window may be updating its caption while the parent
                // samples it. Never treat a transient empty title as a result.
                for (int attempt = 0; attempt < 12; attempt++)
                {
                    string title = Win.Name(Target.Handle);
                    if (title.StartsWith("QA-", StringComparison.Ordinal) && title[3..].Split(',') is { Length: 13 } fields)
                        return fields;
                    if (proc.HasExited || !Target.Alive) break;
                    Thread.Sleep(1);
                }
                throw new InvalidDataException($"Missing test receiver status. Alive={Target.Alive} Exited={proc.HasExited}");
            }
        }
        internal int this[int i] => int.Parse(Metrics[i]);
        public void Dispose()
        {
            if (!proc.HasExited && Target.Alive) Win.PostMessage(Target.Handle, Win.Close, 0, 0);
            proc.WaitForExit(1000);
            proc.Dispose();
        }
    }
    [StructLayout(LayoutKind.Sequential)]
    struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput data);
    static uint? LastInputStamp()
    {
        var info = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
        return GetLastInputInfo(ref info) ? info.Time : null;
    }
    static void Desktop()
    {
        nint original = Win.GetForegroundWindow();
        uint? startStamp = LastInputStamp();
        Win.GetCursorPos(out var oldPointer);
        var work = Screen.AllScreens.OrderBy(s => s.Bounds.Contains(oldPointer)).First().WorkingArea;
        int x = work.Left + 45, y = work.Top + 95;
        using var first = new Receiver(x, y);
        using var second = new Receiver(x + 380, y);
        using var watch = new WindowLifetime(second.Target, () => { });
        using var sample = new Fixture();
        var styles = new CursorLibrary(sample.Store);
        var added = styles.Prepare([sample.First]);
        styles.Import(added);
        var pack = styles.Catalog.Find(added.Packs.Single().Id);
        styles.Select(0, new(pack.Id, null, 150, false));
        styles.Select(1, new(pack.Id, pack.Resolve(null, CursorRole.IBeam).Asset.Id, 100, true));
        var selected = styles.Styles();
        var viewA = new CursorSprite(0, selected[0]);
        var viewB = new CursorSprite(1, selected[1]);
        var ignored = new HashSet<nint>();
        using var a = new PointerLane(first.Target, viewA, ignored);
        using var b = new PointerLane(second.Target, viewB, ignored);
        static bool Anchored(CursorSprite sprite, PointerLane lane)
        {
            if (sprite.Displayed is not { } frame || !Win.GetWindowRect(sprite.Hwnd, out var bounds)) return false;
            return bounds.Bounds.Left + frame.Tip.X == lane.ScreenPoint.X && bounds.Bounds.Top + frame.Tip.Y == lane.ScreenPoint.Y;
        }
        Pump(100); Check(new[] { first, second }.All(c => (Win.GetWindowLongPtr(c.Target.Handle, -20) & Win.ExNoActivate) == 0), "normal activatable test windows");
        Check(first.Target.Pid != second.Target.Pid && first.Target.Pid != Environment.ProcessId, "two independent Windows receivers on the current desktop");
        Console.WriteLine($"    foreground {original} now {Win.GetForegroundWindow()} A {first.Target.Handle} B {second.Target.Handle}"); Check(Win.GetForegroundWindow() == original, "test receivers showed without stealing focus");
        Console.WriteLine($"    A {a.Bounds} B {b.Bounds}");
        Check(a.Move(35, 34) && b.Move(57, 41), "background motion to both clients " + a.Error + " " + b.Error);
        a.Render(); b.Render(); Pump(30);
        Check(ignored.Count == 2 && ignored.All(Win.IsWindowVisible), "both cursor sprites are visible");
        var expectedA = new CursorPainter(0, selected[0]);
        uint dpi = Math.Max(96, Win.GetDpiForWindow(a.Target.Handle));
        var oldB = viewB.Displayed;
        Check(viewA.Displayed!.Pixels.SequenceEqual(expectedA.Frame(CursorRole.Arrow, false, dpi, 0).Pixels) &&
            !viewA.Displayed.Pixels.SequenceEqual(oldB!.Pixels) && Anchored(viewA, a) && Anchored(viewB, b),
            "two live styles and hot spots aligned with actual screen coordinates");
        WaitFor(() => { b.Render(); return viewB.Displayed != oldB; }, 1000, "B ANI playback");
        Check(Anchored(viewB, b) && viewB.Displayed!.Tip != oldB!.Tip, "stationary ANI changes frame and origin without moving the click point");
        Check(Win.GetForegroundWindow() == original, "showing cursor overlays does not activate either one");
        Check(!a.Move(-1, 0) && !b.Move(5, b.Bounds.Height) && !a.Move(double.NaN, 6), "reject invalid coordinates");
        Dictionary<nint, int> routes = new() { [10] = 0, [11] = 1, [20] = 2, [21] = 3 };
        var router = new DeviceRouter(routes, a, b, 1.0);
        Packet Mouse(int dev, int dx = 0, int dy = 0, ushort flags = 0, ushort data = 0) => new(dev, 0, dx, dy, flags, data);
        Packet Key(int dev, ushort vk, ushort f = 0) => new(dev, DeviceKind.Keyboard, Vk: vk, Scan: 30, KeyFlags: f);
        router.Accept(Mouse(101, 10, 45, 1)); router.Accept(Mouse(11, 55, 21, 1));
        Check(a.Position == new Point(35, 34) && a.Buttons == 0, "ignore unknown devices and wrong input class");
        router.Accept(Mouse(10, flags: 1)); router.Accept(Mouse(20, flags: 1));
        WaitFor(() => first[0] == 1 && second[0] == 1);
        Check(a.Buttons == 1 && b.Buttons == 1, "both processes observed left-down at the same time");
        a.Render(); b.Render();
        Check(Anchored(viewA, a) && Anchored(viewB, b), "both press effect origins anchored during simultaneous drags");
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 60; ++i)
        {
            router.Accept(Mouse(10, 2, 1)); router.Accept(Mouse(20, 3, 0));
            if (i % 6 == 0) { a.Render(); b.Render(); Pump(3); }
        }
        WaitFor(() => first[1] == 60 && second[1] == 60, 2500, "parallel drag counts");
        Console.WriteLine($"    two overlapping 60-step drags took {sw.ElapsedMilliseconds} ms");
        Check(first[10] == 155 && first[11] == 94 && second[10] == 237 && second[11] == 41, "actual receiver coordinates for interleaved raw packets");
        router.Accept(Mouse(10, flags: 2)); router.Accept(Mouse(20, flags: 4));
        WaitFor(() => first[3] == 1 && second[5] == 1);
        Check(second[0] == 1 && first[0] == 0, "one seat releases while other drags and right clicks");
        router.Accept(Mouse(20, flags: 10));
        router.Accept(Mouse(10, flags: 48));
        router.Accept(Mouse(20, flags: 1024, data: 65416));
        router.Accept(Mouse(10, flags: 1024, data: 120));
        WaitFor(() => first[6] == 1 && second[3] == 1 && second[4] == -120 && first[4] == 120);
        Check(first[5] == 0 && second[6] == 0 && a.Buttons == 0 && b.Buttons == 0, "middle, right and signed wheel events isolated");
        a.Move(25, 26); a.Click(Button.Left); a.Click(Button.Left);
        WaitFor(() => first[7] >= 1);
        Check(first[7] == 1 && second[7] == 0, "double click stays on its own lane");
        Check(a.Move(30, 124) && b.Move(34, 124) && a.Click(Button.Left) && b.Click(Button.Left), "click actual EDIT child windows");
        a.Render(); b.Render();
        Check(Anchored(viewA, a) && Anchored(viewB, b) &&
            (viewA.Displayed!.Pixels.SequenceEqual(expectedA.Frame(CursorRole.IBeam, false, dpi, 0).Pixels) ||
             viewA.Displayed.Pixels.SequenceEqual(expectedA.Frame(CursorRole.IBeam, false, dpi, 55).Pixels)),
            "A follows the text cursor in an independent native EDIT control");
        router.Accept(Key(11, 16)); router.Accept(Key(21, 65)); router.Accept(Key(11, 66));
        router.Accept(Key(11, 16, 1)); router.Accept(Key(11, 67)); router.Accept(Key(21, 68));
        Pump(90);
        Check(first.Metrics[12] == "Bc" && second.Metrics[12] == "ad", "independent fields and per-device modifier state in two real processes");
        router.Accept(Key(11, 8));
        WaitFor(() => first.Metrics[12] == "B");
        Check(second.Metrics[12] == "ad", "simulated backspace routed to A only");
        Check(a.Move(212, 130) && a.Click(Button.Left), "deliver left click to native button");
        a.Render();
        Check(Anchored(viewA, a) && viewA.Displayed!.Pixels.SequenceEqual(expectedA.Frame(CursorRole.Hand, false, dpi, 0).Pixels),
            "automatic hand cursor matches a real button in another process");
        Pump(120);
        Check(first[8] == 1 && second[8] == 0, "standard Windows button performed exactly one click");
        Check(Win.GetForegroundWindow() == original, "cross-process moves, drags, keyboard and clicks preserve foreground");
        Win.GetCursorPos(out var current);
        uint? finalStamp = LastInputStamp();
        Console.WriteLine($"    Windows last-input timestamp changed: {startStamp != finalStamp}. System pointer moved: {current != oldPointer}.");
        Check(current == oldPointer, "system cursor position unchanged during parallel operations (if interrupted rerun when idle)");
        Check(b.Move(90, 30) && b.Press(Button.Left), "begin drag before disconnect");
        b.Cancel();
        WaitFor(() => second[9] > 0 && second[0] == 0);
        Check(b.Buttons == 0, "release and cancel are received on interrupted drag");
        using (var cover = new Receiver(x + 380, y))
        {
            // The first top-level handle is visible before WinForms has completed
            // its startup and z-order changes. Verify actual occlusion with
            // Windows' own hit test, independently of the routing code.
            var testPoint = new Point(b.Bounds.Left + 50, b.Bounds.Top + 40);
            Win.SetWindowPos(cover.Target.Handle, -1, b.Bounds.Left, b.Bounds.Top, 0, 0, Win.NoSize | Win.NoActivate | Win.Show);
            WaitFor(() => Win.Root(Win.WindowFromPoint(testPoint)) == cover.Target.Handle && !Win.Cloaked(cover.Target.Handle), 2000, "test occluder is not topmost");
            int before = second[2];
            bool moved = b.Move(50, 40);
            bool clicked = b.Click(Button.Left);
            Pump(35);
            Check(!moved && !clicked && cover[2] == 0 && second[2] == before, "occluded client blocks dispatch and neither window gets the click");
        }
        Check(b.Move(50, 40), "uncover recovers motion");
        var keysOnly = new DeviceRouter(new() { { 10, 0 }, { 21, 3 } }, a, b, 1, true);
        var prev = a.Position;
        keysOnly.Accept(Key(21, 39));
        keysOnly.Accept(Key(21, 39, 1));
        Check(a.Position == prev && b.Position == new Point(51, 40), "keyboard-controlled B can nudge one pixel without moving A");
        keysOnly.Accept(Key(21, 32));
        keysOnly.Accept(Key(21, 40));
        keysOnly.TickKeys(Environment.TickCount64 + 300);
        keysOnly.Accept(Key(21, 40, 1));
        WaitFor(() => second[0] == 1);
        Check(b.Position.Y > 41 && second[0] == 1 && a.Buttons == 0, "keyboard pointer supports simultaneous drag and acceleration");
        keysOnly.Accept(Key(21, 32, 1)); keysOnly.Accept(Key(21, 33));
        WaitFor(() => second[0] == 0 && second[4] == 0);
        Check(b.Buttons == 0 && second[4] == 0, "keyboard pointer release and scroll");
        router.Accept(new(10, DeviceKind.Mouse, 0, 0, Motion: 1));
        Check(a.Position == Point.Empty, "absolute input clamps at client origin");
        PipeChecks(b, second);
        bool gone = false;
        using var life = new WindowLifetime(first.Target, () => gone = true);
        Win.PostMessage(first.Target.Handle, Win.Close, 0, 0);
        WaitFor(() => gone);
        Check(!a.Move(45, 45) && a.Failed, "destroyed window invalidates lane");
        Check(Win.GetForegroundWindow() == original, "no focus theft across test run");
    }

    static void PipeChecks(PointerLane lane, Receiver receiver)
    {
        using var endpoint = new LocalPointer(lane, Dispatcher.CurrentDispatcher);
        Task client = Task.Run(async () =>
        {
            using var p = new NamedPipeClientStream(".", endpoint.Name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await p.ConnectAsync(1800);
            using var read = new StreamReader(p); using var send = new StreamWriter(p, new UTF8Encoding(false)) { AutoFlush = true };
            async Task<JsonElement> Run(string cmd)
            {
                await send.WriteLineAsync(cmd);
                var result = await read.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3));
                return JsonSerializer.Deserialize<JsonElement>(result!);
            }
            Check((await Run("""{"op":"status"}""")).GetProperty("width").GetInt32() == lane.Bounds.Width, "local capability pipe reports client dimensions");
            Check(!(await Run("""{"op":"type","text":"x"}""")).GetProperty("ok").GetBoolean(), "no text operation in program interface");
            Check(!(await Run("bad-json")).GetProperty("ok").GetBoolean(), "invalid JSON rejected");
            Check(!(await Run("""{"op":"move","x":-1,"y":20}""")).GetProperty("ok").GetBoolean(), "off-client commands fail closed");
            Check((await Run("""{"op":"move","x":95,"y":51}""")).GetProperty("ok").GetBoolean(), "valid pipe motion");
            Check((await Run("""{"op":"down"}""")).GetProperty("buttons").GetInt32() == 1, "reserve independent drag");
            Check((await Run("""{"op":"moveBy","dx":41,"dy":1}""")).GetProperty("x").GetInt32() == 136, "relative move on same connection");
        });
        WaitFor(() => client.IsCompleted, 6000);
        client.GetAwaiter().GetResult();
        WaitFor(() => !endpoint.Connected && receiver[9] >= 2);
        Check(lane.Buttons == 0 && receiver[0] == 0 && receiver[10] == 136, "abrupt pipe close cancels held button in target application");
        endpoint.Dispose();
        WaitFor(() => endpoint.Service.IsCompleted);
        Check(endpoint.Service.IsCompletedSuccessfully, "pipe shuts down cleanly");
    }
}
