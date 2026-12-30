using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Interop;
using SickPointer;
using Button = System.Windows.Controls.Button;

internal static partial class Checks
{
    static void Workspace()
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var area = Screen.PrimaryScreen!.WorkingArea;
        using var left = new Receiver(area.Left + 155, area.Top + 120);
        using var right = new Receiver(area.Left + 510, area.Top + 120);
        var ignored = new HashSet<nint>();
        using var a = new PointerLane(left.Target, new CursorSprite(0), ignored);
        using var b = new PointerLane(right.Target, new CursorSprite(1), ignored);
        var routes = new Dictionary<nint, int> { { 10, 0 }, { 11, 1 }, { 20, 2 }, { 21, 3 } };
        var router = new DeviceRouter(routes, a, b, 1);
        var prior = Win.GetForegroundWindow();
        string reason = "";
        var surface = new CaptureSurface(router, s => reason = s);
        var surfaceId = surface.Handle; ignored.Add(surfaceId);
        try
        {
            surface.StartReceiving();
            Check(Win.GetForegroundWindow() == surface.Handle, "foreground input surface started on this Windows desktop");
            Check(Win.GetWindowRect(surface.Handle, out var outer) && outer.Bounds == SystemInformation.VirtualScreen, "surface covers all monitors even at negative coordinates");
            Check(Win.WindowFromPoint(b.ScreenPoint) == surface.Handle, "glass hit-test catches physical clicks");
            Check(a.Move(10, 15) && b.Move(50, 15), "input targets under glass");
            a.Render(); b.Render();
            for (int i = 0; i < 85; i++) { surface.Accept(new(10, 0, 2, 0)); surface.Accept(new(20, 0, 1, 1)); }
            surface.Accept(new(10, 0, Flags: 1)); surface.Accept(new(20, 0, Flags: 1));
            surface.Accept(new(20, 0, 7, 0)); surface.Accept(new(10, 0, 0, 6));
            WaitFor(() => left[11] == 21 && right[10] == 142, 800, "physical movement tail without a session tick");
            Check(left[0] == 1 && right[0] == 1 && left[10] == 180 && left[11] == 21 && right[10] == 142 && right[11] == 100, "coalesced 170 motion packets separated across two held pointers");
            Check(Win.GetForegroundWindow() == surface.Handle && reason == "", "two drags under glass never activate the targets");
            surface.Accept(new(10, 0, Flags: 2)); surface.Accept(new(20, 0, Flags: 2));
            surface.Accept(new(42, DeviceKind.Keyboard, Vk: 27));
            Check(reason.Contains("退出"), "unpaired Escape works");
            Win.PostMessage(surface.Handle, Win.DeviceChange, 2, 10);
            Pump(35);
            Check(reason.Contains("断开"), "unplug notification requests shutdown");
        }
        finally { surface.End(); }
        Check(!Win.IsWindow(surfaceId), "surface released");
        Console.WriteLine($"   previous focus restored by Windows {Win.GetForegroundWindow() == prior}");
    }

    static void Panel()
    {
        var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var settings = new Bindings { MouseA = "mA", MouseB = "mB" };
        var panel = new PanelWindow(settings, () => [new(-210, DeviceKind.Mouse, "mA", "模拟 A"), new(-220, DeviceKind.Mouse, "mB", "模拟 B"),
            new(-230, DeviceKind.Mouse, "mC", "模拟 C"), new(-240, DeviceKind.Mouse, "mD", "模拟 D")], false)
        { ShowActivated = false, ShowInTaskbar = false, Left = -16000, Top = -16000, WindowStartupLocation = WindowStartupLocation.Manual };
        panel.Show();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(panel.Dispatcher));
        var controller = new WindowInteropHelper(panel).Handle;
        var original = Win.GetForegroundWindow();
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static WindowTarget[] Pads() => Win.TopLevels().Where(h => Win.Name(h).Contains("练习窗口") && Win.Name(h).Contains("SICK Pointer"))
            .Select(h => WindowTarget.Read(h)).OfType<WindowTarget>().ToArray();
        Check(Pads().Length == 0, "no previous practice windows");
        try
        {
            Click(panel.TryBtn);
            WaitFor(() => panel.State.Text == "练习中" || panel.TryBtn.IsEnabled, 8000, "practice UI failed to start");
            Check(panel.State.Text == "练习中" && Pads().Length == 2, "practice mode launched two live Windows processes " + panel.Info.Text);
            var windows = Pads();
            var b = windows.First(p => p.Caption.Contains("B"));
            var a = windows.First(p => p.Caption.Contains("A"));
            Check(windows.All(w => (Win.GetWindowLongPtr(w.Handle, -20) & Win.ExNoActivate) == 0),
                "practice windows can be activated by the user after startup");
            Console.WriteLine($"    start orig {original} now {Win.GetForegroundWindow()} A {a.Handle} B {b.Handle} controller {controller}");
            Check(b.Pid != a.Pid && !Win.IsIconic(b.Handle) && Win.GetForegroundWindow() != b.Handle, "B window is independent and not the foreground window");
            Check(a.Available(out var left) && b.Available(out var right) && !left.IntersectsWith(right), "visible practice clients are side by side");
            WaitFor(() => Win.Name(b.Handle).Contains("轨迹 1"), 3000, "practice active stroke");
            Console.WriteLine($"    original {original} now {Win.GetForegroundWindow()} A {a.Handle} B {b.Handle} controller {controller} status {panel.State.Text} {panel.Info.Text}");
            Check(panel.State.Text == "练习中" && Win.GetForegroundWindow() == original, "practice animation does not require focus");
            Pump(250); Check(Win.Name(a.Handle).Contains("轨迹 0  点击 0  滚轮 0"), "practice A counters idle " + Win.Name(a.Handle));
            Win.PostMessage(a.Handle, Win.Close, 0, 0);
            WaitFor(() => panel.TryBtn.IsEnabled && Pads().Length == 0, 4000);
            Check(panel.State.Text == "待机", "closing A gracefully ends exercise and closes B");
            panel.ApiTab.IsChecked = true;
            Click(panel.LinkBtn);
            Click(panel.StopBtn);
            Click(panel.LinkBtn);
            WaitFor(() => panel.Copy.IsEnabled || panel.LinkBtn.IsEnabled, 8000);
            Check(panel.Endpoint.Text.StartsWith("SickPointer-") && panel.Copy.IsEnabled && Pads().Length == 1, "immediate cancellation and restart leaves one independent practice window");
            var name = panel.Endpoint.Text;
            var receiver = Pads().Single();
            Click(panel.LinkBtn);
            WaitFor(() => panel.LinkBtn.IsEnabled, 8000);
            var secondName = panel.Endpoint.Text;
            Check(Pads().Length == 2 && secondName != name && panel.Copy.IsEnabled, "second pad has a fresh endpoint");
            var other = Pads().Single(p => p.Handle != receiver.Handle);
            Check(receiver.Available(out var r1) && other.Available(out var r2) && !r1.IntersectsWith(r2),
                "new independent practice pads start in separate visible areas");
            var js = new ProcessStartInfo("node") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            js.ArgumentList.Add(Path.GetFullPath("sdk/practice.cjs"));
            js.ArgumentList.Add(name);
            js.ArgumentList.Add(secondName);
            using var node = Process.Start(js)!;
            WaitFor(() => node.HasExited, 10000, "Node client timeout");
            Check(node.ExitCode == 0, "external Node.js SDK round trip " + node.StandardError.ReadToEnd());
            Pump(80);
            Check(Pads().All(t => Win.Name(t.Handle).Contains("轨迹 1  点击 1  滚轮 2")), "both practice processes independently report one SDK drag, click and two wheel steps");
            Win.PostMessage(controller, Win.Hotkey, 0x4B1, 0);
            WaitFor(() => panel.LinkBtn.IsEnabled && Pads().Length == 0, 4000);
            Check(panel.State.Text == "待机" && !panel.Copy.IsEnabled && panel.Endpoint.Text != name, "emergency stop path revokes endpoint and restores UI");
            panel.DeviceTab.IsChecked = true;
            Click(panel.PairBtn);
            WaitFor(() => !panel.IsVisible || panel.PairBtn.IsEnabled, 7000, "dual UI startup");
            Check(!panel.IsVisible && panel.State.Text == "双人模式" && Pads().Length == 2, "paired workspace launches from WPF control panel " + panel.Info.Text);
            var capture = Win.GetForegroundWindow();
            Check(Win.GetWindowThreadProcessId(capture, out uint pid) != 0 && pid == Environment.ProcessId && capture != controller, "dual session holds one input surface for both seats");
            Pump(60);
            Check(Win.GetForegroundWindow() == capture && !panel.IsVisible, "hidden control panel does not disturb active input workspace");
            Win.PostMessage(capture, Win.DeviceChange, 2, -210);
            WaitFor(() => panel.IsVisible && Pads().Length == 0, 2000);
            Check(!Win.IsWindow(capture) && panel.Info.Text.Contains("断开"), "device removal in actual dispatcher tears down workspace and restores panel");
            Click(panel.AddDevice); Click(panel.AddDevice);
            settings[4] = "mC"; settings[6] = "mD";
            Click(panel.PairBtn);
            WaitFor(() => !panel.IsVisible || panel.PairBtn.IsEnabled, 10000, "four mouse UI startup");
            Check(!panel.IsVisible && panel.State.Text.Contains('4') && Pads().Length == 4, "four-pair workspace launches via the same UI " + panel.Info.Text);
            capture = Win.GetForegroundWindow();
            Check(Win.GetWindowThreadProcessId(capture, out pid) != 0 && pid == Environment.ProcessId && capture != controller,
                "a single capture surface serves all four hardware routes");
            Win.PostMessage(capture, Win.DeviceChange, 2, -240);
            WaitFor(() => panel.IsVisible && Pads().Length == 0, 3500);
            Check(!Win.IsWindow(capture) && panel.Info.Text.Contains("断开"), "unplugging D safely releases the whole hardware surface");
        }
        finally { panel.Close(); app.Shutdown(); }
    }
}
