using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using Darkraise.Imaging.Pixels;
using Darkraise.IO.Compression;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.Tiff;

// D12: one page of classic little-endian TIFF in chunky strips of about 256 KiB before compression: the header, the
// directory with its values and the metadata of D13, then the strips. Gray and RGB of 8 or 16 bits a sample, with or
// without straight alpha (ExtraSamples 2); BGR is stored as RGB. LZW and Deflate take the horizontal predictor, PackBits
// packs each row alone. The file is built before the enumerator advances and written after it, so a refused encode
// writes nothing and the caller may reuse the frame's buffer as soon as a second frame is asked for.
internal static class TiffEncoder
{
    internal static readonly PixelFormat[] Formats =
    [
        PixelFormat.Gray8,
        PixelFormat.Gray16,
        PixelFormat.GrayAlpha8,
        PixelFormat.GrayAlpha16,
        PixelFormat.Rgb8,
        PixelFormat.Rgb16,
        PixelFormat.Rgba8,
        PixelFormat.Rgba16,
        PixelFormat.Bgra8,
        PixelFormat.Bgra16,
    ];

    internal const int StripBytes = 256 * 1024;

    private const ushort Short = 3;
    private const ushort Long = 4;
    private const ushort Rational = 5;
    private const int MaxPacket = 128;

