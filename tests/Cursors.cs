using System.IO;
using System.IO.Compression;
using System.Text;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using SickPointer;

internal static partial class Checks
{
    sealed class Fixture : IDisposable
    {
        readonly string parent = Path.GetFullPath("artifacts");
        internal string Root { get; }
        internal CursorStore Store { get; }
        internal string Sets => Path.Combine(Root, "样式包");
        internal string First => Path.Combine(Sets, "清风");
        internal string Second => Path.Combine(Sets, "暮色");
        internal Fixture(bool withIndex = false)
        {
            Root = Path.Combine(parent, "cursor-test-" + Guid.NewGuid().ToString("N"));
            Store = new(Path.Combine(Root, "Settings"));
            Directory.CreateDirectory(First);
            Directory.CreateDirectory(Second);
            File.WriteAllBytes(Path.Combine(First, "Arrow.cur"), SampleCursor(235, 3, 4));
            File.WriteAllBytes(Path.Combine(First, "Hand.cur"), SampleCursor(85, 12, 6));
            File.WriteAllBytes(Path.Combine(First, "IBeam.ani"), SampleAni());
            File.WriteAllText(Path.Combine(First, "bad.cur"), "broken");
            File.WriteAllText(Path.Combine(First, "do-not-run.inf"), "[DefaultInstall]\nNothing");
            File.WriteAllBytes(Path.Combine(Second, "正常选择.cur"), SampleCursor(235, 3, 4));
            File.WriteAllBytes(Path.Combine(Second, "Link.cur"), SampleCursor(45, 6, 10));
            if (withIndex)
            {
                // Copy only the local cursor index, never a user's saved customization.
                var index = new CursorStore(CursorStore.UserDirectory).Index();
                Store.SaveIndex(index);
            }
        }
        public void Dispose()
        {
            string path = Path.GetFullPath(Root);
            if (Path.GetDirectoryName(path) == parent && Path.GetFileName(path).StartsWith("cursor-test-") && Directory.Exists(path))
                Directory.Delete(path, true);
        }
    }

