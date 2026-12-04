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
    private const int TableEntries = 256;

    // Counts LzwDecoder constructions on this thread: the seam that shows each frame is decoded once.
    [ThreadStatic]
    internal static int LzwDecodersCreated;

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
        if (frame.MinimumCodeSize < 0)
            return;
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
        while (true)
        {
            int got = source.ReadAt(pos, block);
            if (got == 0)
                return null;
            int size = block[0];
            if (size == 0)
                return $"the LZW data ends after {(long)rows.Done * frame.Width + filled} of {(long)frame.Width * frame.Height} pixels";
            int available = Math.Min(size, got - 1);
            pos += 1 + size;
            // LzwDecoder does not report the input it consumed when the row fills, so it gets one byte per call: at
            // each call it holds fewer bits than a code, so the byte is always taken.
            for (int i = 1; i <= available; i++)
            {
                LzwResult result = decoder.Decode(block.Slice(i, 1), row.AsSpan(filled));
                while (true)
                {
                    filled += result.Written;
                    if (filled == row.Length)
                    {
                        rows.Write(row);
                        filled = 0;
                        if (rows.Done == frame.Height)
                            return null;
                        if (rows.Done % RowCheckInterval == 0)
                            GifCheckpoints.Check(GifCheckpoint.FrameRows, rows.Done, cancellationToken);
                    }
                    if (result.Status == LzwStatus.OutputFull)
                    {
                        result = decoder.Decode([], row.AsSpan(filled));
                        continue;
                    }
                    if (result.Status == LzwStatus.Corrupt)
                        return $"invalid LZW code after {(long)rows.Done * frame.Width + filled} pixels";
                    if (result.Status == LzwStatus.End)
                        return $"the LZW end code comes after {(long)rows.Done * frame.Width + filled} of {(long)frame.Width * frame.Height} pixels";
                    break;
                }
            }
            if (available < size)
                return null;
        }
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
            for (int x = 0; x < target.Length; x++)
            {
                byte value = row[x];
                if (value != transparent)
                    target[x] = _colours[value];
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
