using Microsoft.Win32;

namespace SickPointer;

internal sealed class CursorCatalog
{
    internal const string AllId = "@all";
    internal static readonly string WindowsFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Cursors");
    internal static readonly string LocalFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Cursors");
    internal List<CursorTheme> Themes { get; } = [];
    internal List<CursorAsset> Unique { get; } = [];
    internal int Skipped { get; private set; }
    internal int Offline { get; private set; }
    readonly Dictionary<string, CursorAsset?> byPath = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, CursorAsset> byHash = [];
    internal int Animated => Unique.Count(c => c.Animated);
    internal CursorTheme All => Themes[^1];
    internal CursorTheme Find(string id) => Themes.Find(t => t.Id == id) ?? Themes[0];

    internal CursorCatalog(CursorStore store, PointerSettings settings, IEnumerable<string>? additional = null)
    {
        Themes.Add(new("sick", T("BuiltIn"), PackSource.Builtin,
            [new(new(CursorAsset.Mint, T("Mint"), CursorAsset.Mint, false, false)),
             new(new(CursorAsset.Orange, T("Coral"), CursorAsset.Orange, false, false)),
             new(new(CursorAsset.Automatic, T("SeatColor"), CursorAsset.Automatic, false, false))]));
        Registered();
        AddLocal(WindowsFolder, T("WindowsOther"), false);
        AddLocal(LocalFolder, T("WindowsAccessible"), true);
        AddTemplates();
        var paths = additional ?? store.Index();
        foreach (var group in paths.Where(LocalPath).GroupBy(p => Path.GetDirectoryName(p)!, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Any(f => string.Equals(Path.GetFileName(f), "Arrow.cur", StringComparison.OrdinalIgnoreCase)))
            .ThenByDescending(g => g.Count()))
            AddFolder(group.Key, FriendlyName(group.Key), group, false);
        foreach (var saved in settings.Themes)
        {
            List<CursorAsset> assets = [];
            foreach (var f in saved.Files)
            {
                try
                {
                    if (f.Extension == ".builtin")
                    {
                        var reference = Themes[0].Entries.Find(e => e.Asset.Id == f.Hash)?.Asset;
                        if (reference != null) assets.Add(reference);
                        continue;
                    }
                    if (f.Extension == ".svg")
                    {
                        if (byHash.TryGetValue(f.Hash, out var reference) && reference.File.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                            assets.Add(reference);
                        else Skipped++;
                        continue;
                    }
                    if (Load(store.FileFor(f), f.Name, f.Hash) is { } asset) assets.Add(asset);
                }
                catch (Exception e) when (CursorStore.Expected(e)) { Skipped++; }
            }
            if (assets.Count > 0) Themes.Add(CursorTheme.Group(saved.Id, saved.Name, PackSource.Imported, assets, saved.Order, saved.Overrides));
            else Offline++;
        }
        Unique.AddRange(byHash.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase));
        Themes.Add(new(AllId, T("AllCursors"), PackSource.All, Unique.Select(a => new CursorItem(a)).ToList()));
    }

    void AddTemplates()
    {
        List<CursorItem> entries = [];
        foreach (var (path, role) in WindowsTemplates.Available())
        {
            try
            {
                WindowsTemplates.Decode(path, 1);
                string hash = CursorAsset.Hash(File.ReadAllBytes(path));
                var template = new CursorAsset(hash, Path.GetFileName(path), path, false, false);
                entries.Add(new(template, role));
                byHash.TryAdd(hash, template);
            }
            catch (Exception e) when (CursorStore.Expected(e)) { Skipped++; }
        }
        if (entries.Count != 0) Themes.Add(new(WindowsTemplates.Id, T("WindowsVector"), PackSource.Local, entries));
    }

