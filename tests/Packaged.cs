using System.Diagnostics;
using System.IO;
using SickPointer;

internal static partial class Checks
{
    // Test the actual released EXE's native-cursor path in an offscreen A pad.
    // An existing console keeps its mutex and never receives a test message.
    static void Packaged(string path)
    {
        path = Path.GetFullPath(path);
        var library = new CursorLibrary(new(CursorStore.UserDirectory));
        var config = Bindings.Load();
        Console.WriteLine($"   Version {FileVersionInfo.GetVersionInfo(path).FileVersion}, scheme fallback={library.Fallback}, settings error={library.Recovery}, bindings resolved={config.Resolve(RawDevices.List(), out _, out _)}");
        var start = new ProcessStartInfo(path, $"--pad 0 -16000 -16000 460 550 {Environment.ProcessId}")
        {
            UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden
        };
        PracticeCursor.Configure(start, library.Styles()[0]);
        start.Environment["SP_CHECK_PADS"] = "1";
        start.Environment["SP_PAD_LANGUAGE"] = TextCatalog.Active;
        using var proc = Process.Start(start)!;
        nint hwnd = 0;
        bool Owned(nint h) => h != 0 && Win.GetWindowThreadProcessId(h, out var pid) != 0 && pid == proc.Id;
        try
        {
            WaitFor(() =>
            {
                if (proc.HasExited) throw new Exception($"Early exit {proc.ExitCode}");
                hwnd = Win.TopLevels().FirstOrDefault(h => Owned(h) && Win.Name(h).StartsWith(PracticePad.Caption(0), StringComparison.Ordinal));
                return hwnd != 0;
            }, 12000, "published offscreen pad startup");
            bool hasBounds = Win.ClientBounds(hwnd, out var client);
            Check(hasBounds && !SystemInformation.VirtualScreen.IntersectsWith(client) && Win.GetForegroundWindow() != hwnd,
                "published A pad started offscreen without activating");
            Check((Win.GetWindowLongPtr(hwnd, -20) & Win.ExNoActivate) == 0,
                "published practice window remains selectable after its first caption");
            var area = PracticePad.Counter(client.Width, client.Height);
            var paper = PracticePad.Board(client.Width, client.Height);
            void Post(uint id, int key, int x, int y)
            {
                if (!Owned(hwnd) || !Win.PostMessage(hwnd, id, key, Win.Pack(x, y)))
                    throw new Exception("Failed to post to the packaged test pad");
            }
            for (int i = 0; i < 1600; i++) Post(Win.MouseMove, 0, 45 + i % 240, paper.Top + 5);
            Post(Win.MouseMove, 0, area.Left + 10, area.Top + 10);
            Post(Win.LDown, 1, area.Left + 10, area.Top + 10);
            Post(Win.LUp, 0, area.Left + 10, area.Top + 10);
            Post(Win.LDown, 1, paper.Left + 5, paper.Top + 10);
            for (int i = 0; i < 200; i++) Post(Win.MouseMove, 1, paper.Left + 5 + i, paper.Top + 10);
            Post(Win.LUp, 0, paper.Left + 205, paper.Top + 10);
            string stats = TextCatalog.T("PadStats", PracticePad.Caption(0), 1, 1, 0);
            WaitFor(() => Win.Name(hwnd).Contains(stats + "  steps 200"), 4500, "published hover, click and drag");
            Check(Win.GetForegroundWindow() != hwnd, "published pad handles 1600 hovers, role change, one click and 200-step drag");
        }
        finally
        {
            if (Owned(hwnd)) Win.PostMessage(hwnd, Win.Close, 0, 0);
            proc.WaitForExit(2500);
        }
        Check(proc.HasExited && proc.ExitCode == 0, "packaged test pad exits cleanly");
    }
}
