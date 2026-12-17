using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;

namespace MoscoGame.Cards;

// Still used by Zoom. Non-zoom sequences are for legacy connector compatibility only.
// The model specifies only bounded integers. No fonts, links, source code,
// arbitrary SVG or external media are accepted from the connector.
internal static class PlanMorph
{
    private const int Width = 320, Height = 260;
    private static readonly int[] Colors =
        [0x142136, 0xffd457, 0xf45c66, 0xfff6df, 0x54d397, 0x52bbf3, 0xff913c, 0xab86ff, 0xf48bbc, 0x995631];
    private const byte Background = 10;
    private const byte Halo = 11;

    private readonly record struct Shape(int Kind, int Color, int X, int Y, int Width, int Height, int Tilt);

    private static InvalidOperationException Invalid() =>
        new("Le forme della trasformazione non sono valide o non producono una figura riconoscibile.");

    internal static List<string> Render(JsonElement data, bool zoom = false)
    {
        if (data.ValueKind != JsonValueKind.Array || data.GetArrayLength() is < 4 or > 24)
            throw Invalid();
        var shapes = new List<Shape>();
        foreach (var item in data.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Array || item.GetArrayLength() != 7) throw Invalid();
            var parts = item.EnumerateArray().Select(p =>
                p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var n) ? n : throw Invalid()).ToArray();
            if (parts[0] is < 0 or > 2 || parts[1] is < 0 or > 9 || parts[2] is < 0 or >= Width ||
                parts[3] is < 0 or >= Height || parts[4] is < 3 or > 300 || parts[5] is < 3 or > 240 ||
                parts[6] is < -180 or > 180) throw Invalid();
            shapes.Add(new Shape(parts[0],parts[1],parts[2],parts[3],parts[4],parts[5],parts[6]));
        }

        // Check the final silhouette before spending time on intermediate frames.
        var final = Paint(shapes, 1);
        var counts = new int[Colors.Length];
        foreach (var c in final)
            if (c < Background) counts[c]++;
        if (counts.Sum() < 1400 || counts.Count(n => n >= 32) < 3) throw Invalid();

        var frames = new List<string>(10);
        for (int i = 0; i < 10; i++)
        {
            double t = i / 9.0;
            t = t * t * (3 - 2 * t);
            if (zoom)
                frames.Add(Encode(i == 9 ? final : Crop(final, shapes[^1], t), 1, shapes));
            else frames.Add(Encode(i == 9 ? final : Paint(shapes, t), t, shapes));
        }
        return frames;
    }

    // Each stage contains only a resampled crop, not the full image hidden with CSS.
    private static byte[] Crop(byte[] final, Shape detail, double t)
    {
        double magnification = 1 + 4 * (1 - t);
        double w = Width / magnification, h = Height / magnification;
        double cx = detail.X + (Width / 2.0 - detail.X) * t;
        double cy = detail.Y + (Height / 2.0 - detail.Y) * t;
        double left = Math.Clamp(cx - w / 2, 0, Width - w);
        double top = Math.Clamp(cy - h / 2, 0, Height - h);
        var pixels = new byte[Width * Height];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                pixels[y * Width + x] = final[Math.Min(Height - 1, (int)(top + y * h / Height)) * Width
                    + Math.Min(Width - 1, (int)(left + x * w / Width))];
        return pixels;
    }

    private static byte[] Paint(List<Shape> shapes, double t)
    {
        var pixels = new byte[Width * Height];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                pixels[y * Width + x] = (x - 160) * (x - 160) + (y - 130) * (y - 130) <= 116 * 116 ? Halo : Background;

        // Start from a neutral, original mask. Move the eyes, mouth and face to
        // their final positions while growing the remaining details from the centre.
        for (int i = 0; i < shapes.Count; i++)
        {
            var s = shapes[i];
            var (sx, sy, sw, sh) = i switch
            {
                0 => (160,130,124,158),
                1 => (136,116,14,20),
                2 => (184,116,14,20),
                3 => (160,163,36,6),
                _ => (160,130,0,0)
            };
            var cx = sx + (s.X - sx) * t;
            var cy = sy + (s.Y - sy) * t;
            var rx = (sw + (s.Width - sw) * t) / 2;
            var ry = (sh + (s.Height - sh) * t) / 2;
            if (rx < 0.5 || ry < 0.5) continue;
            var (sin, cos) = Math.SinCos(s.Tilt * t * Math.PI / 180);
            var extent = Math.Sqrt(rx * rx + ry * ry);
            var x0 = Math.Max(0, (int)Math.Floor(cx - extent));
            var x1 = Math.Min(Width - 1, (int)Math.Ceiling(cx + extent));
            var y0 = Math.Max(0, (int)Math.Floor(cy - extent));
            var y1 = Math.Min(Height - 1, (int)Math.Ceiling(cy + extent));
            var blend = Math.Clamp(t * 1.4, 0, 1);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var u = ((x - cx) * cos + (y - cy) * sin) / rx;
                    var v = ((y - cy) * cos - (x - cx) * sin) / ry;
                    var ellipse = Math.Sqrt(u * u + v * v);
                    var target = s.Kind switch
                    {
                        1 => Math.Max(Math.Abs(u), Math.Abs(v)),
                        2 => Math.Max(Math.Abs(v), 2 * Math.Abs(u) - v),
                        _ => ellipse
                    };
                    if (ellipse + (target - ellipse) * blend <= 1)
                        pixels[y * Width + x] = i switch
                        {
                            0 => 12, 1 => 13, 2 => 14, 3 => 15, _ => (byte)s.Color
                        };
                }
        }
        // Remap the mask slots for the final validation and indexed colour palette.
        if (t == 1)
            for (int i = 0; i < pixels.Length; i++)
                if (pixels[i] >= 12) pixels[i] = (byte)shapes[pixels[i] - 12].Color;
        return pixels;
    }

    private static string Encode(byte[] pixels, double t, List<Shape> shapes)
    {
        var palette = new byte[16 * 3];
        for (int i = 0; i < 16; i++)
        {
            int color = i switch
            {
                Background => 0x19273b, Halo => 0x213149,
                12 => 0xd1dde4, 13 or 14 or 15 => 0x19273b,
                _ => Colors[i]
            };
            for (int channel = 0; channel < 3; channel++)
            {
                int shift = 16 - 8 * channel;
                int start = (color >> shift) & 255;
                int end = i < 12 ? start : (Colors[shapes[i - 12].Color] >> shift) & 255;
                palette[i * 3 + channel] = (byte)Math.Round(start + (end - start) * t);
            }
        }
        return IndexedPng(pixels,palette,Width,Height);
    }

    internal static string IndexedPng(byte[] pixels,byte[] palette,int width,int height)
    {
        using var output = new MemoryStream();
        output.Write([137,80,78,71,13,10,26,10]);
        Span<byte> header = stackalloc byte[13];
        header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8; // Eight-bit palette index
        header[9] = 3;
        Chunk(output, "IHDR"u8, header);

        Chunk(output, "PLTE"u8, palette);
        using var zipped = new MemoryStream();
        using (var zlib = new ZLibStream(zipped, CompressionLevel.Fastest, true))
            for (int y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(pixels.AsSpan(y * width, width));
            }
        Chunk(output, "IDAT"u8, zipped.ToArray());
        Chunk(output, "IEND"u8, []);
        return "data:image/png;base64," + Convert.ToBase64String(output.ToArray());
    }

    private static void Chunk(Stream output, ReadOnlySpan<byte> kind, ReadOnlySpan<byte> content)
    {
        Span<byte> value = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(value, content.Length);
        output.Write(value);
        output.Write(kind);
        output.Write(content);
        uint crc = Update(Update(uint.MaxValue, kind), content);
        BinaryPrimitives.WriteUInt32BigEndian(value, ~crc);
        output.Write(value);
    }

    private static uint Update(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (byte value in data)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 1 ? 0xedb88320u : 0);
        }
        return crc;
    }
}
