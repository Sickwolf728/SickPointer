using SickPointer;
using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using Wpf = System.Windows.Controls;
using System.Text;

internal static partial class Checks
{
    static RenderTargetBitmap RenderSurface(System.Windows.FrameworkElement element)
    {
        element.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        return bitmap;
    }

    static void SplitChecks(PanelWindow panel, bool export)
    {
        void Click(Wpf.Button button) => button.RaiseEvent(new System.Windows.RoutedEventArgs(Wpf.Button.ClickEvent));
        panel.UpdateLayout();
        var animation = panel.SplitStage;
        animation.Finish();
        Click(panel.Replay);
        Check(animation.Playing && animation.TipA == animation.TipB && animation.SecondOpacity == 0,
            "split replay starts with a single visible pointer at a shared origin");
        WaitFor(() => animation.Position > .37 && animation.Position < .95, 1800, "on-screen animation progress");
        Check(animation.TipA.X < 320 && animation.TipB.X > 320 && animation.SecondOpacity > .9,
            "the new pointer separates from A along its own curve");
        WaitFor(() => !animation.Playing, 2500, "animation release");
        Check(animation.Position == 1 && animation.TipB.X - animation.TipA.X > 305 && animation.SecondOpacity == 1,
            "entrance settles at two visible tips and releases the rendering callback");
        Click(panel.Replay);
        panel.DeviceTab.IsChecked = true;
        Check(!animation.Playing && panel.DeviceTab.IsChecked == true, "leaving practice immediately stops its animation");
        panel.TrialTab.IsChecked = true;
        animation.Finish();
        Click(panel.SideToggle);
        Check(panel.SidebarWidth.Width.Value == 66 && !panel.SidePointers.IsVisible, "sidebar folds to icon rail");
        Screenshot(panel, "compact");
        Click(panel.SideToggle);
        Check(panel.SidebarWidth.Width.Value == 216 && panel.SidePointers.IsVisible, "sidebar and live pointer shortcuts restore");
        Click(panel.SideB);
        Check(panel.LibraryTab.IsChecked == true && panel.SeatActionB.Text == "正在设置", "sidebar B opens the B library directly");
        Click(panel.SideA);
        Check(panel.SeatActionA.Text == "正在设置", "sidebar switches the selected seat inside the library");
        double width = panel.Width, height = panel.Height;
        panel.Width = panel.MinWidth; panel.Height = panel.MinHeight;
        Pump(75);
        Check(panel.SidebarWidth.Width.Value == 66 && panel.ThemeList.ActualHeight > 180 &&
            panel.NewPack.TranslatePoint(new System.Windows.Point(), panel).X < panel.ResetCursor.TranslatePoint(new System.Windows.Point(), panel).X,
            "minimum-size library folds sidebar with import and seat controls visible");
        Screenshot(panel, "library-small");
        panel.TrialTab.IsChecked = true;
        animation.Finish();
        Screenshot(panel, "trial-small");
        panel.Width = width; panel.Height = height;
        Pump(70);
        Check(panel.SidebarWidth.Width.Value == 216 && panel.SidePointers.IsVisible,
            "restoring a normal window expands the sidebar again");
        animation.Seek(0);
        Screenshot(panel, "split-start");
        animation.Seek(.48);
        Screenshot(panel, "split-middle");
        animation.Seek(1);
        Screenshot(panel, "split-finish");
        Check(!File.ReadAllBytes("artifacts/split-start.png").SequenceEqual(File.ReadAllBytes("artifacts/split-middle.png")) &&
            !File.ReadAllBytes("artifacts/split-finish.png").SequenceEqual(File.ReadAllBytes("artifacts/split-middle.png")),
            "rendered frames differ at origin, separation and rest");
        if (export) ExportAnimation(panel);
    }

