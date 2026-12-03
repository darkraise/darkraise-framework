using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Darkraise.Imaging.Codecs.Png;

namespace Darkraise.Imaging.Tests.Codecs.Png;

// Builds PNG and APNG chunk streams with correct lengths, CRCs and sequence numbers by default; every chunk method takes
// overrides (length field, CRC, sequence number) to inject one defect at a time.
internal sealed class PngStreamBuilder
{
    private static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly List<byte> _out = [];
    private uint _sequence;

    public PngStreamBuilder() => _out.AddRange(Signature);

    // The offset the next chunk will start at.
    public long Position => _out.Count;

    public PngStreamBuilder Chunk(string type, ReadOnlySpan<byte> body, uint? length = null, uint? crc = null)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(word, length ?? (uint)body.Length);
        _out.AddRange(word);
        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        _out.AddRange(typeBytes);
        _out.AddRange(body);
        BinaryPrimitives.WriteUInt32BigEndian(word, crc ?? Crc(typeBytes, body));
        _out.AddRange(word);
        return this;
    }

    public PngStreamBuilder Ihdr(int width, int height, int bitDepth, PngColorType colorType, bool interlaced = false)
    {
        byte[] body = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(body, width);
        BinaryPrimitives.WriteInt32BigEndian(body.AsSpan(4), height);
        body[8] = (byte)bitDepth;
        body[9] = (byte)colorType;
        body[12] = interlaced ? (byte)1 : (byte)0;
        return Chunk("IHDR", body);
    }

    public PngStreamBuilder Plte(ReadOnlySpan<byte> rgb) => Chunk("PLTE", rgb);

    public PngStreamBuilder Trns(ReadOnlySpan<byte> body) => Chunk("tRNS", body);

    public PngStreamBuilder Actl(uint numFrames, uint numPlays = 0, uint? length = null, uint? crc = null)
    {
        byte[] body = new byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(body, numFrames);
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(4), numPlays);
        return Chunk("acTL", body, length, crc);
    }

    // Takes the next sequence number unless one is given.
    public PngStreamBuilder Fctl(
        uint width,
        uint height,
        uint x = 0,
        uint y = 0,
        ushort delayNum = 0,
        ushort delayDen = 0,
        byte dispose = 0,
        byte blend = 0,
        uint? sequence = null,
        uint? length = null,
        uint? crc = null
    )
    {
        byte[] body = new byte[26];
        BinaryPrimitives.WriteUInt32BigEndian(body, sequence ?? _sequence++);
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(4), width);
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(8), height);
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(12), x);
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(16), y);
        BinaryPrimitives.WriteUInt16BigEndian(body.AsSpan(20), delayNum);
        BinaryPrimitives.WriteUInt16BigEndian(body.AsSpan(22), delayDen);
        body[24] = dispose;
        body[25] = blend;
        return Chunk("fcTL", body, length, crc);
    }

    public PngStreamBuilder Idat(ReadOnlySpan<byte> data, uint? crc = null) => Chunk("IDAT", data, crc: crc);

    public PngStreamBuilder Fdat(ReadOnlySpan<byte> data, uint? sequence = null, uint? length = null, uint? crc = null)
    {
        byte[] body = new byte[4 + data.Length];
        BinaryPrimitives.WriteUInt32BigEndian(body, sequence ?? _sequence++);
        data.CopyTo(body.AsSpan(4));
        return Chunk("fdAT", body, length, crc);
    }

    public PngStreamBuilder Iccp(ReadOnlySpan<byte> profile) => Chunk("iCCP", [.. "icc"u8, 0, 0, .. Zlib(profile)]);

    public PngStreamBuilder Exif(ReadOnlySpan<byte> tiff) => Chunk("eXIf", tiff);

    public PngStreamBuilder Xmp(string packet) =>
        Chunk("iTXt", [.. "XML:com.adobe.xmp"u8, 0, 0, 0, 0, 0, .. Encoding.UTF8.GetBytes(packet)]);

    public PngStreamBuilder Iend() => Chunk("IEND", []);

    public byte[] Build() => [.. _out];

    // Filter type 0 before every row of `rows` (each `rowBytes` long), deflated.
    public static byte[] Rows(ReadOnlySpan<byte> rows, int rowBytes)
    {
        var raw = new MemoryStream();
        for (int at = 0; at < rows.Length; at += rowBytes)
        {
            raw.WriteByte(0);
            raw.Write(rows.Slice(at, rowBytes));
        }
        return Zlib(raw.ToArray());
    }

    public static byte[] Zlib(ReadOnlySpan<byte> raw)
    {
        var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(raw);
        return output.ToArray();
    }

    private static uint Crc(ReadOnlySpan<byte> type, ReadOnlySpan<byte> body) => Darkraise.IO.Crc32.Compute(type, body);
}
