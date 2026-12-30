namespace SickPointer;
internal readonly record struct Stroke(int Vk, int Scan, bool Extended, bool Up, char Character);

internal sealed class DeviceRouter
{
    readonly Dictionary<nint, int> routes;
    readonly Dictionary<int, PointerLane> lanes;
    readonly Dictionary<int, SeatKeyboard> keyboards;
    readonly double speed;
    readonly KeyboardPointer? keyPointer;

    internal DeviceRouter(Dictionary<nint, int> routes, PointerLane first, PointerLane second, double speed, bool keyPointer = false)
        : this(routes, new() { [0] = first, [1] = second }, speed, keyPointer) { }

    internal DeviceRouter(Dictionary<nint, int> routes, Dictionary<int, PointerLane> pointers, double speed, bool keyPointer = false)
    {
        this.routes = new(routes);
        if (pointers.Values.DistinctBy(l => l.Target.Handle).Count() != pointers.Count)
            throw new ArgumentException(T("UniqueTargets"));
        lanes = new(pointers);
        keyboards = lanes.Keys.ToDictionary(i => i, _ => new SeatKeyboard());
        this.speed = Math.Clamp(speed, 0.25, 3);
        if (keyPointer) this.keyPointer = new(lanes[1], this.speed);
    }

    internal bool Assigned(nint h) => routes.ContainsKey(h);
    internal void Accept(Packet packet)
    {
        if (!routes.TryGetValue(packet.Device, out var slot) || slot < 0 || Bindings.Kind(slot) != packet.Kind) return;
        int idx = slot / 2;
        if (!lanes.TryGetValue(idx, out var lane) || lane.Failed || lane.Disposed) return;
        if (packet.Kind == DeviceKind.Keyboard)
        {
            if (idx == 1 && keyPointer != null) { keyPointer.Accept(packet.Vk, packet.IsUp); return; }
            if (keyboards[idx].Translate(packet) is { } stroke) lane.Key(stroke);
            return;
        }
        if ((packet.Motion & 1) != 0)
        {
            // Absolute HID reports use a 0..65535 range; map to this client's own bounds.
            if (!lane.Refresh()) return;
            lane.Move(Math.Clamp(packet.X, 0, 65535) / 65535d * (lane.Bounds.Width - 1),
                      Math.Clamp(packet.Y, 0, 65535) / 65535d * (lane.Bounds.Height - 1));
        }
        else if (packet.X != 0 || packet.Y != 0)
            lane.Move(packet.X * speed, packet.Y * speed, true);

        var f = packet.Flags;
        if ((f & 1) != 0) lane.Press(Button.Left);
        if ((f & 2) != 0) lane.Release(Button.Left);
        if ((f & 4) != 0) lane.Press(Button.Right);
        if ((f & 8) != 0) lane.Release(Button.Right);
        if ((f & 16) != 0) lane.Press(Button.Middle);
        if ((f & 32) != 0) lane.Release(Button.Middle);
        if ((f & 1024) != 0) lane.Scroll(unchecked((short)packet.Data));
        if ((f & 2048) != 0) lane.Scroll(unchecked((short)packet.Data), true);
    }

    internal void TickKeys(long now) => keyPointer?.Tick(now);
}

internal sealed class KeyboardPointer(PointerLane lane, double speed)
{
    readonly HashSet<int> commands = [];
    long lastStep, moveStart;

    internal void Accept(int vk, bool up)
    {
        if (up)
        {
            if (!commands.Remove(vk)) return;
            if (vk == 32) lane.Release(Button.Left);
            if (vk == 88) lane.Release(Button.Right);
            return;
        }
        if (vk is 33 or 34) { lane.Scroll(vk == 33 ? 120 : -120); return; }
        if (vk is not (32 or 88 or >= 37 and <= 40)) return;
        bool moving = commands.Any(x => x is >= 37 and <= 40);
        if (!commands.Add(vk)) return;
        if (vk == 32) lane.Press(Button.Left);
        else if (vk == 88) lane.Press(Button.Right);
        else
        {
            if (!moving) moveStart = lastStep = Environment.TickCount64;
            Tick(lastStep, true);
        }
    }
    internal void Tick(long now, bool single = false)
    {
        if (commands.Count == 0) return;
        int dx = (commands.Contains(39) ? 1 : 0) - (commands.Contains(37) ? 1 : 0);
        int dy = (commands.Contains(40) ? 1 : 0) - (commands.Contains(38) ? 1 : 0);
        if (dx == 0 && dy == 0) return;
        double dt = Math.Clamp(now - lastStep, 0, 55) / 1000d;
        lastStep = now;
        if (!single && now - moveStart < 125) return;
        double advance = single ? 1 : speed * dt * (now - moveStart > 560 ? 535 : 205) / (dx * dy == 0 ? 1 : Math.Sqrt(2));
        lane.Move(dx * advance, dy * advance, true);
    }
}

internal sealed class SeatKeyboard
{
    // Deliberately small US-layout text layer, separate modifier state for each seat.
    // OS shortcuts and text services (IME, clipboard, passwords) are not emulated.
    bool leftShift, rightShift, caps, capsHeld, control, alt;
    internal Stroke? Translate(Packet p)
    {
        int vk = p.Vk;
        bool up = p.IsUp;
        switch (vk)
        {
            case 0x10:
            case 0xA0:
            case 0xA1:
                if (p.Scan == 0x36 || vk == 0xA1) rightShift = !up;
                else leftShift = !up;
                return null;
            case 0x14: if (!up && !capsHeld) caps = !caps; capsHeld = !up; return null;
            case 0x11: case 0xa2: case 0xa3: control = !up; return null;
            case 0x12: case 0xa4: case 0xa5: alt = !up; return null;
        }
        bool shift = leftShift || rightShift;
        if (!up && (control || alt)) return null;
        if (vk is 0x25 or 0x26 or 0x27 or 0x28 or 0x23 or 0x24 or 0x2e)
            return new(vk, p.Scan, (p.KeyFlags & 2) != 0, up, '\0');
        if (up) return null;
        char ch = vk switch
        {
            >= 65 and <= 90 => (char)(vk + ((shift ^ caps) ? 0 : 32)),
            >= 48 and <= 57 => shift ? ")!@#$%^&*("[vk - 48] : (char)vk,
            >= 96 and <= 105 => (char)(vk - 96 + '0'),
            8 => '\b',
            13 => '\r',
            32 => ' ',
            0xba => shift ? ':' : ';',
            0xbb => shift ? '+' : '=',
            0xbc => shift ? '<' : ',',
            0xbd => shift ? '_' : '-',
            0xbe => shift ? '>' : '.',
            0xbf => shift ? '?' : '/',
            0xc0 => shift ? '~' : '\u0060',
            0xdb => shift ? '{' : '[',
            0xdc => shift ? '|' : '\\',
            0xdd => shift ? '}' : ']',
            0xde => shift ? '"' : '\'',
            0x6a => '*',
            0x6b => '+',
            0x6d => '-',
            0x6e => '.',
            0x6f => '/',
            _ => '\0'
        };
        return ch == 0 ? null : new(vk, p.Scan, false, false, ch);
    }
}
