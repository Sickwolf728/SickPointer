namespace SickPointer;

// Non-activating status strip in the workspace. It never takes input.
internal sealed class SessionBadge : Forms.Form
{
    readonly double scale;
    readonly bool keyPointer;
    readonly int[] seats;
    readonly bool[] pressed;
    readonly int labelWidth;
    readonly bool compact;
    internal SessionBadge(bool keyPointer, nint monitor, int[] seats)
    {
        this.seats = seats;
        pressed = new bool[seats.Length];
        this.keyPointer = keyPointer;
        scale = Math.Max(1, Win.GetDpiForWindow(monitor) / 96d);
        var s = Forms.Screen.FromHandle(monitor);
        ShowInTaskbar = false;
        StartPosition = Forms.FormStartPosition.Manual;
        FormBorderStyle = Forms.FormBorderStyle.None;
        AutoScaleMode = Forms.AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = Drawing.Color.FromArgb(30, 30, 30);
        TopMost = true;
        Opacity = .96;
        int hintWidth = (int)((keyPointer ? 365 : 245) * scale);
        labelWidth = (int)(Math.Max(37, seats.Max(i => 12 + Seat.Name(i).Length * 10)) * scale);
        compact = seats.Length * labelWidth + hintWidth > s.WorkingArea.Width;
        int w = Math.Min(s.WorkingArea.Width, hintWidth + (compact ? (int)(160 * scale) : labelWidth * seats.Length));
        int h = (int)(31 * scale);
        Bounds = new Rect(s.WorkingArea.Left + (s.WorkingArea.Width - w) / 2, s.WorkingArea.Top, w, h);
    }
    protected override bool ShowWithoutActivation => true;
    protected override Forms.CreateParams CreateParams
    {
        get { var p = base.CreateParams; p.ExStyle |= Win.ExNoActivate | Win.ExToolWindow | Win.ExTransparent; return p; }
    }
    internal int Report(Dictionary<int, PointerLane> lanes)
    {
        int count = 0;
        bool changed = false;
        for (int i = 0; i < seats.Length; ++i)
        {
            bool down = lanes[seats[i]].Buttons != 0;
            if (down) count++;
            changed |= pressed[i] != down;
            pressed[i] = down;
        }
        if (changed) Invalidate();
        return count;
    }
    protected override void OnPaint(Forms.PaintEventArgs e)
    {
        var g = e.Graphics;
        using var font = new Drawing.Font("Microsoft YaHei UI", (float)(12 * scale), Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
        int offset = (int)(10 * scale);
        if (compact)
        {
            Forms.TextRenderer.DrawText(g, $"按下 {pressed.Count(d => d)} / {seats.Length}", font,
                new Rect(offset, 0, (int)(150 * scale), Height), CursorSprite.Accent(0), Forms.TextFormatFlags.VerticalCenter);
            offset += (int)(160 * scale);
        }
        else for (int i = 0; i < seats.Length; ++i)
        {
            using var ink = new Drawing.SolidBrush(CursorSprite.Accent(seats[i]));
            var r = new Rect(offset, 0, labelWidth - (int)(5 * scale), Height);
            bool down = pressed[i];
            if (down) g.FillRectangle(ink, r);
            Forms.TextRenderer.DrawText(g, Seat.Name(seats[i]), font, r, down ? BackColor : ink.Color,
                Forms.TextFormatFlags.VerticalCenter | Forms.TextFormatFlags.HorizontalCenter);
            offset += labelWidth;
        }
        string hint = keyPointer ? "方向键移动 B  ·  空格左击  ·  X 右击    |    Esc 退出" : "实体键鼠    |    Esc 或 F12 退出";
        Forms.TextRenderer.DrawText(g, hint, font, new Rect(offset, 0, Width - offset, Height),
            Drawing.Color.White, Forms.TextFormatFlags.VerticalCenter | Forms.TextFormatFlags.SingleLine);
    }
}
