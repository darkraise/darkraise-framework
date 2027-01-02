using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.IO;
using Darkraise.IO.Compression;

namespace Darkraise.Imaging.Codecs.Gif;

// Draws one frame's pixels onto an Rgba8 canvas: the code size check of Decision 7 (g), the LZW data fed sub-block by
// sub-block, interlace, transparency, the colour tables of rows (e) and (f) and the clipping of rows (d2) and (d3).
// Disposal and the canvas's life between frames belong to the compositor.
internal static class GifFrameDecoder
{
    internal const string CorruptFrameDataCode = "gif.corrupt-frame-data";

    private const int RowCheckInterval = 256;

    // Data that draws no row (clear codes alone) never reaches a row check, so the token is also checked per MiB fed.
    private const long DataCheckBytes = 1024 * 1024;
    private const int TableEntries = 256;
    private const int MaxCodes = 4096;

    // One input byte completes at most four codes (width 2 at code size 1), each at most 4,096 indices long.
    private const int TailBytes = 4 * MaxCodes;

    // Counts LzwDecoder constructions on this thread: the seam that shows each frame is decoded once.
    [ThreadStatic]
    internal static int LzwDecodersCreated;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void Draw(
        IByteSource source,
        GifFile file,
        int index,
        Span<byte> canvas,
        List<DecodeWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        GifFrameRecord frame = file.Frames[index];
        if (frame.MinimumCodeSize is < 1 or > 8)
        {
            warnings.Add(Corrupt(index, frame, $"LZW minimum code size {frame.MinimumCodeSize} is outside 1-8"));
            return;
        }
        // Row (d3): libnsgif counts a zero-sided frame and reads none of its data.
        if (frame.Width == 0 || frame.Height == 0)
            return;

        Span<byte> colourBytes = stackalloc byte[TableEntries * 4];
        FillColours(file, index, colourBytes);
        ReadOnlySpan<uint> colours = MemoryMarshal.Cast<byte, uint>(colourBytes);

        GifCheckpoints.Check(GifCheckpoint.FrameRows, 0, cancellationToken);
        var decoder = new LzwDecoder(LzwOptions.Gif(frame.MinimumCodeSize));
        LzwDecodersCreated++;

        var rows = new RowWriter(file, frame, canvas, colours);
        var row = new byte[frame.Width];
        int filled = 0;
        string? damage = Decode(source, frame, decoder, ref rows, row, ref filled, cancellationToken);
        // Row (h): every index produced before the data stopped is drawn, the last row's too.
        if (filled > 0)
            rows.Write(row.AsSpan(0, filled));
        if (damage is not null)
            warnings.Add(Corrupt(index, frame, damage));
    }

