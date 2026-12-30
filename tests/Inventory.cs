using System.IO;
using System.Security.Cryptography;
using SickPointer;
internal static partial class Checks
{
    static void ScanInventory()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        string[] extra = CursorDiscovery.Scan(CancellationToken.None);
        Console.WriteLine($"Scanned local fixed disks in {sw.Elapsed.TotalSeconds:F2}s. External paths {extra.Length}");
        var store = new CursorStore(Path.GetFullPath("artifacts/scanned"));
        store.SaveIndex(extra);
        var scanned = new CursorCatalog(store, store.Settings());
        var userIndex = new CursorStore(CursorStore.UserDirectory).Index();
        var cached = new CursorCatalog(store, store.Settings(), userIndex);
        Console.WriteLine($"Scanned library {scanned.Unique.Count}, cached library {cached.Unique.Count}, skipped {scanned.Skipped}");
        Check(scanned.Unique.Select(a => a.Id).ToHashSet().SetEquals(cached.Unique.Select(a => a.Id)),
            "app's fixed-disk scan agrees with the provisioned user library");
        Check(scanned.Skipped == 0, "no inaccessible cursor references");
    }
    static void Inventory(string manifest)
    {
        var files = File.ReadAllLines(manifest).Where(CursorFile.Supported).ToArray();
        var groups = files.GroupBy(f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))).ToArray();
        int failed = 0, animated = 0, transparent = 0, frames = 0;
        foreach (var group in groups)
        {
            var file = group.First();
            try
            {
                var bytes = CursorFile.Read(file);
                foreach (double scale in new[] { 1.0, 1.5, 2.0 })
                {
                    var clip = CursorFile.Decode(bytes, scale);
                    if (clip.Frames.Any(f => f.Tip.X >= f.Width || f.Tip.Y >= f.Height || f.Tip.X < 0 || f.Tip.Y < 0))
                        throw new Exception("hotspot out of bounds");
                    if (scale != 1) continue;
                    frames += clip.Frames.Length;
                    if (clip.Steps > 1) animated++;
                    if (clip.Frames.All(f => f.Pixels.All(v => v == 0)))
                    {
                        transparent++;
                        Console.WriteLine($"Fully transparent: {Path.GetFileName(file)}");
                    }
                }
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine($"Rejected {Path.GetFileName(file)}: {ex.Message} {ex.StackTrace?.Split('\n').Take(2).Last().Trim()}");
            }
        }
        Console.WriteLine($"INVENTORY {files.Length} paths, {groups.Length} unique, {groups.Length - failed} decoded, {animated} animated, {frames} frames, {transparent} invisible");
        Check(failed == 0, "all inventory files decode at 100/150/200 percent");
        var store = new CursorStore(Path.GetFullPath("artifacts/inventory"));
        var index = CursorDiscovery.External(files);
        store.SaveIndex(index);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var library = new CursorCatalog(store, store.Settings());
        Console.WriteLine($"Library {library.Unique.Count} files, {library.Animated} animated, {library.Skipped} skipped, in {sw.ElapsedMilliseconds}ms");
        foreach (var theme in library.Themes)
            Console.WriteLine($"    {theme.Source} {theme}  (text: {theme.Resolve(null, CursorRole.IBeam).Asset.Name})");
        Check(groups.Select(g => g.Key).ToHashSet().SetEquals(library.Unique.Where(a => CursorFile.Supported(a.File)).Select(a => a.Id)),
            "all unique source images accessible from a reloaded library");
        Check(library.Themes.SelectMany(p => p.Entries).Where(i => !i.Asset.Builtin).All(i => File.Exists(i.Asset.File)),
            "all catalog references point at available files");
    }
}
