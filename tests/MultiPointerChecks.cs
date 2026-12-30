using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using SickPointer;

internal static partial class Checks
{
    static void Multi()
    {
        var walk = new Win.WindowWalk();
        Check(Enumerable.Range(1, 5000).All(i => walk.Visit(i)) && !walk.Visit(4899) && !walk.Visit(0),
            "a long desktop window list remains reachable and a repeated handle ends the walk");
        Check(Seat.Name(0) == "A" && Seat.Name(1) == "B" && Seat.Name(25) == "Z" && Seat.Name(26) == "AA" &&
            Seat.Name(701) == "ZZ" && Seat.Name(702) == "AAA" &&
            Seat.Name(Seat.FirstLocal) == "1" && Seat.Name(-102) == "101", "unique physical labels beyond Z and numbered independent pointers");
        using var fixture = new Fixture();
        string devices = Path.Combine(fixture.Root, "devices.json");
        File.WriteAllText(devices, """{"MouseA":"m0","MouseB":"m1","KeysB":"k1","Speed":1.25}""");
        var bindings = Bindings.Load(devices);
        List<PhysicalDevice> source = [];
        bool ok = true;
        const int count = 48;
        for (int s = 0; s < count; s++)
        {
            if (s > 1) ok &= bindings.Add() == s;
            source.Add(new(500 + s * 2, DeviceKind.Mouse, "m" + s, "mouse"));
            source.Add(new(501 + s * 2, DeviceKind.Keyboard, "k" + s, "keys"));
            if (s > 1) ok &= bindings.Assign(s * 2, source[^2]);
            if (s != 1) ok &= bindings.Assign(s * 2 + 1, source[^1]);
        }
        Check(ok && bindings.Resolve(source, out var first, out _) && first.Count == 2 * count && first[594] == 94 &&
            !bindings.Assign(94, source[0]) && !bindings.Assign(95, source[3]) && !bindings.Assign(2, source[^2]),
            "0.4 bindings expand to 48 mice and keyboards without device sharing");
        Check(bindings.Extra.Remove(3) && bindings.Save(devices), "remove a middle seat and save sparse mapping");
        bindings = Bindings.Load(devices);
        Check(bindings.Speed == 1.25 && bindings[94] == "m47" && bindings[95] == "k47" &&
            bindings.Resolve(source, out var sparse, out _) && !sparse.ContainsKey(506) && sparse[508] == 8 &&
            sparse.Count == 2 * (count - 1), "reload preserves original and higher device IDs");
        Check(!bindings.Resolve(source[..^2], out _, out var offline) && offline.Contains(Seat.Name(47)) &&
            bindings.Add() == 3 && bindings[6] == null && !bindings.Resolve(source, out _, out _),
            "offline or newly unbound seats fail closed without affecting other IDs");
        Check(bindings.Assign(6, source[6]) && bindings.Resolve(source, out _, out _), "rebind a released ID");
        bindings.KeyPointerB = true;
        Check(bindings.Resolve(source, out var keyboard, out _) && !keyboard.ContainsKey(502) && keyboard[503] == 3 && keyboard[594] == 94,
            "B keyboard mode does not swallow additional mice");
        bindings.KeyPointerB = false;
        if (!bindings.Resolve(source, out var routes, out var why)) throw new Exception(why);

        var old = new CursorChoice("sick", CursorAsset.Mint, 125);
        string settings = Path.Combine(fixture.Root, "Settings", CursorStore.SettingsFile);
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        File.WriteAllText(settings, JsonSerializer.Serialize(new { Seats = new[] { CursorChoice.Default(0), old } }));
        var library = new CursorLibrary(fixture.Store);
        Check(library[Seat.FirstLocal] == old, "existing B style copied to the first local mouse");
        library.Select(1, CursorChoice.Default(1));
        library.Select(47, new("sick", CursorAsset.Orange, 175, false));
        library.Select(-102, new("sick", CursorAsset.Mint, 75));
        library = new CursorLibrary(fixture.Store);
        Check(library.Style(47).Percent == 175 && !library.Style(47).Badge && library.Style(-102).Percent == 75 &&
            library[Seat.FirstLocal] == old && library[1] == CursorChoice.Default(1),
            "separate local and physical appearance settings survive restart");
        var space = new Rectangle(-1920, 0, 1920, 1080);
        var pads = PracticeWindows.Arrange(space, 96, 12, []);
        Check(pads.Length == 12 && pads.All(r => space.Contains(r) && pads.Count(r.IntersectsWith) == 1),
            "twelve practice windows fit the display without overlap");
        var avoid = PracticeWindows.Arrange(space, 96, 1, [pads[0], pads[1], pads[2]]);
        Check(avoid.Length == 1 && !pads.Take(3).Any(avoid[0].IntersectsWith), "new pads avoid occupied windows");
        Rectangle[] displays = [new(-800, 0, 800, 600), new(0, 0, 800, 600)];
        var split = PracticeWindows.ArrangeScreens(displays, 96, 9, []);
        Check(split.Length == 9 && split.All(r => displays.Any(d => d.Contains(r)) && split.Count(r.IntersectsWith) == 1),
            "a large hardware group uses the combined space of adjacent monitors");
        Check(PracticeWindows.ArrangeScreens(displays, 96, 9, [displays[0]]).Length == 0 &&
            PracticeWindows.ArrangeScreens(displays, 96, 2, [displays[0]]).All(displays[1].Contains),
            "blocked monitors are skipped and incomplete groups never start");

        // Real, click-through HWND receivers. The cursor pixels remain offscreen.
        var receivers = new List<MotionTarget>();
        var views = new List<OffsetView>();
        var lanes = new Dictionary<int, PointerLane>();
        HashSet<nint> ignored = [];
        try
        {
            for (int s = 0; s < count; s++)
            {
                var target = new MotionTarget(0);
                receivers.Add(target);
                var view = new OffsetView(s, library.Style(s));
                views.Add(view);
                lanes.Add(s, new PointerLane(WindowTarget.Read(target.Handle, true)!, view, ignored));
            }
            var router = new DeviceRouter(routes, lanes, 1);
            using var motion = new MotionStream(router.Accept);
            for (int i = 0; i < count; i++) motion.Accept(new(500 + 2 * i, 0, i + 1, 0));
            motion.Flush();
            WaitFor(() => receivers.All(r => r.Moves > 0));
            Check(lanes.All(p => p.Value.Position.X == p.Value.Bounds.Width / 2 + p.Key + 1 &&
                receivers[p.Key].LastX == p.Value.Position.X && views[p.Key].Anchored(p.Value.ScreenPoint)),
                "48 interleaved raw mouse routes reach 48 actual HWNDs at distinct coordinates with matching hotspots");
            for (int i = 0; i < count; i++) router.Accept(new(500 + 2 * i, 0, Flags: 1));
            for (int i = 0; i < count; i += 2) router.Accept(new(500 + 2 * i, 0, Flags: 2));
            Check(lanes.All(p => p.Value.Buttons == p.Key % 2), "simultaneous holds and releases beyond a 32-bit mask remain independent");
            for (int i = 1; i < count; i += 2) router.Accept(new(500 + 2 * i, 0, Flags: 2));
            router.Accept(new(595, 0, Flags: 1));
            Check(lanes.All(p => p.Value.Buttons == 0), "wrong-kind high slot rejected");
            MultiPipes(lanes);
        }
        finally
        {
            foreach (var lane in lanes.Values) lane.Dispose();
            foreach (var receiver in receivers) receiver.Dispose();
        }
        Check(ignored.Count == 0, "all cursor layers released");
    }

