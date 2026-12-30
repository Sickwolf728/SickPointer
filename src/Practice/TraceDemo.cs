namespace SickPointer;

internal sealed class TraceDemo
{
    readonly PointerLane lane;
    int step;
    int pattern;
    internal TraceDemo(PointerLane lane) => this.lane = lane;
    internal void Tick()
    {
        if (!lane.Refresh()) { step = 0; return; }
        if (step > 0 && step < 144 && lane.Buttons == 0) step = 0;
        var b = lane.Bounds;
        var paper = PracticePad.Board(b.Width, b.Height);
        var count = PracticePad.Counter(b.Width, b.Height);
        if (step < 144)
        {
            double t = step * Math.PI * 2 / 143;
            double x = paper.Left + paper.Width * (.5 + .38 * Math.Sin(t));
            double y = paper.Top + paper.Height * (.5 + .36 * Math.Sin((2 + pattern % 2) * t));
            if (!lane.Move(x, y)) return;
            if (step == 0 && !lane.Press(Button.Left)) return;
            if (step == 143) lane.Release(Button.Left);
        }
        else if (step == 158)
        {
            if (!lane.Move(count.Left + count.Width / 2, count.Top + count.Height / 2)) return;
            lane.Click(Button.Left);
        }
        else if (step == 177)
        {
            if (!lane.Move(paper.Left + paper.Width * .80, paper.Top + paper.Height * .60)) return;
            lane.Scroll(120);
        }
        else if (step == 210)
        {
            if (!lane.Move(paper.Left + paper.Width * .5, paper.Top + paper.Height * .5)) return;
            lane.Click(Button.Right);
            pattern++; step = -1;
        }
        step++;
    }
}
