using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace MoscoGame.Api;

/// <summary>Interpolates two organizer-supplied RGB24 crops. No image decoders, files or network access.</summary>
internal static class PortraitRenderer
{
    private const int Size = 480;
    private const int Row = Size * 3;
    private const int Step = 4;
    private const int Columns = Size / Step + 1;
    private const int Marks = 5; // Left and right eye in image order, nose, mouth, chin.
    private static readonly uint[] CrcTable = BuildTable();

    internal static byte[][] Render(byte[] from, int[][] start, byte[] to, int[][] end,
        int count, CancellationToken ct)
    {
        if (count is < 4 or > 60) throw new ArgumentOutOfRangeException(nameof(count));
        Validate(from, start);
        Validate(to, end);
        ct.ThrowIfCancellationRequested();

        // Reuse a single filtered raster and compressed scratch buffer for the entire sequence.
        var filtered = new byte[(Row + 1) * Size];
        using var zipped = new MemoryStream(filtered.Length + 1024);
        var frames = new byte[count][];
        for (int i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (i == 0 || i == count - 1)
            {
                // Both endpoints are pixel-exact, including the last frame held for final guesses.
                var original = i == 0 ? from : to;
                for (int y = 0; y < Size; y++)
                    original.AsSpan(y * Row, Row).CopyTo(filtered.AsSpan(y * (Row + 1) + 1, Row));
            }
            else
                Warp(from, start, to, end, (float)i / (count - 1), filtered, ct);
            frames[i] = Png(filtered, zipped, ct);
        }
        return frames;
    }

    private static void Validate(byte[] image, int[][] points)
    {
        if (image is null || image.Length != Size * Row || points is not { Length: Marks } ||
            points.Any(p => p is not [>= 0 and < Size, >= 0 and < Size]))
            throw new ArgumentException("Immagine o punti del volto non validi.");
    }

    private static void Warp(byte[] from, int[][] start, byte[] to, int[][] end,
        float t, byte[] output, CancellationToken ct)
    {
        // Eight stationary boundary anchors keep the background stable.
        Span<Vector2> anchors = stackalloc Vector2[Marks + 8];
        Span<Vector2> motion = stackalloc Vector2[Marks + 8];
        motion.Clear();
        for (int i = 0; i < Marks; i++)
        {
            var a = new Vector2(start[i][0], start[i][1]);
            motion[i] = new Vector2(end[i][0], end[i][1]) - a;
            anchors[i] = a + t * motion[i];
        }
        int index = Marks;
        for (int y = 0; y <= Size; y += Size / 2)
            for (int x = 0; x <= Size; x += Size / 2)
                if (x != Size / 2 || y != Size / 2) anchors[index++] = new Vector2(x, y);

        // Only two scanlines of the displacement grid need to be resident.
        Span<Vector2> upper = stackalloc Vector2[Columns];
        Span<Vector2> lower = stackalloc Vector2[Columns];
        for (int y = 0; y < Size; y++)
        {
            if (y % Step == 0)
            {
                ct.ThrowIfCancellationRequested();
                if (y == 0) upper.Clear();
                else lower.CopyTo(upper);
                for (int col = 0; col < Columns; col++)
                    lower[col] = Displacement(new Vector2(col * Step, y + Step), anchors, motion);
            }
            float fy = (float)(y % Step) / Step;
            var left = Vector2.Lerp(upper[0], lower[0], fy);
            int dst = y * (Row + 1) + 1;
            for (int col = 1; col < Columns; col++)
            {
                var right = Vector2.Lerp(upper[col], lower[col], fy);
                for (int offset = 0; offset < Step; offset++)
                {
                    // Inverse mapping samples both sources for every output pixel, avoiding holes.
                    var p = new Vector2((col - 1) * Step + offset, y);
                    var d = Vector2.Lerp(left, right, (float)offset / Step);
                    var a = new Sample(p - t * d);
                    var b = new Sample(p + (1 - t) * d);
                    for (int channel = 0; channel < 3; channel++)
                    {
                        float first = a.Read(from, channel);
                        float last = b.Read(to, channel);
                        output[dst++] = (byte)(first + (last - first) * t + .5f);
                    }
                }
                left = right;
            }
        }
    }