    internal static void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        TiffEncoderOptions options,
        CancellationToken cancellationToken
    )
    {
        using IEnumerator<EncodeFrame> frame = frames.GetEnumerator();
        if (!frame.MoveNext())
        {
            throw new ArgumentException("There is no frame to encode.", nameof(frames));
        }

        PixelBuffer buffer = frame.Current.Buffer;
        if (Array.IndexOf(Formats, buffer.Format) < 0)
        {
            throw new ArgumentException($"TIFF encodes {string.Join(", ", Formats)}, not {buffer.Format}.", nameof(frames));
        }

        if (!Enum.IsDefined(options.Compression))
        {
            throw new ArgumentException($"{options.Compression} is not a TIFF compression.", nameof(options));
        }

        var layout = new StripLayout(buffer);
        var strips = new byte[layout.Strips][];
        var scratch = new StripScratch(layout, options.Compression);
        for (int strip = 0; strip < layout.Strips; strip++)
        {
            TiffCheckpoints.Check(TiffCheckpoint.EncodeStrip, strip, cancellationToken);
            strips[strip] = Strip(buffer, layout, strip, options.Compression, scratch);
        }

        byte[] head = Directory(buffer, layout, options, strips, nameof(frames));

        // Checked only now: the caller may reuse the first frame's buffer once the enumerator advances.
        if (frame.MoveNext())
        {
            throw new ArgumentException("TIFF encodes a single frame.", nameof(frames));
        }

        // Advancing the frames can run caller code after the last strip's check.
        cancellationToken.ThrowIfCancellationRequested();
        output.Write(head);
        foreach (byte[] strip in strips)
        {
            output.Write(strip);
        }
    }

    // The header and the directory with its values, laid out before the strips, which follow it in order.
    private static byte[] Directory(
        PixelBuffer buffer,
        StripLayout layout,
        TiffEncoderOptions options,
        byte[][] strips,
        string framesName
    )
    {
        PixelFormat format = buffer.Format;
        bool alpha = format.AlphaMode != AlphaMode.None;
        var writer = new TiffIfdWriter(littleEndian: true);
        TiffIfdBuilder ifd = writer.AddIfd();
        ifd.Add(TiffTags.ImageWidth, Long, [(ulong)buffer.Width]);
        ifd.Add(TiffTags.ImageLength, Long, [(ulong)buffer.Height]);
        ifd.Add(TiffTags.BitsPerSample, Short, [.. Enumerable.Repeat((ulong)layout.Bits, layout.Samples)]);
        ifd.Add(TiffTags.Compression, Short, [CompressionCode(options.Compression)]);
        ifd.Add(TiffTags.Photometric, Short, [format.ColorModel == ColorModel.Gray ? 1UL : 2UL]);
        ifd.Add(TiffTags.StripOffsets, Long, new ulong[strips.Length]);
        if (buffer.Orientation != 1)
        {
            ifd.Add(TiffTags.Orientation, Short, [(ulong)buffer.Orientation]);
        }

        ifd.Add(TiffTags.SamplesPerPixel, Short, [(ulong)layout.Samples]);
        ifd.Add(TiffTags.RowsPerStrip, Long, [(ulong)layout.RowsPerStrip]);
        ifd.Add(TiffTags.StripByteCounts, Long, [.. strips.Select(strip => (ulong)strip.Length)]);
        ifd.Add(TiffTags.PlanarConfiguration, Short, [1]);
        if (Predicted(options.Compression))
        {
            ifd.Add(TiffTags.Predictor, Short, [2]);
        }

        if (alpha)
        {
            ifd.Add(TiffTags.ExtraSamples, Short, [2]);
        }

        TiffMetadataWriter.Add(ifd, options.Metadata);

        // The EXIF block's resolution wins; without it the file says 96 dpi, as WIC writes.
        if (!ifd.Has(TiffTags.XResolution))
        {
            ifd.AddRationals(TiffTags.XResolution, Rational, [(96, 1)]);
        }

        if (!ifd.Has(TiffTags.YResolution))
        {
            ifd.AddRationals(TiffTags.YResolution, Rational, [(96, 1)]);
        }

        if (!ifd.Has(TiffTags.ResolutionUnit))
        {
            ifd.Add(TiffTags.ResolutionUnit, Short, [2]);
        }

        TiffLayout placed;
        try
        {
            placed = writer.Layout(8);
        }
        catch (InvalidOperationException e)
        {
            // Nothing is pinned, so the layout fails only when the directory and its values pass 4 GiB.
            throw new ArgumentException("The metadata does not fit the 4 GiB a TIFF file can hold.", nameof(options), e);
        }

        long total = placed.TotalSize;
        var offsets = new ulong[strips.Length];
        for (int i = 0; i < strips.Length; i++)
        {
            offsets[i] = (ulong)total;
            total += strips[i].Length;
        }

        if (total > uint.MaxValue)
        {
            throw new ArgumentException(
                $"The image and its metadata take {total} bytes, more than the 4 GiB a TIFF file can hold.",
                framesName
            );
        }

        writer.SetValues(TiffTags.StripOffsets, offsets);
        var head = new byte[placed.TotalSize];
        writer.WriteTo(head, withHeader: true);
        return head;
    }

    private static ulong CompressionCode(TiffCompression compression) =>
        compression switch
        {
            TiffCompression.None => 1,
            TiffCompression.Lzw => 5,
            TiffCompression.Zip => 8,
            _ => 32773,
        };

    private static bool Predicted(TiffCompression compression) => compression is TiffCompression.Lzw or TiffCompression.Zip;

    // One strip's rows as stored, then compressed into the scratch output, which every strip reuses.
    private static byte[] Strip(
        PixelBuffer buffer,
        StripLayout layout,
        int strip,
        TiffCompression compression,
        StripScratch scratch
    )
    {
        int first = strip * layout.RowsPerStrip;
        int rows = Math.Min(layout.RowsPerStrip, buffer.Height - first);
        byte[] row = scratch.Row;
        switch (compression)
        {
            case TiffCompression.None:
            {
                var stored = new byte[(long)rows * layout.RowBytes];
                for (int y = 0; y < rows; y++)
                {
                    StoredRow(buffer, layout, first + y, stored.AsSpan(y * layout.RowBytes, layout.RowBytes));
                }

                return stored;
            }
            case TiffCompression.PackBits:
            {
                ArrayBufferWriter<byte> packed = scratch.Output!;
                packed.ResetWrittenCount();
                for (int y = 0; y < rows; y++)
                {
                    StoredRow(buffer, layout, first + y, row);
                    PackBits(row, packed);
                }

                return packed.WrittenSpan.ToArray();
            }
            case TiffCompression.Lzw:
            {
                ArrayBufferWriter<byte> lzw = scratch.Output!;
                lzw.ResetWrittenCount();
                var encoder = new LzwEncoder(LzwOptions.Tiff, lzw);
                for (int y = 0; y < rows; y++)
                {
                    StoredRow(buffer, layout, first + y, row);
                    Difference(row, layout);
                    encoder.Encode(row);
                }

                encoder.Finish();
                return lzw.WrittenSpan.ToArray();
            }
            default:
            {
                MemoryStream deflated = scratch.Deflated!;
                deflated.SetLength(0);
                using (var zlib = new ZLibStream(deflated, CompressionLevel.Optimal, leaveOpen: true))
                {
                    for (int y = 0; y < rows; y++)
                    {
                        StoredRow(buffer, layout, first + y, row);
                        Difference(row, layout);
                        zlib.Write(row);
                    }
                }

                return deflated.ToArray();
            }
        }
    }

    // A row as the file stores it: samples in RGB order, 16-bit ones little-endian.
    private static void StoredRow(PixelBuffer buffer, StripLayout layout, int y, Span<byte> stored)
    {
        ReadOnlySpan<byte> pixels = buffer.GetRow(0, y)[..layout.RowBytes];
        pixels.CopyTo(stored);
        int bytes = layout.Bits / 8;
        if (bytes == 2 && !BitConverter.IsLittleEndian)
        {
            for (int i = 0; i < stored.Length; i += 2)
            {
                stored.Slice(i, 2).Reverse();
            }
        }

        if (buffer.Format.ChannelOrder == ChannelOrder.Bgr)
        {
            int pixel = layout.Samples * bytes;
            for (int i = 0; i < stored.Length; i += pixel)
            {
                for (int b = 0; b < bytes; b++)
                {
                    (stored[i + b], stored[i + (2 * bytes) + b]) = (stored[i + (2 * bytes) + b], stored[i + b]);
                }
            }
        }
    }

    // The horizontal predictor (2): each sample less the same sample of the pixel before it, modulo its width.
    private static void Difference(Span<byte> row, StripLayout layout)
    {
        int samples = layout.Samples;
        if (layout.Bits == 8)
        {
            for (int i = row.Length - 1; i >= samples; i--)
            {
                row[i] = (byte)(row[i] - row[i - samples]);
            }

            return;
        }

        for (int i = (row.Length / 2) - 1; i >= samples; i--)
        {
            ushort difference = (ushort)(
                BinaryPrimitives.ReadUInt16LittleEndian(row[(i * 2)..])
                - BinaryPrimitives.ReadUInt16LittleEndian(row[((i - samples) * 2)..])
            );
            BinaryPrimitives.WriteUInt16LittleEndian(row[(i * 2)..], difference);
        }
    }

    // PackBits as Apple's TechNote 1023 defines it: a run of three or more equal bytes is one replicate packet, and a
    // run of two stays inside the literal around it, which splitting would only lengthen. Packets hold at most 128 bytes.
    private static void PackBits(ReadOnlySpan<byte> row, ArrayBufferWriter<byte> output)
    {
        int i = 0;
        while (i < row.Length)
        {
            int end = Math.Min(row.Length, i + MaxPacket);
            int run = i + 1;
            while (run < end && row[run] == row[i])
            {
                run++;
            }

            if (run - i >= 3)
            {
                Span<byte> packet = output.GetSpan(2);
                packet[0] = (byte)(257 - (run - i));
                packet[1] = row[i];
                output.Advance(2);
                i = run;
                continue;
            }

            int start = i;
            while (i < row.Length && i - start < MaxPacket && !StartsRepeat(row, i))
            {
                i++;
            }

            int count = i - start;
            Span<byte> literal = output.GetSpan(count + 1);
            literal[0] = (byte)(count - 1);
            row.Slice(start, count).CopyTo(literal[1..]);
            output.Advance(count + 1);
        }
    }

    private static bool StartsRepeat(ReadOnlySpan<byte> row, int at) =>
        at + 2 < row.Length && row[at] == row[at + 1] && row[at] == row[at + 2];

    // One stored row, and an output that holds the largest strip's worst case, so no strip regrows or discards a buffer.
    // PackBits adds a header byte to each literal of at most 128 bytes, and a replicate packet is shorter than its run.
    // An LZW code of at most 12 bits stands for one byte or more, beside the first Clear, a Clear each 3,836 codes and
    // the end code. zlib-ng's deflateBound for any level is an eighth over the input, plus its blocks and wrapper.
    private sealed class StripScratch
    {
        public StripScratch(StripLayout layout, TiffCompression compression)
        {
            Row = new byte[layout.RowBytes];
            long stored = (long)layout.RowsPerStrip * layout.RowBytes;
            switch (compression)
            {
                case TiffCompression.PackBits:
                    long literals = (layout.RowBytes + MaxPacket - 1) / MaxPacket;
                    Output = new ArrayBufferWriter<byte>(Capacity(stored + (layout.RowsPerStrip * literals)));
                    break;
                case TiffCompression.Lzw:
                    long codes = stored + (stored / 3836) + 3;
                    Output = new ArrayBufferWriter<byte>(Capacity(((codes * 12) + 7) / 8));
                    break;
                case TiffCompression.Zip:
                    Deflated = new MemoryStream(Capacity(stored + (stored / 8) + 64));
                    break;
            }
        }

        public byte[] Row { get; }

        public ArrayBufferWriter<byte>? Output { get; }

        public MemoryStream? Deflated { get; }

        // Capped at the largest array: a strip that compresses past it fails as it grows, as before.
        private static int Capacity(long bytes) => (int)Math.Min(bytes, Array.MaxLength);
    }

    // The page's samples, the bytes of one stored row and the rows of a strip: as many as about 256 KiB holds, at least
    // one and at most the image's height.
    private readonly struct StripLayout
    {
        public StripLayout(PixelBuffer buffer)
        {
            Samples = buffer.Format.ChannelCount;
            Bits = buffer.Format.SampleType == SampleType.UInt16 ? 16 : 8;
            long rowBytes = (long)buffer.Width * Samples * (Bits / 8);
            RowBytes = checked((int)rowBytes);
            RowsPerStrip = (int)Math.Clamp(StripBytes / rowBytes, 1, buffer.Height);
            Strips = (buffer.Height + RowsPerStrip - 1) / RowsPerStrip;
        }

        public int Samples { get; }

        public int Bits { get; }

        public int RowBytes { get; }

        public int RowsPerStrip { get; }

        public int Strips { get; }
    }
}
