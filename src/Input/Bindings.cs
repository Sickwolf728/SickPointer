using System.Text.Json;

namespace SickPointer;

internal sealed class Bindings
{
    internal sealed class ExtraDevice
    {
        public string? Mouse { get; set; }
        public string? Keys { get; set; }
    }
    public string? MouseA { get; set; }
    public string? KeysA { get; set; }
    public string? MouseB { get; set; }
    public string? KeysB { get; set; }
    public double Speed { get; set; } = 1;
    public bool KeyPointerB { get; set; }
    public SortedDictionary<int, ExtraDevice> Extra { get; set; } = [];
    internal IEnumerable<int> Seats => Extra.Keys.Prepend(1).Prepend(0);
    internal int Add()
    {
        int seat = 2;
        while (Extra.ContainsKey(seat)) seat++;
        Extra.Add(seat, new());
        return seat;
    }

    internal string? this[int index]
    {
        get => index switch
        {
            0 => MouseA, 1 => KeysA, 2 => MouseB, 3 => KeysB,
            >= 4 => index % 2 == 0 ? Extra[index / 2].Mouse : Extra[index / 2].Keys,
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
        set
        {
            switch (index)
            {
                case 0: MouseA = value; break;
                case 1: KeysA = value; break;
                case 2: MouseB = value; break;
                case 3: KeysB = value; break;
                case >= 4:
                    if (index % 2 == 0) Extra[index / 2].Mouse = value;
                    else Extra[index / 2].Keys = value;
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(index));
            }
        }
    }
    internal static DeviceKind Kind(int index) => index % 2 == 0 ? DeviceKind.Mouse : DeviceKind.Keyboard;
    internal bool Assign(int index, PhysicalDevice device)
    {
        if (index < 0 || device.Kind != Kind(index) || (index >= 4 && !Extra.ContainsKey(index / 2))) return false;
        if (Seats.Any(s => s != index / 2 && this[s * 2 + index % 2] == device.Id)) return false;
        this[index] = device.Id;
        return true;
    }
    internal PhysicalDevice? Lookup(int index, List<PhysicalDevice> devices)
        => devices.FirstOrDefault(d => d.Id == this[index] && d.Kind == Kind(index));
    internal bool Resolve(List<PhysicalDevice> devices, out Dictionary<nint, int> routes, out string error)
    {
        routes = [];
        foreach (int seat in Seats)
        for (int i = seat * 2; i < seat * 2 + 2; ++i)
        {
            if (KeyPointerB && i == 2) continue;
            if (this[i] == null && i % 2 != 0 && !(KeyPointerB && i == 3)) continue;
            var device = Lookup(i, devices);
            if (device == null || !routes.TryAdd(device.Handle, i))
            {
                string input = i % 2 == 0 ? T("Mouse") : T("Keyboard");
                error = T("CheckPairing", Seat.Name(seat), input);
                return false;
            }
        }
        error = "";
        return true;
    }

    static string PathName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SickPointer", "devices.json");
    internal static Bindings Load(string? path = null)
    {
        try
        {
            var b = JsonSerializer.Deserialize<Bindings>(File.ReadAllText(path ?? PathName)) ?? new();
            b.Extra ??= [];
            foreach (var id in b.Extra.Keys.Where(k => k < 2 || k >= int.MaxValue / 2 || b.Extra[k] == null).ToArray())
                b.Extra.Remove(id);
            b.Speed = Math.Clamp(b.Speed, 0.25, 3);
            return b;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }
    internal bool Save(string? path = null)
    {
        try
        {
            path ??= PathName;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".new", JsonSerializer.Serialize(this));
            File.Move(path + ".new", path, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
