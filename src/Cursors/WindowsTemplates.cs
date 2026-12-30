using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace SickPointer;

// Windows ships these named 32x32 vector templates and corresponding accessibility
// CURs. We read only those local shapes. No general SVG viewer, scripts, references,
// web content, arbitrary user SVG or native shell extensions are loaded.
internal static class WindowsTemplates
{
    internal const string Id = "windows-vectors";
    static readonly string[] Files = ["arrow", "helpsel", "busy", "wait", "cross", "ibeam",
        "pen", "unavail", "ns", "ew", "nwse", "nesw", "move", "up", "link", "pin", "person"];
    internal static IEnumerable<(string Path, CursorRole Role)> Available()
    {
        foreach (var role in CursorRoles.All)
        {
            var path = Path.Combine(CursorCatalog.WindowsFolder, Files[(int)role] + ".svg");
            if (File.Exists(path) && File.Exists(Companion(path))) yield return (path, role);
        }
    }
    static string Companion(string path) => Path.Combine(CursorCatalog.LocalFolder, Path.GetFileNameWithoutExtension(path) + "_eoa.cur");

    static double Number(string? text, double fallback = 0) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n) ? n : fallback;
    static double At(XElement node, string name) => Number(node.Attribute(name)?.Value);
    static Brush? BrushFor(string? value) => value switch
    {
        "#FFFFFE" or "#FFFFFF" => Brushes.White,
        "#000001" or "#000000" => Brushes.Black,
        _ => null
    };
    internal static CursorAnimation Decode(string path, double scale)
    {
        if (!Available().Any(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase))
            || new FileInfo(path).Length > 65536) throw new InvalidDataException(T("TemplateMissing"));
        var hotspot = CursorFile.Decode(CursorFile.Read(Companion(path)), 1, true).At(0);
        int width = Math.Clamp((int)Math.Round(32 * scale), 1, 256);
        var tip = new Point((int)Math.Round(hotspot.Tip.X * (double)width / hotspot.Width),
            (int)Math.Round(hotspot.Tip.Y * (double)width / hotspot.Height));
        using var data = File.OpenRead(path);
        using var reader = XmlReader.Create(data, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 65536
        });
        var root = XDocument.Load(reader).Root;
        if (root?.Attribute("viewBox")?.Value != "0 0 32 32") throw new InvalidDataException(T("TemplateSize"));
        DrawingVisual visual = new();
        using (var context = visual.RenderOpen())
        {
            // The system cursor templates store their silhouettes bottom-up,
            // whereas WPF and the decoded companion CUR are top-down.
            context.PushTransform(new MatrixTransform(width / 32d, 0, 0, -width / 32d, 0, width));
            foreach (var element in root.Descendants())
            {
                string tag = element.Name.LocalName;
                if (tag == "g") continue;
                var style = (element.Attribute("style")?.Value ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
                    .Select(pair => pair.Split(':', 2)).Where(pair => pair.Length == 2)
                    .ToDictionary(p => p[0].Trim(), p => p[1].Trim());
                var fill = BrushFor(style.GetValueOrDefault("fill"));
                Pen? outline = null;
                if (BrushFor(style.GetValueOrDefault("stroke")) is { } stroke)
                    outline = new Pen(stroke, Number(style.GetValueOrDefault("stroke-width"), 1))
                    {
                        LineJoin = style.GetValueOrDefault("stroke-linejoin") == "round" ? PenLineJoin.Round : PenLineJoin.Miter
                    };
                switch (tag)
                {
                    case "rect":
                        context.DrawRectangle(fill, outline, new WpfRect(At(element, "x"), At(element, "y"), At(element, "width"), At(element, "height")));
                        break;
                    case "circle":
                        context.DrawEllipse(fill, outline, new WpfPoint(At(element, "cx"), At(element, "cy")), At(element, "r"), At(element, "r"));
                        break;
                    case "line":
                        if (outline != null) context.DrawLine(outline, new(At(element, "x1"), At(element, "y1")), new(At(element, "x2"), At(element, "y2")));
                        break;
                    case "path":
                    case "polygon":
                    case "polyline":
                        string? d = tag == "path" ? element.Attribute("d")?.Value :
                            "M " + element.Attribute("points")?.Value + (tag == "polygon" ? " Z" : "");
                        if (d != null) context.DrawGeometry(fill, outline, Geometry.Parse("F1 " + d));
                        break;
                    default: throw new InvalidDataException(T("TemplateShape"));
                }
            }
            context.Pop();
        }
        var bitmap = new RenderTargetBitmap(width, width, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[width * width * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        if (pixels.All(b => b == 0)) throw new InvalidDataException(T("TemplateEmpty"));
        return CursorAnimation.Still(new(width, width, tip, pixels));
    }
}
