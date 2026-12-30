using System.IO.Compression;

namespace SickPointer;

// A folder is a set. Files selected together form one set even across a mix
// of CUR and ANI. A ZIP can contain several folders. Never extract ZIP paths.
internal sealed class CursorImport
{
    internal List<SavedTheme> Packs { get; } = [];
    internal Dictionary<SavedAsset, byte[]> Data { get; } = [];
    internal int Skipped { get; private set; }
    readonly HashSet<string> taken = new(StringComparer.CurrentCultureIgnoreCase);
    long total;
    int count;
    internal static string Title(string value)
    {
        var text = new string(value.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(text) ? "我的指针" : text[..Math.Min(48, text.Length)];
    }

    internal static CursorImport Read(IEnumerable<string> selection, IEnumerable<string> existing, CancellationToken cancel = default)
    {
        var result = new CursorImport();
        result.taken.UnionWith(existing);
        List<string> loose = [];
        foreach (string path in selection)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                if (Directory.Exists(path))
                {
                    var groups = Directory.EnumerateFiles(path, "*", CursorDiscovery.Options(12))
                        .Where(CursorFile.Supported).Take(1025).ToArray();
                    if (groups.Length > 1024) throw new InvalidOperationException("一次最多添加 1024 个指针。");
                    foreach (var group in groups.GroupBy(f => Path.GetDirectoryName(f)!, StringComparer.OrdinalIgnoreCase))
                        result.Folder(new DirectoryInfo(group.Key).Name, group.ToArray(), cancel);
                }
                else if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    result.Zip(path, cancel);
                else if (CursorFile.Supported(path)) loose.Add(path);
            }
            catch (Exception ex) when (CursorStore.Expected(ex)) { result.Skipped++; }
        }
        if (loose.Count > 0)
        {
            string name = loose.Count == 1 ? Path.GetFileNameWithoutExtension(loose[0]) :
                Path.GetFileName(Path.GetDirectoryName(loose[0])) ?? "我的指针";
            result.Folder(name, loose.ToArray(), cancel);
        }
        cancel.ThrowIfCancellationRequested();
        if (result.Packs.Count == 0) throw new InvalidDataException("没有可导入的指针。请检查 .cur、.ani 文件或压缩包。");
        return result;
    }

    SavedAsset Validate(string name, Stream stream, long length)
    {
        if (++count > 1024 || length < 0 || length > 128 * 1024 * 1024 - total)
            throw new InvalidOperationException("一次最多添加 1024 个指针，合计不超过 128 MB。");
        total += length;
        var bytes = CursorFile.Read(stream, length);
        CursorFile.Decode(bytes);
        var file = new SavedAsset(name, CursorAsset.Hash(bytes), Path.GetExtension(name).ToLowerInvariant());
        Data.TryAdd(file, bytes);
        return file;
    }
    void Finish(string title, List<SavedAsset> assets, string[] order)
    {
        if (assets.Count == 0) return;
        if (Packs.Count == 64) throw new InvalidOperationException("一次最多添加 64 套指针。");
        string name = Title(title);
        string stem = name[..Math.Min(40, name.Length)];
        for (int i = 2; !taken.Add(name); ++i) name = $"{stem} ({i})";
        Packs.Add(new("mine-" + Guid.NewGuid().ToString("N"), name, assets, order, []));
    }

    void Folder(string name, string[] files, CancellationToken cancel)
    {
        List<SavedAsset> assets = [];
        foreach (string file in files.Order(StringComparer.CurrentCultureIgnoreCase))
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                using var stream = File.OpenRead(file);
                assets.Add(Validate(Path.GetFileName(file), stream, stream.Length));
            }
            catch (Exception ex) when (CursorStore.Expected(ex)) { Skipped++; }
        }
        Finish(name, assets, CursorDiscovery.FolderOrder(Path.GetDirectoryName(Path.GetFullPath(files[0]))!, assets.Select(f => f.Name)));
    }
    void Zip(string file, CancellationToken cancel)
    {
        using var zip = ZipFile.OpenRead(file);
        if (zip.Entries.Count > 8192) throw new InvalidDataException("压缩包内的文件过多。");
        var entries = zip.Entries.Select(e => (Zip: e, Key: e.FullName.Replace('\\', '/'))).Where(e =>
            !e.Key.StartsWith('/') && !e.Key.Contains(':') && !e.Key.Split('/').Contains("..") &&
            !e.Key.StartsWith("__MACOSX/") && !e.Zip.Name.StartsWith("._") &&
            (CursorFile.Supported(e.Key) || e.Key.EndsWith(".inf", StringComparison.OrdinalIgnoreCase)));
        foreach (var group in entries.GroupBy(e => Path.GetDirectoryName(e.Key) ?? "", StringComparer.OrdinalIgnoreCase))
        {
            List<SavedAsset> assets = [];
            foreach (var (entry, key) in group.Where(e => CursorFile.Supported(e.Key)).OrderBy(e => e.Key))
            {
                cancel.ThrowIfCancellationRequested();
                try
                {
                    using var stream = entry.Open();
                    assets.Add(Validate(Path.GetFileName(key), stream, entry.Length));
                }
                catch (Exception ex) when (CursorStore.Expected(ex)) { Skipped++; }
            }
            if (assets.Count == 0) continue;
            string[] order = [];
            foreach (var (entry, _) in group.Where(e => e.Key.EndsWith(".inf", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(e => e.Key).Take(16))
            {
                if (entry.Length is <= 0 or > 262144) continue;
                try
                {
                    using var stream = entry.Open();
                    var buffer = new byte[entry.Length];
                    stream.ReadExactly(buffer);
                    order = CursorRoles.ReadOrder(buffer, assets.Select(f => f.Name));
                    if (order.Length > 0) break;
                }
                catch (Exception ex) when (CursorStore.Expected(ex)) { }
            }
            Finish(group.Key.Length == 0 ? Path.GetFileNameWithoutExtension(file) : Path.GetFileName(group.Key), assets, order);
        }
    }
}
