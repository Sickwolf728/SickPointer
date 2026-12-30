using System.IO;
using System.Drawing;
using System.Diagnostics;
using System.Text.Json;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Forms;
using SickPointer;
using Button = SickPointer.Button;
using Point = System.Drawing.Point;
using WinForms = System.Windows.Forms;

internal static partial class Checks
{
    private static int count = 0;
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine($"PASS {++count,2} | {name}");
    }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            WinForms.Application.EnableVisualStyles();
            WinForms.Application.SetCompatibleTextRenderingDefault(false);
            if (args is ["--receiver" or "--transparent-receiver", var x, var y])
            {
                WinForms.Application.Run(new Probe(int.Parse(x), int.Parse(y), args[0] == "--transparent-receiver"));
                return 0;
            }
            if (args is ["--pad", _, _, _, _, _, _])
            {
                TextCatalog.Use(Environment.GetEnvironmentVariable("SP_PAD_LANGUAGE") ?? "zh");
                var n = args.Skip(1).Select(int.Parse).ToArray();
                // Simulate a second top-level input indicator belonging to
                // the pad process. It must never be selected as the canvas.
                using var extra = Environment.GetEnvironmentVariable("SP_TEST_AUX_WINDOW") == "1"
                    ? new MotionTarget(0) { Text = "SICK Pointer auxiliary test window" } : null;
                WinForms.Application.Run(new PracticePad(n[0], new Rectangle(n[1], n[2], n[3], n[4]), n[5]));
                return 0;
            }
            Console.WriteLine($"SICK Pointer checks, {DateTimeOffset.Now:O}, {Environment.OSVersion}, x64={Environment.Is64BitProcess}");
            foreach (var s in Screen.AllScreens) Console.WriteLine($"   {s.DeviceName} {s.Bounds}");
            if (args.Length == 0 || args.Contains("unit")) Unit();
            if (args.Contains("cursors")) Cursors();
            if (args.Contains("languages")) Languages(args.Contains("animation"));
            if (args.Contains("multi")) Multi();
            if (args.Contains("multisdk")) MultiplePads(args.Contains("--example") ? args[Array.IndexOf(args, "--example") + 1] : "sdk/practice.cjs");
            if (args.Contains("multilinks")) MultiplePanel();
            if (args.Contains("visual")) Visual(args.Contains("animation"));
            if (args.Contains("inventory")) Inventory(args[Array.IndexOf(args, "inventory") + 1]);
            if (args.Contains("scan-inventory")) ScanInventory();
            if (args.Contains("desktop")) Desktop();
            if (args.Contains("panel")) Panel();
            if (args.Contains("workspace")) Workspace();
            if (args.Contains("motion")) Motion();
            if (args.Contains("edges")) RoutedEdges(new CursorLibrary(new(CursorStore.UserDirectory)).Styles());
            if (args.Contains("packaged"))
            {
                foreach (var code in TextCatalog.Names.Keys)
                {
                    TextCatalog.Use(code);
                    Packaged(args[Array.IndexOf(args, "packaged") + 1]);
                }
            }
            Console.WriteLine($"OK {count} assertions");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine($"FAIL #{count + 1} {ex}"); return 1; }
        finally { RawDevices.Clear(); }
    }
    static void Unit()
    {
        var devices = RawDevices.List();
        var mice = devices.Count(d => d.Kind == DeviceKind.Mouse);
        var keys = devices.Count(d => d.Kind == DeviceKind.Keyboard);
        Console.WriteLine($"Raw Input physical interfaces {mice} mouse, {keys} keyboard (endpoints, not a physical seat count)");
        Check(mice > 0 && keys > 0 && devices.DistinctBy(d => d.Id).Count() == devices.Count, "enumerate live desktop HID interfaces with unique short ids");
        Check(devices.Select(d => d.Id).Order().SequenceEqual(RawDevices.List().Select(d => d.Id).Order()), "stable identifiers across live scans");
        Check(Marshal.SizeOf<NativeInput>() == 48, "native x64 RAWINPUT union size");
        var mouse = new NativeInput { Type = 0, Device = 123, Size = 48, X = -32, Y = 12, Flags = 1024, Data = 65416 };
        Check(mouse.Decode(48) is { Device: 123, X: -32, Y: 12, Flags: 1024, Data: 65416, Kind: DeviceKind.Mouse }, "decode signed relative motion + negative wheel");
        var key = new NativeInput { Type = 1, Device = 124, Size = 40, Scan = 34, Vk = 65, KeyFlags = 1 };
        Check(key.Decode(40) is { Vk: 65, Scan: 34, IsUp: true, Kind: DeviceKind.Keyboard }, "decode keyboard break code");
        Check(mouse.Decode(40) == null && key.Decode(48) == null && new NativeInput { Size = 48 }.Decode(48) == null, "discard partial and no-device packets");
        key.Vk = 255;
        Check(key.Decode(40) == null, "discard keyboard overrun");
        nint xy = Win.Pack(-2550, -65);
        Check(Win.Low(xy) == -2550 && Win.High(xy) == -65, "signed multi-monitor coordinates");
        List<PhysicalDevice> source = [new(81,0,"one","M1"),new(82,0,"two","M2"),
            new(91,DeviceKind.Keyboard,"three","K1"),new(92,DeviceKind.Keyboard,"four","K2")];
        var bindings = new Bindings();
        Check(!bindings.Resolve(source, out _, out _), "two physical mice required in seat mode");
        Check(bindings.Assign(0, source[0]) && !bindings.Assign(2, source[0]) && !bindings.Assign(1, source[0]), "reject shared devices and mouse as keyboard");
        Check(bindings.Assign(2, source[1]) && bindings.Resolve(source, out var onlyMouse, out _) && onlyMouse.Count == 2, "two mouse bindings, keyboards optional");
        Check(bindings.Assign(1, source[2]) && bindings.Assign(3, source[3]) && bindings.Resolve(source, out var all, out _)
           && all[81] == 0 && all[82] == 2 && all[91] == 1 && all[92] == 3, "independent keyboard pairing");
        Check(!bindings.Resolve(source.Take(3).ToList(), out _, out _), "do not fall back to an unbound device on disconnect");
        var fallback = new Bindings { MouseA = "one", KeyPointerB = true };
        Check(!fallback.Resolve(source, out _, out _), "keyboard cursor requires an explicit B keyboard");
        fallback.KeysB = "four";
        Check(fallback.Resolve(source, out var map, out _) && map.Count == 2 && map[92] == 3, "one physical mouse and one keyboard can drive different pointers");
        var ka = new SeatKeyboard(); var kb = new SeatKeyboard();
        Packet K(ushort vk, ushort scan = 0, ushort flags = 0) => new(91, DeviceKind.Keyboard, Vk: vk, Scan: scan, KeyFlags: flags);
        ka.Translate(K(16));
        Check(ka.Translate(K(65))?.Character == 'A' && kb.Translate(K(65))?.Character == 'a', "independent shift state");
        ka.Translate(K(16, 0, 1));
        ka.Translate(K(20)); ka.Translate(K(20)); ka.Translate(K(20, 0, 1));
        Check(ka.Translate(K(90))?.Character == 'Z' && ka.Translate(K(49))?.Character == '1', "caps repeat and punctuation");
        Check(kb.Translate(K(27)) == null && kb.Translate(K(0x5b)) == null && kb.Translate(K(123)) == null, "no OS shortcut forwarding");
        kb.Translate(K(17));
        Check(kb.Translate(K(86)) == null, "no clipboard shortcut forwarding");
        kb.Translate(K(17, 0, 1));
        Check(kb.Translate(K(0x25, 75, 2)) is { Vk: 0x25, Extended: true, Character: '\0' }, "extended arrow");
        using var native = new WinForms.Form { ShowInTaskbar = false };
        Check(RawDevices.Learn(native.Handle, DeviceKind.Mouse) && RawDevices.Learn(native.Handle, DeviceKind.Keyboard), "register physical pairing on Windows");
        Check(RawDevices.Workspace(native.Handle), "Windows accepts two-seat NOLEGACY raw input registration");
        RawDevices.Clear();
    }

    static void Visual(bool export)
    {
        Directory.CreateDirectory("artifacts");
        var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
        using var fx = new Fixture(true);
        var panel = new PanelWindow(new Bindings(), RawDevices.List, false, fx.Store) { ShowActivated = false, ShowInTaskbar = false, Left = -18000, Top = -18000, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual };
        panel.Show();
        SplitChecks(panel, export);
        var tabs = new[] { panel.TrialTab, panel.DeviceTab, panel.ApiTab, panel.LibraryTab };
        for (int i = 0; i < tabs.Length; i++)
        {
            tabs[i].IsChecked = true; panel.UpdateLayout();
            var element = (System.Windows.FrameworkElement)panel.Content;
            element.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(element);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create($"artifacts/panel-{i}.png"); png.Save(file);
            Check(element.ActualWidth > 660 && element.ActualHeight > 420, $"render tab {i}");
        }
        TestLibraryPanel(panel, fx);
        using var practice = new PracticePad(1, new(-17000, -17000, 460, 520), 0);
        practice.Show();
        Pump(60);
        string? prior = Environment.GetEnvironmentVariable("SP_CHECK_PADS");
        Environment.SetEnvironmentVariable("SP_CHECK_PADS", "1");
        try
        {
            using var check = new PracticePad(1, new(-17000, -17000, 460, 520), 0);
            check.Show();
            Pump(40);
            var h = check.Handle;
            Win.PostMessage(h, Win.LDown, 1, Win.Pack(155, 170));
            Win.PostMessage(h, Win.MouseMove, 0, Win.Pack(210, 220));
            Win.PostMessage(h, Win.MouseMove, 1, Win.Pack(160, 175));
            Win.PostMessage(h, Win.LUp, 0, Win.Pack(160, 175));
            Win.PostMessage(h, Win.MouseMove, 1, Win.Pack(161, 176));
            Pump(40);
            Check(check.Text.Contains("steps 1 "), "unrelated primary hover cannot interrupt a secondary stroke");
            check.Close();
        }
        finally { Environment.SetEnvironmentVariable("SP_CHECK_PADS", prior); }
        using var bmp = new System.Drawing.Bitmap(practice.Width, practice.Height);
        practice.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
        bmp.Save("artifacts/pad.png");
        practice.Close();
        panel.Close(); app.Shutdown();
    }
    static void Pump(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
    static void WaitFor(Func<bool> ok, int timeout = 2500, string message = "timeout")
    {
        long end = Environment.TickCount64 + timeout;
        while (!ok())
        {
            if (Environment.TickCount64 >= end) throw new TimeoutException(message);
            Pump(10);
        }
    }
}
