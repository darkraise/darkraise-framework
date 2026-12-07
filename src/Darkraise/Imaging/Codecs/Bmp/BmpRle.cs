using System.Buffers.Binary;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Bmp;

// RLE8, RLE4 and OS/2 RLE24. RLE coordinates count rows from the bottom, while the sink takes rows top-down, so a
// first pass over the stream records where each band's commands start, and each band is then decoded alone: a
// stream of a few bytes may legally cover the whole declared size, whose pixels are never buffered whole (the
// compressed stream is, bounded by the input limit). A band starts zeroed, so a pixel no command paints is
// transparent. A write past the right edge is dropped, and a stream that ends early stops where it ends.
internal static class BmpRle
{
    internal const string CorruptCode = "bmp.corrupt-rle";

    private const int BandRows = BmpCodec.BandRows;
    private const uint Opaque = 0xFF000000u;

    private enum Step
    {
        Next,
        End,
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

    // Decodes the stream into the sink, band by band; the warning of a stream that is damaged, or null.
    internal static DecodeWarning? Decode(IByteSource source, in BmpHeader bmp, IPixelSink sink, CancellationToken ct)
    {
        int length = (int)Math.Min(source.Length - bmp.PixelOffset, Array.MaxLength);
        byte[] stream = CodecBuffers.Rent(length);
        try
        {
            int read = source.ReadAt(bmp.PixelOffset, stream.AsSpan(0, length));
            int corruptAt = Decode(stream.AsSpan(0, read), in bmp, sink, ct);
            return corruptAt < 0
                ? null
                : new DecodeWarning(
                    CorruptCode,
                    $"a run or a delta above the top row ends the run-length data at byte {bmp.PixelOffset + corruptAt}"
                );
        }
        finally
        {
            CodecBuffers.Return(stream);
        }
    }

    // Returns the stream offset of the run or delta met above the top row, or -1 when there is none.
    private static int Decode(ReadOnlySpan<byte> data, in BmpHeader bmp, IPixelSink sink, CancellationToken ct)
    {
        int height = bmp.Height;
        int bands = (int)(((long)height + BandRows - 1) / BandRows);
        var starts = new Cursor[bands];
        var cursor = default(Cursor);
        int next = bands - 1;
        int corruptAt = -1;
        int checkedAt = 0;
        while (true)
        {
            while (next >= 0 && cursor.Y >= BandBottom(next, height))
                starts[next--] = cursor;
            Step step = Run(data, ref cursor, in bmp, [], 0, 0);
            if (step != Step.Next)
            {
                if (step == Step.Corrupt)
                    corruptAt = cursor.Pos;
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
        return corruptAt;
    }

    // The lowest RLE row of the band that holds image rows [k * BandRows, k * BandRows + BandRows).
    private static int BandBottom(int k, int height) => height - (int)Math.Min((k + 1L) * BandRows, height);

    // Runs the command at the cursor, painting only RLE rows [bottom, top) into band. End: the end-of-bitmap
    // command, or the stream holds no further whole command. Corrupt: a run or a delta above the top row. Either
    // leaves the cursor at that command.
    private static Step Run(ReadOnlySpan<byte> data, ref Cursor c, in BmpHeader bmp, Span<byte> band, int bottom, int top)
    {
        int left = data.Length - c.Pos;
        if (left < 2)
            return Step.End;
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
                return Step.End;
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
                    return Step.End;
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
                if (left - 2 < bytes)
                    return Step.End;
                ReadOnlySpan<byte> literal = data.Slice(c.Pos + 2, bytes);
                int shown = Math.Min(value, room);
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
                c.X += Math.Min(value, width - c.X);
                // An absolute run is padded to an even count of bytes.
                c.Pos += 2 + bytes + (bytes & 1);
                return Step.Next;
        }
    }

    private static void Put(Span<byte> row, int x, uint color) => BinaryPrimitives.WriteUInt32LittleEndian(row[(x * 4)..], color);
}
