using System.Text;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.IO.Compression;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

// Writes GIF block streams by hand, damaged ones included, and records where each block starts so tests can name
// offsets. Image data is LZW-encoded by LzwEncoder unless the raw sub-block bytes are supplied.
internal sealed class GifStreamBuilder
{
    private readonly List<byte> _bytes = [];

    // The offset of every block after the logical screen (and global table), in order, the trailer included.
    public List<long> BlockOffsets { get; } = [];

    // The offset of each image descriptor and of its first data sub-block (after the code size byte).
    public List<long> ImageOffsets { get; } = [];
    public List<long> DataOffsets { get; } = [];

    public long Length => _bytes.Count;

    public GifStreamBuilder Header(string version = "89a")
    {
        _bytes.AddRange(Encoding.ASCII.GetBytes("GIF" + version));
        return this;
    }

    // A global table of RGB triples is padded with zeros to the next power of two of at least 2 entries.
    public GifStreamBuilder Screen(int width, int height, byte[]? globalTable = null, int background = 0)
    {
        U16(width);
        U16(height);
        int bits = globalTable is null ? 0 : TableBits(globalTable.Length / 3);
        _bytes.Add((byte)(globalTable is null ? 0x70 : 0xF0 | (bits - 1)));
        _bytes.Add((byte)background);
        _bytes.Add(0);
        if (globalTable is not null)
            WriteTable(globalTable, bits);
        return this;
    }

    public GifStreamBuilder GraphicControl(int disposal = 0, int transparentIndex = -1, int delayCs = 0)
    {
        Block();
        int packed = (disposal << 2) | (transparentIndex >= 0 ? 1 : 0);
        _bytes.AddRange([0x21, 0xF9, 4, (byte)packed]);
        U16(delayCs);
        _bytes.AddRange([(byte)Math.Max(0, transparentIndex), 0]);
        return this;
    }

    public GifStreamBuilder Netscape(int count) => Loop("NETSCAPE2.0", count);

    public GifStreamBuilder AnimExts(int count) => Loop("ANIMEXTS1.0", count);

    private GifStreamBuilder Loop(string identifier, int count)
    {
        Block();
        _bytes.AddRange([0x21, 0xFF, 11]);
        _bytes.AddRange(Encoding.ASCII.GetBytes(identifier));
        _bytes.AddRange([3, 1, (byte)count, (byte)(count >> 8), 0]);
        return this;
    }

    // An application extension whose payload is written exactly as given (sub-block lengths included), then the
    // block terminator.
    public GifStreamBuilder Application(string identifier, ReadOnlySpan<byte> rawPayload)
    {
        Block();
        _bytes.AddRange([0x21, 0xFF, 11]);
        _bytes.AddRange(Encoding.ASCII.GetBytes(identifier));
        _bytes.AddRange(rawPayload);
        _bytes.Add(0);
        return this;
    }

    // XMP as the XMP specification part 3 writes it: the packet unblocked, then the 257-byte magic trailer.
    public GifStreamBuilder Xmp(ReadOnlySpan<byte> packet, bool magicTrailer = true)
    {
        var payload = new byte[packet.Length + (magicTrailer ? 257 : 0)];
        packet.CopyTo(payload);
        if (magicTrailer)
        {
            payload[packet.Length] = 1;
            for (int i = 0; i < 256; i++)
                payload[packet.Length + 1 + i] = (byte)(255 - i);
        }
        return Application("XMP DataXMP", payload);
    }

    public GifStreamBuilder Icc(ReadOnlySpan<byte> profile) => Application("ICCRGBG1012", SubBlocks(profile));

    public GifStreamBuilder Comment(string text) => Extension(0xFE, Encoding.ASCII.GetBytes(text));

    // A plain text extension: its 12-byte header is the first sub-block, the text the next.
    public GifStreamBuilder PlainText() => Extension(0x01, [0, 0, 0, 0, 8, 0, 8, 0, 8, 8, 1, 0], "hi"u8.ToArray());

    // Any extension: the label, then each payload as one or more sub-blocks, then the terminator.
    public GifStreamBuilder Extension(byte label, params byte[][] payloads)
    {
        Block();
        _bytes.AddRange([0x21, label]);
        foreach (byte[] payload in payloads)
            _bytes.AddRange(SubBlocks(payload));
        _bytes.Add(0);
        return this;
    }

