using System.Text.Json;

namespace SickPointer;

// Only the demo's A pad uses a real WinForms cursor. Its lifetime is scoped to
// that process and to this form and its edit control. There is no system change.
internal sealed class PracticeCursor : IDisposable
{
    const string Variable = "SP_PRACTICE_APPEARANCE";
    [StructLayout(LayoutKind.Sequential)]
    struct IconInfo { internal int Icon, HotX, HotY; internal nint Mask, Color; }

    [DllImport("user32.dll")] static extern nint CreateIconIndirect(ref IconInfo info);
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);
    [DllImport("gdi32.dll")] static extern nint CreateBitmap(int w, int h, uint planes, uint depth, byte[] bits);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint gdi);

    readonly CursorPainter painter;
    readonly Forms.Form pad;
    readonly Forms.TextBox text;
    readonly Forms.Timer tick = new() { Interval = 16 };
    readonly long begin = Stopwatch.GetTimestamp();
    CursorRole? applied;
    uint appliedDpi;
    readonly Dictionary<CursorFrame, Forms.Cursor> cursors = new(ReferenceEqualityComparer.Instance);
    internal static void Configure(ProcessStartInfo process, PointerStyle? style)
    {
        process.Environment.Remove(Variable);
        if (style == null) return;
        // A practice pad uses precisely these three roles.
        var padStyle = style with { Roles = style.Roles.Where(p => p.Key is CursorRole.IBeam or CursorRole.Hand).ToDictionary() };
        process.Environment[Variable] = JsonSerializer.Serialize(padStyle);
    }
    internal static PracticeCursor? Open(Forms.Form pad, Forms.TextBox text)
    {
        string? json = Environment.GetEnvironmentVariable(Variable);
        if (json == null) return null;
        try
        {
            if (JsonSerializer.Deserialize<PointerStyle>(json) is { Roles: not null, Main: not null } style
                && CursorChoice.Sizes.Contains(style.Percent) && style.Roles.All(p => p.Value != null))
                return new(pad, text, style);
        }
        catch (Exception e) when (CursorStore.Expected(e)) { }
        return null;
    }

    internal PracticeCursor(Forms.Form pad, Forms.TextBox text, PointerStyle style)
    {
        this.pad = pad;
        this.text = text;
        painter = new(0, style);
        Apply(CursorRole.Arrow);
        pad.DpiChanged += Dpi;
        tick.Tick += Animate;
    }
    void Dpi(object? sender, Forms.DpiChangedEventArgs e)
    {
        Clear();
        Apply(CursorRole.Arrow);
    }
    void Animate(object? sender, EventArgs e)
    {
        if (!pad.Visible || !Win.GetCursorPos(out var pt)) return;
        var h = Win.WindowFromPoint(pt);
        if (h != pad.Handle && h != text.Handle) return;
        var p = pad.PointToClient(pt);
        Refresh(PracticePad.Counter(pad.ClientSize.Width, pad.ClientSize.Height).Contains(p) ? CursorRole.Hand : CursorRole.Arrow);
    }
    internal void Apply(CursorRole role)
    {
        // Native cursor motion belongs to Windows. Re-select a shape only
        // when the control role or scale changes. ANI has its own clock.
        if (applied == role && appliedDpi == Math.Max(96, pad.DeviceDpi)) return;
        Refresh(role);
    }
    void Refresh(CursorRole role)
    {
        uint dpi = (uint)Math.Max(96, pad.DeviceDpi);
        long elapsed = Stopwatch.GetElapsedTime(begin).Ticks / TimeSpan.TicksPerMillisecond;
        var normal = painter.Frame(role, false, dpi, elapsed);
        var edit = painter.Frame(CursorRole.IBeam, false, dpi, elapsed);
        if (painter.Animated && !tick.Enabled) tick.Start();
        if (cursors.Count > 128) Clear();
        var arrow = Native(normal);
        var beam = Native(edit);
        if (arrow != null && pad.Cursor != arrow) pad.Cursor = arrow;
        if (beam != null && text.Cursor != beam) text.Cursor = beam;
        applied = arrow == null || beam == null ? null : role;
        appliedDpi = dpi;
    }
    Forms.Cursor? Native(CursorFrame frame)
    {
        if (cursors.TryGetValue(frame, out var previous)) return previous;
        using var bmp = frame.Bitmap();
        var info = new IconInfo
        {
            HotX = frame.Tip.X,
            HotY = frame.Tip.Y,
            Mask = CreateBitmap(frame.Width, frame.Height, 1, 1, new byte[((frame.Width + 15) / 16) * 2 * frame.Height]),
            Color = bmp.GetHbitmap(Drawing.Color.FromArgb(0))
        };
        try
        {
            if (info.Mask == 0 || info.Color == 0) return null;
            var handle = CreateIconIndirect(ref info);
            if (handle == 0) return null;
            return cursors[frame] = new Forms.Cursor(handle);
        }
        finally { DeleteObject(info.Mask); DeleteObject(info.Color); }
    }
    void Clear()
    {
        applied = null;
        if (!pad.IsDisposed) pad.Cursor = Forms.Cursors.Default;
        if (!text.IsDisposed) text.Cursor = Forms.Cursors.IBeam;
        foreach (var cursor in cursors.Values)
        {
            nint h = cursor.Handle;
            cursor.Dispose();
            DestroyIcon(h);
        }
        cursors.Clear();
    }
    public void Dispose()
    {
        tick.Dispose();
        pad.DpiChanged -= Dpi;
        Clear();
    }
}
