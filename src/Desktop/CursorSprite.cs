using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace SickPointer;

// Per-pixel alpha, never receives activation or mouse input. Small cached DIBs
// keep high-rate motion independent of the control panel and the real pointer.
internal sealed class CursorSprite : Forms.Form, IPointerView
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Blend { internal byte Op, Flags, Alpha, Format; }
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UpdateLayeredWindow(nint hwnd, nint dc,
        ref Point destination, ref Drawing.Size size, nint src, ref Point origin, uint key, ref Blend blend, uint flags);
    [DllImport("user32.dll", EntryPoint = "UpdateLayeredWindow", SetLastError = true)]
    static extern bool MoveLayer(nint hwnd, nint dc, ref Point destination, nint size, nint src,
        nint origin, uint key, nint blend, uint flags);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);

    protected override bool ShowWithoutActivation => true;
    protected override Forms.CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Win.ExLayered | Win.ExToolWindow | Win.ExNoActivate | Win.ExTransparent;
            return cp;
        }
    }
    static readonly Drawing.Color[] Colors = new[] { "#34E1BD", "#FF956F", "#7DBDFF", "#FFDC70", "#EC97CB", "#A9E878", "#85E3F2", "#FFA85E" }
        .Select(Drawing.ColorTranslator.FromHtml).ToArray();
    internal static Drawing.Color Accent(int index) =>
        Colors[(int)(Math.Abs((long)index) % Colors.Length)];
    internal static int BadgeExtra(int index, float diameter) =>
        (int)Math.Ceiling(Math.Max(0, Seat.Name(index).Length - 1) * diameter * .5f);
    CursorPainter painter;
    readonly long start = Stopwatch.GetTimestamp();
    CursorFrame? displayed;
    (CursorRole Role, bool Down, uint Dpi) attributes;
    bool shown;
    Point last;
    public bool Automatic => painter.Automatic;
    internal CursorFrame? Displayed => displayed;
    internal CursorSprite(int index, PointerStyle? style = null)
    {
        painter = new(index, style ?? PointerStyle.Default(index));
        AutoScaleMode = Forms.AutoScaleMode.None;
        ShowInTaskbar = false;
        FormBorderStyle = Forms.FormBorderStyle.None;
        StartPosition = Forms.FormStartPosition.Manual;
        Bounds = new Rect(-5000, -5000, 64, 64);
    }
    public nint Hwnd => Handle;
    internal void ChangeStyle(int seat, PointerStyle style)
    {
        painter = new(seat, style);
        displayed = null;
    }
    internal void Prepare(uint dpi)
    {
        // Decode the selected arrow before the capture surface takes input.
        painter.Frame(CursorRole.Arrow, false, dpi, 0);
    }
    void IPointerView.Hide()
    {
        if (shown) Win.SetWindowPos(Handle, 0, 0, 0, 0, 0, Win.NoActivate | Win.NoMove | Win.NoSize | 4 | 0x80);
        shown = false;
    }
    CursorFrame Frame(CursorRole role, bool down, uint dpi) =>
        displayed != null && attributes == (role, down, dpi) && !painter.Animated
            ? displayed
            : painter.Frame(role, down, dpi, Stopwatch.GetElapsedTime(start).Ticks / TimeSpan.TicksPerMillisecond);
    public void Draw(Point tip, bool down, uint dpi, CursorRole role = CursorRole.Arrow)
    {
        var frame = Frame(role, down, dpi);
        PaintFrame(frame, new(tip.X - frame.Tip.X, tip.Y - frame.Tip.Y), down, dpi, role);
    }
    void PaintFrame(CursorFrame frame, Point dest, bool down, uint dpi, CursorRole role)
    {
        // Complete the monitor transition before uploading the DPI-specific
        // bitmap. Otherwise the first WM_DPICHANGED can roll back its size
        // to the previous monitor's dimensions. No extra work for movement.
        if ((!shown || dpi != attributes.Dpi) && Win.GetDpiForWindow(Handle) != dpi &&
            !Win.SetWindowPos(Handle, 0, dest.X, dest.Y, frame.Width, frame.Height,
                Win.NoActivate | Win.NoOwnerZOrder | Win.NoZOrder))
            throw new InvalidOperationException(T("LayerLocate"));
        attributes = (role, down, dpi);
        bool update = !ReferenceEquals(frame, displayed);
        if (shown && !update && last == dest) return;
        if (update)
        {
            using var image = frame.Bitmap();
            var size = image.Size;
            var zero = Point.Empty;
            var blend = new Blend { Alpha = 255, Format = 1 };
            var src = CreateCompatibleDC(0);
            var bitmap = image.GetHbitmap(Drawing.Color.FromArgb(0));
            var prev = SelectObject(src, bitmap);
            try
            {
                if (!UpdateLayeredWindow(Handle, 0, ref dest, ref size, src, ref zero, 0, ref blend, 2))
                    throw new InvalidOperationException(T("LayerMissing"));
            }
            finally { SelectObject(src, prev); DeleteObject(bitmap); DeleteDC(src); }
        }
        // A frame upload already positions the layer. For plain movement, keep
        // both the compositor's existing pixels and the pointer stacking order.
        if (!shown)
        {
            if (!Win.SetWindowPos(Handle, -1, dest.X, dest.Y, 0, 0, Win.NoActivate | Win.NoSize | Win.Show | Win.NoOwnerZOrder))
                throw new InvalidOperationException(T("LayerDisplay"));
        }
        else if (!update && !MoveLayer(Handle, 0, ref dest, 0, 0, 0, 0, 0, 0) &&
            !Win.SetWindowPos(Handle, 0, dest.X, dest.Y, 0, 0, Win.NoActivate | Win.NoSize | Win.NoZOrder))
            throw new InvalidOperationException(T("LayerMove"));
        last = dest;
        displayed = frame;
        shown = true;
    }
    internal static Drawing.Bitmap PaintPointer(int index, float scale, bool down, int? color = null, bool badge = true)
    {
        var bm = new Drawing.Bitmap((int)Math.Ceiling(56 * scale) + (badge ? BadgeExtra(index, 20 * scale) : 0),
            (int)Math.Ceiling(52 * scale), PixelFormat.Format32bppPArgb);
        using var g = Drawing.Graphics.FromImage(bm);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.ScaleTransform(scale, scale);
        Point[] arrow = [new(7, 7), new(11, 34), new(17, 27), new(23, 38), new(28, 35), new(22, 24), new(32, 23)];
        using var dark = new Drawing.Pen(Drawing.Color.FromArgb(242, 12, 22, 36), 3.8f) { LineJoin = LineJoin.Round };
        using var border = new Drawing.Pen(Drawing.Color.White, 1.2f) { LineJoin = LineJoin.Round };
        using var brush = new Drawing.SolidBrush(Accent(color ?? index));
        if (down) g.FillEllipse(brush, 0, 0, 14, 14);
        g.DrawPolygon(dark, arrow);
        g.FillPolygon(down ? Drawing.Brushes.White : brush, arrow);
        g.DrawPolygon(border, arrow);
        if (badge) PaintBadge(g, index, 32, 28, 20);
        return bm;
    }
    internal static void PaintBadge(Drawing.Graphics g, int index, float x, float y, float diameter)
    {
        g.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var brush = new Drawing.SolidBrush(Accent(index));
        using var dark = new Drawing.Pen(Drawing.Color.FromArgb(242, 12, 22, 36), diameter * .14f);
        string name = Seat.Name(index);
        int extra = BadgeExtra(index, diameter);
        using var path = new GraphicsPath();
        if (extra == 0) path.AddEllipse(x, y, diameter, diameter);
        else
        {
            path.AddArc(x, y, diameter, diameter, 90, 180);
            path.AddArc(x + extra, y, diameter, diameter, -90, 180);
            path.CloseFigure();
        }
        g.FillPath(brush, path);
        g.DrawPath(dark, path);
        using var font = new Drawing.Font("Segoe UI", diameter * (extra == 0 ? .64f : .56f), Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
        using var format = new Drawing.StringFormat(Drawing.StringFormat.GenericTypographic)
            { Alignment = Drawing.StringAlignment.Center, LineAlignment = Drawing.StringAlignment.Center, FormatFlags = Drawing.StringFormatFlags.NoWrap };
        g.DrawString(name, font, Drawing.Brushes.Black, new Drawing.RectangleF(x, y, diameter + extra, diameter), format);
    }
}