    // Moving least squares. Fit a local translation, rotation and uniform scale to the
    // displacement at the landmarks, weighting nearby features more strongly.
    private static Vector2 Displacement(Vector2 p, ReadOnlySpan<Vector2> anchors, ReadOnlySpan<Vector2> motion)
    {
        float edge = Math.Min(Math.Min(p.X, Size - p.X), Math.Min(p.Y, Size - p.Y));
        if (edge <= 0) return Vector2.Zero;
        Span<float> weights = stackalloc float[Marks + 8];
        float sum = 0;
        var center = Vector2.Zero;
        var drift = Vector2.Zero;
        for (int i = 0; i < anchors.Length; i++)
        {
            float weight = 1f / (1f + Vector2.DistanceSquared(p, anchors[i]));
            weights[i] = weight;
            sum += weight;
            center += anchors[i] * weight;
            drift += motion[i] * weight;
        }
        center /= sum;
        drift /= sum;
        float variance = 0, scale = 0, rotation = 0;
        for (int i = 0; i < anchors.Length; i++)
        {
            var a = anchors[i] - center;
            var b = motion[i] - drift;
            variance += weights[i] * a.LengthSquared();
            scale += weights[i] * Vector2.Dot(a, b);
            rotation += weights[i] * (a.X * b.Y - a.Y * b.X);
        }
        var delta = p - center;
        var correction = (delta * scale + new Vector2(-delta.Y, delta.X) * rotation) / variance;
        return (drift + correction) * Math.Min(1f, edge / 32f);
    }

    private readonly struct Sample
    {
        private readonly int index;
        private readonly float dx, dy;

        internal Sample(Vector2 p)
        {
            p = Vector2.Clamp(p, Vector2.Zero, new Vector2(Size - 1));
            int x = Math.Min((int)p.X, Size - 2);
            int y = Math.Min((int)p.Y, Size - 2);
            index = y * Row + x * 3;
            dx = p.X - x;
            dy = p.Y - y;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal float Read(byte[] data, int channel)
        {
            int i = index + channel;
            float top = data[i] + (data[i + 3] - data[i]) * dx;
            float bottom = data[i + Row] + (data[i + Row + 3] - data[i + Row]) * dx;
            return top + (bottom - top) * dy;
        }
    }

    private static byte[] Png(byte[] pixels, MemoryStream zipped, CancellationToken ct)
    {
        // PNG Sub predictor, applied right to left to preserve the preceding RGB triple.
        for (int y = 0; y < Size; y++)
        {
            int row = y * (Row + 1);
            pixels[row] = 1;
            for (int i = row + Row; i > row + 3; i--)
                pixels[i] = unchecked((byte)(pixels[i] - pixels[i - 3]));
        }
        ct.ThrowIfCancellationRequested();
        zipped.SetLength(0);
        using (var zlib = new ZLibStream(zipped, CompressionLevel.Fastest, true))
            zlib.Write(pixels);
        var result = new byte[8 + 3 * 12 + 13 + (int)zipped.Length];
        using var output = new MemoryStream(result);
        output.Write([137,80,78,71,13,10,26,10]);
        Span<byte> header = stackalloc byte[13];
        header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header, Size);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], Size);
        header[8] = 8;
        header[9] = 2; // Truecolor RGB
        Chunk(output, "IHDR"u8, header);
        Chunk(output, "IDAT"u8, zipped.GetBuffer().AsSpan(0, (int)zipped.Length));
        Chunk(output, "IEND"u8, []);
        return result;
    }

    private static void Chunk(Stream stream, ReadOnlySpan<byte> tag, ReadOnlySpan<byte> bytes)
    {
        Span<byte> value = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(value, bytes.Length);
        stream.Write(value);
        stream.Write(tag);
        stream.Write(bytes);
        uint crc = uint.MaxValue;
        foreach (byte b in tag) crc = CrcTable[(crc ^ b) & 255] ^ (crc >> 8);
        foreach (byte b in bytes) crc = CrcTable[(crc ^ b) & 255] ^ (crc >> 8);
        BinaryPrimitives.WriteUInt32BigEndian(value, ~crc);
        stream.Write(value);
    }

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint crc = i;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 1 ? 0xedb88320u : 0);
            table[i] = crc;
        }
        return table;
    }
}
