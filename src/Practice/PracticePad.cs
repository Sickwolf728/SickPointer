using System.Drawing.Drawing2D;

namespace SickPointer;

// Ordinary, independently running top-level windows. The practice app has no
// private input protocol: interactions arrive through its Windows message loop.
internal sealed class PracticePad : Forms.Form
{
    readonly int seat;
    readonly Drawing.Color accent;
    readonly Forms.TextBox input;
    PracticeCursor? appearance;
    readonly List<List<Point>> ink = [];
    readonly Forms.Timer lifeTimer = new() { Interval = 500 };
    readonly Rect initial;
    readonly int owner;
    bool drawing, shown;
    int clicks, wheel, lines, rightClicks;
    readonly bool testCounters = Environment.GetEnvironmentVariable("SP_CHECK_PADS") == "1";
    int moves;
    string source = "";
    [StructLayout(LayoutKind.Sequential)]
    struct Source { internal int Device, Origin; }
    [DllImport("user32.dll")] static extern bool GetCurrentInputMessageSource(out Source value);

    internal PracticePad(int seat, Rect bounds, int parent)
    {
        this.seat = seat;
        initial = bounds;
        owner = parent;
        accent = CursorSprite.Accent(seat);
        StartPosition = Forms.FormStartPosition.Manual;
        FormBorderStyle = Forms.FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        AutoScaleMode = Forms.AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = Color("#212121");
        ForeColor = Color("#F3F3F3");
        Bounds = bounds;
        input = new Forms.TextBox
        {
            BorderStyle = Forms.BorderStyle.FixedSingle,
            BackColor = Color("#303030"),
            ForeColor = Drawing.Color.White,
            PlaceholderText = T("TestKeyboard"),
            Font = new Drawing.Font("Microsoft YaHei UI", 11),
            MaxLength = 240,
            ShortcutsEnabled = false
        };
        Controls.Add(input);
        PositionBox();
        lifeTimer.Tick += (_, _) =>
        {
            try { using var p = Process.GetProcessById(owner); if (p.HasExited) Close(); }
            catch (ArgumentException) { Close(); }
        };
        if (owner > 0) lifeTimer.Start();
    }
    protected override bool ShowWithoutActivation => true;
    internal static string Caption(int seat) => T("PadCaption", Seat.Name(seat));
    void UpdateCaption() => Text = T("PadStats", Caption(seat), lines, clicks, wheel) +
        (testCounters ? $"  steps {moves} {source}" : "");
    protected override Forms.CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            // WinForms may refresh styles when publishing the first caption.
            // Do not reapply the startup-only flag after the form is visible.
            if (!shown) p.ExStyle |= Win.ExNoActivate;
            return p;
        }
    }
    internal static Drawing.Color Color(string s) => Drawing.ColorTranslator.FromHtml(s);
    void PositionBox()
    {
        if (input == null) return;
        int margin = ClientSize.Width / 16;
        input.Bounds = new Rect(margin, (int)(ClientSize.Height * .845), ClientSize.Width - 2 * margin, input.PreferredHeight);
    }
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        shown = true;
        Win.DarkCaption(Handle);
        Win.SetWindowLongPtr(Handle, -20, Win.GetWindowLongPtr(Handle, -20) & ~Win.ExNoActivate);
        Bounds = initial;
        PositionBox();
        if (seat == 0) appearance = PracticeCursor.Open(this, input);
        // Publish the title only after first-show layout and activation have
        // finished. The parent uses the non-empty title as a readiness check.
        BeginInvoke(new Action(UpdateCaption));
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); PositionBox(); }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { appearance?.Dispose(); appearance = null; lifeTimer.Dispose(); }
        base.Dispose(disposing);
    }

    static void TextAt(Drawing.Graphics g, string text, Rect box, float pixels, Drawing.Color color, bool bold = false, bool center = false)
    {
        using var f = new Drawing.Font("Microsoft YaHei UI", pixels, bold ? Drawing.FontStyle.Bold : Drawing.FontStyle.Regular, Drawing.GraphicsUnit.Pixel);
        Forms.TextRenderer.DrawText(g, text, f, box, color, Forms.TextFormatFlags.VerticalCenter | Forms.TextFormatFlags.NoPadding |
            Forms.TextFormatFlags.SingleLine | Forms.TextFormatFlags.EndEllipsis | (center ? Forms.TextFormatFlags.HorizontalCenter : 0));
    }
    internal static Rect Board(int w, int h) => new(w / 16, h * 21 / 100, w - 2 * (w / 16), h * 42 / 100);
    Rect Paper => Board(ClientSize.Width, ClientSize.Height);
    internal static Rect Counter(int w, int h) => new(w / 16, h * 67 / 100, w * 40 / 100, h * 12 / 100);
    Rect CountButton => Counter(ClientSize.Width, ClientSize.Height);
    protected override void OnPaint(Forms.PaintEventArgs e)
    {
        var g = e.Graphics;
        int w = ClientSize.Width, h = ClientSize.Height;
        if (w < 40 || h < 40) return;
        float s = Math.Clamp(Math.Min(w / 430f, h / 465f), .72f, 2.5f);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var muted = Color("#BABABA");
        using var tint = new Drawing.SolidBrush(accent);
        using var paper = new Drawing.SolidBrush(Color("#2D2D2D"));
        int x = w / 16;
        string name = Seat.Name(seat);
        int badge = (int)(s * Math.Max(34, 12 + 12 * name.Length));
        g.FillEllipse(tint, x, h * 6 / 100, badge, (int)(s * 34));
        TextAt(g, name, new(x, h * 6 / 100, badge, (int)(s * 34)), 17 * s, BackColor, true, true);
        TextAt(g, seat < 0 ? T("LocalTab") : seat == 0 ? T("Primary") : T("Secondary"),
            new(x + badge + (int)(s * 13), h * 4 / 100, w - x, h * 10 / 100), 22 * s, ForeColor, true);
        TextAt(g, T("PadCounters", lines, rightClicks, wheel), new(x, h * 13 / 100, w - 2 * x, h * 6 / 100), 13 * s, muted);
        g.FillRectangle(paper, Paper);
        var state = g.Save();
        g.SetClip(Paper);
        using (var grid = new Drawing.SolidBrush(Color("#505050")))
            for (int u = Paper.Left + 12; u < Paper.Right; u += Math.Max(12, (int)(s * 20)))
                for (int v = Paper.Top + 12; v < Paper.Bottom; v += Math.Max(12, (int)(s * 20))) g.FillEllipse(grid, u, v, 2, 2);
        if (ink.Count == 0)
            TextAt(g, T("DrawPaper"), Paper, 15 * s, muted, false, true);
        using var pen = new Drawing.Pen(accent, s * 3.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        foreach (var line in ink)
        {
            if (line.Count > 1) g.DrawLines(pen, line.ToArray());
            else if (line.Count == 1) g.FillEllipse(tint, line[0].X - 2, line[0].Y - 2, 4, 4);
        }
        g.Restore(state);
        g.FillRectangle(tint, CountButton);
        TextAt(g, T("ClickCounter", clicks), CountButton, 16 * s, BackColor, true, true);
        var bar = new Rect((int)(w * .51), CountButton.Top, w - x - (int)(w * .51), CountButton.Height);
        g.FillRectangle(paper, bar);
        int n = (wheel % 10 + 10) % 10 + 1;
        int step = bar.Width / 12;
        for (int i = 0; i < 10; i++)
            g.FillRectangle(i < n ? tint : Drawing.Brushes.DimGray, bar.X + step + i * step, bar.Y + bar.Height / 3, Math.Max(3, step - 4), bar.Height / 3);
        TextAt(g, T("PadStopHint"), new(x, (int)(h * .92), w - 2 * x, (int)(h * .065)), 12 * s, muted);
    }

    protected override void WndProc(ref Forms.Message m)
    {
        var p = new Point(Win.Low(m.LParam), Win.High(m.LParam));
        switch ((uint)m.Msg)
        {
            case Win.LDown:
            case Win.LDbl:
                drawing = false;
                if (Paper.Contains(p))
                {
                    if (testCounters && GetCurrentInputMessageSource(out var info))
                        source = $"input {info.Device}/{info.Origin}";
                    if (ink.Count >= 40) ink.RemoveAt(0);
                    ink.Add([p]); lines++; drawing = true;
                }
                if (CountButton.Contains(p)) clicks++;
                UpdateCaption();
                Invalidate(); m.Result = 0; return;
            case Win.MouseMove:
                if (appearance != null)
                    appearance.Apply(CountButton.Contains(p) ? CursorRole.Hand : CursorRole.Arrow);
                if (drawing && (m.WParam & 1) != 0 && ink.Count > 0 && ink[^1].Count < 3000)
                {
                    ink[^1].Add(p); moves++; Invalidate();
                }
                // Windows can report an unrelated hover of the primary mouse
                // here. Only a real release/cancel ends a virtual stroke.
                m.Result = 0; return;
            case Win.LUp: case Win.CancelMode: drawing = false; if (testCounters) UpdateCaption(); break;
            case Win.RDown:
            case Win.RDbl:
                drawing = false; ink.Clear(); rightClicks++; Invalidate(); m.Result = 0; return;
            case Win.Wheel:
            case Win.HWheel:
                wheel += Win.High(m.WParam) / 120; UpdateCaption(); Invalidate(); m.Result = 0; return;
        }
        base.WndProc(ref m);
    }
}

