using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Darkraise.Imaging.Testing;

// Builds PNG files chunk by chunk for the managed codec's tests. It shares no code with the codec: the CRC is
// the test project's own (Formats/WicTestImages.cs).
public static partial class PngFixture
{
    public static byte[] Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly (int ColorType, int Depth)[] TypeDepthCombos =
    [
        (0, 1),
        (0, 2),
        (0, 4),
        (0, 8),
        (0, 16),
        (2, 8),
        (2, 16),
        (3, 1),
        (3, 2),
        (3, 4),
        (3, 8),
        (4, 8),
        (4, 16),
        (6, 8),
        (6, 16),
    ];

    private static readonly int[] GreyDepths = [1, 2, 4, 8, 16];
    private static readonly int[] TruecolourDepths = [8, 16];
    private static readonly int[] IndexedDepths = [1, 2, 4, 8];

    /// <summary>Every colour type and bit depth the specification allows, each with and without interlacing.</summary>
    public static IEnumerable<(int ColorType, int Depth, bool Interlaced)> EveryTypeDepthAndInterlace()
    {
        foreach (var (colorType, depth) in TypeDepthCombos)
        {
            yield return (colorType, depth, false);
            yield return (colorType, depth, true);
        }
    }

    /// <summary>The tRNS forms per colour type: a colour key for grey and truecolour, a partial and a full table for
    /// indexed, each with and without interlacing.</summary>
    public static IEnumerable<(int ColorType, int Depth, bool Interlaced, string Kind)> TransparencyVariants()
    {
        foreach (bool interlaced in (bool[])[false, true])
        {
            foreach (int depth in GreyDepths)
                yield return (0, depth, interlaced, "key");
            foreach (int depth in TruecolourDepths)
                yield return (2, depth, interlaced, "key");
            foreach (int depth in IndexedDepths)
            {
                yield return (3, depth, interlaced, "partial");
                yield return (3, depth, interlaced, "full");
            }
        }
    }

    public static byte[] Chunk(string type, byte[] data) => Chunk(type, data, corruptCrc: false);

    public static byte[] ChunkWithBadCrc(string type, byte[] data) => Chunk(type, data, corruptCrc: true);

    private static byte[] Chunk(string type, byte[] data, bool corruptCrc)
    {
        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        var chunk = new byte[12 + data.Length];
        BinaryPrimitives.WriteInt32BigEndian(chunk, data.Length);
        typeBytes.CopyTo(chunk, 4);
        data.CopyTo(chunk, 8);
        uint crc = Crc32.Compute(typeBytes, data);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + data.Length), corruptCrc ? crc ^ 1 : crc);
        return chunk;
    }

    // `interlace` overrides the byte `interlaced` would write, for headers that declare an unknown method.
    public static byte[] Ihdr(
        int width,
        int height,
        int depth,
        int colorType,
        bool interlaced = false,
        byte compression = 0,
        byte filter = 0,
        byte? interlace = null
    )
    {
        var data = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(data, width);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(4), height);
        data[8] = (byte)depth;
        data[9] = (byte)colorType;
        data[10] = compression;
        data[11] = filter;
        data[12] = interlace ?? (byte)(interlaced ? 1 : 0);
        return Chunk("IHDR", data);
    }

    public static byte[] Iend() => Chunk("IEND", []);

    public static byte[] Zlib(byte[] raw)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true))
            zlib.Write(raw);
        return output.ToArray();
    }

    // Profile name, NUL, compression method, then the zlib-compressed profile.
    public static byte[] Iccp(byte[] profile, string name = "icc", byte method = 0) =>
        Chunk("iCCP", [.. Encoding.ASCII.GetBytes(name), 0, method, .. Zlib(profile)]);

    // Keyword, NUL, compression flag, compression method, an empty language tag and an empty translated
    // keyword (one NUL each), then the packet.
    public static byte[] ItxtXmp(byte[] packet, bool compressed = false, string keyword = "XML:com.adobe.xmp") =>
        Chunk(
            "iTXt",
            [.. Encoding.ASCII.GetBytes(keyword), 0, (byte)(compressed ? 1 : 0), 0, 0, 0, .. compressed ? Zlib(packet) : packet]
        );

    public static byte[] File(params byte[][] chunks) => [.. Signature, .. chunks.SelectMany(c => c)];

    public static string[] ChunkTypes(byte[] file)
    {
        var types = new List<string>();
        int pos = 8;
        while (pos + 12 <= file.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(pos));
            types.Add(Encoding.ASCII.GetString(file, pos + 4, 4));
            pos += 12 + length;
        }
        return [.. types];
    }
}
