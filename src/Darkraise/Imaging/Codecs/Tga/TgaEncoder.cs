using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Tga;

// Writes one frame as a TGA of image type 1, 2 or 3, or 9, 10 or 11 with run-length packets: the 18-byte header, the
// colour map of a colour-mapped image, the pixel data and the version 2 footer. A file whose pixels store alpha
// (32-bit colour, 16-bit gray) holds an extension area before the footer, which says the alpha is straight.
internal static class TgaEncoder
{
    internal static readonly PixelFormat[] Formats =
    [
        PixelFormat.Bgra8,
        PixelFormat.Rgba8,
        PixelFormat.Gray8,
        PixelFormat.GrayAlpha8,
    ];

    private const int MaxSide = ushort.MaxValue;
    private const int MapColours = 256;
    private const int LongestPacket = 128;
    private const int TopDown = 0x20;
    private const int AlphaBits = 8;
    private const int FooterBytes = 26;
    private const int ExtensionBytes = 495;
    private const int AttributesAt = 494;
    private const byte StraightAlpha = 3;

    // The colour map as the file stores it, and each pixel's index into it. An image without a map has no entry.
    private readonly record struct ColourMap(byte[] Entries, int Bits, byte[] Indices)
    {
        internal static readonly ColourMap None = new([], 0, []);

        internal int Count => Bits == 0 ? 0 : Entries.Length / (Bits / 8);
    }