internal sealed class PracticeWindows : IDisposable
{
    sealed class Child(Process process, int seat)
    {
        internal Process Process => process;
        internal string Title { get; } = PracticePad.Caption(seat);
        internal WindowTarget? Pad;
    }
    readonly List<Child> children = [];
    internal static Rect[] ArrangeScreens(IEnumerable<Rect> screens, int dpi, int count, IReadOnlyList<Rect> occupied)
    {
        // Keep a group together if possible. Otherwise fill the preferred
        // display first, then use free space on the other monitors.
        var areas = screens.Distinct().ToArray();
        foreach (var area in areas)
        {
            var group = Arrange(area, dpi, count, occupied);
            if (group.Length == count) return group;
        }
        if (areas.Length < 2) return [];
        List<Rect> placed = [];
        foreach (var area in areas)
        {
            placed.AddRange(Arrange(area, dpi, count - placed.Count, [.. occupied, .. placed], partial: true));
            if (placed.Count == count) return placed.ToArray();
        }
        return [];
    }

    internal static Rect[] Arrange(Rect work, int dpi, int count, IReadOnlyList<Rect> occupied, bool partial = false)
    {
        if (count <= 0) return [];
        int gap = Math.Max(12, dpi / 5);
        int idealW = 444 * dpi / 96, idealH = 536 * dpi / 96;
        Rect[] best = [];
        double score = 0;
        for (int cols = 1; cols * (220 + gap) <= work.Width - gap; cols++)
        {
            int w = Math.Min((work.Width - gap) / cols - gap, idealW);
            for (int rows = partial ? 1 : (count + cols - 1) / cols; rows * (270 + gap) <= work.Height - gap; rows++)
            {
                int h = Math.Min((work.Height - gap) / rows - gap, idealH);
                var fit = Math.Min((double)w / idealW, (double)h / idealH);
                if (best.Length == count && fit < score) break;
                int left = work.X + (work.Width - cols * (w + gap) + gap) / 2;
                int top = work.Y + (work.Height - rows * (h + gap) + gap) / 2;
                var spaces = new List<Rect>();
                for (int row = 0; row < rows && spaces.Count < count; row++)
                for (int col = 0; col < cols && spaces.Count < count; col++)
                {
                    var cell = new Rect(left + col * (w + gap), top + row * (h + gap), w, h);
                    if (!occupied.Any(cell.IntersectsWith)) spaces.Add(cell);
                }
                if (!partial && spaces.Count != count) continue;
                if (spaces.Count > best.Length || (spaces.Count == best.Length &&
                    (fit > score || (fit == score && cols == count && rows == 1))))
                { best = spaces.ToArray(); score = fit; }
            }
        }
        return best;
    }
    internal async Task<WindowTarget[]> Open(Rect[] bounds, int[] seats, PointerStyle? activeA = null)
    {
        if (bounds.Length != seats.Length || seats.Length == 0)
            throw new InvalidOperationException(T("NoRoom"));
        for (int i = 0; i < seats.Length; ++i)
        {
            var box = bounds[i];
            var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            // A queued preference must not change the caption expected by the running parent.
            info.Environment["SP_PAD_LANGUAGE"] = TextCatalog.Active;
            PracticeCursor.Configure(info, seats[i] == 0 ? activeA : null);
            info.ArgumentList.Add("--pad");
            foreach (int n in new[] { seats[i], box.Left, box.Top, box.Width, box.Height, Environment.ProcessId })
                info.ArgumentList.Add(n.ToString());
            var process = Process.Start(info) ?? throw new InvalidOperationException(T("PadFailed"));
            children.Add(new Child(process, seats[i]));
        }
        var pending = children.ToDictionary(c => (uint)c.Process.Id);
        for (int i = 0; i < 120; i++)
        {
            await Task.Delay(50);
            if (children.Count == 0) throw new OperationCanceledException();
            if (children.Any(c => c.Process.HasExited)) throw new InvalidOperationException(T("PadClosed"));
            // An input indicator or auxiliary window can be reported as the
            // process's main HWND. Match both our child PID and its seat.
            foreach (var h in Win.TopLevels())
            {
                if (Win.GetWindowThreadProcessId(h, out uint pid) == 0 || !pending.TryGetValue(pid, out var child)) continue;
                if (WindowTarget.Read(h) is not { } pad || pad.Pid != pid ||
                    !pad.Caption.StartsWith(child.Title, StringComparison.Ordinal)) continue;
                child.Pad = pad;
                pending.Remove(pid);
                if (pending.Count == 0) return children.Select(c => c.Pad!).ToArray();
            }
        }
        throw new TimeoutException(T("PadTimeout"));
    }
    public void Dispose()
    {
        foreach (var child in children)
        {
            // Cancellation may precede creation of the first HWND. Only our
            // just-spawned practice process can be in this collection.
            try
            {
                if (!child.Process.HasExited && (child.Pad is not { Alive: true } pad ||
                    !Win.PostMessage(pad.Handle, Win.Close, 0, 0))) child.Process.Kill();
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            child.Process.Dispose();
        }
        children.Clear();
    }
}
