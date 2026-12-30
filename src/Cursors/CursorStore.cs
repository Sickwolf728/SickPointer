using System.Text.Json;
using System.Text.Json.Serialization;

namespace SickPointer;

internal sealed record SavedAsset(string Name, string Hash, string Extension);
internal sealed record SavedTheme(string Id, string Name, List<SavedAsset> Files, string[] Order,
    Dictionary<CursorRole, string> Overrides);
internal sealed record PointerSettings
{
    public CursorChoice[] Seats { get; set; } = [CursorChoice.Default(0), CursorChoice.Default(1)];
    public Dictionary<int, CursorChoice> Additional { get; set; } = [];
    public List<SavedTheme> Themes { get; set; } = [];

    internal IEnumerable<int> Ids => Additional.Keys.Prepend(1).Prepend(0);
    internal CursorChoice this[int seat]
    {
        get => seat is 0 or 1 ? Seats[seat] : Additional.TryGetValue(seat, out var value) ? value : CursorChoice.Default(seat);
        set
        {
            if (seat is 0 or 1) Seats[seat] = value;
            else Additional[seat] = value;
        }
    }
    internal PointerSettings Copy() => this with { Seats = Seats.ToArray(), Additional = new(Additional) };
}

internal sealed class CursorStore
{
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
    internal static string UserDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SickPointer");
    readonly string? directory;
    internal CursorStore(string? directory) => this.directory = directory;
    internal bool Persistent => directory != null;
    internal bool SettingsError { get; private set; }
    internal const string SettingsFile = "pointers.json";
    internal const string IndexFile = "cursor-index.json";
    internal string FileFor(SavedAsset file)
    {
        if (file.Hash is not { Length: 64 } || !file.Hash.All(char.IsAsciiHexDigit) || file.Extension is not (".cur" or ".ani"))
            throw new InvalidDataException(T("InvalidCatalogName"));
        return Path.Combine(directory ?? "", "PointerFiles", file.Hash + file.Extension);
    }

    internal static bool Expected(Exception ex) => ex is IOException or UnauthorizedAccessException or
        InvalidDataException or ArgumentException or NotSupportedException or JsonException or
        System.Security.SecurityException or ExternalException or OutOfMemoryException or FormatException or System.Xml.XmlException;

    TValue? Read<TValue>(string name)
    {
        if (directory == null) return default;
        string path = Path.Combine(directory, name);
        if (!File.Exists(path)) return default;
        if (new FileInfo(path).Length > 8 * 1024 * 1024) throw new InvalidDataException(T("CatalogLarge"));
        return JsonSerializer.Deserialize<TValue>(File.ReadAllBytes(path), Json);
    }
    internal PointerSettings Settings()
    {
        try
        {
            var data = Read<PointerSettings>(SettingsFile);
            if (data == null) return new();
            if (data.Seats is not { Length: 2 } || data.Additional == null || data.Additional.Keys.Any(k => k is 0 or 1) ||
                data.Seats.Concat(data.Additional.Values).Any(s => s?.Theme == null || !CursorChoice.Sizes.Contains(s.Percent))
                || data.Themes == null || data.Themes.Any(p => p?.Id == null || !p.Id.StartsWith("mine-") ||
                    string.IsNullOrWhiteSpace(p.Name) || p.Order == null || p.Overrides == null || p.Files == null ||
                    p.Files.Any(f => f?.Hash == null || f.Name == null || f.Extension == null))) throw new InvalidDataException();
            // Existing users keep B’s style for their first independent pointer.
            data.Additional.TryAdd(Seat.FirstLocal, data.Seats[1]);
            return data;
        }
        catch (Exception e) when (Expected(e)) { SettingsError = true; return new(); }
    }
    internal string[] Index()
    {
        try { return Read<string[]>(IndexFile)?.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray() ?? []; }
        catch (Exception e) when (Expected(e)) { return []; }
    }
    static void AtomicWrite(string path, byte[] data)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(data);
                output.Flush(true);
            }
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    internal void Save(PointerSettings data)
    {
        if (directory == null) return;
        string path = Path.Combine(directory, SettingsFile);
        if (SettingsError && File.Exists(path))
        {
            File.Copy(path, path + "." + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff") + ".backup");
            SettingsError = false;
        }
        var serialized = JsonSerializer.SerializeToUtf8Bytes(data, Json);
        if (serialized.Length > 8 * 1024 * 1024) throw new InvalidDataException(T("CatalogLarge"));
        AtomicWrite(path, serialized);
    }
    internal void SaveIndex(IEnumerable<string> files)
    {
        if (directory == null) return;
        var data = JsonSerializer.SerializeToUtf8Bytes(files.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), Json);
        if (data.Length > 8 * 1024 * 1024) throw new InvalidDataException(T("ScanLarge"));
        AtomicWrite(Path.Combine(directory, IndexFile), data);
    }
    internal void Copy(SavedAsset file, byte[] data)
    {
        if (directory == null) throw new InvalidOperationException(T("CatalogMissing"));
        string path = FileFor(file);
        if (File.Exists(path) && new FileInfo(path).Length == data.Length && CursorAsset.Hash(CursorFile.Read(path)) == file.Hash) return;
        AtomicWrite(path, data);
    }

    // Only delete explicitly imported, unreferenced content in our own store.
    internal void Forget(IEnumerable<SavedAsset> removed, PointerSettings keep)
    {
        if (directory == null) return;
        var used = keep.Themes.SelectMany(p => p.Files).Select(p => p.Hash + p.Extension).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in removed)
        {
            if (item.Extension is ".builtin" or ".svg") continue;
            if (used.Contains(item.Hash + item.Extension)) continue;
            try
            {
                string path = FileFor(item);
                if (File.Exists(path) && (File.GetAttributes(Path.GetDirectoryName(path)!) & FileAttributes.ReparsePoint) == 0 &&
                    (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0 &&
                    CursorAsset.Hash(CursorFile.Read(path)) == item.Hash) File.Delete(path);
            }
            catch (Exception e) when (Expected(e)) { }
        }
    }
}
