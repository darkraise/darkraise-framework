using System.Buffers.Binary;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Bmp;

// RLE8, RLE4 and OS/2 RLE24. RLE coordinates count rows from the bottom, while the sink takes rows top-down, so a
// first pass over the stream records where each band's commands start, and each band is then decoded alone: a
// stream of a few bytes may legally cover the whole declared size, whose pixels are never buffered whole (the
// compressed stream is, bounded by the input limit). A band starts zeroed, so a pixel no command paints is
// transparent. A write past the right edge is dropped. A stream that stops inside a command, or between two commands
// before the top row's last pixel, is truncated: what it painted is kept, with the whole pixels of a cut absolute run.
internal static class BmpRle
{
    internal const string CorruptCode = "bmp.corrupt-rle";

    private const int BandRows = BmpCodec.BandRows;
    private const uint Opaque = 0xFF000000u;

    private enum Step
    {
        Next,
        End,
        Cut,
        Corrupt,
    }

    // X never passes the width and Y never passes the height, so neither can overflow on a long stream: every
    // column from the width on drops its writes alike, and every row from the height on is above the top row.
    private struct Cursor
    {
        public int Pos;
        public int X;
        public int Y;
    }

    // Decode holds the whole stream while it walks the bands, so the stream is charged to the input limit here: a
    // caller of the codec alone has not passed the registry's check of the source's length.
    internal static void CheckStream(IByteSource source, in BmpHeader bmp, DecodeLimits limits)
    {
        long stored = source.Length - bmp.PixelOffset;
        long limit = Math.Min(limits.MaxInputBytes, Array.MaxLength);
        if (stored > limit)
            throw new ImageLimitExceededException($"The BMP run-length stream is {stored} bytes; the limit is {limit}.");
    }

    // Decodes the stream into the sink, band by band; the warning of a stream that is damaged, or null. The caller
    // has passed CheckStream.
    internal static DecodeWarning? Decode(IByteSource source, in BmpHeader bmp, IPixelSink sink, CancellationToken ct)
    {
        int length = checked((int)(source.Length - bmp.PixelOffset));
        byte[] stream = CodecBuffers.Rent(length);
        try
        {
            if (source.ReadAt(bmp.PixelOffset, stream.AsSpan(0, length)) < length)
                throw new MalformedFileException("The source ended before the length it reports.");
            return Decode(stream.AsSpan(0, length), in bmp, sink, ct);
        }
        finally
        {
            CodecBuffers.Return(stream);
        }
    }

    private static DecodeWarning? Decode(ReadOnlySpan<byte> data, in BmpHeader bmp, IPixelSink sink, CancellationToken ct)
    {
        int height = bmp.Height;
        int bands = (int)(((long)height + BandRows - 1) / BandRows);
        var starts = new Cursor[bands];
        var cursor = default(Cursor);
        int next = bands - 1;
        DecodeWarning? damage;
        int checkedAt = 0;
        while (true)
        {
            while (next >= 0 && cursor.Y >= BandBottom(next, height))
                starts[next--] = cursor;
            Step step = Run(data, ref cursor, in bmp, [], 0, 0);
            if (step != Step.Next)
            {
                damage = Damage(step, cursor, data.Length, in bmp);
                break;
            }
            if (cursor.Pos - checkedAt >= CodecCheckpoints.InputInterval)
            {
                CodecCheckpoints.Check(CodecCheckpoints.BmpRleScan, cursor.Pos, ct);
                checkedAt = cursor.Pos;
            }
        }
        // A band the stream never reached starts where the stream ended, and so paints nothing.
        cursor.Pos = data.Length;
        while (next >= 0)
            starts[next--] = cursor;

        int stride = bmp.Width * 4;
        byte[] band = CodecBuffers.Rent(stride * Math.Min(BandRows, height));
        try
        {
            for (int k = 0; k < bands; k++)
            {
                CodecCheckpoints.Check(CodecCheckpoints.BmpBand, (long)k * BandRows, ct);
                int rows = Math.Min(BandRows, height - (k * BandRows));
                var pixels = band.AsSpan(0, rows * stride);
                pixels.Clear();
                int bottom = BandBottom(k, height);
                int top = bottom + rows;
                var c = starts[k];
                int origin = c.Pos;
                checkedAt = origin;
                while (c.Y < top && Run(data, ref c, in bmp, pixels, bottom, top) == Step.Next)
                {
                    if (c.Pos - checkedAt >= CodecCheckpoints.InputInterval)
                    {
                        CodecCheckpoints.Check(CodecCheckpoints.BmpRleBand, c.Pos - origin, ct);
                        checkedAt = c.Pos;
                    }
                }
                sink.WriteRows(0, k * BandRows, rows, pixels, stride);
            }
        }
        finally
        {
            CodecBuffers.Return(band);
        }
        return damage;
    }

