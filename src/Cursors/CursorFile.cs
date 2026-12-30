using System.Buffers.Binary;
using System.Drawing.Imaging;
using PixelFormats = System.Windows.Media.PixelFormats;
using System.Windows.Media.Imaging;

namespace SickPointer;

// Premultiplied BGRA, ready for both WPF and UpdateLayeredWindow.
// Coordinates always denote the source artwork's actual hotspot.
internal sealed record CursorFrame(int Width, int Height, Point Tip, byte[] Pixels)
{
    internal Drawing.Bitmap Bitmap()
    {
        var bitmap = new Drawing.Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
        var locked = bitmap.LockBits(new Rect(0, 0, Width, Height), ImageLockMode.WriteOnly, bitmap.PixelFormat);
        try { Marshal.Copy(Pixels, 0, locked.Scan0, Pixels.Length); }
        finally { bitmap.UnlockBits(locked); }
        return bitmap;
    }

    internal BitmapSource Image()
    {
        var source = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Pbgra32, null, Pixels, Width * 4);
        source.Freeze();
        return source;
    }

    internal static CursorFrame From(Drawing.Bitmap bitmap, Point tip)
    {
        var pixels = new byte[bitmap.Width * bitmap.Height * 4];
        var locked = bitmap.LockBits(new Rect(Point.Empty, bitmap.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try { Marshal.Copy(locked.Scan0, pixels, 0, pixels.Length); }
        finally { bitmap.UnlockBits(locked); }
        return new(bitmap.Width, bitmap.Height, tip, pixels);
    }

    internal CursorFrame Resize(int w, int h)
    {
        if (Width == w && Height == h) return this;
        using var original = Bitmap();
        using var scaled = new Drawing.Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g = Drawing.Graphics.FromImage(scaled))
        using (var edge = new ImageAttributes())
        {
            edge.SetWrapMode(Drawing.Drawing2D.WrapMode.TileFlipXY);
            g.CompositingMode = Drawing.Drawing2D.CompositingMode.SourceCopy;
            g.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = Drawing.Drawing2D.PixelOffsetMode.Half;
            g.DrawImage(original, new Rect(0, 0, w, h), 0, 0, Width, Height, Drawing.GraphicsUnit.Pixel, edge);
        }
        return From(scaled, new(Math.Min(w - 1, (int)Math.Round(Tip.X * (double)w / Width)),
            Math.Min(h - 1, (int)Math.Round(Tip.Y * (double)h / Height))));
    }
}

internal sealed class CursorAnimation(CursorFrame[] frames, int[] order, int[] ends)
{
    internal CursorFrame[] Frames { get; } = frames;
    internal int Steps => order.Length;
    internal int Jiffies => ends[^1];
    internal int Index(long elapsedMs)
    {
        if (order.Length == 1) return 0;
        int time = (int)(Math.Max(0, elapsedMs) * 60 / 1000 % Jiffies);
        int i = Array.BinarySearch(ends, time + 1);
        return order[i < 0 ? ~i : i];
    }
    internal CursorFrame At(long elapsedMs) => Frames[Index(elapsedMs)];
    internal static CursorAnimation Still(CursorFrame image) => new([image], [0], [1]);
}

// Read only the image data. No shell image handlers, theme installers or scripts.
internal static class CursorFile
{
    internal const int MaxBytes = 16 * 1024 * 1024;
    static int U16(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
    static int I32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);
    static void Require(bool valid)
    {
        if (!valid) throw new InvalidDataException(T("UnsupportedCursor"));
    }
    internal static bool Supported(string name) =>
        name.EndsWith(".cur", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".ani", StringComparison.OrdinalIgnoreCase);

    internal static CursorAnimation Open(string path, double scale, bool firstOnly = false) =>
        path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ? WindowsTemplates.Decode(path, scale)
            : Decode(Read(path), scale, firstOnly);

    internal static byte[] Read(string path)
    {
        if (!Supported(path)) throw new InvalidDataException(T("ChooseCursor"));
        using var stream = File.OpenRead(path);
        return Read(stream, stream.Length);
    }
    internal static byte[] Read(Stream stream, long length)
    {
        Require(length is >= 22 and <= MaxBytes);
        byte[] data = new byte[length];
        stream.ReadExactly(data);
        return data;
    }

