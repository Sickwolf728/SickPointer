using System.IO.Enumeration;

namespace SickPointer;

internal static class CursorDiscovery
{
    internal static EnumerationOptions Options(int depth) => new()
    {
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline,
        IgnoreInaccessible = true,
        RecurseSubdirectories = depth > 0,
        MaxRecursionDepth = depth,
        MatchCasing = MatchCasing.CaseInsensitive,
        BufferSize = 65536
    };
    static bool Below(string path, string root) => path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    internal static string[] External(IEnumerable<string> files)
    {
        return files.Where(f => CursorFile.Supported(f) && !Below(f, CursorCatalog.WindowsFolder) &&
            !Below(f, CursorCatalog.LocalFolder) && !Below(f, CursorStore.UserDirectory) &&
            !Below(f, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "WinSxS")))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static string[] FolderOrder(string path, IEnumerable<string> filenames)
    {
        try
        {
            var files = Directory.EnumerateFiles(path, "*.inf", Options(0)).Take(32)
                .OrderByDescending(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                using var input = File.OpenRead(file);
                if (input.Length is <= 0 or > 262144) continue;
                var bytes = new byte[input.Length];
                input.ReadExactly(bytes);
                var order = CursorRoles.ReadOrder(bytes, filenames);
                if (order.Length != 0) return order;
            }
        }
        catch (Exception ex) when (CursorStore.Expected(ex)) { }
        return [];
    }

    // Explicit scan only. OS schemes and the previous index are sufficient for normal startup.
    internal static string[] Scan(CancellationToken cancellation, IProgress<int>? progress = null, string[]? roots = null)
    {
        var files = new List<string>();
        roots ??= DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d => d.RootDirectory.FullName).ToArray();
        int folders = 0;
        foreach (var root in roots)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                var walk = new FileSystemEnumerable<string>(root, (ref FileSystemEntry e) => e.ToFullPath(), Options(80))
                {
                    ShouldRecursePredicate = (ref FileSystemEntry e) =>
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (++folders % 8000 == 0) progress?.Report(files.Count);
                        if (e.FileName.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) ||
                            e.FileName.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase) ||
                            e.FileName.Equals("WinSxS", StringComparison.OrdinalIgnoreCase)) return false;
                        return !e.FileName.Equals("SickPointer", StringComparison.OrdinalIgnoreCase) ||
                            !e.ToFullPath().Equals(CursorStore.UserDirectory, StringComparison.OrdinalIgnoreCase);
                    },
                    ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory &&
                        (e.FileName.EndsWith(".cur", StringComparison.OrdinalIgnoreCase) ||
                         e.FileName.EndsWith(".ani", StringComparison.OrdinalIgnoreCase))
                };
                foreach (var path in walk)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (files.Count >= 12000) throw new InvalidOperationException("扫描超过 12000 个文件，请按文件夹导入。");
                    files.Add(path);
                }
            }
            catch (Exception ex) when (CursorStore.Expected(ex)) { }
        }
        cancellation.ThrowIfCancellationRequested();
        return External(files);
    }
}
