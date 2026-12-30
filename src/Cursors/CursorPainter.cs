using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace SickPointer;

internal static class CursorHitTest
{
    [DllImport("user32.dll", EntryPoint = "LoadCursorW")]
    static extern nint LoadCursor(nint instance, nint name);
    static readonly (int Id, CursorRole Role)[] Known = [(32513, CursorRole.IBeam), (32514, CursorRole.Wait),
        (32515, CursorRole.Crosshair), (32516, CursorRole.UpArrow), (32642, CursorRole.SizeNWSE), (32643, CursorRole.SizeNESW),
        (32644, CursorRole.SizeWE), (32645, CursorRole.SizeNS), (32646, CursorRole.SizeAll), (32648, CursorRole.No),
        (32649, CursorRole.Hand), (32650, CursorRole.AppStarting), (32651, CursorRole.Help),
        (32671, CursorRole.Pin), (32672, CursorRole.Person)];
    static readonly (nuint Handle, CursorRole Role)[] Shared =
        Known.Select(c => ((nuint)LoadCursor(0, c.Id), c.Role)).ToArray();

    // Inspect only window classes. Never ask a target to set the shared system cursor.
    internal static CursorRole For(nint window)
    {
        if (window == 0) return CursorRole.Arrow;
        if (!Win.IsWindowEnabled(window)) return CursorRole.No;
        string name = Win.Name(window, true);
        if (name.Equals("Edit", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("WindowsForms10.EDIT.", StringComparison.OrdinalIgnoreCase)) return CursorRole.IBeam;
        if (name.Equals("Button", StringComparison.OrdinalIgnoreCase) || name.Equals("SysLink", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("WindowsForms10.BUTTON.", StringComparison.OrdinalIgnoreCase)) return CursorRole.Hand;
        var cursor = Win.GetClassLongPtr(window, -12);
        if (cursor != 0)
            foreach (var match in Shared)
                if (cursor == match.Handle) return match.Role;
        return CursorRole.Arrow;
    }
}

internal sealed class CursorPainter(int seat, PointerStyle style)
{
    readonly Dictionary<string, CursorAnimation> cache = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<(CursorFrame, bool), CursorFrame> decorated = [];
    readonly HashSet<string> missing = new(StringComparer.OrdinalIgnoreCase);
    int cacheBytes;
    uint lastDpi;
    internal bool Automatic => style.Roles.Count > 0;
    internal bool Fallback => missing.Count != 0;
    internal bool Animated { get; private set; }
    internal CursorFrame Frame(CursorRole role, bool pressed, uint dpi, long elapsed)
    {
        if (lastDpi != dpi) { lastDpi = dpi; ResetFrames(); }
        float density = Math.Clamp(dpi / 96f, 0.75f, 5);
        float scale = density * style.Percent / 100f;
        string path = style.PathFor(role);
        if (missing.Contains(path)) path = CursorAsset.Default(seat);
        bool builtin = path is CursorAsset.Mint or CursorAsset.Orange or CursorAsset.Automatic;
        string key = builtin && pressed ? path + "-down" : path;
        if (!cache.TryGetValue(key, out var animation))
        {
            if (builtin) animation = Native(path switch { CursorAsset.Mint => 0, CursorAsset.Orange => 1, _ => seat }, scale, pressed);
            else
            {
                try { animation = CursorFile.Open(path, scale); }
                catch (Exception e) when (CursorStore.Expected(e))
                {
                    missing.Add(path);
                    return Frame(role, pressed, dpi, elapsed);
                }
            }
            int bytes = animation.Frames.Sum(f => f.Pixels.Length);
            if (cache.Count >= 20 || cacheBytes + bytes > 48 * 1024 * 1024) ResetFrames();
            cacheBytes += bytes;
            cache[key] = animation;
            Animated |= animation.Steps > 1;
        }
        var frame = animation.At(elapsed);
        if (builtin || (!style.Badge && !pressed)) return frame;
        if (!decorated.TryGetValue((frame, pressed), out var result))
        {
            if (decorated.Count > 96) decorated.Clear();
            result = Decorate(frame, density, pressed);
            decorated[(frame, pressed)] = result;
        }
        return result;
    }
    void ResetFrames() { cache.Clear(); decorated.Clear(); cacheBytes = 0; Animated = false; }

    CursorAnimation Native(int color, float scale, bool down)
    {
        using var image = CursorSprite.PaintPointer(seat, scale, down, color, style.Badge);
        int offset = (int)Math.Round(7 * scale);
        return CursorAnimation.Still(CursorFrame.From(image, new(offset, offset)));
    }
    CursorFrame Decorate(CursorFrame frame, float scale, bool pressed)
    {
        int margin = (int)Math.Ceiling(scale * 8), tag = style.Badge ? (int)Math.Ceiling(scale * 18) : 0;
        int right = Math.Max(margin, tag - (int)(3 * scale));
        int extra = CursorSprite.BadgeExtra(seat, tag);
        int w = Math.Max(tag + margin, frame.Width + margin + right) + extra;
        int h = Math.Max(tag + margin, frame.Height + margin + right);
        var tip = new Point(frame.Tip.X + margin, frame.Tip.Y + margin);
        using var output = new Drawing.Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var original = frame.Bitmap())
        using (var g = Drawing.Graphics.FromImage(output))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.DrawImageUnscaled(original, margin, margin);
            if (pressed)
            {
                float r = Math.Max(4, 6 * scale);
                using var ring = new Drawing.Pen(CursorSprite.Accent(seat), 2 * scale);
                g.DrawEllipse(ring, tip.X - r, tip.Y - r, r * 2, r * 2);
            }
            if (style.Badge)
                CursorSprite.PaintBadge(g, seat, w - tag - scale - extra, h - tag - scale, tag - scale);
        }
        return CursorFrame.From(output, tip);
    }
}