    internal CursorChoice Normalize(int seat, CursorChoice choice)
    {
        var pack = Themes.Find(t => t.Id == choice.Theme);
        if (pack == null || pack.Entries.Count == 0 || (choice.Fixed != null && !pack.Entries.Any(e => e.Asset.Id == choice.Fixed)))
            return CursorChoice.Default(seat);
        if (choice.Fixed == null && pack.Source is PackSource.All or PackSource.Builtin)
            choice = choice with { Fixed = pack.Primary.Asset.Id };
        if (pack.Resolve(choice.Fixed).Asset.Invisible) choice = choice with { Badge = true };
        return choice;
    }
    internal PointerStyle Style(int seat, CursorChoice choice)
    {
        choice = Normalize(seat, choice);
        var pack = Find(choice.Theme);
        var main = pack.Resolve(choice.Fixed).Asset;
        var paths = new Dictionary<CursorRole, string>();
        if (choice.Fixed == null)
        {
            foreach (var e in pack.Entries)
                if (e.Role is { } r && !e.Asset.Invisible) paths.TryAdd(r, e.Asset.File);
            if (pack.Source == PackSource.Registered && pack.Id.StartsWith("windows-") &&
                Themes.Find(t => t.Id == WindowsTemplates.Id) is { } templates)
                foreach (var e in templates.Entries)
                    if (e.Role is { } r) paths.TryAdd(r, e.Asset.File);
        }
        return new(main.File, paths, choice.Percent, choice.Badge);
    }

    static bool LocalPath(string? path)
        => !string.IsNullOrWhiteSpace(path) && path.Length >= 4 && char.IsAsciiLetter(path[0]) &&
           path[1] == ':' && path[2] == '\\' && !path.AsSpan(2).Contains(':') && CursorFile.Supported(path);

    CursorAsset? Load(string path, string? name = null, string? expected = null)
    {
        if (!LocalPath(path)) return null;
        if (!byPath.TryGetValue(path, out var asset))
        {
            try
            {
                var bytes = CursorFile.Read(path);
                string hash = CursorAsset.Hash(bytes);
                if (expected != null && hash != expected) throw new InvalidDataException();
                if (byHash.TryGetValue(hash, out var existing))
                    asset = existing with { File = path, Name = name ?? Path.GetFileName(path) };
                else
                {
                    asset = CursorAsset.Inspect(path, name ?? Path.GetFileName(path), bytes, hash);
                    byHash.Add(hash, asset);
                }
            }
            catch (Exception ex) when (CursorStore.Expected(ex)) { Skipped++; }
            byPath[path] = asset;
        }
        return asset == null || (expected != null && expected != asset.Id) ? null :
            name == null || name == asset.Name ? asset : asset with { Name = name };
    }

    void Registered()
    {
        void Add(string id, string name, IEnumerable<string?> files, bool current)
        {
            List<CursorItem> entries = [];
            int role = -1;
            foreach (string? token in files.Take(CursorRoles.All.Length))
            {
                role++;
                if (string.IsNullOrWhiteSpace(token)) continue;
                string path = Environment.ExpandEnvironmentVariables(token.Trim().Trim('"'));
                if (Load(path) is { } asset) entries.Add(new(asset, (CursorRole)role));
            }
            if (entries.Count == 0) return;
            if (current)
            {
                if (name.Length == 0 && entries.Find(f => f.Role == CursorRole.Arrow) is { } arrow)
                {
                    string parent = Path.GetDirectoryName(arrow.Asset.File)!;
                    if (!parent.Equals(WindowsFolder, StringComparison.OrdinalIgnoreCase) &&
                        !parent.Equals(LocalFolder, StringComparison.OrdinalIgnoreCase)) name = Path.GetFileName(parent);
                }
                name = name.Length == 0 ? T("CurrentScheme") : T("CurrentPrefix") + name;
            }
            Themes.Add(new(id, name, current ? PackSource.Current : PackSource.Registered, entries));
        }
        try
        {
            using var current = Registry.CurrentUser.OpenSubKey(@"Control Panel\Cursors");
            if (current != null) Add("current", current.GetValue("") as string ?? "",
                CursorRoles.All.Select(r => current.GetValue(r.ToString()) as string), true);
        }
        catch (Exception ex) when (CursorStore.Expected(ex)) { Skipped++; }
        foreach (var (registry, key, prefix) in new[]
        {
            (Registry.CurrentUser, @"Control Panel\Cursors\Schemes", "user-"),
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Control Panel\Cursors\Schemes", "windows-")
        })
        {
            try
            {
                using var schemes = registry.OpenSubKey(key);
                if (schemes == null) continue;
                foreach (string name in schemes.GetValueNames().Order(StringComparer.CurrentCultureIgnoreCase))
                    if (schemes.GetValue(name) is string csv)
                        Add(prefix + name, name.EndsWith(" XL)") ? name.TrimEnd(')') : name, csv.Split(','), false);
            }
            catch (Exception ex) when (CursorStore.Expected(ex)) { Skipped++; }
        }
    }