    // A deterministic palette keeps flat charcoal backgrounds flat. Do not
    // error-diffuse those pixels into speckles or change colors between frames.
    sealed class PreviewPalette
    {
        readonly List<System.Windows.Media.Color> colors = [];
        readonly BitmapPalette table;
        readonly Dictionary<int, byte> lookup = [];
        internal PreviewPalette()
        {
            for (int i = 0; i < 256; i += (i < 64 ? 1 : 2))
                colors.Add(System.Windows.Media.Color.FromRgb((byte)i, (byte)i, (byte)i));
            foreach (var tint in new[] { System.Windows.Media.Color.FromRgb(52, 225, 189), System.Windows.Media.Color.FromRgb(255, 149, 111) })
            {
                for (int i = 1; i <= 21; i++)
                {
                    byte Channel(int value) => (byte)(33 + (value - 33) * i / 21);
                    colors.Add(System.Windows.Media.Color.FromRgb(Channel(tint.R), Channel(tint.G), Channel(tint.B)));
                }
                for (int i = 1; i <= 8; i++)
                {
                    byte Channel(int value) => (byte)(value + (255 - value) * i / 9);
                    colors.Add(System.Windows.Media.Color.FromRgb(Channel(tint.R), Channel(tint.G), Channel(tint.B)));
                }
            }
            colors.Add(Colors.White);
            colors.Add(System.Windows.Media.Color.FromRgb(107, 229, 194));
            colors.Add(System.Windows.Media.Color.FromRgb(255, 164, 123));
            colors.Add(System.Windows.Media.Color.FromRgb(12, 22, 36));
            colors.Add(System.Windows.Media.Color.FromRgb(24, 49, 52));
            colors.Add(System.Windows.Media.Color.FromRgb(63, 41, 34));
            table = new BitmapPalette(colors);
        }
        byte Index(int c)
        {
            if (lookup.TryGetValue(c, out var cached)) return cached;
            int closest = int.MaxValue;
            byte id = 0;
            for (int i = 0; i < colors.Count; i++)
            {
                int r = colors[i].R - ((c >> 16) & 255), g = colors[i].G - ((c >> 8) & 255), b = colors[i].B - (c & 255);
                int cost = r * r + g * g + b * b;
                if (cost < closest) { closest = cost; id = (byte)i; }
                if (cost == 0) break;
            }
            return lookup[c] = id;
        }
        internal BitmapSource Map(RenderTargetBitmap source)
        {
            int w = source.PixelWidth, h = source.PixelHeight;
            int[] rgb = new int[w * h];
            source.CopyPixels(rgb, w * 4, 0);
            byte[] pixels = new byte[rgb.Length];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = Index(rgb[i]);
            return BitmapSource.Create(w, h, 96, 96, PixelFormats.Indexed8, table, pixels, w);
        }
    }
    // Capture only the control panel's visual tree.
    static void ExportAnimation(PanelWindow panel)
    {
        var element = (System.Windows.FrameworkElement)panel.Content;
        const int steps = 37;
        var palette = new PreviewPalette();
        string path = "artifacts/SICK-Pointer.gif";
        using (var target = new BinaryWriter(File.Create(path)))
        {
            target.Write("GIF89a"u8);
            target.Write((ushort)element.ActualWidth);
            target.Write((ushort)element.ActualHeight);
            target.Write(new byte[] { 112, 0, 0, 33, 255, 11 });
            target.Write("NETSCAPE2.0"u8);
            target.Write(new byte[] { 3, 1, 0, 0, 0 });
            for (int i = 0; i <= steps; i++)
            {
                panel.SplitStage.Seek(i / (double)steps);
                var shot = RenderSurface(element);
                var encoder = new GifBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(palette.Map(shot)));
                using var bytes = new MemoryStream();
                encoder.Save(bytes);
                byte[] file = bytes.ToArray();
                int table = (file[10] & 128) == 0 ? 0 : 6 << (file[10] & 7);
                int offset = 13 + table;
                while (file[offset] == 33)
                {
                    offset += 2;
                    while (file[offset] != 0) offset += 1 + file[offset];
                    offset++;
                }
                if (file[offset] != 44 || file[^1] != 59) throw new InvalidDataException("GIF frame descriptor");
                target.Write(new byte[] { 33, 249, 4, 4 });
                target.Write((ushort)(i == steps ? 155 : 4));
                target.Write((ushort)0);
                target.Write(file, offset, 9);
                if ((file[offset + 9] & 128) != 0) target.Write(file, offset + 9, file.Length - offset - 10);
                else
                {
                    if (table == 0) throw new InvalidDataException("GIF frame palette");
                    target.Write((byte)(128 | (file[offset + 9] & 64) | (file[10] & 7)));
                    target.Write(file, 13, table);
                    target.Write(file, offset + 10, file.Length - offset - 11);
                }
            }
            target.Write((byte)59);
        }
        using var input = File.OpenRead(path);
        var decoded = new GifBitmapDecoder(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        Check(decoded.Frames.Count == steps + 1 && decoded.Frames.All(f => f.PixelWidth == (int)element.ActualWidth &&
            f.PixelHeight == (int)element.ActualHeight), "exported preview contains 38 decodable full-size frames");
        var preview = new PngBitmapEncoder();
        preview.Frames.Add(decoded.Frames[^1]);
        using var output = File.Create("artifacts/decoded-animation.png");
        preview.Save(output);
    }
}