    internal static CursorAnimation Decode(byte[] data, double scale = 1, bool firstOnly = false)
    {
        Require(data.Length is >= 22 and <= MaxBytes && scale is > 0 and <= 12);
        if (!data.AsSpan(0, 4).SequenceEqual("RIFF"u8))
            return CursorAnimation.Still(Icon(data, scale));

        // RIFF chunks are padded to even boundaries. 'seq ' indexes source frames,
        // 'rate' is in 1/60 s per playback step, not per source frame.
        int end = I32(data, 4);
        // Some ICON editors include the RIFF header itself in this size.
        if (end == data.Length) end -= 8;
        Require(data.AsSpan(8, 4).SequenceEqual("ACON"u8) && end >= 4 && end <= data.Length - 8);
        ReadOnlyMemory<byte> header = default, rates = default, sequence = default;
        List<ReadOnlyMemory<byte>> images = [];
        void Parse(int start, int limit, bool inFrames)
        {
            for (int pos = start; pos < limit;)
            {
                Require(limit - pos >= 8);
                int size = I32(data, pos + 4);
                Require(size >= 0 && size <= limit - pos - 8);
                var tag = data.AsSpan(pos, 4);
                var block = data.AsMemory(pos + 8, size);
                if (!inFrames)
                {
                    if (tag.SequenceEqual("anih"u8)) header = block;
                    else if (tag.SequenceEqual("rate"u8)) rates = block;
                    else if (tag.SequenceEqual("seq "u8)) sequence = block;
                    else if (tag.SequenceEqual("LIST"u8) && size >= 4 && block.Span[..4].SequenceEqual("fram"u8))
                        Parse(pos + 12, pos + 8 + size, true);
                }
                else if (tag.SequenceEqual("icon"u8))
                {
                    Require(images.Count < 256);
                    images.Add(block);
                }
                pos += 8 + size + (size & 1);
            }
        }
        Parse(12, end + 8, false);
        Require(header.Length >= 36 && images.Count > 0 && I32(header.Span, 4) == images.Count);
        int steps = I32(header.Span, 8), delay = I32(header.Span, 28);
        Require(steps is >= 1 and <= 4096 && (rates.IsEmpty || rates.Length >= steps * 4)
            && (sequence.IsEmpty ? steps <= images.Count : sequence.Length >= steps * 4));
        int[] order = new int[steps], ends = new int[steps];
        int time = 0;
        for (int i = 0; i < steps; i++)
        {
            order[i] = sequence.IsEmpty ? i : I32(sequence.Span, i * 4);
            Require(order[i] >= 0 && order[i] < images.Count);
            time += Math.Clamp(rates.IsEmpty ? delay : I32(rates.Span, i * 4), 1, 36000);
            ends[i] = time;
        }
        if (firstOnly) return CursorAnimation.Still(Icon(images[order[0]].Span, scale));
        var frames = new CursorFrame[images.Count];
        int bytes = 0;
        for (int i = 0; i < images.Count; i++)
        {
            frames[i] = Icon(images[i].Span, scale);
            bytes += frames[i].Pixels.Length;
            Require(bytes <= 32 * 1024 * 1024);
        }
        return new(frames, order, ends);
    }