    // The file is built before the enumerator advances and written after it, so a refused or cancelled encode writes
    // nothing and the caller may reuse the frame's buffer as soon as a second frame is asked for.
    internal static void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        TgaEncoderOptions options,
        CancellationToken cancellationToken
    )
    {
        using IEnumerator<EncodeFrame> frame = frames.GetEnumerator();
        if (!frame.MoveNext())
            throw new ArgumentException("There is no frame to encode.", nameof(frames));
        PixelBuffer buffer = frame.Current.Buffer;
        if (Array.IndexOf(Formats, buffer.Format) < 0)
            throw new ArgumentException($"TGA encodes {string.Join(", ", Formats)}, not {buffer.Format}.", nameof(frames));
        TgaKind kind = Resolve(buffer, options, cancellationToken);
        int width = buffer.Width;
        int height = buffer.Height;
        int size = PixelBytes(kind);
        // A run-length row holds at most one byte more for each pixel than the pixels themselves.
        long stored = (long)width * height * (options.Rle ? size + 1 : size);
        if (width > MaxSide || height > MaxSide || stored > Array.MaxLength)
        {
            throw new ArgumentException(
                $"An image of {width}x{height} pixels is too large for a TGA of the kind {kind}.",
                nameof(frames)
            );
        }

        ColourMap map = kind == TgaKind.ColorMapped8 ? Map(buffer, options, cancellationToken) : ColourMap.None;
        ReadOnlyMemory<byte> pixels = Rows(buffer, kind, map.Indices, options, cancellationToken);
        byte[] head = Head(width, height, kind, options, in map);
        bool storesAlpha = kind is TgaKind.TrueColor32 or TgaKind.GrayAlpha16;
        byte[] tail = Tail(storesAlpha ? (uint)(head.Length + (long)pixels.Length) : 0);

        // Checked only now: the caller may reuse the first frame's buffer once the enumerator advances.
        if (frame.MoveNext())
            throw new ArgumentException("TGA encodes a single frame.", nameof(frames));
        // An image of one band has one check; a token cancelled after it still stops the encode here.
        cancellationToken.ThrowIfCancellationRequested();
        output.Write(head);
        output.Write(pixels.Span);
        output.Write(tail);
    }

    // The kind written: a gray frame has one kind, which Auto picks and no other kind replaces; a colour frame takes
    // any colour kind, and Auto stores its alpha only when a pixel has some.
    private static TgaKind Resolve(PixelBuffer buffer, TgaEncoderOptions options, CancellationToken cancellationToken)
    {
        PixelFormat format = buffer.Format;
        TgaKind kind = options.Kind;
        if (format == PixelFormat.Gray8 || format == PixelFormat.GrayAlpha8)
        {
            TgaKind gray = format == PixelFormat.Gray8 ? TgaKind.Gray8 : TgaKind.GrayAlpha16;
            return kind == TgaKind.Auto || kind == gray
                ? gray
                : throw new ArgumentException($"A {format} frame encodes as {gray}, not as {kind}.", nameof(options));
        }
        if (kind is TgaKind.Gray8 or TgaKind.GrayAlpha16)
            throw new ArgumentException($"{kind} takes a gray frame, not {format}.", nameof(options));
        if (kind != TgaKind.Auto)
            return kind;
        return HasAlpha(buffer, cancellationToken) ? TgaKind.TrueColor32 : TgaKind.TrueColor24;
    }

    private static int PixelBytes(TgaKind kind) =>
        kind switch
        {
            TgaKind.TrueColor32 => 4,
            TgaKind.TrueColor24 => 3,
            TgaKind.TrueColor16 or TgaKind.GrayAlpha16 => 2,
            _ => 1,
        };

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool HasAlpha(PixelBuffer buffer, CancellationToken cancellationToken)
    {
        for (int y = 0; y < buffer.Height; y++)
        {
            if (y % TgaCodec.BandRows == 0)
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

    // An image of at most 256 colours, alpha counted, keeps each of them in order of first appearance from the top
    // left, in 32-bit entries when a pixel has alpha below 255. An image of more colours is reduced on red, green and
    // blue alone, as BMP's indexed depths are, and its alpha is dropped.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static ColourMap Map(PixelBuffer buffer, TgaEncoderOptions options, CancellationToken cancellationToken)
    {
        int width = buffer.Width;
        int height = buffer.Height;
        int red = buffer.Format == PixelFormat.Rgba8 ? 0 : 2;
        int blue = 2 - red;
        var indices = new byte[width * height];
        var seen = new Dictionary<uint, byte>(MapColours);
        // Each colour as the four bytes of its map entry, read as one little-endian value.
        var colours = new uint[MapColours];
        bool alpha = false;
        for (int y = 0; y < height; y++)
        {
            if (y % TgaCodec.BandRows == 0)
                cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                ReadOnlySpan<byte> pixel = row.Slice(x * 4, 4);
                uint colour = pixel[blue] | ((uint)pixel[1] << 8) | ((uint)pixel[red] << 16) | ((uint)pixel[3] << 24);
                if (!seen.TryGetValue(colour, out byte index))
                {
                    if (seen.Count == MapColours)
                        return Reduced(buffer, options, cancellationToken);
                    index = (byte)seen.Count;
                    colours[index] = colour;
                    seen.Add(colour, index);
                    alpha |= pixel[3] != 255;
                }
                indices[(y * width) + x] = index;
            }
        }

        int entryBytes = alpha ? 4 : 3;
        var entries = new byte[seen.Count * entryBytes];
        Span<byte> entry = stackalloc byte[4];
        for (int i = 0; i < seen.Count; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(entry, colours[i]);
            entry[..entryBytes].CopyTo(entries.AsSpan(i * entryBytes));
        }
        return new ColourMap(entries, entryBytes * 8, indices);
    }

    private static ColourMap Reduced(PixelBuffer buffer, TgaEncoderOptions options, CancellationToken cancellationToken)
    {
        PaletteResult reduced = BmpEncoder.Reduce(buffer, MapColours, options.Quantizer, options.Dither, cancellationToken);
        var entries = new byte[reduced.Count * 3];
        for (int i = 0; i < reduced.Count; i++)
        {
            entries[i * 3] = reduced.Palette[(i * 3) + 2];
            entries[(i * 3) + 1] = reduced.Palette[(i * 3) + 1];
            entries[(i * 3) + 2] = reduced.Palette[i * 3];
        }
        return new ColourMap(entries, 24, reduced.Indices);
    }

    // The pixel data in the file's row order. A band check reports the rows written so far.
    private static ReadOnlyMemory<byte> Rows(
        PixelBuffer buffer,
        TgaKind kind,
        byte[] indices,
        TgaEncoderOptions options,
        CancellationToken cancellationToken
    )
    {
        int width = buffer.Width;
        int height = buffer.Height;
        int size = PixelBytes(kind);
        int stride = width * size;
        int red = buffer.Format == PixelFormat.Rgba8 ? 0 : 2;
        // With run-length encoding one stored row is held at a time, and its packets are what the file keeps.
        ArrayBufferWriter<byte>? packets = options.Rle ? new ArrayBufferWriter<byte>() : null;
        var stored = new byte[packets is null ? stride * height : stride];
        for (int fileRow = 0; fileRow < height; fileRow++)
        {
            if (fileRow % TgaCodec.BandRows == 0)
                CodecCheckpoints.Check(CodecCheckpoints.TgaEncodeBand, fileRow, cancellationToken);
            int y = options.BottomUp ? height - 1 - fileRow : fileRow;
            Span<byte> row = stored.AsSpan(packets is null ? fileRow * stride : 0, stride);
            if (kind == TgaKind.ColorMapped8)
                indices.AsSpan(y * width, width).CopyTo(row);
            else
                StoreRow(buffer.GetRow(0, y), row, kind, red);
            packets?.Advance(Pack(row, size, packets.GetSpan(stride + width)));
        }
        return packets is null ? stored : packets.WrittenMemory;
    }

    // A gray row is stored as it is. A colour is blue, green, red and alpha, or one little-endian word of five bits a
    // channel with red on top and the sixteenth bit clear.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void StoreRow(ReadOnlySpan<byte> row, Span<byte> stored, TgaKind kind, int red)
    {
        if (kind is TgaKind.Gray8 or TgaKind.GrayAlpha16)
        {
            row.CopyTo(stored);
            return;
        }
        int blue = 2 - red;
        ReadOnlySpan<uint> pixels = MemoryMarshal.Cast<byte, uint>(row);
        switch (kind)
        {
            case TgaKind.TrueColor16:
                for (int x = 0; x < pixels.Length; x++)
                {
                    ReadOnlySpan<byte> pixel = row.Slice(x * 4, 4);
                    int word = ((pixel[red] >> 3) << 10) | ((pixel[1] >> 3) << 5) | (pixel[blue] >> 3);
                    BinaryPrimitives.WriteUInt16LittleEndian(stored[(x * 2)..], (ushort)word);
                }
                break;
            case TgaKind.TrueColor24:
                Span<Pixel24> three = MemoryMarshal.Cast<byte, Pixel24>(stored)[..pixels.Length];
                for (int x = 0; x < three.Length; x++)
                {
                    ReadOnlySpan<byte> pixel = row.Slice(x * 4, 4);
                    three[x] = new Pixel24(pixel[blue], pixel[1], pixel[red]);
                }
                break;
            default:
                PixelFormat format = red == 0 ? PixelFormat.Rgba8 : PixelFormat.Bgra8;
                PixelConverter.ConvertRows(format, row, row.Length, PixelFormat.Bgra8, stored, row.Length, pixels.Length, 1);
                break;
        }
    }

    private readonly record struct Pixel24(byte Blue, byte Green, byte Red);

    private static int Pack(ReadOnlySpan<byte> row, int size, Span<byte> packets) =>
        size switch
        {
            1 => Pack<byte>(row, 3, packets),
            2 => Pack(MemoryMarshal.Cast<byte, ushort>(row), 2, packets),
            3 => Pack(MemoryMarshal.Cast<byte, Pixel24>(row), 2, packets),
            _ => Pack(MemoryMarshal.Cast<byte, uint>(row), 2, packets),
        };

    // One row as packets of at most 128 pixels: a run packet for equal pixels, a raw packet for the pixels between
    // two runs. Each row is packed alone, so no packet crosses a row end. Returns the bytes written: at most one for
    // each pixel beside the pixels themselves.
    //
    // A run packet is one byte and one pixel. Two equal pixels of one byte save nothing as a run, and would split the raw
    // packet around them, so shortestRun is 3 for those.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int Pack<T>(ReadOnlySpan<T> row, int shortestRun, Span<byte> packets)
        where T : unmanaged, IEquatable<T>
    {
        int at = 0;
        int x = 0;
        while (x < row.Length)
        {
            int run = RunAt(row, x, LongestPacket);
            if (run >= shortestRun)
            {
                packets[at++] = (byte)(0x80 | (run - 1));
                MemoryMarshal.Write(packets[at..], row[x]);
                at += Unsafe.SizeOf<T>();
                x += run;
                continue;
            }

            int end = x + 1;
            while (end < row.Length && end - x < LongestPacket && RunAt(row, end, shortestRun) < shortestRun)
                end++;
            packets[at++] = (byte)(end - x - 1);
            ReadOnlySpan<byte> raw = MemoryMarshal.AsBytes(row[x..end]);
            raw.CopyTo(packets[at..]);
            at += raw.Length;
            x = end;
        }
        return at;
    }

    // How many pixels from x on equal the pixel at x, itself included, counted up to limit.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int RunAt<T>(ReadOnlySpan<T> row, int x, int limit)
        where T : unmanaged, IEquatable<T>
    {
        T pixel = row[x];
        int run = 1;
        while (run < limit && x + run < row.Length && row[x + run].Equals(pixel))
            run++;
        return run;
    }

    // The 18-byte header, with no image id, and the colour map.
    private static byte[] Head(int width, int height, TgaKind kind, TgaEncoderOptions options, in ColourMap map)
    {
        int type = kind switch
        {
            TgaKind.ColorMapped8 => 1,
            TgaKind.Gray8 or TgaKind.GrayAlpha16 => 3,
            _ => 2,
        };
        var head = new byte[TgaHeader.Bytes + map.Entries.Length];
        head[1] = (byte)(map.Bits == 0 ? 0 : 1);
        head[2] = (byte)(options.Rle ? type + 8 : type);
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(5), (ushort)map.Count);
        head[7] = (byte)map.Bits;
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(12), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(14), (ushort)height);
        head[16] = (byte)(PixelBytes(kind) * 8);
        // The low four bits count the alpha bits of a pixel. A 16-bit colour has none, its sixteenth bit being
        // unused, and neither has an index into a map, whatever the map's entries hold.
        bool alpha = kind is TgaKind.TrueColor32 or TgaKind.GrayAlpha16;
        head[17] = (byte)((options.BottomUp ? 0 : TopDown) | (alpha ? AlphaBits : 0));
        map.Entries.CopyTo(head, TgaHeader.Bytes);
        return head;
    }

    // The version 2 footer, behind an extension area when extensionOffset, the area's place in the file, is not 0.
    // The area's fields are empty but its size and its attributes type.
    private static byte[] Tail(uint extensionOffset)
    {
        int area = extensionOffset == 0 ? 0 : ExtensionBytes;
        var tail = new byte[area + FooterBytes];
        if (area > 0)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(tail, ExtensionBytes);
            tail[AttributesAt] = StraightAlpha;
            BinaryPrimitives.WriteUInt32LittleEndian(tail.AsSpan(area), extensionOffset);
        }
        "TRUEVISION-XFILE.\0"u8.CopyTo(tail.AsSpan(area + 8));
        return tail;
    }
}
