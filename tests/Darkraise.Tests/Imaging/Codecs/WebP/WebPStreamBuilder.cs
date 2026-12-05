using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// A fluent writer of RIFF/WEBP streams for hand-built cases: VP8X, ANIM, ANMF with sub-chunks, ALPH, VP8 and VP8L
// chunks holding minimal valid headers or supplied bitstreams, metadata and unknown chunks, odd sizes with or without
// pads, overridden sizes, and truncation at any byte. Every chunk's offsets are recorded in Chunks.
internal sealed class WebPStreamBuilder
{
    private readonly List<byte> _body = [];
    private readonly Stack<(long SizeAt, int Index)> _open = new();
    private uint? _riffSize;

    // A chunk as written: its header offset, payload offset and declared payload size, in file offsets.
    internal readonly record struct BuiltChunk(string FourCc, long Header, long Data, long Size);

    public List<BuiltChunk> Chunks { get; } = [];

    public WebPStreamBuilder Chunk(string fourCc, ReadOnlySpan<byte> payload, bool pad = true, uint? declaredSize = null)
    {
        long header = 12 + _body.Count;
        _body.AddRange(Encoding.ASCII.GetBytes(fourCc));
        WriteUInt32(declaredSize ?? (uint)payload.Length);
        _body.AddRange(payload);
        if (pad && (payload.Length & 1) != 0)
            _body.Add(0);
        Chunks.Add(new BuiltChunk(fourCc, header, header + 8, declaredSize ?? (uint)payload.Length));
        return this;
    }

    // Flags: ICC 0x20, alpha 0x10, EXIF 0x08, XMP 0x04, animation 0x02; extraFlags is OR-ed with the two named ones.
    public WebPStreamBuilder Vp8X(
        int canvasWidth,
        int canvasHeight,
        bool animation = false,
        bool alpha = false,
        int size = 10,
        byte extraFlags = 0
    )
    {
        var payload = new byte[Math.Max(size, 10)];
        payload[0] = (byte)((animation ? 0x02 : 0) | (alpha ? 0x10 : 0) | extraFlags);
        WriteUInt24(payload.AsSpan(4), canvasWidth - 1);
        WriteUInt24(payload.AsSpan(7), canvasHeight - 1);
        return Chunk("VP8X", payload.AsSpan(0, size));
    }

    public WebPStreamBuilder Anim(int loopCount, int size = 6)
    {
        var payload = new byte[size];
        if (size >= 6)
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4), (ushort)loopCount);
        return Chunk("ANIM", payload);
    }

    // Opens an ANMF; the chunks written until EndAnmf are its sub-chunks, and its size is set when it closes.
    public WebPStreamBuilder BeginAnmf(
        int x,
        int y,
        int width,
        int height,
        int durationMs,
        bool blend = true,
        bool dispose = false
    )
    {
        var header = new byte[16];
        WriteUInt24(header, x / 2);
        WriteUInt24(header.AsSpan(3), y / 2);
        WriteUInt24(header.AsSpan(6), width - 1);
        WriteUInt24(header.AsSpan(9), height - 1);
        WriteUInt24(header.AsSpan(12), durationMs);
        header[15] = (byte)((blend ? 0 : 2) | (dispose ? 1 : 0));
        Chunk("ANMF", header);
        _open.Push((_body.Count - 16 - 4, Chunks.Count - 1));
        return this;
    }

    public WebPStreamBuilder EndAnmf(uint? declaredSize = null)
    {
        (long sizeAt, int index) = _open.Pop();
        uint size = declaredSize ?? (uint)(_body.Count - (sizeAt + 4));
        for (int k = 0; k < 4; k++)
            _body[(int)sizeAt + k] = (byte)(size >> (8 * k));
        Chunks[index] = Chunks[index] with { Size = size };
        return this;
    }

    public WebPStreamBuilder Vp8(int width, int height, int dataBytes = 16) =>
        Chunk("VP8 ", Vp8Payload(width, height, dataBytes));

    public WebPStreamBuilder Vp8L(int width, int height, bool alpha = false, int dataBytes = 8) =>
        Chunk("VP8L", Vp8LPayload(width, height, alpha, dataBytes));

    public WebPStreamBuilder Alph(int dataBytes = 8) => Chunk("ALPH", new byte[1 + dataBytes]);

    public WebPStreamBuilder Unknown(string fourCc = "UNKN", int bytes = 4) => Chunk(fourCc, new byte[bytes]);

    public WebPStreamBuilder Raw(ReadOnlySpan<byte> bytes)
    {
        _body.AddRange(bytes);
        return this;
    }

    public WebPStreamBuilder RiffSize(uint size)
    {
        _riffSize = size;
        return this;
    }

    public byte[] Build()
    {
        byte[] body = [.. _body];
        var file = new byte[12 + body.Length];
        "RIFF"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), _riffSize ?? (uint)(4 + body.Length));
        "WEBP"u8.CopyTo(file.AsSpan(8));
        body.CopyTo(file, 12);
        return file;
    }

    public byte[] Build(long cutAt) => Build()[..(int)cutAt];

    public BuiltChunk Find(string fourCc, int occurrence = 0) => Chunks.Where(c => c.FourCc == fourCc).ElementAt(occurrence);

    // A key frame header (VP8GetInfo's 10 bytes) and zero filler: version and inter frame as given.
    public static byte[] Vp8Payload(int width, int height, int dataBytes = 16, bool interFrame = false, int version = 0)
    {
        var payload = new byte[10 + dataBytes];
        uint bits = (interFrame ? 1u : 0u) | ((uint)version << 1) | (1u << 4) | (1u << 5);
        payload[0] = (byte)bits;
        payload[1] = (byte)(bits >> 8);
        payload[2] = (byte)(bits >> 16);
        payload[3] = 0x9d;
        payload[4] = 0x01;
        payload[5] = 0x2a;
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(6), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(8), (ushort)height);
        return payload;
    }

    public static byte[] Vp8LPayload(int width, int height, bool alpha = false, int dataBytes = 8, int version = 0)
    {
        var payload = new byte[5 + dataBytes];
        payload[0] = 0x2f;
        uint bits = (uint)(width - 1) | ((uint)(height - 1) << 14) | ((alpha ? 1u : 0u) << 28) | ((uint)version << 29);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(1), bits);
        return payload;
    }

    private void WriteUInt32(uint value)
    {
        for (int k = 0; k < 4; k++)
            _body.Add((byte)(value >> (8 * k)));
    }

    private static void WriteUInt24(Span<byte> destination, int value)
    {
        destination[0] = (byte)value;
        destination[1] = (byte)(value >> 8);
        destination[2] = (byte)(value >> 16);
    }
}