    static CursorFrame Icon(ReadOnlySpan<byte> data, double scale)
    {
        Require(data.Length >= 22);
        int kind = U16(data, 2), count = U16(data, 4);
        // A few old ANI encoders write 00 02 01 00 for a CUR frame.
        bool legacy = U16(data, 0) == 512 && kind == 1;
        Require(((U16(data, 0) == 0 && kind is 1 or 2) || legacy)
            && count is >= 1 and <= 128 && data.Length >= 6 + count * 16);
        static int Dimension(int d) => d == 0 ? 256 : d;
        int basis = 256;
        for (int n = 0; n < count; n++)
        {
            int size = Dimension(data[6 + n * 16]);
            if (size >= 32 || count == 1) basis = Math.Min(basis, size);
        }
        if (basis == 256 && count > 1) basis = 32;
        int width = Math.Clamp((int)Math.Round(Math.Min(96, basis) * scale), 1, 256);
        int best = 0, score = int.MaxValue;
        for (int n = 0; n < count; n++)
        {
            int d = Dimension(data[6 + n * 16]) - width;
            int cost = d < 0 ? -2 * d : d;
            if (cost < score) { best = 6 + n * 16; score = cost; }
        }
        int w = Dimension(data[best]), h = Dimension(data[best + 1]);
        int length = I32(data, best + 8), offset = I32(data, best + 12);
        Require(offset >= 6 + count * 16 && length >= 24 && offset <= data.Length - length);
        Point tip = kind == 1 && !legacy ? new(w / 2, h / 2) : new(U16(data, best + 4), U16(data, best + 6));
        Require(tip.X < w && tip.Y < h);
        var payload = data.Slice(offset, length);
        CursorFrame frame;
        if (payload.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
        {
            Require(BinaryPrimitives.ReadInt32BigEndian(payload[16..]) == w &&
                BinaryPrimitives.ReadInt32BigEndian(payload[20..]) == h);
            using var memory = new MemoryStream(payload.ToArray(), false);
            using var png = new Drawing.Bitmap(memory);
            Require(png.Width == w && png.Height == h);
            frame = CursorFrame.From(png, tip);
        }
        else frame = Dib(payload, w, h, tip);
        return frame.Resize(width, Math.Clamp((int)Math.Round(h * (double)width / w), 1, 256));
    }

    static CursorFrame Dib(ReadOnlySpan<byte> data, int w, int h, Point tip)
    {
        Require(data.Length >= 40 && I32(data, 0) is 40 or 108 or 124 &&
            I32(data, 4) == w && Math.Abs((long)I32(data, 8)) == h * 2 && I32(data, 16) == 0);
        int depth = U16(data, 14);
        Require(depth is 1 or 4 or 8 or 16 or 24 or 32);
        int palette = I32(data, 32);
        if (palette == 0 && depth <= 8) palette = 1 << depth;
        Require(palette is >= 0 and <= 256);
        int start = I32(data, 0), rgb = start + palette * 4;
        int stride = ((w * depth + 31) / 32) * 4, maskStride = ((w + 31) / 32) * 4;
        int mask = rgb + stride * h;
        Require(mask <= data.Length && (depth == 32 || mask + maskStride * h <= data.Length));
        bool alpha = false;
        if (depth == 32)
            for (int i = rgb + 3; i < mask; i += 4)
                if (data[i] != 0) { alpha = true; break; }
        bool hasMask = mask + maskStride * h <= data.Length;
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            int row = I32(data, 8) < 0 ? y : h - 1 - y;
            for (int x = 0; x < w; x++)
            {
                int p = rgb + stride * row + x * depth / 8;
                if (depth <= 8)
                {
                    int color = (data[p] >> (8 - depth - (x * depth & 7))) & ((1 << depth) - 1);
                    Require(color < palette);
                    p = start + color * 4;
                }
                int b = data[p], g = data[p + 1], r = depth == 16 ? 0 : data[p + 2];
                if (depth == 16)
                {
                    int v = U16(data, p);
                    b = (v & 31) * 255 / 31;
                    g = ((v >> 5) & 31) * 255 / 31;
                    r = ((v >> 10) & 31) * 255 / 31;
                }
                int a = alpha ? data[p + 3] : 255;
                if (!alpha && hasMask && (data[mask + row * maskStride + x / 8] & (128 >> (x & 7))) != 0)
                {
                    if (depth == 1 && (r | g | b) != 0)
                    {
                        // A layered, click-through window has no destination XOR.
                        // Use a contrasting fill for inverted pixels without reading the screen.
                        r = 115; g = 202; b = 255;
                    }
                    else a = 0;
                }
                int j = (y * w + x) * 4;
                pixels[j] = (byte)((b * a + 127) / 255);
                pixels[j + 1] = (byte)((g * a + 127) / 255);
                pixels[j + 2] = (byte)((r * a + 127) / 255);
                pixels[j + 3] = (byte)a;
            }
        }
        return new(w, h, tip, pixels);
    }
}
