using System.Buffers.Binary;
using System.IO.Compression;
using MoscoGame.Core;

namespace MoscoGame.Cards;

public sealed record SketchRequest(string Model,string[] Exclude,bool BlindReview)
{
    public void Validate()
    {
        if (Model is not {Length: <=100} || Model.Any(c=>!char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_' and not '.') ||
            Exclude is not {Length:<=100} || Exclude.Any(v=>string.IsNullOrWhiteSpace(v)||v.Length>80||v.Any(char.IsControl)))
            throw new InvalidOperationException("Modello o soggetti da escludere non validi.");
    }

    // Only a raster of validated, generated primitives can leave the connector.
    public static string Render(int[][] ink,bool progressive=false)
    {
        Sketch.Validate(ink);
        // Use the same time budget as playback (including pen lifts), not
        // thirds of the stroke count. Never add labels or metadata to the PNG.
        int frames=progressive?3:1;
        const int gap=8;
        int height=480*frames+gap*(frames-1);
        var pixels=new byte[800*height];
        var palette=Sketch.Palette.ToArray().Prepend(0xfffdf6).Append(0xd0d0d0)
            .SelectMany(c=>new byte[]{(byte)(c>>16),(byte)(c>>8),(byte)c}).ToArray();
        for(int i=0;i<frames;i++)
        {
            int offset=800*(480+gap)*i;
            if(i>0) pixels.AsSpan(offset-800*gap,800*gap).Fill((byte)(palette.Length/3-1));
            Paint(Sketch.Project(ink,frames,i+1,false),pixels.AsSpan(offset,800*480));
        }
        return IndexedPng(pixels,palette,800,height);
    }

    private static void Paint(SketchView view,Span<byte> pixels)
    {
        foreach(var line in view.Lines)
        {
            int radius=line[1]/2;
            for(int i=4;i<line.Length;i+=2)
            {
                int dx=line[i]-line[i-2],dy=line[i+1]-line[i-1];
                int steps=Math.Max(1,Math.Max(Math.Abs(dx),Math.Abs(dy)));
                for(int n=0;n<=steps;n++)
                {
                    int x=line[i-2]+dx*n/steps,y=line[i-1]+dy*n/steps;
                    for(int row=Math.Max(0,y-radius);row<=Math.Min(479,y+radius);row++)
                    {
                        int half=(int)Math.Sqrt(radius*radius-(row-y)*(row-y));
                        int start=Math.Max(0,x-half),end=Math.Min(800,x+half+1);
                        pixels.Slice(row*800+start,end-start).Fill((byte)(line[0]+1));
                    }
                }
            }
        }
    }

    private static string IndexedPng(byte[] pixels,byte[] palette,int width,int height)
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
