using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;

namespace SickPointer;

// Runs on the input dispatcher. Send the first move immediately, merge only
// within a very short per-device interval and wake once for a trailing sample.
// Continuous reports advance on their own, even if the dispatcher timer is late.
internal sealed class MotionStream : IDisposable
{
    sealed class Channel
    {
        internal long Due;
        internal Packet? Pending;
    }

    readonly Dictionary<nint, Channel> channels = new(2);
    readonly Action<Packet> deliver;
    readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
    readonly Deadline timer = new();
    readonly RegisteredWaitHandle? wait;
    readonly Action wake;
    readonly long interval = Math.Max(1, Stopwatch.Frequency / 500);
    bool armed;
    volatile bool disposed;

    internal MotionStream(Action<Packet> deliver)
    {
        this.deliver = deliver;
        wake = Wake;
        if (!timer.SafeWaitHandle.IsInvalid)
            wait = ThreadPool.RegisterWaitForSingleObject(timer, OnTimer, null, Timeout.Infinite, false);
    }

    internal void Accept(Packet p)
    {
        if (disposed) return;
        bool absolute = (p.Motion & 1) != 0;
        if (!absolute && p.X == 0 && p.Y == 0) return;
        if (!channels.TryGetValue(p.Device, out var c))
            channels.Add(p.Device, c = new());
        if (c.Pending is { } previous)
        {
            if (((previous.Motion ^ p.Motion) & 1) != 0) Send(c);
            else if (!absolute) p = p with { X = previous.X + p.X, Y = previous.Y + p.Y };
        }
        c.Pending = p;
        long remaining = c.Due - Stopwatch.GetTimestamp();
        if (remaining <= 0 || wait == null) Send(c);
        else Arm(remaining);
    }

    void Send(Channel c)
    {
        if (disposed || c.Pending is not { } p) return;
        c.Pending = null;
        c.Due = Stopwatch.GetTimestamp() + interval;
        deliver(p);
    }

    void Arm(long remaining)
    {
        if (armed || disposed) return;
        armed = timer.Schedule(remaining);
        if (!armed) Flush(); // Never drop a tail, even if the native timer fails.
    }

    void OnTimer(object? state, bool timedOut)
    {
        if (!disposed && !ui.HasShutdownStarted) ui.InvokeAsync(wake, DispatcherPriority.Normal);
    }

    void Wake()
    {
        if (disposed) return;
        armed = false;
        long next = long.MaxValue;
        foreach (var c in channels.Values)
        {
            if (c.Pending == null) continue;
            if (c.Due <= Stopwatch.GetTimestamp()) Send(c);
            else next = Math.Min(next, c.Due);
        }
        if (next != long.MaxValue) Arm(next - Stopwatch.GetTimestamp());
    }

    // Buttons, wheel and keyboard events are strict ordering boundaries.
    internal void Flush()
    {
        foreach (var c in channels.Values) Send(c);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        wait?.Unregister(null);
        timer.Dispose();
    }

    sealed class Deadline : WaitHandle
    {
        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern SafeWaitHandle CreateWaitableTimerExW(nint attributes, nint name, uint flags, uint access);
        [DllImport("kernel32.dll")]
        static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long dueTime, int period, nint callback, nint argument, bool resume);

        // Synchronization timer, high resolution. No process-wide change to
        // timeBeginPeriod, no spinning and no periodic work while stationary.
        internal Deadline() => SafeWaitHandle = CreateWaitableTimerExW(0, 0, 2, 0x100002);
        internal bool Schedule(long remaining)
        {
            long due = -Math.Max(1, remaining * TimeSpan.TicksPerSecond / Stopwatch.Frequency);
            return SetWaitableTimer(SafeWaitHandle, ref due, 0, 0, 0, false);
        }
    }
}