    // Feeds the sub-blocks until the region is full, the data ends or the LZW stream does; returns the damage to
    // report, or null, leaving the indices of a row not yet full in row[..filled]. The input ending inside the data is
    // silent: the walk already reported gif.truncated.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static string? Decode(
        IByteSource source,
        GifFrameRecord frame,
        LzwDecoder decoder,
        ref RowWriter rows,
        byte[] row,
        ref int filled,
        CancellationToken cancellationToken
    )
    {
        Span<byte> block = stackalloc byte[256];
        long pos = frame.FirstSubBlockOffset;
        long nextCheck = pos + DataCheckBytes;
        while (true)
        {
            if (pos >= nextCheck)
            {
                GifCheckpoints.Check(GifCheckpoint.FrameRows, rows.Done, cancellationToken);
                nextCheck = pos + DataCheckBytes;
            }
            int got = source.ReadAt(pos, block);
            if (got == 0)
                return null;
            int size = block[0];
            if (size == 0)
                return $"the LZW data ends after {Drawn(rows, frame, filled)} of {(long)frame.Width * frame.Height} pixels";
            // Row (m): the bytes of a final sub-block the input cuts short are not decoded.
            if (got - 1 < size)
                return null;
            pos += 1 + size;
            bool last = !Readable(source, pos);
            if (
                Feed(
                    frame,
                    decoder,
                    block.Slice(1, last ? size - 1 : size),
                    ref rows,
                    row,
                    ref filled,
                    out string? damage,
                    cancellationToken
                )
            )
                return damage;
            if (
                last
                && FeedLast(
                    source,
                    frame,
                    decoder,
                    block.Slice(size, 1),
                    pos,
                    ref rows,
                    row,
                    ref filled,
                    out damage,
                    cancellationToken
                )
            )
                return damage;
        }
    }

    // Feeds the bytes, drawing their indices; true when the frame stops, with the damage to report or null.
    private static bool Feed(
        GifFrameRecord frame,
        LzwDecoder decoder,
        scoped ReadOnlySpan<byte> input,
        ref RowWriter rows,
        byte[] row,
        ref int filled,
        out string? damage,
        CancellationToken cancellationToken
    )
    {
        damage = null;
        while (true)
        {
            LzwResult result = decoder.Decode(input, row.AsSpan(filled));
            input = input[decoder.Consumed..];
            filled += result.Written;
            if (filled == row.Length && Commit(ref rows, row, ref filled, frame, cancellationToken))
                return true;
            if (result.Status == LzwStatus.OutputFull)
                continue;
            damage = Damage(result.Status, rows, frame, filled);
            return damage is not null;
        }
    }

    // The last byte of a sub-block libnsgif's reader cannot move past. lzw__read_code asks for the byte holding the
    // bit after a code, from the next sub-block when the code ends on this one's last bit, so it drops such a code
    // when no readable sub-block follows (row (m)). The byte's indices are held back until the replay says whether
    // its last code ends there; a byte that holds an end or invalid code needs no replay, as nothing follows it.
    private static bool FeedLast(
        IByteSource source,
        GifFrameRecord frame,
        LzwDecoder decoder,
        scoped ReadOnlySpan<byte> input,
        long end,
        ref RowWriter rows,
        byte[] row,
        ref int filled,
        out string? damage,
        CancellationToken cancellationToken
    )
    {
        damage = null;
        byte[] tail = CodecBuffers.Rent(TailBytes);
        try
        {
            LzwResult result = decoder.Decode(input, tail.AsSpan(0, TailBytes));
            int count = result.Written;
            while (result.Status == LzwStatus.OutputFull)
            {
                result = decoder.Decode([], tail.AsSpan(count, TailBytes - count));
                count += result.Written;
            }
            if (result.Status == LzwStatus.InputExhausted)
                count -= DroppedTail(source, frame, end, rows.Done, cancellationToken);
            for (int at = 0; at < count; )
            {
                int n = Math.Min(count - at, row.Length - filled);
                tail.AsSpan(at, n).CopyTo(row.AsSpan(filled));
                filled += n;
                at += n;
                if (filled == row.Length && Commit(ref rows, row, ref filled, frame, cancellationToken))
                    return true;
            }
            damage = Damage(result.Status, rows, frame, filled);
            return damage is not null;
        }
        finally
        {
            CodecBuffers.Return(tail);
        }
    }

    // Writes a full row; true when it was the region's last.
    private static bool Commit(
        ref RowWriter rows,
        byte[] row,
        ref int filled,
        GifFrameRecord frame,
        CancellationToken cancellationToken
    )
    {
        rows.Write(row);
        filled = 0;
        if (rows.Done == frame.Height)
            return true;
        if (rows.Done % RowCheckInterval == 0)
            GifCheckpoints.Check(GifCheckpoint.FrameRows, rows.Done, cancellationToken);
        return false;
    }

    private static string? Damage(LzwStatus status, in RowWriter rows, GifFrameRecord frame, int filled) =>
        status switch
        {
            LzwStatus.Corrupt => $"invalid LZW code after {Drawn(rows, frame, filled)} pixels",
            LzwStatus.End =>
                $"the LZW end code comes after {Drawn(rows, frame, filled)} of {(long)frame.Width * frame.Height} pixels",
            _ => null,
        };

    private static long Drawn(in RowWriter rows, GifFrameRecord frame, int filled) => ((long)rows.Done * frame.Width) + filled;

    // libnsgif's lzw__block_advance: a sub-block is readable when it is present in full and is not the terminator.
    private static bool Readable(IByteSource source, long pos)
    {
        Span<byte> size = stackalloc byte[1];
        return source.ReadAt(pos, size) == 1 && size[0] != 0 && pos + size[0] < source.Length;
    }

    // Replays the frame's codes up to end, keeping only bit positions and string lengths, and returns the index count
    // of the last code when it ends on end's last bit, else 0. Only a frame whose data stops without an end code
    // comes here, so a well-formed file never pays for the replay.
    private static int DroppedTail(
        IByteSource source,
        GifFrameRecord frame,
        long end,
        int rowsDone,
        CancellationToken cancellationToken
    )
    {
        int minimum = frame.MinimumCodeSize;
        int clear = 1 << minimum;
        Span<short> lengths = stackalloc short[MaxCodes];
        lengths[..clear].Fill(1);
        Span<byte> block = stackalloc byte[256];
        int width = minimum + 1;
        int next = clear + 2;
        int previous = -1;
        int lastLength = 0;
        int bits = 0;
        ulong accumulator = 0;
        long nextCheck = frame.FirstSubBlockOffset + DataCheckBytes;
        for (long pos = frame.FirstSubBlockOffset; pos < end; pos += 1 + block[0])
        {
            if (pos >= nextCheck)
            {
                GifCheckpoints.Check(GifCheckpoint.FrameRows, rowsDone, cancellationToken);
                nextCheck = pos + DataCheckBytes;
            }
            source.ReadAt(pos, block);
            for (int i = 1; i <= block[0]; i++)
            {
                accumulator |= (ulong)block[i] << bits;
                bits += 8;
                while (bits >= width)
                {
                    int code = (int)(accumulator & ((1UL << width) - 1));
                    accumulator >>= width;
                    bits -= width;
                    if (code == clear)
                    {
                        width = minimum + 1;
                        next = clear + 2;
                        previous = -1;
                        lastLength = 0;
                        continue;
                    }
                    if (code == clear + 1 || code > next || (code == next && previous < 0))
                        return 0;
                    lastLength = code < next ? lengths[code] : lengths[previous] + 1;
                    if (previous >= 0 && next < MaxCodes)
                    {
                        lengths[next] = (short)(lengths[previous] + 1);
                        next++;
                        if (next >= 1 << width && width < 12)
                            width++;
                    }
                    previous = code;
                }
            }
        }
        return bits == 0 ? lastLength : 0;
    }

    // Rows (e) and (f): libnsgif reads tables into two 256-entry arrays that start (0, 0, 0, 0). The global array holds
    // the global table, or with none the default black and white entries; the local array is shared by every frame,
    // each local table written over the earlier ones, so its entries past this frame's table are the latest earlier
    // frame's that covered them.
    private static void FillColours(GifFile file, int index, Span<byte> colours)
    {
        colours.Clear();
        byte[]? local = file.Frames[index].LocalTable;
        if (local is null)
        {
            if (file.GlobalTable is { } global)
            {
                WriteTable(global, 0, colours);
            }
            else
            {
                colours[3] = 255;
                colours[4..8].Fill(255);
            }
            return;
        }
        WriteTable(local, 0, colours);
        int covered = local.Length / 3;
        for (int k = index - 1; k >= 0 && covered < TableEntries; k--)
        {
            if (file.Frames[k].LocalTable is { } earlier && earlier.Length / 3 > covered)
            {
                WriteTable(earlier, covered, colours);
                covered = earlier.Length / 3;
            }
        }
    }

    private static void WriteTable(byte[] table, int from, Span<byte> colours)
    {
        for (int i = from; i < table.Length / 3; i++)
        {
            colours[i * 4] = table[i * 3];
            colours[i * 4 + 1] = table[i * 3 + 1];
            colours[i * 4 + 2] = table[i * 3 + 2];
            colours[i * 4 + 3] = 255;
        }
    }

    private static DecodeWarning Corrupt(int index, GifFrameRecord frame, string detail) =>
        new(CorruptFrameDataCode, $"frame {index}, image descriptor at byte {frame.DescriptorOffset}: {detail}");

    // Places decoded rows on the canvas in display order, clipped to it (row (d2)), skipping the transparent index.
    private ref struct RowWriter(GifFile file, GifFrameRecord frame, Span<byte> canvas, ReadOnlySpan<uint> colours)
    {
        private readonly Span<uint> _canvas = MemoryMarshal.Cast<byte, uint>(canvas);
        private readonly ReadOnlySpan<uint> _colours = colours;
        private readonly int _visible = Math.Max(0, Math.Min(frame.Width, file.CanvasWidth - frame.X));

        public int Done { get; private set; }

        public void Write(ReadOnlySpan<byte> row)
        {
            int y = frame.Y + DisplayRow(Done++);
            if (y >= file.CanvasHeight || _visible == 0)
                return;
            Span<uint> target = _canvas.Slice(y * file.CanvasWidth + frame.X, Math.Min(_visible, row.Length));
            int transparent = frame.TransparentIndex;
            ReadOnlySpan<uint> colours = _colours[..TableEntries];
            row = row[..target.Length];
            if (transparent is < 0 or >= TableEntries)
            {
                for (int x = 0; x < target.Length; x++)
                    target[x] = colours[row[x]];
                return;
            }
            for (int x = 0; x < target.Length; x++)
            {
                byte value = row[x];
                if (value != transparent)
                    target[x] = colours[value];
            }
        }

        // The display row of the n-th row in the data: sequential, or the four passes 0, 8, ...; 4, 12, ...;
        // 2, 6, ...; 1, 3, ...
        private readonly int DisplayRow(int n)
        {
            if (!frame.Interlaced)
                return n;
            int height = frame.Height;
            int first = (height + 7) / 8;
            if (n < first)
                return n * 8;
            n -= first;
            int second = (height + 3) / 8;
            if (n < second)
                return 4 + n * 8;
            n -= second;
            int third = (height + 1) / 4;
            if (n < third)
                return 2 + n * 4;
            return 1 + (n - third) * 2;
        }
    }
}