    // Bytes written as they are, recorded as a block (an unknown introducer, say).
    public GifStreamBuilder Raw(params byte[] bytes)
    {
        Block();
        _bytes.AddRange(bytes);
        return this;
    }

    // An image whose indices (width x height, in display row order) are LZW-encoded at the given code size; an
    // interlaced image's rows are written in the four-pass order.
    public GifStreamBuilder Image(
        int x,
        int y,
        int width,
        int height,
        byte[] indices,
        byte[]? localTable = null,
        bool interlaced = false,
        int minimumCodeSize = 2
    ) =>
        ImageData(
            x,
            y,
            width,
            height,
            minimumCodeSize,
            Lzw(StreamOrder(indices, width, height, interlaced), minimumCodeSize),
            localTable,
            interlaced
        );

    // An image whose data sub-blocks are the given bytes exactly (lengths included), then the terminator.
    public GifStreamBuilder ImageData(
        int x,
        int y,
        int width,
        int height,
        int minimumCodeSize,
        byte[] rawSubBlocks,
        byte[]? localTable = null,
        bool interlaced = false
    )
    {
        Block();
        ImageOffsets.Add(_bytes.Count);
        _bytes.Add(0x2C);
        U16(x);
        U16(y);
        U16(width);
        U16(height);
        int bits = localTable is null ? 0 : TableBits(localTable.Length / 3);
        _bytes.Add((byte)((localTable is null ? 0 : 0x80 | (bits - 1)) | (interlaced ? 0x40 : 0)));
        if (localTable is not null)
            WriteTable(localTable, bits);
        _bytes.Add((byte)minimumCodeSize);
        DataOffsets.Add(_bytes.Count);
        _bytes.AddRange(rawSubBlocks);
        _bytes.Add(0);
        return this;
    }

    public GifStreamBuilder Trailer()
    {
        Block();
        _bytes.Add(0x3B);
        return this;
    }

    public byte[] Build() => _bytes.ToArray();

    // The stream cut to its first length bytes.
    public byte[] Cut(long length) => [.. _bytes.Take((int)length)];

    // The payload as sub-blocks of at most 255 bytes, without the terminator.
    public static byte[] SubBlocks(ReadOnlySpan<byte> payload)
    {
        var output = new MemoryStream();
        for (int i = 0; i < payload.Length; i += 255)
        {
            int n = Math.Min(255, payload.Length - i);
            output.WriteByte((byte)n);
            output.Write(payload.Slice(i, n));
        }
        return output.ToArray();
    }

    // The indices LZW-encoded as GIF data sub-blocks, without the terminator.
    public static byte[] Lzw(ReadOnlySpan<byte> indices, int minimumCodeSize)
    {
        var output = new MemoryStream();
        var writer = new GifSubBlockWriter(output);
        var encoder = new LzwEncoder(LzwOptions.Gif(minimumCodeSize), writer);
        encoder.Encode(indices);
        encoder.Finish();
        writer.Complete();
        byte[] blocks = output.ToArray();
        return blocks.AsSpan(0, blocks.Length - 1).ToArray();
    }

    public static byte[] StreamOrder(byte[] indices, int width, int height, bool interlaced)
    {
        if (!interlaced)
            return indices;
        var output = new byte[indices.Length];
        int row = 0;
        foreach ((int start, int step) in (ReadOnlySpan<(int, int)>)[(0, 8), (4, 8), (2, 4), (1, 2)])
        {
            for (int y = start; y < height; y += step)
                indices.AsSpan(y * width, width).CopyTo(output.AsSpan(row++ * width));
        }
        return output;
    }

    private void Block() => BlockOffsets.Add(_bytes.Count);

    private void U16(int value)
    {
        _bytes.Add((byte)value);
        _bytes.Add((byte)(value >> 8));
    }

    private static int TableBits(int entries)
    {
        int bits = 1;
        while ((1 << bits) < entries)
            bits++;
        return bits;
    }

    private void WriteTable(byte[] table, int bits)
    {
        var padded = new byte[3 << bits];
        table.CopyTo(padded, 0);
        _bytes.AddRange(padded);
    }
}
