using System.Security.Cryptography;

namespace SickPointer;

internal enum DeviceKind : uint { Mouse, Keyboard }
internal sealed record PhysicalDevice(nint Handle, DeviceKind Kind, string Id, string Label);
internal readonly record struct Packet(nint Device, DeviceKind Kind,
    int X = 0, int Y = 0, ushort Flags = 0, ushort Data = 0, ushort Motion = 0,
    ushort Vk = 0, ushort Scan = 0, ushort KeyFlags = 0)
{
    internal bool IsUp => (KeyFlags & 1) != 0;
}

// x64 RAWINPUT: a 24-byte header followed by a union of RAWMOUSE and RAWKEYBOARD.
[StructLayout(LayoutKind.Explicit, Size = 48)]
internal struct NativeInput
{
    [FieldOffset(0)] internal uint Type;
    [FieldOffset(4)] internal uint Size;
    [FieldOffset(8)] internal nint Device;
    [FieldOffset(24)] internal ushort Motion;
    [FieldOffset(28)] internal ushort Flags;
    [FieldOffset(30)] internal ushort Data;
    [FieldOffset(36)] internal int X;
    [FieldOffset(40)] internal int Y;
    [FieldOffset(24)] internal ushort Scan;
    [FieldOffset(26)] internal ushort KeyFlags;
    [FieldOffset(30)] internal ushort Vk;

    internal readonly Packet? Decode(uint read)
    {
        if (read != Size || Device == 0) return null;
        if (Type == 0 && Size == 48) return new(Device, DeviceKind.Mouse, X, Y, Flags, Data, Motion);
        if (Type == 1 && Size == 40 && Vk is > 0 and < 255 && Scan != 255)
            return new(Device, DeviceKind.Keyboard, Vk: Vk, Scan: Scan, KeyFlags: KeyFlags);
        return null;
    }
}

internal static class RawDevices
{
    [StructLayout(LayoutKind.Sequential)]
    struct Usage { internal ushort Page, Code; internal uint Flags; internal nint Hwnd; }
    [StructLayout(LayoutKind.Sequential)]
    struct Info { internal nint Hwnd; internal uint Kind; }
    [DllImport("user32.dll", SetLastError = true)] static extern uint GetRawInputDeviceList([Out] Info[]? list, ref uint count, uint size);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern uint GetRawInputDeviceInfo(nint device, uint cmd, StringBuilder? name, ref uint count);
    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(Usage[] items, uint count, uint size);
    [DllImport("user32.dll", SetLastError = true)] static extern uint GetRawInputData(nint raw, uint cmd, out NativeInput input, ref uint size, uint header);

    internal static List<PhysicalDevice> List()
    {
        List<PhysicalDevice> devices = [];
        uint n = 0, cb = (uint)Marshal.SizeOf<Info>();
        if (GetRawInputDeviceList(null, ref n, cb) != 0 || n > Array.MaxLength - 8) return devices;
        var infos = new Info[n + 8];
        n = (uint)infos.Length;
        uint count = GetRawInputDeviceList(infos, ref n, cb);
        if (count > infos.Length) return devices;
        foreach (var i in infos.Take((int)count))
        {
            if (i.Kind > 1 || i.Hwnd == 0) continue;
            uint size = 0;
            if (GetRawInputDeviceInfo(i.Hwnd, 0x20000007, null, ref size) != 0 || size is 0 or > 8192) continue;
            var b = new StringBuilder((int)size);
            if (GetRawInputDeviceInfo(i.Hwnd, 0x20000007, b, ref size) == uint.MaxValue) continue;
            string path = b.ToString().ToUpperInvariant();
            if (path.Length < 4) continue;
            string id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{i.Kind}:{path}")))[..24];
            int vid = path.IndexOf("VID_", StringComparison.Ordinal);
            string tag = vid >= 0 && vid + 8 <= path.Length ? "USB " + path.Substring(vid + 4, 4)
                : path.Contains("ACPI") ? T("InternalDevice") : "HID";
            devices.Add(new(i.Hwnd, (DeviceKind)i.Kind, id, $"{tag}  ·  {id[..4]}"));
        }
        return devices;
    }

    // Foreground only. No INPUTSINK, global keyboard hook or background key collection.
    static bool Set(nint h, uint mouse, uint keyboard)
    {
        Usage[] specs = [
            new() { Page=1, Code=2, Flags=mouse, Hwnd=mouse==1 ? 0 : h },
            new() { Page=1, Code=6, Flags=keyboard, Hwnd=keyboard==1 ? 0 : h }
        ];
        return RegisterRawInputDevices(specs, 2, (uint)Marshal.SizeOf<Usage>());
    }
    internal static bool Learn(nint h, DeviceKind kind) => Set(h, kind == DeviceKind.Mouse ? 0x2000u : 1, kind == DeviceKind.Keyboard ? 0x2030u : 1);
    internal static bool Workspace(nint h) => Set(h, 0x2230, 0x2030); // DEVNOTIFY | NOLEGACY (+ CAPTUREMOUSE)
    internal static void Clear() => Set(0, 1, 1);
    internal static Packet? Read(nint raw)
    {
        uint length = 48;
        uint got = GetRawInputData(raw, 0x10000003, out var native, ref length, 24);
        return got is 40 or 48 ? native.Decode(got) : null;
    }
}