    sealed class PipeClient : IDisposable
    {
        readonly NamedPipeClientStream pipe;
        readonly StreamWriter send;
        readonly StreamReader read;
        internal PipeClient(string name)
        {
            pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            pipe.Connect(2000);
            send = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
            read = new StreamReader(pipe);
        }
        internal async Task<JsonElement> Command(string json)
        {
            await send.WriteLineAsync(json);
            string? reply = await read.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(4));
            var result = JsonSerializer.Deserialize<JsonElement>(reply ?? throw new IOException("missing reply"));
            if (!result.GetProperty("ok").GetBoolean()) throw new IOException(result.GetProperty("error").GetString());
            return result;
        }
        public void Dispose() => pipe.Dispose();
    }

    static void MultiPipes(Dictionary<int, PointerLane> lanes)
    {
        var pipes = new List<LocalPointer>();
        var clients = new List<PipeClient>();
        try
        {
            foreach (var lane in lanes.Values)
                pipes.Add(new LocalPointer(lane, Dispatcher.CurrentDispatcher));
            Check(pipes.Select(p => p.Name).Distinct().Count() == lanes.Count, "every local mouse has its own capability");
            foreach (var pipe in pipes) clients.Add(new(pipe.Name));
            WaitFor(() => pipes.All(p => p.Connected));
            Check(!pipes[1].BeginKeys(1), "manual control cannot interrupt a connected client");
            var commands = Task.WhenAll(clients.Select(async (client, index) =>
            {
                await client.Command(JsonSerializer.Serialize(new { op = "move", x = 12 + index, y = 31 }));
                return await client.Command("""{"op":"down"}""");
            }));
            WaitFor(() => commands.IsCompleted, 5500);
            Check(commands.GetAwaiter().GetResult().Select((e, i) => e.GetProperty("x").GetInt32() == 12 + i &&
                e.GetProperty("buttons").GetInt32() == 1).All(v => v), "48 concurrent clients hold independent buttons at distinct coordinates");
            clients[2].Dispose();
            WaitFor(() => !pipes[2].Connected);
            Check(lanes[2].Buttons == 0 && lanes.Where(p => p.Key != 2).All(p => p.Value.Buttons == 1),
                "one abrupt disconnect cancels only its own drag");
            Check(pipes[2].BeginKeys(1), "manual control available after disconnect");
            pipes[2].Keys!.Accept(39, false);
            pipes[2].Keys!.Accept(39, true);
            pipes[2].Keys!.Accept(32, false);
            using (var refused = new PipeClient(pipes[2].Name))
            {
                var attempt = refused.Command("""{"op":"status"}""");
                WaitFor(() => attempt.IsCompleted, 4500);
                Check(attempt.Exception?.GetBaseException() is IOException && lanes[2].Position.X == 15 && lanes[2].Buttons == 1,
                    "late client cannot take over a manual drag");
            }
            pipes[2].EndKeys();
            Check(lanes[2].Buttons == 0 && lanes[3].Buttons == 1, "leaving manual control releases only the selected mouse");
            pipes[3].Dispose();
            WaitFor(() => pipes[3].Service.IsCompleted);
            var other = clients[4].Command("""{"op":"moveBy","dx":2,"dy":0}""");
            WaitFor(() => other.IsCompleted);
            Check(lanes[3].Buttons == 0 && other.GetAwaiter().GetResult().GetProperty("x").GetInt32() == 18 &&
                lanes[4].Buttons == 1, "disposing one endpoint leaves its neighbor usable");
        }
        finally
        {
            foreach (var client in clients) client.Dispose();
            foreach (var pipe in pipes) pipe.Dispose();
        }
        WaitFor(() => pipes.All(p => p.Service.IsCompleted));
        Check(pipes.All(p => p.Service.IsCompletedSuccessfully) && lanes.Values.All(l => l.Buttons == 0),
            "all services and pending input released");
    }
}