    static byte[] SampleCursor(byte red, int x, int y, bool empty = false)
    {
        using var buf = new MemoryStream();
        using var w = new BinaryWriter(buf);
        w.Write((ushort)0); w.Write((ushort)2); w.Write((ushort)1);
        w.Write((byte)32); w.Write((byte)32); w.Write((ushort)0); w.Write((ushort)x); w.Write((ushort)y);
        w.Write(40 + 32 * 32 * 4 + 128); w.Write(22);
        w.Write(40); w.Write(32); w.Write(64); w.Write((ushort)1); w.Write((ushort)32);
        w.Write(new byte[24]);
        for (int j = 31; j >= 0; j--)
            for (int i = 0; i < 32; i++)
            {
                bool visible = !empty && (Math.Abs(i - j) <= 2 || Math.Abs(i + j - 31) <= 2);
                w.Write((byte)90); w.Write((byte)140); w.Write(red); w.Write((byte)(visible ? 160 : 0));
            }
        w.Write(Enumerable.Repeat((byte)255, 128).ToArray());
        return buf.ToArray();
    }
    static byte[] SampleAni()
    {
        using var buf = new MemoryStream();
        using var w = new BinaryWriter(buf);
        void Chunk(string id, byte[] bytes)
        {
            w.Write(Encoding.ASCII.GetBytes(id)); w.Write(bytes.Length); w.Write(bytes);
            if ((bytes.Length & 1) != 0) w.Write((byte)0);
        }
        byte[] Numbers(params int[] data) => data.SelectMany(BitConverter.GetBytes).ToArray();
        w.Write("RIFF"u8); w.Write(0); w.Write("ACON"u8);
        Chunk("anih", Numbers(36, 2, 3, 0, 0, 0, 0, 6, 3));
        Chunk("JUNK", [1, 2, 3]);
        Chunk("rate", Numbers(3, 6, 9));
        Chunk("seq ", Numbers(1, 0, 1));
        byte[] a = SampleCursor(230, 3, 4), b = SampleCursor(15, 11, 16);
        w.Write("LIST"u8); w.Write(a.Length + b.Length + 20); w.Write("fram"u8);
        Chunk("icon", a); Chunk("icon", b);
        buf.Position = 4; w.Write((int)buf.Length - 8);
        return buf.ToArray();
    }
    static bool Rejects(Action action)
    {
        try { action(); return false; }
        catch (Exception e) when (CursorStore.Expected(e) || e is InvalidOperationException or OperationCanceledException) { return true; }
    }
    static void Cursors()
    {
        var raw = SampleCursor(255, 3, 4);
        var frame = CursorFile.Decode(raw).At(0);
        Check(frame.Tip == new System.Drawing.Point(3, 4) && frame.Width == 32 && frame.Height == 32 &&
            frame.Pixels[2] == 160 && frame.Pixels[3] == 160 && frame.Pixels[4 * 13 + 3] == 0,
            "CUR decodes bottom-up with alpha premultiplication and explicit hotspot");
        var large = CursorFile.Decode(raw, 2).At(0);
        Check(large.Width == 64 && large.Tip == new System.Drawing.Point(6, 8), "DPI scales the cursor and anchor together");
        var sequence = CursorFile.Decode(SampleAni());
        Check(sequence.Frames.Length == 2 && sequence.Steps == 3 && sequence.Jiffies == 18 &&
            sequence.Index(0) == 1 && sequence.Index(49) == 1 && sequence.Index(50) == 0 &&
            sequence.Index(149) == 0 && sequence.Index(150) == 1 && sequence.Index(300) == 1 &&
            sequence.At(0).Tip.X == 11 && sequence.At(50).Tip.X == 3, "ANI order, variable dwell, wrap, padding and per-frame hotspots");
        Check(CursorFile.Decode(SampleAni(), 1, true).At(0).Pixels.SequenceEqual(sequence.At(0).Pixels),
            "thumbnail follows the first playback step");
        byte[] broken = SampleAni();
        BitConverter.GetBytes(int.MaxValue).CopyTo(broken, 16);
        Check(Rejects(() => CursorFile.Decode(broken)) && Rejects(() => CursorFile.Decode(raw[..20])) &&
            Rejects(() => CursorFile.Decode(SampleCursor(0, 32, 0))) && Rejects(() => CursorFile.Decode(raw[..60])),
            "reject invalid ANI length, CUR directory, hotspot and payload");
        var order = CursorRoles.All.Take(15).Select(r => r.ToString() + ".cur").ToArray();
        var info = Encoding.UTF8.GetBytes("[Unrelated]\nrun=test\n[Scheme.Cur]\n" +
            string.Join('\n', order.Select(f => "\"" + f + "\"")) + "\n[Strings]\nother=0");
        Check(CursorRoles.ReadOrder(info, order).SequenceEqual(order) && CursorRoles.ReadOrder(info, order.Skip(1)).Length == 0,
            "scheme lookup only accepts matching local file names");
        using var fx = new Fixture();
        var index = CursorDiscovery.Scan(default, null, [fx.Sets]);
        Check(index.Length == 6 && index.All(CursorFile.Supported), "local scan finds cursor extensions only");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Check(Rejects(() => CursorDiscovery.Scan(cancel.Token, null, [fx.Sets])), "cancelled scans do not create an index");
        var library = new CursorLibrary(fx.Store);
        Check(library[0] == CursorChoice.Default(0) && library[1] == CursorChoice.Default(1), "distinct default appearances");
        Check(library.Catalog.Themes.Any(t => t.Source == PackSource.Registered) &&
            library.Catalog.Unique.Select(a => a.Id).Distinct().Count() == library.Catalog.Unique.Count,
            "Windows registry schemes and deduplicated cursor file inventory");
        var templates = WindowsTemplates.Available().ToArray();
        Check(templates.All(t => library.Catalog.Find(WindowsTemplates.Id).Entries.Any(e => e.Role == t.Role) &&
            CursorFile.Open(t.Path, 1.5).At(0) is { Width: 48, Height: 48 }),
            $"all {templates.Length} Windows SVG templates rasterize with companion CUR hotspots");
        double weakest = 1;
        foreach (var template in templates)
        {
            var source = CursorFile.Open(Path.Combine(CursorCatalog.LocalFolder, Path.GetFileNameWithoutExtension(template.Path) + "_eoa.cur"), 1).At(0);
            var outline = CursorFile.Open(template.Path, source.Width / 32d).At(0);
            int common = 0, total = 0;
            for (int i = 3; i < source.Pixels.Length; i += 4)
            {
                if (source.Pixels[i] > 110 || outline.Pixels[i] > 110) total++;
                if (source.Pixels[i] > 110 && outline.Pixels[i] > 110) common++;
            }
            double overlap = total == 0 || source.Tip != outline.Tip ? 0 : common / (double)total;
            Console.WriteLine($"   template {template.Role}: {overlap:P1} silhouette match");
            weakest = Math.Min(weakest, overlap);
        }
        Check(weakest > 0.90, "each vector silhouette and hotspot aligns with its Windows companion");
        var batch = library.Prepare([fx.Sets]);
        Check(batch.Packs.Count == 2 && batch.Data.Count == 5 && batch.Skipped == 1,
            "two folder imports, skip a malformed cursor, ignore installer text");
        library.Import(batch);
        var one = batch.Packs.First(p => p.Name == "清风");
        var two = batch.Packs.First(p => p.Name == "暮色");
        var normal = library.Catalog.Find(one.Id).Primary.Asset;
        var hand = library.Catalog.Find(one.Id).Resolve(null, CursorRole.Hand).Asset;
        var link = library.Catalog.Find(two.Id).Resolve(null, CursorRole.Hand).Asset;
        Check(normal.File == library.Catalog.Find(two.Id).Primary.Asset.File && normal.File.StartsWith(fx.Root) &&
            !normal.File.StartsWith(fx.Sets) && File.Exists(normal.File),
            "imported packs share a content-addressed copy inside private storage");
        library.Select(0, new(one.Id, null, 150, false));
        library.Select(1, new(two.Id, link.Id, 75, true));
        File.Move(Path.Combine(fx.First, "Arrow.cur"), Path.Combine(fx.First, "moved.cur"));
        var after = new CursorLibrary(fx.Store);
        Check(after[0] == library[0] && after[1] == library[1] && after.Selected(0).Asset.File == normal.File,
            "both seat selections survive restart and moving the original file");
        var style = after.Styles();
        var a = new CursorPainter(0, style[0]);
        var b = new CursorPainter(1, style[1]);
        Check(style[0].PathFor(CursorRole.Hand) == hand.File && style[1].PathFor(CursorRole.IBeam) == link.File &&
            style[0].PathFor(CursorRole.SizeWE) == normal.File, "scheme follows roles and fixed pointer ignores roles");
        var fa = a.Frame(CursorRole.Arrow, false, 96, 0);
        var fb = b.Frame(CursorRole.Arrow, false, 96, 0);
        Check(fa.Width == 48 && fb.Width != fa.Width && fa.Tip == new System.Drawing.Point(4, 6) &&
            b.Frame(CursorRole.IBeam, false, 96, 400) == fb, "seat sizes, badge and scales independent");
        Check(a.Frame(CursorRole.IBeam, false, 96, 0).Tip != a.Frame(CursorRole.IBeam, false, 96, 55).Tip &&
            a.Frame(CursorRole.Hand, false, 96, 5).Tip == new System.Drawing.Point(18, 9),
            "lane switches between animated text, hand, and normal imagery");
        var pressed = a.Frame(CursorRole.Arrow, true, 96, 0);
        Check(pressed.Width > fa.Width && pressed.Tip.X - fa.Tip.X == 8 && pressed.Tip.Y - fa.Tip.Y == 8,
            "mouse press feedback pads around the same physical tip");
        after.Edit(one.Id, "新名字", new() { [CursorRole.Arrow] = hand.Id, [CursorRole.Hand] = normal.Id });
        after = new CursorLibrary(fx.Store);
        Check(after.Theme(0).Name == "新名字" && after.Selected(0).Asset.Id == hand.Id && after.Selected(1).Asset.Id == link.Id,
            "renaming and remapping an imported set updates automatic seats only");
        Check(Rejects(() => after.Edit(one.Id, "另一个", new() { [CursorRole.No] = "missing" })) &&
            Rejects(() => after.Remove("sick")) && Rejects(() => after.Remove("current")),
            "invalid role references and attempts to remove system sets are rejected");
        var blend = new Dictionary<CursorRole, string>
        {
            [CursorRole.Arrow] = handheld(after, two.Id, CursorRole.Hand),
            [CursorRole.IBeam] = handheld(after, one.Id, CursorRole.IBeam),
            [CursorRole.Hand] = CursorAsset.Mint
        };
        static string handheld(CursorLibrary lib, string pack, CursorRole role) => lib.Catalog.Find(pack).Resolve(null, role).Asset.Id;
        if (templates.Length > 0) blend[CursorRole.Crosshair] = handheld(after, WindowsTemplates.Id, CursorRole.Crosshair);
        string mixed = after.Edit(null, "混搭", blend);
        Check(after[0].Theme == one.Id && after[1].Theme == two.Id &&
            blend.All(entry => handheld(after, mixed, entry.Key) == entry.Value), "compose cross-pack CUR, ANI, native and template assets without changing either seat");
        Check(Rejects(() => after.Edit(null, "混搭", blend)) && Rejects(() => after.Edit(null, "未完成", [])),
            "new theme requires a different name and a primary pointer");
        after.Remove(one.Id);
        Check(after[0] == CursorChoice.Default(0) && after[1] == library[1] &&
            File.Exists(normal.File) && !File.Exists(hand.File) && File.Exists(Path.Combine(fx.First, "Hand.cur")),
            "remove affects its own references only, keeps shared files and originals");
        var composed = new CursorLibrary(fx.Store);
        Check(blend.All(entry => handheld(composed, mixed, entry.Key) == entry.Value) &&
            composed.Catalog.Find(mixed).Resolve(null, CursorRole.IBeam).Asset.Animated,
            "composed pack survives removal of its original import and a fresh restart");
        composed.Remove(mixed);
        File.Delete(link.File);
        var missing = new CursorLibrary(fx.Store);
        Check(missing.Fallback && missing[1] == CursorChoice.Default(1) &&
            missing[0] == CursorChoice.Default(0), "missing selected file restores a visible fallback");
        var lost = new CursorPainter(1, style[1]);
        Check(lost.Frame(CursorRole.Hand, true, 96, 0).Pixels.Any(v => v != 0) && lost.Fallback,
            "file disappearing during a session cannot hide its cursor");

        string path = Path.Combine(fx.Root, "组合.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (string name in new[] { "A/Arrow.cur", "A/IBeam.ani", "B/主指针.cur", "../escape.cur", "executable.exe" })
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(name.EndsWith("ani") ? SampleAni() : SampleCursor(99, 17, 13));
            }
        }
        var zipped = missing.Prepare([path]);
        missing.Import(zipped);
        Check(zipped.Packs.Count == 2 && zipped.Packs.Sum(p => p.Files.Count) == 3 &&
            !File.Exists(Path.Combine(fx.Root, "escape.cur")), "ZIP accepts two subpacks without extracting paths or installers");
        var loose = missing.Prepare([Path.Combine(fx.Second, "正常选择.cur"), Path.Combine(fx.Second, "Link.cur")]);
        Check(loose.Packs.Single().Files.Count == 2 && loose.Packs.Single().Name != two.Name, "multi-select creates a new set with a distinct name");
        Check(Rejects(() => missing.Prepare([Path.Combine(fx.First, "bad.cur")])) &&
            Rejects(() => missing.Prepare([path], cancel.Token)), "invalid and cancelled imports leave saved packs alone");

        string invisible = Path.Combine(fx.Root, "empty.cur");
        File.WriteAllBytes(invisible, SampleCursor(15, 1, 1, true));
        var blank = missing.Prepare([invisible]);
        missing.Import(blank);
        missing.Select(1, new(blank.Packs[0].Id, null, 100, false));
        Check(missing[1].Badge && new CursorPainter(1, missing.Styles()[1]).Frame(CursorRole.Arrow, false, 96, 0).Pixels.Any(v => v != 0),
            "always retain a visible seat marker for transparent cursors");
        var settings = Path.Combine(fx.Root, "Settings", CursorStore.SettingsFile);
        File.WriteAllText(settings, "{invalid");
        var recovery = new CursorLibrary(new(Path.GetDirectoryName(settings)));
        Check(recovery.Recovery && recovery[0] == CursorChoice.Default(0), "invalid preference file falls back without crashing");
        recovery.Select(0, CursorChoice.Default(0));
        Check(File.ReadAllText(Directory.EnumerateFiles(Path.GetDirectoryName(settings)!, "*.backup").Single()) == "{invalid",
            "corrupt preference file backed up before replacement");
    }
}