    // The warning of the step that ended the stream. A stream that stops between two commands is whole once the top
    // row's last pixel is painted or passed, whatever end codes are missing. The cursor is past the end when the
    // padding byte of the last absolute run is missing, which is a stop between two commands too.
    private static DecodeWarning? Damage(Step step, Cursor c, int streamLength, in BmpHeader bmp)
    {
        long at = bmp.PixelOffset + Math.Min(c.Pos, streamLength);
        if (step == Step.Corrupt)
            return new DecodeWarning(CorruptCode, $"a run or a delta above the top row ends the run-length data at byte {at}");
        bool whole = c.Pos >= streamLength && (c.Y >= bmp.Height || (c.Y == bmp.Height - 1 && c.X == bmp.Width));
        return step == Step.Cut && !whole
            ? new DecodeWarning(BmpCodec.TruncatedCode, $"the run-length data stops before the end of the bitmap at byte {at}")
            : null;
    }

    // The lowest RLE row of the band that holds image rows [k * BandRows, k * BandRows + BandRows).
    private static int BandBottom(int k, int height) => height - (int)Math.Min((k + 1L) * BandRows, height);

    // Runs the command at the cursor, painting only RLE rows [bottom, top) into band. End: the end-of-bitmap
    // command. Cut: the stream holds no further whole command; of a cut absolute run the pixels whose bytes are all
    // there are painted. Corrupt: a run or a delta above the top row. Each leaves the cursor at that command.
    private static Step Run(ReadOnlySpan<byte> data, ref Cursor c, in BmpHeader bmp, Span<byte> band, int bottom, int top)
    {
        int left = data.Length - c.Pos;
        if (left < 2)
            return Step.Cut;
        int count = data[c.Pos];
        int value = data[c.Pos + 1];
        int width = bmp.Width;
        BmpEncoding encoding = bmp.Encoding;
        bool aboveTheTop = c.Y >= bmp.Height;
        Span<byte> row = c.Y >= bottom && c.Y < top ? band.Slice((top - 1 - c.Y) * width * 4, width * 4) : [];
        int room = row.IsEmpty ? 0 : width - c.X;

        if (count > 0)
        {
            if (aboveTheTop)
                return Step.Corrupt;
            int size = encoding == BmpEncoding.Rle24 ? 4 : 2;
            if (left < size)
                return Step.Cut;
            int painted = Math.Min(count, room);
            if (encoding == BmpEncoding.Rle24)
            {
                uint color = (uint)value | ((uint)data[c.Pos + 2] << 8) | ((uint)data[c.Pos + 3] << 16) | Opaque;
                for (int i = 0; i < painted; i++)
                    Put(row, c.X + i, color);
            }
            else if (encoding == BmpEncoding.Rle4)
            {
                for (int i = 0; i < painted; i++)
                    Put(row, c.X + i, bmp.Palette[(i & 1) == 0 ? value >> 4 : value & 0x0F]);
            }
            else
            {
                for (int i = 0; i < painted; i++)
                    Put(row, c.X + i, bmp.Palette[value]);
            }
            c.X += Math.Min(count, width - c.X);
            c.Pos += size;
            return Step.Next;
        }

        switch (value)
        {
            case 0:
                c.X = 0;
                c.Y += aboveTheTop ? 0 : 1;
                c.Pos += 2;
                return Step.Next;
            case 1:
                return Step.End;
            case 2:
                if (aboveTheTop)
                    return Step.Corrupt;
                if (left < 4)
                    return Step.Cut;
                c.X += Math.Min(data[c.Pos + 2], width - c.X);
                c.Y += Math.Min(data[c.Pos + 3], bmp.Height - c.Y);
                c.Pos += 4;
                return Step.Next;
            default:
                if (aboveTheTop)
                    return Step.Corrupt;
                int bytes = encoding switch
                {
                    BmpEncoding.Rle24 => value * 3,
                    BmpEncoding.Rle4 => (value + 1) / 2,
                    _ => value,
                };
                ReadOnlySpan<byte> literal = data.Slice(c.Pos + 2, Math.Min(bytes, left - 2));
                // Every byte a cut RLE4 run holds gives two pixels: only the run's last byte can give one, and a
                // cut run does not hold it.
                int held = encoding switch
                {
                    _ when literal.Length == bytes => value,
                    BmpEncoding.Rle24 => literal.Length / 3,
                    BmpEncoding.Rle4 => literal.Length * 2,
                    _ => literal.Length,
                };
                int shown = Math.Min(held, room);
                for (int i = 0; i < shown; i++)
                {
                    uint color = encoding switch
                    {
                        BmpEncoding.Rle24 => literal[i * 3]
                            | ((uint)literal[(i * 3) + 1] << 8)
                            | ((uint)literal[(i * 3) + 2] << 16)
                            | Opaque,
                        BmpEncoding.Rle4 => bmp.Palette[(i & 1) == 0 ? literal[i / 2] >> 4 : literal[i / 2] & 0x0F],
                        _ => bmp.Palette[literal[i]],
                    };
                    Put(row, c.X + i, color);
                }
                if (literal.Length < bytes)
                    return Step.Cut;
                c.X += Math.Min(value, width - c.X);
                // An absolute run is padded to an even count of bytes.
                c.Pos += 2 + bytes + (bytes & 1);
                return Step.Next;
        }
    }

    private static void Put(Span<byte> row, int x, uint color) => BinaryPrimitives.WriteUInt32LittleEndian(row[(x * 4)..], color);
}
