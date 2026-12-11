using System.Buffers;
using System.Buffers.Binary;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Bmp;

// Writes one frame as a bottom-up BMP. The header is 40 bytes, 108 for Argb32 (BI_BITFIELDS with an alpha mask) and
// 124 whenever an ICC profile is embedded, which then follows the pixel data. Rgb565 is BI_BITFIELDS too; its masks
// follow a 40-byte header. An indexed depth stores as many palette entries as the image has colours.
internal static class BmpEncoder
{
    internal static readonly PixelFormat[] Formats = [PixelFormat.Bgra8, PixelFormat.Rgba8];

    private const int FileHeaderBytes = 14;
    private const uint BiRgb = 0;
    private const uint BiRle8 = 1;
    private const uint BiRle4 = 2;
    private const uint BiBitfields = 3;
    private const uint Srgb = 0x73524742;
    private const uint ProfileEmbedded = 0x4D424544;
    private const uint IntentImages = 4;
    private const int LongestRun = 255;

    // An absolute run holds at least three pixels, and an encoded run of fewer saves nothing over one.
    private const int ShortestRun = 3;

    // The file is built before the enumerator advances and written after it, so a refused encode writes nothing and
    // the caller may reuse the frame's buffer as soon as a second frame is asked for.
    internal static void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        BmpEncoderOptions options,
        CancellationToken cancellationToken
    )
    {
        using IEnumerator<EncodeFrame> frame = frames.GetEnumerator();
        if (!frame.MoveNext())
            throw new ArgumentException("There is no frame to encode.", nameof(frames));
        PixelBuffer buffer = frame.Current.Buffer;
        if (Array.IndexOf(Formats, buffer.Format) < 0)
            throw new ArgumentException($"BMP encodes {string.Join(", ", Formats)}, not {buffer.Format}.", nameof(frames));
        if (options.Rle && options.Depth is not (BmpDepth.Indexed4 or BmpDepth.Indexed8))
        {
            throw new ArgumentException(
                $"BMP run-length encoding takes {BmpDepth.Indexed4} or {BmpDepth.Indexed8}, not {options.Depth}.",
                nameof(options)
            );
        }

        BmpDepth depth =
            options.Depth != BmpDepth.Auto ? options.Depth
            : HasAlpha(buffer, cancellationToken) ? BmpDepth.Argb32
            : BmpDepth.Rgb24;
        byte[]? profile = options.Metadata?.IccProfile is { Length: > 0 } icc ? icc : null;
        int bits = BitCount(depth);
        CheckSize(buffer.Width, buffer.Height, bits, options.Rle, profile?.Length ?? 0, nameof(frames));

        byte[] palette = [];
        ReadOnlyMemory<byte> pixels;
        if (bits > 8)
        {
            pixels = DirectRows(buffer, depth, cancellationToken);
        }
        else
        {
            PaletteResult reduced = Reduce(buffer, 1 << bits, options.Quantizer, options.Dither, cancellationToken);
            palette = reduced.Palette.AsSpan(0, reduced.Count * 3).ToArray();
            pixels = options.Rle
                ? RunLengthRows(reduced.Indices, buffer.Width, buffer.Height, bits == 4, cancellationToken)
                : PackedRows(reduced.Indices, buffer.Width, buffer.Height, bits, cancellationToken);
        }
        byte[] head = Head(buffer.Width, buffer.Height, depth, options.Rle, palette, pixels.Length, profile);

        // Checked only now: the caller may reuse the first frame's buffer once the enumerator advances.
        if (frame.MoveNext())
            throw new ArgumentException("BMP encodes a single frame.", nameof(frames));
        // Advancing the frames can run caller code after the last band's check.
        cancellationToken.ThrowIfCancellationRequested();
        output.Write(head);
        output.Write(pixels.Span);
        if (profile is not null)
            output.Write(profile);
    }

    private static int BitCount(BmpDepth depth) =>
        depth switch
        {
            BmpDepth.Indexed1 => 1,
            BmpDepth.Indexed4 => 4,
            BmpDepth.Indexed8 => 8,
            BmpDepth.Rgb555 or BmpDepth.Rgb565 => 16,
            BmpDepth.Rgb24 => 24,
            _ => 32,
        };

    private static int Stride(int width, int bits) => (int)((((long)width * bits) + 31) / 32 * 4);

    // The pixel data and the palette pass each fit one array, and the file's size fits its 32-bit field. A
    // run-length stream holds at most two bytes for each pixel, two for each row's end and two for its own.
    private static void CheckSize(int width, int height, int bits, bool rle, int profileBytes, string paramName)
    {
        long stored = rle ? (((2L * width) + 2) * height) + 2 : ((((long)width * bits) + 31) / 32 * 4) * height;
        long indexed = bits <= 8 ? (long)width * height : 0;
        long file = FileHeaderBytes + 124 + (256 * 4) + stored + profileBytes;
        if (stored > Array.MaxLength || indexed > Array.MaxLength || file > uint.MaxValue)
            throw new ArgumentException($"An image of {width}x{height} pixels is too large for a BMP of this depth.", paramName);
    }

    private static bool HasAlpha(PixelBuffer buffer, CancellationToken cancellationToken)
    {
        for (int y = 0; y < buffer.Height; y++)
        {
            if (y % BmpCodec.BandRows == 0)
                cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> row = buffer.GetRow(0, y);
            for (int x = 3; x < row.Length; x += 4)
            {
                if (row[x] != 255)
                    return true;
            }
        }
        return false;
    }

    // Rows are written in file order, the image's last row first; a band check reports the rows written so far.
    private static void Check(int fileRow, CancellationToken cancellationToken)
    {
        if (fileRow % BmpCodec.BandRows == 0)
            CodecCheckpoints.Check(CodecCheckpoints.BmpEncodeBand, fileRow, cancellationToken);
    }

    private static byte[] DirectRows(PixelBuffer buffer, BmpDepth depth, CancellationToken cancellationToken)
    {
        int width = buffer.Width;
        int height = buffer.Height;
        int stride = Stride(width, BitCount(depth));
        int red = buffer.Format == PixelFormat.Rgba8 ? 0 : 2;
        int blue = 2 - red;
        var stored = new byte[stride * height];
        for (int fileRow = 0; fileRow < height; fileRow++)
        {
            Check(fileRow, cancellationToken);
            ReadOnlySpan<byte> row = buffer.GetRow(0, height - 1 - fileRow);
            Span<byte> target = stored.AsSpan(fileRow * stride, stride);
            for (int x = 0; x < width; x++)
            {
                ReadOnlySpan<byte> pixel = row.Slice(x * 4, 4);
                byte r = pixel[red];
                byte g = pixel[1];
                byte b = pixel[blue];
                switch (depth)
                {
                    case BmpDepth.Rgb555:
                        BinaryPrimitives.WriteUInt16LittleEndian(
                            target[(x * 2)..],
                            (ushort)(((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3))
                        );
                        break;
                    case BmpDepth.Rgb565:
                        BinaryPrimitives.WriteUInt16LittleEndian(
                            target[(x * 2)..],
                            (ushort)(((r >> 3) << 11) | ((g >> 2) << 5) | (b >> 3))
                        );
                        break;
                    case BmpDepth.Rgb24:
                        target[x * 3] = b;
                        target[(x * 3) + 1] = g;
                        target[(x * 3) + 2] = r;
                        break;
                    default:
                        target[x * 4] = b;
                        target[(x * 4) + 1] = g;
                        target[(x * 4) + 2] = r;
                        target[(x * 4) + 3] = pixel[3];
                        break;
                }
            }
        }
        return stored;
    }

    // The exact palette when the image's colours fit it, in order of first appearance from the top left; alpha is
    // dropped before the colours are compared.
    internal static PaletteResult Reduce(
        PixelBuffer buffer,
        int colours,
        PaletteQuantizer quantizer,
        PaletteDither dither,
        CancellationToken cancellationToken
    )
    {
        int width = buffer.Width;
        int height = buffer.Height;
        int red = buffer.Format == PixelFormat.Rgba8 ? 0 : 2;
        int blue = 2 - red;
        uint[] rgb = ArrayPool<uint>.Shared.Rent(width * height);
        try
        {
            for (int y = 0; y < height; y++)
            {
                if (y % BmpCodec.BandRows == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                ReadOnlySpan<byte> row = buffer.GetRow(0, y);
                Span<uint> target = rgb.AsSpan(y * width, width);
                for (int x = 0; x < width; x++)
                    target[x] = ((uint)row[(x * 4) + red] << 16) | ((uint)row[(x * 4) + 1] << 8) | row[(x * 4) + blue];
            }
            return PaletteReducer.Reduce(
                rgb.AsSpan(0, width * height),
                width,
                height,
                colours,
                quantizer,
                dither,
                cancellationToken
            );
        }
        finally
        {
            ArrayPool<uint>.Shared.Return(rgb);
        }
    }

    // The first pixel of a byte takes its top bits.
    private static byte[] PackedRows(byte[] indices, int width, int height, int bits, CancellationToken cancellationToken)
    {
        int stride = Stride(width, bits);
        var stored = new byte[stride * height];
        for (int fileRow = 0; fileRow < height; fileRow++)
        {
            Check(fileRow, cancellationToken);
            ReadOnlySpan<byte> row = indices.AsSpan((height - 1 - fileRow) * width, width);
            Span<byte> target = stored.AsSpan(fileRow * stride, stride);
            if (bits == 8)
            {
                row.CopyTo(target);
                continue;
            }
            int perByte = 8 / bits;
            for (int x = 0; x < width; x++)
                target[x / perByte] |= (byte)(row[x] << (8 - (bits * ((x % perByte) + 1))));
        }
        return stored;
    }

    // Every row ends with an end-of-line code, the last one included, and the stream with an end-of-bitmap code.
    private static ReadOnlyMemory<byte> RunLengthRows(
        byte[] indices,
        int width,
        int height,
        bool nibbles,
        CancellationToken cancellationToken
    )
    {
        var stream = new ArrayBufferWriter<byte>();
        for (int fileRow = 0; fileRow < height; fileRow++)
        {
            Check(fileRow, cancellationToken);
            Span<byte> target = stream.GetSpan((2 * width) + 2);
            int written = RunLengthRow(indices.AsSpan((height - 1 - fileRow) * width, width), target, nibbles);
            target[written] = 0;
            target[written + 1] = 0;
            stream.Advance(written + 2);
        }
        Span<byte> end = stream.GetSpan(2);
        end[0] = 0;
        end[1] = 1;
        stream.Advance(2);
        return stream.WrittenMemory;
    }

    // Three or more equal pixels are an encoded run. The pixels between two such runs are one absolute run when
    // there are three or more of them, and encoded runs otherwise. No code moves the cursor, so the stream holds no
    // delta. Returns the bytes written: at most two for each pixel.
    private static int RunLengthRow(ReadOnlySpan<byte> row, Span<byte> stream, bool nibbles)
    {
        int at = 0;
        int x = 0;
        while (x < row.Length)
        {
            int run = 1;
            while (run < LongestRun && x + run < row.Length && row[x + run] == row[x])
                run++;
            if (run >= ShortestRun)
            {
                stream[at++] = (byte)run;
                stream[at++] = nibbles ? (byte)((row[x] << 4) | row[x]) : row[x];
                x += run;
                continue;
            }

            int end = x + 1;
            while (end < row.Length && end - x < LongestRun && !StartsRun(row, end))
                end++;
            int count = end - x;
            if (count >= ShortestRun)
            {
                stream[at++] = 0;
                stream[at++] = (byte)count;
                int bytes;
                if (nibbles)
                {
                    bytes = (count + 1) / 2;
                    Span<byte> packed = stream.Slice(at, bytes);
                    packed.Clear();
                    for (int i = 0; i < count; i++)
                        packed[i / 2] |= (byte)(row[x + i] << ((i & 1) == 0 ? 4 : 0));
                }
                else
                {
                    bytes = count;
                    row.Slice(x, count).CopyTo(stream[at..]);
                }
                at += bytes;
                if ((bytes & 1) != 0)
                    stream[at++] = 0;
            }
            else if (nibbles || (count == 2 && row[x] == row[x + 1]))
            {
                // One code holds a pair: a four-bit run alternates between its two nibbles.
                stream[at++] = (byte)count;
                stream[at++] = nibbles ? (byte)((row[x] << 4) | row[end - 1]) : row[x];
            }
            else
            {
                for (int i = x; i < end; i++)
                {
                    stream[at++] = 1;
                    stream[at++] = row[i];
                }
            }
            x = end;
        }
        return at;
    }

    private static bool StartsRun(ReadOnlySpan<byte> row, int x) =>
        x + ShortestRun <= row.Length && row[x + 1] == row[x] && row[x + 2] == row[x];

    // The file header, the info header, a 40-byte header's masks and the palette.
    private static byte[] Head(int width, int height, BmpDepth depth, bool rle, byte[] palette, int pixelBytes, byte[]? profile)
    {
        int bits = BitCount(depth);
        int headerSize =
            profile is not null ? 124
            : depth == BmpDepth.Argb32 ? 108
            : 40;
        bool bitfields = depth is BmpDepth.Rgb565 or BmpDepth.Argb32;
        int colours = palette.Length / 3;
        int pixelOffset = FileHeaderBytes + headerSize + (bitfields && headerSize == 40 ? 12 : 0) + (colours * 4);
        var head = new byte[pixelOffset];
        head[0] = (byte)'B';
        head[1] = (byte)'M';
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(2), (uint)((long)pixelOffset + pixelBytes + (profile?.Length ?? 0)));
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(10), (uint)pixelOffset);

        Span<byte> info = head.AsSpan(FileHeaderBytes);
        uint compression =
            bitfields ? BiBitfields
            : !rle ? BiRgb
            : bits == 4 ? BiRle4
            : BiRle8;
        BinaryPrimitives.WriteUInt32LittleEndian(info, (uint)headerSize);
        BinaryPrimitives.WriteInt32LittleEndian(info[4..], width);
        BinaryPrimitives.WriteInt32LittleEndian(info[8..], height);
        BinaryPrimitives.WriteUInt16LittleEndian(info[12..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(info[14..], (ushort)bits);
        BinaryPrimitives.WriteUInt32LittleEndian(info[16..], compression);
        BinaryPrimitives.WriteUInt32LittleEndian(info[20..], (uint)pixelBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(info[32..], (uint)colours);
        if (bitfields)
        {
            // Header fields from byte 40 on; after a 40-byte header the same offsets hold the masks that follow it.
            bool wide = depth == BmpDepth.Argb32;
            BinaryPrimitives.WriteUInt32LittleEndian(info[40..], wide ? 0x00FF0000u : 0xF800u);
            BinaryPrimitives.WriteUInt32LittleEndian(info[44..], wide ? 0x0000FF00u : 0x07E0u);
            BinaryPrimitives.WriteUInt32LittleEndian(info[48..], wide ? 0x000000FFu : 0x001Fu);
            if (wide)
                BinaryPrimitives.WriteUInt32LittleEndian(info[52..], 0xFF000000u);
        }
        if (headerSize >= 108)
            BinaryPrimitives.WriteUInt32LittleEndian(info[56..], profile is null ? Srgb : ProfileEmbedded);
        if (profile is not null)
        {
            // bV5ProfileData counts from the start of the info header.
            BinaryPrimitives.WriteUInt32LittleEndian(info[108..], IntentImages);
            BinaryPrimitives.WriteUInt32LittleEndian(info[112..], (uint)(pixelOffset - FileHeaderBytes + pixelBytes));
            BinaryPrimitives.WriteUInt32LittleEndian(info[116..], (uint)profile.Length);
        }

        Span<byte> entries = head.AsSpan(pixelOffset - (colours * 4));
        for (int i = 0; i < colours; i++)
        {
            entries[i * 4] = palette[(i * 3) + 2];
            entries[(i * 4) + 1] = palette[(i * 3) + 1];
            entries[(i * 4) + 2] = palette[i * 3];
        }
        return head;
    }
}
