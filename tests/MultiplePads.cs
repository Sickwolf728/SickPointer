using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Threading;
using SickPointer;

internal static partial class Checks
{
    // Exercise the SDK against the same WinForms practice controls used
    // by the panel. The test never captures the desktop or moves the OS cursor.
    static void MultiplePads(string example)
    {
        var ui = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(ui));
        var outside = SystemInformation.VirtualScreen.Left - 9000;
        int[] seats = [2, 26, -2, -15];
        Rectangle[] slots = seats.Select((_, i) => new Rectangle(outside + 520 * i, -6500, 460, 530)).ToArray();
        var cancelled = new PracticeWindows();
        var pending = cancelled.Open([slots[0]], [seats[0]]);
        cancelled.Dispose();
        using (var group = new PracticeWindows())
        {
            var saved = Environment.GetEnvironmentVariable("SP_TEST_AUX_WINDOW");
            Task<WindowTarget[]> open;
            try
            {
                Environment.SetEnvironmentVariable("SP_TEST_AUX_WINDOW", "1");
                open = group.Open(slots, seats);
            }
            finally { Environment.SetEnvironmentVariable("SP_TEST_AUX_WINDOW", saved); }
            WaitFor(() => pending.IsCompleted && open.IsCompleted, 12500, "offscreen practice group");
            var windows = open.GetAwaiter().GetResult();
            Check(pending.IsCanceled && windows.Length == 4 && windows.Select(w => w.Pid).Distinct().Count() == 4,
                "cancel during startup and reopen four separate practice processes");
            Check(windows.Select((w, i) => w.Caption.Contains(Seat.Name(seats[i]) + " 练习窗口") &&
                w.Available(out var rect) && !rect.IntersectsWith(SystemInformation.VirtualScreen)).All(v => v),
                "practice captions match C, AA, 1 and 14 offscreen");
            var children = windows.Select(w => w.Pid).ToHashSet();
            var indicators = Win.TopLevels().Where(h => Win.GetWindowThreadProcessId(h, out var pid) != 0 &&
                children.Contains(pid) && Win.Name(h) == "SICK Pointer auxiliary test window").ToArray();
            Check(indicators.Length == 4 && windows.All(w => !indicators.Contains(w.Handle)),
                "the four auxiliary windows from the same processes are never bound as practice targets");
            group.Dispose();
            WaitFor(() => windows.All(w => !w.Alive) && indicators.All(h => !Win.IsWindow(h)), 5000, "practice processes released");
            Check(windows.All(w => !Win.IsWindow(w.Handle)), "closing the group releases all practice windows");
        }

        HashSet<nint> ignored = [];
        List<PracticePad> pads = [];
        List<PointerLane> lanes = [];
        List<LocalPointer> pipes = [];
        try
        {
            var spaces = PracticeWindows.ArrangeScreens(Screen.AllScreens.Select(s => s.WorkingArea), 96, 3, []);
            if (spaces.Length != 3) throw new Exception("Not enough room for three practice controls");
            for (int i = 0; i < 3; i++)
            {
                int seat = Seat.FirstLocal - i;
                var pad = new PracticePad(seat, spaces[i], 0)
                    { ShowInTaskbar = false, Opacity = 0, TopMost = true };
                pads.Add(pad);
                pad.Show();
                WaitFor(() => pad.Text.Contains("练习窗口"), 2000, "test practice caption");
                Win.SetWindowLongPtr(pad.Handle, -20, Win.GetWindowLongPtr(pad.Handle, -20) |
                    Win.ExNoActivate | Win.ExTransparent | Win.ExLayered);
                Win.SetWindowPos(pad.Handle, -1, 0, 0, 0, 0, Win.NoActivate | Win.NoMove | Win.NoSize);
                var target = WindowTarget.Read(pad.Handle, true) ?? throw new Exception("missing private practice pad");
                var lane = new PointerLane(target, new OffsetView(i, PointerStyle.Default(seat)), ignored, practice: true);
                lanes.Add(lane);
                pipes.Add(new LocalPointer(lane, ui, practice: true));
            }
            var start = new ProcessStartInfo("node") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            start.ArgumentList.Add(Path.GetFullPath(example));
            foreach (var pipe in pipes) start.ArgumentList.Add(pipe.Name);
            start.ArgumentList.Add(pipes[0].Name); // A repeated argument must not double the first drag.
            using var node = Process.Start(start)!;
            WaitFor(() => node.HasExited, 12000, "SDK command");
            Check(node.ExitCode == 0, "one SDK command controls three independent practice mice " + node.StandardError.ReadToEnd());
            WaitFor(() => pipes.All(p => !p.Connected), 3000, "SDK release");
            Check(pads.All(p => p.Text.Contains("轨迹 1  点击 1  滚轮 2")) && lanes.All(l => l.Buttons == 0),
                "every practice pad receives one drag, one click and two scroll steps without a stuck button");
        }
        finally
        {
            foreach (var pipe in pipes) pipe.Dispose();
            foreach (var lane in lanes) lane.Dispose();
            foreach (var pad in pads) pad.Dispose();
        }
        WaitFor(() => pipes.All(p => p.Service.IsCompleted), 4000);
        Check(ignored.Count == 0 && pipes.All(p => p.Service.IsCompletedSuccessfully), "practice connections and all sprites released");
    }
}
