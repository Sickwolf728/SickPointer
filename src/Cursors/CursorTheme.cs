using System.Security.Cryptography;

namespace SickPointer;

// The order is the same as the comma-separated Windows cursor scheme values.
internal enum CursorRole
{
    Arrow, Help, AppStarting, Wait, Crosshair, IBeam, NWPen, No, SizeNS, SizeWE,
    SizeNWSE, SizeNESW, SizeAll, UpArrow, Hand, Pin, Person
}

internal static class CursorRoles
{
    internal static readonly CursorRole[] All = Enum.GetValues<CursorRole>();
    internal static readonly string[] LabelKeys = ["NormalSelect", "HelpSelect", "Working", "Busy", "Precision",
        "TextSelect", "Handwriting", "Unavailable", "ResizeVertical", "ResizeHorizontal", "ResizeDiagonalDown", "ResizeDiagonalUp", "Move",
        "AlternateSelect", "LinkSelect", "LocationSelect", "PersonSelect"];
    internal static string Label(this CursorRole role) => T(LabelKeys[(int)role]);

    internal static CursorRole? Infer(string file)
    {
        var stem = Path.GetFileNameWithoutExtension(file).ToLowerInvariant()
            .Replace("_eoa", "").Replace("cursor_", "").Replace("aero_", "").Replace(" ", "");
        if (Enum.TryParse<CursorRole>(stem, true, out var role) && Enum.IsDefined(role) && !int.TryParse(stem, out _))
            return role;
        return stem switch
        {
            "default" or "normal" or "pointer" or "select" or "正常选择" or "正常" or "主指针" => CursorRole.Arrow,
            "helpsel" or "帮助选择" => CursorRole.Help,
            "working" or "work" or "后台运行" or "后台工作" => CursorRole.AppStarting,
            "busy" or "忙" or "忙碌" or "等待" => CursorRole.Wait,
            "cross" or "precision" or "精确选择" or "精準選擇" => CursorRole.Crosshair,
            "text" or "beam" or "文本" or "文本选择" => CursorRole.IBeam,
            "handwriting" or "pen" or "手写" => CursorRole.NWPen,
            "nodrop" or "unavail" or "unavailable" or "禁止" or "不可用" => CursorRole.No,
            "ns" or "垂直调整" or "垂直调整大小" => CursorRole.SizeNS,
            "ew" or "水平调整" or "水平调整大小" => CursorRole.SizeWE,
            "nwse" or "沿对角线调整大小1" => CursorRole.SizeNWSE,
            "nesw" or "沿对角线调整大小2" => CursorRole.SizeNESW,
            "move" or "移动" => CursorRole.SizeAll,
            "up" or "alternate" or "候选" or "候选选择" => CursorRole.UpArrow,
            "link" or "链接" or "链接选择" => CursorRole.Hand,
            "位置选择" => CursorRole.Pin,
            "人员选择" => CursorRole.Person,
            _ => null
        };
    }

    // Only read an ordered list of filenames if it agrees with the actual folder.
    // No setup commands, paths, registry text, run-once sections or variable expansion.
    internal static string[] ReadOrder(byte[] info, IEnumerable<string> files)
    {
        if (info.Length is 0 or > 262144) return [];
        string text = info.AsSpan().StartsWith(new byte[] { 255, 254 })
            ? Encoding.Unicode.GetString(info) : Encoding.UTF8.GetString(info);
        var names = files.ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool list = false;
        List<string> order = [];
        foreach (string s in text.Split('\n'))
        {
            string line = s.Split(';')[0].Trim().TrimStart('\uFEFF');
            if (line.Length == 0) continue;
            if (line.StartsWith('['))
            {
                if (list) break;
                list = line.Equals("[Scheme.Cur]", StringComparison.OrdinalIgnoreCase);
            }
            else if (list)
            {
                string name = line.Trim('"');
                if (!names.Contains(name) || !CursorFile.Supported(name)) return [];
                order.Add(name);
            }
        }
        return order.Count is 15 or 17 ? order.ToArray() : [];
    }
}

internal enum PackSource { Builtin, Current, Registered, Local, Imported, All }
internal sealed record CursorAsset(string Id, string Name, string File, bool Animated, bool Invisible)
{
    internal const string Mint = "$mint", Orange = "$orange", Automatic = "$seat";
    internal bool Builtin => File is Mint or Orange or Automatic;
    internal static string Default(int seat) => seat switch { 0 => Mint, 1 => Orange, _ => Automatic };
    internal static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    internal static CursorAsset Inspect(string file, string name, byte[] data, string hash)
    {
        var clip = CursorFile.Decode(data);
        bool blank = clip.Frames.All(frame => frame.Pixels.All(v => v == 0));
        return new(hash, name, file, clip.Steps > 1, blank);
    }
}
internal sealed record CursorItem(CursorAsset Asset, CursorRole? Role = null)
{
    internal string Label => Role?.Label() ?? Path.GetFileNameWithoutExtension(Asset.Name);
}

internal sealed class CursorTheme(string id, string name, PackSource source, List<CursorItem> entries)
{
    internal string Id => id;
    internal string Name => name;
    internal PackSource Source => source;
    internal List<CursorItem> Entries => entries;
    internal CursorItem Primary => entries.Find(e => e.Role == CursorRole.Arrow && !e.Asset.Invisible)
        ?? entries.Find(e => !e.Asset.Invisible) ?? entries[0];
    internal CursorItem Resolve(string? pinned, CursorRole role = CursorRole.Arrow)
        => (pinned == null ? entries.Find(e => e.Role == role) : entries.Find(e => e.Asset.Id == pinned)) ?? Primary;
    public override string ToString() => $"{name}   ·   {entries.Count}";

    internal static CursorTheme Group(string id, string name, PackSource source,
        List<CursorAsset> assets, string[] order, Dictionary<CursorRole, string>? custom = null)
    {
        var entries = new List<CursorItem>();
        foreach (var role in CursorRoles.All)
        {
            CursorAsset? match;
            if (custom != null && custom.TryGetValue(role, out var hash)) match = assets.Find(f => f.Id == hash);
            else if ((int)role < order.Length) match = assets.Find(f => f.Name.Equals(order[(int)role], StringComparison.OrdinalIgnoreCase));
            else match = assets.Find(f => CursorRoles.Infer(f.Name) == role);
            if (match != null) entries.Add(new(match, role));
        }
        var used = entries.Select(a => a.Asset.Id).ToHashSet();
        entries.AddRange(assets.Where(f => !used.Contains(f.Id)).Select(f => new CursorItem(f)));
        return new(id, name, source, entries);
    }
}

internal sealed record CursorChoice(string Theme, string? Fixed = null, int Percent = 100, bool Badge = true)
{
    internal static CursorChoice Default(int seat) => new("sick", CursorAsset.Default(seat));
    internal static readonly int[] Sizes = [75, 100, 125, 150, 175, 200];
}

// A value snapshot belongs to exactly one input lane for the whole session.
internal sealed record PointerStyle(string Main, Dictionary<CursorRole, string> Roles, int Percent, bool Badge)
{
    internal static PointerStyle Default(int seat) => new(CursorAsset.Default(seat), [], 100, true);
    internal string PathFor(CursorRole role) => Roles.GetValueOrDefault(role, Main);
}