    void AddLocal(string root, string name, bool keepAll)
    {
        if (!Directory.Exists(root)) return;
        try
        {
            var options = CursorDiscovery.Options(8);
            foreach (var group in Directory.EnumerateFiles(root, "*", options).Where(CursorFile.Supported)
                .GroupBy(p => Path.GetDirectoryName(p)!, StringComparer.OrdinalIgnoreCase))
                AddFolder(group.Key, group.Key == root ? name : Path.GetFileName(group.Key), group, keepAll);
        }
        catch (Exception ex) when (CursorStore.Expected(ex)) { Skipped++; }
    }
    void AddFolder(string dir, string name, IEnumerable<string> files, bool keepAll)
    {
        string id = "local-" + CursorAsset.Hash(Encoding.UTF8.GetBytes(dir.ToUpperInvariant()));
        if (Themes.Any(t => t.Id == id)) return;
        bool anyNew = false;
        List<CursorAsset> assets = [];
        foreach (var file in files.Order(StringComparer.CurrentCultureIgnoreCase))
        {
            int before = byHash.Count;
            if (Load(file) is not { } asset) continue;
            bool added = byHash.Count > before;
            anyNew |= added;
            if (added || keepAll || !dir.Equals(WindowsFolder, StringComparison.OrdinalIgnoreCase)) assets.Add(asset);
        }
        bool hasArrow = assets.Any(a => CursorRoles.Infer(a.Name) == CursorRole.Arrow);
        if (assets.Count == 0 || (!anyNew && !keepAll && (!hasArrow || Themes.Any(t => t.Name == name)))) return;
        string[] order = hasArrow ? CursorDiscovery.FolderOrder(dir, assets.Select(a => a.Name)) : [];
        Themes.Add(CursorTheme.Group(id, name, PackSource.Local, assets, order));
    }
    static string FriendlyName(string dir)
    {
        var parts = dir.Split('\\');
        int i = Array.FindIndex(parts, s => s.Equals("steamapps", StringComparison.OrdinalIgnoreCase));
        if (i >= 0 && i + 2 < parts.Length && parts[i + 1] == "common") return parts[i + 2];
        string leaf = parts[^1];
        if (parts.Length >= 3 && leaf.Equals("raw", StringComparison.OrdinalIgnoreCase) && parts.Length > 4 &&
            Version.TryParse(parts[^3], out _)) return parts[^4] + " · " + leaf;
        if (parts.Length >= 3 && leaf.ToLowerInvariant() is "cursor" or "cursors" or "media" or "icons" or "resource" or "data")
        {
            string label = parts[^2];
            if (label.Equals("Slate", StringComparison.OrdinalIgnoreCase) && parts.Length >= 5)
                label = parts[^3].Equals("Editor", StringComparison.OrdinalIgnoreCase) ? "Slate Editor" : "Slate";
            return label + " · " + leaf;
        }
        return leaf;
    }
}
