using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Globalization;
using P = System.Windows.Point;
using Bounds = System.Windows.Rect;

namespace SickPointer;

// A local visual only. The preview never creates a desktop window, moves a real
// cursor, posts mouse messages or starts an input session.
public sealed class SplitPreview : FrameworkElement
{
    internal const int Duration = 1470;
    static readonly P Center = new(320, 103);
    static readonly P[] Tips = [new(158, 57), new(474, 60)];
    static readonly P[] First = [new(259, 36), new(374, 164)];
    static readonly P[] Second = [new(224, 157), new(416, 40)];
    static readonly System.Windows.Media.Color[] Tints =
        [System.Windows.Media.Color.FromRgb(107, 229, 194), System.Windows.Media.Color.FromRgb(255, 164, 123)];
    readonly Stopwatch clock = new();
    readonly Sprite?[] pictures = new Sprite?[2];
    readonly Brush ink = new SolidColorBrush(System.Windows.Media.Color.FromRgb(22, 22, 22));
    readonly FormattedText[] letters;
    bool playing;
    internal bool Playing => playing;
    internal double Position { get; private set; } = 1;
    internal P TipA { get; private set; } = Tips[0];
    internal P TipB { get; private set; } = Tips[1];
    internal double SecondOpacity { get; private set; } = 1;
    sealed record Sprite(BitmapSource Image, Bounds Area, bool Badge);

    public SplitPreview()
    {
        Width = 640;
        Height = 180;
        SnapsToDevicePixels = false;
        UseLayoutRounding = false;
        IsHitTestVisible = false;
        letters = new[] { "A", "B" }.Select(l => new FormattedText(l, CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold,
                FontStretches.Normal), 13, ink, 1.5)).ToArray();
        Unloaded += (_, _) => Finish();
        IsVisibleChanged += (_, _) => { if (!IsVisible) Finish(); };
    }

    internal void SetStyle(int seat, PointerStyle style)
    {
        // Use the chosen artwork. Badges enter after the two tips have separated.
        var painter = new CursorPainter(seat, style with { Badge = false, Percent = 100 });
        var frame = painter.Frame(CursorRole.Arrow, false, 240, 0);
        int left = frame.Width, top = frame.Height, right = 0, bottom = 0;
        for (int y = 0; y < frame.Height; y++)
            for (int x = 0; x < frame.Width; x++)
            {
                if (frame.Pixels[(y * frame.Width + x) * 4 + 3] < 12) continue;
                left = Math.Min(left, x); top = Math.Min(top, y);
                right = Math.Max(right, x + 1); bottom = Math.Max(bottom, y + 1);
            }
        double size = 46 * Math.Clamp(style.Percent / 100d, .8, 1.32);
        double scale = size / Math.Max(1, Math.Max(right - left, bottom - top));
        scale = Math.Min(scale, 160d / Math.Max(frame.Width, frame.Height));
        pictures[seat] = new(frame.Image(), new Bounds(-frame.Tip.X * scale, -frame.Tip.Y * scale,
            frame.Width * scale, frame.Height * scale), style.Badge);
        InvalidateVisual();
    }

    internal void Play(bool manual = false)
    {
        Finish();
        if (!IsVisible || (!manual && !SystemParameters.ClientAreaAnimation)) return;
        playing = true;
        clock.Restart();
        Seek(0);
        CompositionTarget.Rendering += Next;
    }
    void Next(object? sender, EventArgs e)
    {
        if (clock.ElapsedMilliseconds >= Duration || !IsVisible) Finish();
        else Seek(clock.Elapsed.TotalMilliseconds / Duration);
    }
    internal void Finish()
    {
        if (playing) CompositionTarget.Rendering -= Next;
        playing = false;
        clock.Reset();
        if (Position < 1) Seek(1);
    }

    static double Smooth(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }
    static P Mix(P a, P b, double t) => a + (b - a) * t;
    static (P C1, P C2, P Tip) Curve(int seat, double fraction)
    {
        // A partial cubic Bézier keeps the tip exactly on the growing trail.
        P a = Mix(Center, First[seat], fraction);
        P b = Mix(First[seat], Second[seat], fraction);
        P c = Mix(Second[seat], Tips[seat], fraction);
        P ab = Mix(a, b, fraction);
        P bc = Mix(b, c, fraction);
        return (a, ab, Mix(ab, bc, fraction));
    }
    double Distance => Smooth((Position - .19) / .62);
    internal void Seek(double fraction)
    {
        Position = Math.Clamp(fraction, 0, 1);
        TipA = Curve(0, Distance).Tip;
        TipB = Curve(1, Distance).Tip;
        SecondOpacity = Smooth((Position - .18) / .12);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double t = Position;
        double d = Distance;
        if (d > .001)
        {
            for (int i = 0; i < 2; i++)
            {
                var curve = Curve(i, d);
                var trail = new StreamGeometry();
                using (var line = trail.Open())
                {
                    line.BeginFigure(Center, false, false);
                    line.BezierTo(curve.C1, curve.C2, curve.Tip, true, false);
                }
                var color = Tints[i];
                var faint = color; faint.A = 65;
                var strong = color; strong.A = 202;
                var stroke = new LinearGradientBrush(faint, strong, i == 0 ? 180 : 0);
                var pen = new Pen(stroke, 2.1)
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round,
                    DashCap = PenLineCap.Round,
                    DashStyle = new DashStyle([1, 3], 0)
                };
                dc.DrawGeometry(null, pen, trail);
            }
            var pulse = Smooth((t - .18) / .43);
            var ring = new SolidColorBrush(Colors.White) { Opacity = (1 - pulse) * .42 };
            dc.DrawEllipse(null, new Pen(ring, 1.4), Center, 5 + 37 * pulse, 5 + 37 * pulse);
            dc.DrawEllipse(new SolidColorBrush(Colors.Gray), null, Center, 3.5, 3.5);
        }
        if (SecondOpacity > 0) DrawPointer(dc, 1, TipB, SecondOpacity);
        DrawPointer(dc, 0, TipA, 1);
    }

    void DrawPointer(DrawingContext dc, int seat, P tip, double opacity)
    {
        if (pictures[seat] is not { } shape) return;
        double t = Position;
        double press = Math.Sin(Math.Clamp((t - .045) / .21, 0, 1) * Math.PI);
        double settle = Math.Sin(Math.Clamp((t - .72) / .26, 0, 1) * Math.PI);
        double scale = 1 - .10 * press + .055 * settle;
        double lean = (seat == 0 ? -1 : 1) * 7 * Math.Sin(Math.PI * Distance);
        dc.PushOpacity(opacity);
        dc.PushTransform(new TranslateTransform(tip.X, tip.Y));
        dc.PushTransform(new RotateTransform(lean));
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawImage(shape.Image, shape.Area);
        dc.Pop();
        dc.Pop();
        double badge = Smooth((t - .63 - .07 * seat) / .22);
        if (shape.Badge && badge > 0)
        {
            dc.PushOpacity(badge);
            dc.PushTransform(new TranslateTransform(39, 42 + (1 - badge) * 8));
            dc.DrawEllipse(new SolidColorBrush(Tints[seat]), new Pen(new SolidColorBrush(System.Windows.Media.Color.FromRgb(33, 33, 33)), 2),
                new P(), 12, 12);
            var label = letters[seat];
            dc.DrawText(label, new P(-label.Width / 2, -label.Height / 2 - .3));
            dc.Pop();
            dc.Pop();
        }
        dc.Pop();
        dc.Pop();
    }
}
