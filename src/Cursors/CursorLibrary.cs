namespace SickPointer;

internal sealed class CursorLibrary
{
    readonly CursorStore store;
    PointerSettings settings;
    internal CursorCatalog Catalog { get; private set; }
    internal bool Fallback { get; private set; }
    internal bool Recovery => store.SettingsError;
    internal CursorLibrary(CursorStore storage)
    {
        store = storage;
        settings = store.Settings();
        settings.Additional.TryAdd(Seat.FirstLocal, CursorChoice.Default(Seat.FirstLocal));
        Catalog = new(store, settings);
        Normalize();
    }

    void Normalize()
    {
        Fallback = false;
        foreach (int i in settings.Ids)
        {
            var value = settings[i];
            var adjusted = Catalog.Normalize(i, value);
            Fallback |= adjusted.Theme != value.Theme || adjusted.Fixed != value.Fixed;
            settings[i] = adjusted;
        }
    }
    internal CursorChoice this[int seat] => settings[seat];
    internal CursorTheme Theme(int seat) => Catalog.Find(this[seat].Theme);
    internal CursorItem Selected(int seat) => Theme(seat).Resolve(this[seat].Fixed);
    internal PointerStyle Style(int seat) => Catalog.Style(seat, this[seat]);
    internal PointerStyle[] Styles() => [Style(0), Style(1)];

    internal void Select(int seat, CursorChoice choice)
    {
        var updated = settings.Copy();
        updated[seat] = Catalog.Normalize(seat, choice);
        store.Save(updated);
        settings = updated;
    }

    internal void Refresh(string[]? discovered = null)
    {
        var next = new CursorCatalog(store, settings, discovered);
        if (discovered != null) store.SaveIndex(discovered);
        Catalog = next;
        Normalize();
    }
    internal CursorImport Prepare(string[] selected, CancellationToken cancel = default)
        => CursorImport.Read(selected, Catalog.Themes.Select(t => t.Name), cancel);

    internal void Import(CursorImport import)
    {
        if (settings.Themes.Count + import.Packs.Count > 256) throw new InvalidOperationException(T("CustomLimit"));
        try
        {
            foreach (var (asset, data) in import.Data) store.Copy(asset, data);
            Commit([.. settings.Themes, .. import.Packs]);
        }
        catch
        {
            store.Forget(import.Data.Keys, settings);
            throw;
        }
    }

    internal SavedTheme? Definition(string id) => settings.Themes.Find(t => t.Id == id);
    internal string Edit(string? id, string name, Dictionary<CursorRole, string> overrides)
    {
        if (id == null && settings.Themes.Count >= 256) throw new InvalidOperationException(T("CustomLimit"));
        var original = id == null ? new SavedTheme("mine-" + Guid.NewGuid().ToString("N"), "", [], [], []) :
            Definition(id) ?? throw new InvalidOperationException(T("EditRestricted"));
        name = CursorImport.Title(name);
        if (Catalog.Themes.Any(t => t.Id != id && name.Equals(t.Name, StringComparison.CurrentCultureIgnoreCase)))
            throw new InvalidOperationException(T("NameTaken"));
        if (overrides.Any(p => !Enum.IsDefined(p.Key)) ||
            (id == null && string.IsNullOrEmpty(overrides.GetValueOrDefault(CursorRole.Arrow))))
            throw new InvalidDataException(T("MissingArrow"));
        var files = original.Files.ToList();
        List<SavedAsset> added = [];
        try
        {
            foreach (string hash in overrides.Values.Distinct())
            {
                if (hash.Length == 0 || files.Any(f => f.Hash == hash)) continue;
                var asset = Catalog.Unique.Find(a => a.Id == hash) ?? Catalog.Themes[0].Entries.Find(e => e.Asset.Id == hash)?.Asset
                    ?? throw new InvalidDataException(T("CursorGone"));
                string extension = asset.Builtin ? ".builtin" : Path.GetExtension(asset.File).ToLowerInvariant();
                var saved = new SavedAsset(asset.Name, hash, extension);
                if (extension is ".cur" or ".ani")
                {
                    byte[] data = CursorFile.Read(asset.File);
                    if (CursorAsset.Hash(data) != hash) throw new InvalidDataException(T("SourceChanged"));
                    store.Copy(saved, data);
                    added.Add(saved);
                }
                files.Add(saved);
            }
            var next = original with { Name = name, Files = files, Overrides = new(overrides) };
            Commit(id == null ? [.. settings.Themes, next] : settings.Themes.Select(t => t.Id == id ? next : t).ToList());
            return next.Id;
        }
        catch
        {
            store.Forget(added, settings);
            throw;
        }
    }
    internal void Remove(string id)
    {
        var original = Definition(id) ?? throw new InvalidOperationException(T("RemoveRestricted"));
        Commit(settings.Themes.Where(t => t.Id != id).ToList());
        store.Forget(original.Files, settings);
        Refresh();
    }
    void Commit(List<SavedTheme> themes)
    {
        var updated = settings.Copy() with { Themes = themes };
        var next = new CursorCatalog(store, updated);
        foreach (int i in updated.Ids)
            updated[i] = next.Normalize(i, updated[i]);
        store.Save(updated);
        settings = updated;
        Catalog = next;
    }
}
