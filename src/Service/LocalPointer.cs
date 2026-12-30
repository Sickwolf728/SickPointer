using System.IO.Pipes;
using System.Text.Json;
using System.Windows.Threading;

namespace SickPointer;

// A randomly named, same-user pipe is a session capability. No discovery port,
// no ability to pick windows, send keys, run commands, or read target content.
internal sealed class LocalPointer : IDisposable
{
    readonly Dispatcher ui;
    readonly PointerLane lane;
    readonly bool practice;
    readonly CancellationTokenSource closing = new();
    internal string Name { get; } = "SickPointer-" + Guid.NewGuid().ToString("N");
    internal string Error { get; private set; } = "";
    internal bool Connected { get; private set; }
    internal KeyboardPointer? Keys { get; private set; }
    internal Task Service { get; }
    bool disposed;
    long lastActive;
    int generation;
    internal LocalPointer(PointerLane lane, Dispatcher ui, bool practice = false)
    {
        this.lane = lane;
        this.ui = ui;
        this.practice = practice;
        var first = OpenPipe();
        Service = Task.Run(() => Serve(first, closing.Token));
    }
    NamedPipeServerStream OpenPipe() => new(Name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
        PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous, 4096, 4096);
    // Ownership changes only on the dispatcher. A client arriving during
    // manual control must not cancel the user's in-progress drag.
    internal bool BeginKeys(double speed)
    {
        if (disposed || Connected || Keys != null) return false;
        Keys = new(lane, speed);
        return true;
    }
    internal void EndKeys()
    {
        if (Keys == null) return;
        Keys = null;
        lane.Cancel();
    }
    internal void Watch()
    {
        if (!disposed && Connected && lane.Buttons != 0 && Environment.TickCount64 - lastActive > 1800)
        {
            lane.Cancel();
            generation++;
        }
    }
    async Task Serve(NamedPipeServerStream first, CancellationToken token)
    {
        try
        {
            var pipe = first;
            while (!token.IsCancellationRequested)
            {
                using (pipe)
                {
                    try
                    {
                        await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                        int access = await ui.InvokeAsync(() =>
                        {
                            if (disposed || Keys != null) return 0;
                            Connected = true;
                            return ++generation;
                        }, DispatcherPriority.Normal, token);
                        if (access == 0) throw new IOException(T("KeyboardBusy"));
                        var buffer = new byte[2048];
                        int pending = 0;
                        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                        limit.CancelAfter(30000);
                        while (!token.IsCancellationRequested)
                        {
                            int count = await pipe.ReadAsync(buffer.AsMemory(pending), limit.Token).ConfigureAwait(false);
                            if (count == 0) break;
                            pending += count;
                            int start = 0;
                            for (int i = 0; i < pending; i++)
                            {
                                if (buffer[i] != 10) continue;
                                var line = Encoding.UTF8.GetString(buffer, start, i - start);
                                start = i + 1;
                                var reply = await ui.InvokeAsync(() => Handle(line, access), DispatcherPriority.Background, limit.Token);
                                await pipe.WriteAsync(Encoding.UTF8.GetBytes(reply + "\n"), limit.Token).ConfigureAwait(false);
                                limit.CancelAfter(30000);
                            }
                            if (start > 0)
                            {
                                Buffer.BlockCopy(buffer, start, buffer, 0, pending - start);
                                pending -= start;
                            }
                            if (pending == buffer.Length) break;
                        }
                    }
                    catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
                    finally
                    {
                        if (!token.IsCancellationRequested && Connected)
                            await ui.InvokeAsync(() => { Connected = false; if (!disposed) lane.Cancel(); }, DispatcherPriority.Normal, token);
                    }
                }
                if (token.IsCancellationRequested) return;
                pipe = OpenPipe();
            }
            pipe.Dispose();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            Error = T("PipeError");
        }
    }
    static string Deny(string error) => JsonSerializer.Serialize(new { ok = false, error });
    string Handle(string json, int access)
    {
        if (disposed || lane.Disposed || generation != access) return Deny("session_expired");
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 3 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("op", out var cmd)) return Deny("missing_op");
            string? op = cmd.GetString();
            Button button = Button.Left;
            if (root.TryGetProperty("button", out var prop))
            {
                button = prop.GetString() switch { "left" => Button.Left, "right" => Button.Right, "middle" => Button.Middle, _ => 0 };
                if (button == 0) return Deny("invalid_button");
            }
            int Number(string key) => root.GetProperty(key).GetInt32();
            bool result;
            switch (op)
            {
                case "status": result = lane.Refresh(); break;
                case "move": result = lane.Move(Number("x"), Number("y")); break;
                case "moveBy": result = lane.Move(Number("dx"), Number("dy"), true); break;
                case "click": result = lane.Click(button); break;
                case "down": result = lane.Press(button); break;
                case "up": result = lane.Release(button); break;
                case "scroll":
                    int ticks = Number("ticks");
                    if (ticks is < -10 or > 10 or 0) return Deny("invalid_ticks");
                    result = lane.Scroll(ticks * 120); break;
                case "release": lane.Cancel(); result = true; break;
                default: return Deny("unsupported");
            }
            if (result && op != "status") lastActive = Environment.TickCount64;
            var bounds = lane.Bounds;
            return JsonSerializer.Serialize(new
            {
                ok = result,
                v = 1,
                practice,
                width = bounds.Width,
                height = bounds.Height,
                x = lane.Position.X,
                y = lane.Position.Y,
                buttons = lane.Buttons,
                error = result ? "" : lane.Error
            });
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        { return Deny("bad_request"); }
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        generation++;
        closing.Cancel();
        Connected = false;
        Keys = null;
        lane.Cancel();
    }
}
