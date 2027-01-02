using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Filters;
using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Av1.Encoding;

/// <summary>Encodes the pictures of a video of AV1.</summary>
internal sealed class Av1VideoFrameEncoder
{
    private const int Side = 16;

    private readonly Kept?[] _kept = new Kept?[FrameHeader.RefFrames];
    private readonly Av1StreamWriter _stream;
    private readonly Av1SearchDepth _depth;
    private readonly int _width;
    private readonly int _height;

    internal Av1VideoFrameEncoder(
        int width,
        int height,
        int depth,
        CicpColour? color,
        double rate,
        Av1SearchDepth search,
        int bitRate = 0
    )
    {
        (_width, _height, _depth) = (width, height, search);
        _stream = new Av1StreamWriter(width, height, depth, color, rate, bitRate);
        Size = SizeOf(width, height);
    }

    /// <summary>How large the planes are that a picture is encoded from: whole squares of 64 x 64 pixels.</summary>
    internal (int Width, int Height) Size { get; }

    internal static (int Width, int Height) SizeOf(int width, int height) => (width + 63 & ~63, height + 63 & ~63);

    internal Av1StreamWriter Stream => _stream;

    /// <summary>The picture in a place, as a decoder makes it.</summary>
    internal Av1Picture MadeIn(int place) => _kept[place]!.Frame.Picture;

    /// <summary>Settles what a picture is made from, and gives what encodes it with so many threads when those are encoded.</summary>
    /// <param name="source">What it is to look like; beyond the picture its last samples are repeated.</param>
    /// <param name="plan">What it is.</param>
    internal Func<int, byte[]> Plan(Picture<ushort> source, Av1FramePlan plan)
    {
        FrameHeader header = _stream.Begin(plan);
        Kept[] from = plan.IsKey ? [] : [.. plan.References.Select(place => _kept[place]!)];
        var own = new Kept();
        for (int i = 0; i < _kept.Length; i++)
        {
            if ((header.RefreshFrameFlags >> i & 1) != 0)
                _kept[i] = own;
        }

        return threads => Encode(source, plan, header, from, own, threads);
    }

    private byte[] Encode(Picture<ushort> source, Av1FramePlan plan, FrameHeader header, Kept[] from, Kept own, int threads)
    {
        int depth = _stream.Sequence.BitDepth;
        FrameReferences? references = null;
        if (!plan.IsKey)
        {
            DecodedFrame[] frames = [.. from.Select(one => one.Frame)];
            references = new FrameReferences(_stream.Sequence, header, frames, null);
        }

        FrameContext odds =
            plan.Odds == FrameHeader.PrimaryRefNone ? DefaultCdfs.Create(plan.Step) : from[plan.Odds].Frame.Context;
        var shared = new Av1FrameSearch(_stream.Sequence, header, references, odds)
        {
            Source = source,
            Planes =
            [
                new Av1Plane(Size.Width, Size.Height, depth),
                new Av1Plane(Size.Width / 2, Size.Height / 2, depth),
                new Av1Plane(Size.Width / 2, Size.Height / 2, depth),
            ],
            Depth = _depth,
        };
        if (!plan.IsKey)
        {
            // The nearest on both sides, and then the others.
            int count = 0;
            foreach (int i in (ReadOnlySpan<int>)[0, 4, 1, 5, 2, 6, 3])
            {
                Kept kept = from[i];
                if (count == _depth.Pictures || Array.IndexOf(shared.Pictures, kept.Padded) >= 0)
                    continue;
                (shared.Pictures[i + 1], shared.Guesses[i + 1]) = (kept.Padded, plan.Guesses[i]);
                count++;
            }
        }

        Search(shared, threads);
        (CdefParams? directions, Av1Picture made) = Smooth(shared, threads);
        header.CdefBits = directions?.Bits ?? 0;
        (byte[][] tiles, FrameContext end) = Write(shared, directions, threads);
        own.Frame = new DecodedFrame(made, header, end, shared.Around.Motion, null);
        if (header.RefreshFrameFlags != 0)
        {
            own.Padded = new PaddedPlane(_width, _height);
            own.Padded.CopyFrom(made.Y.Samples, made.Y.Width);
        }

        return _stream.End(plan, header, directions, tiles);
    }

    // A square needs those to its left, above it, and above and to the right. So one row follows the other at a distance.
    private void Search(Av1FrameSearch shared, int threads)
    {
        FrameHeader header = shared.Header;
        TileLayout tiles = _stream.Tiles;
        RowsInTurn.Run(
            Size.Height / 64,
            Size.Width / 64,
            1,
            threads,
            () => new Av1BlockSearch(shared),
            (search, row, column) =>
            {
                (row, column) = (row * Side, column * Side);
                int tileRow = tiles.Rows - 1;
                while (tiles.MiRowStarts[tileRow] > row)
                    tileRow--;
                // Nothing counts from the tile above, whose last row may still be searched further to the right.
                if (row == tiles.MiRowStarts[tileRow])
                {
                    shared.Around.ClearAbove(column, Side);
                    for (int plane = 0; plane < shared.AboveValues.Length; plane++)
                    {
                        int shift = plane > 0 ? 1 : 0;
                        Array.Clear(shared.AboveValues[plane], column >> shift, Side >> shift);
                    }
                }

                int tile = Array.IndexOf(tiles.MiColStarts, column);
                if (tile >= 0 && column < header.MiCols)
                    search.BeginRow(
                        tiles.MiRowStarts[tileRow],
                        column,
                        Math.Min(tiles.MiRowStarts[tileRow + 1], header.MiRows),
                        Math.Min(tiles.MiColStarts[tile + 1], header.MiCols)
                    );
                search.Search(row, column);
            }
        );
    }

    // Smooths the edges between blocks, and then what lies along edges in the picture.
    private (CdefParams? Directions, Av1Picture Made) Smooth(Av1FrameSearch shared, int threads)
    {
        FrameHeader header = shared.Header;
        int depth = _stream.Sequence.BitDepth;
        var coded = new Av1Plane[3];
        for (int i = 0; i < coded.Length; i++)
            coded[i] = Crop(shared.Planes[i], header.MiCols * 4 >> (i > 0 ? 1 : 0), header.MiRows * 4 >> (i > 0 ? 1 : 0));
        int[] widths = [_width, _width + 1 >> 1, _width + 1 >> 1],
            heights = [_height, _height + 1 >> 1, _height + 1 >> 1];
        DeblockGrid grid = MakeGrid(shared);
        LoopFilterLevels levels = FindLevels(shared, coded, grid, threads) with { HasNoDeltas = true };
        header.LoopFilterLevel = [levels.Luma0, levels.Luma1, levels.U, levels.V];
        Deblock.Apply(coded, widths, heights, grid, levels, 1, 1, default, threads);
        CdefParams directions = FindDirections(shared, coded);
        bool isSmoothed = directions.Bits > 0 || directions.Strengths[0] > 0 || directions.UvStrengths[0] > 0;
        if (isSmoothed)
            Cdef.Apply(coded, 1, 1, directions, IsEmpty, header.MiRows, header.MiCols, depth, default, threads);
        var made = new Av1Picture(
            Crop(coded[0], widths[0], heights[0]),
            Crop(coded[1], widths[1], heights[1]),
            Crop(coded[2], widths[2], heights[2]),
            Av1ChromaLayout.Y420
        );
        return (isSmoothed ? directions : null, made);

        bool IsEmpty(int row, int column) => shared.Around.Block(row, column)!.Mode.Skip;
    }

    private CdefParams FindDirections(Av1FrameSearch shared, Av1Plane[] coded)
    {
        FrameHeader header = shared.Header;
        int depth = _stream.Sequence.BitDepth;
        if (!_depth.SearchesLevels)
            return CdefSearch.FromQ(
                header.BaseQIdx,
                depth,
                (header.MiRows + 15 >> 4) * (header.MiCols + 15 >> 4),
                header.IsInter
            );
        var source = new Av1Plane[3];
        for (int i = 0; i < source.Length; i++)
            source[i] = Crop(shared.Source.Planes[i], shared.Source.Sizes[i].Width, coded[i].Width, coded[i].Height, depth);
        // It counts errors as if samples had 8 bits.
        double step = (Quantizer.AcStep(header.BaseQIdx, depth) >> depth - 8) / 8.0;
        return CdefSearch.Search(
            source,
            coded,
            1,
            1,
            (row, column) => shared.Around.Block(row, column)!.Mode.Skip,
            header.MiRows,
            header.MiCols,
            depth,
            header.BaseQIdx,
            (int)Math.Min(0.08 * step * step * 2048, int.MaxValue),
            default
        );
    }

    // Finds how strongly the edges are smoothed in each plane, by what comes nearest to the source.
    private LoopFilterLevels FindLevels(Av1FrameSearch shared, Av1Plane[] coded, DeblockGrid grid, int threads)
    {
        FrameHeader header = shared.Header;
        int depth = _stream.Sequence.BitDepth;
        // About what a step needs, found by libvpx (vp9_picklpf.c).
        int guess = (int)((Quantizer.AcStep(header.BaseQIdx, depth) >> depth - 8) * 0.079 + 3.9) - (header.IsInter ? 0 : 4);
        guess = Math.Clamp(guess, 0, 63);
        if (!_depth.SearchesLevels)
            return new LoopFilterLevels(guess, guess, guess, guess, 0);
        int bright = Find(0, guess);
        // Colours are smoothed only together with the brightness.
        return bright == 0 ? default : new LoopFilterLevels(bright, bright, Find(1, bright), Find(2, bright), 0);

        int Find(int plane, int level)
        {
            Span<double> errors = stackalloc double[64];
            errors.Clear();
            for (int step = level < 16 ? 4 : 8; step > 0; step /= 2)
            {
                int middle = level;
                double least = Try(plane, middle, errors);
                foreach (int other in (ReadOnlySpan<int>)[middle - step, middle + step])
                {
                    if (other is >= 0 and < 64 && Try(plane, other, errors) < least)
                        (least, level) = (errors[other], other);
                }
            }

            return level;
        }

        double Try(int plane, int level, Span<double> errors)
        {
            if (errors[level] > 0)
                return errors[level];
            Av1Plane tried = coded[plane];
            int shift = plane > 0 ? 1 : 0,
                width = _width + shift >> shift,
                height = _height + shift >> shift;
            if (level > 0)
            {
                tried = Crop(tried, tried.Width, tried.Height);
                Deblock.ApplyTo(tried, plane, width, height, grid, level, 1, 1, threads);
            }

            return errors[level] = 1 + ErrorOf(shared.Source, plane, tried, width, height, threads);
        }
    }

    private static double ErrorOf(Picture<ushort> source, int plane, Av1Plane made, int width, int height, int threads)
    {
        const int Columns = 1024;
        int rows = height + 63 >> 6,
            stride = source.Sizes[plane].Width;
        var sums = new long[rows];
        Parallel.For(
            0,
            rows,
            new ParallelOptions { MaxDegreeOfParallelism = threads },
            i =>
            {
                int whole = width & ~15,
                    first = 64 * i,
                    count = Math.Min(64, height - first);
                ReadOnlySpan<ushort> wanted = source.Planes[plane].AsSpan(first * stride),
                    own = made.Samples.AsSpan(first * made.Width);
                long sum = 0;
                // More columns at once could be more than a sum of 32 bits holds.
                for (int x = 0; x < whole; x += Columns)
                    sum += SampleMatch.Squares(wanted[x..], stride, own[x..], made.Width, Math.Min(Columns, whole - x), count);
                for (int y = 0; y < count; y++)
                {
                    for (int x = whole; x < width; x++)
                    {
                        int difference = wanted[y * stride + x] - own[y * made.Width + x];
                        sum += difference * difference;
                    }
                }

                sums[i] = sum;
            }
        );
        return sums.Sum();
    }

    private static DeblockGrid MakeGrid(Av1FrameSearch shared)
    {
        FrameHeader header = shared.Header;
        var grid = new DeblockGrid(header.MiRows, header.MiCols);
        for (int row = 0; row < header.MiRows; row++)
        {
            for (int column = 0; column < header.MiCols; )
            {
                BlockInfo block = shared.Around.Block(row, column)!;
                if (block.MiRow == row)
                    grid.Record(row, column, block.Mode.Size, block.Mode.TxSize);
                column = block.MiCol + BlockSizes.MiWidth(block.Mode.Size);
            }
        }

        return grid;
    }

    private static Av1Plane Crop(Av1Plane plane, int width, int height) =>
        Crop(plane.Samples, plane.Width, width, height, plane.BitDepth);

    private static Av1Plane Crop(ushort[] samples, int stride, int width, int height, int depth)
    {
        var cropped = new Av1Plane(width, height, depth);
        for (int row = 0; row < height; row++)
            samples.AsSpan(row * stride, width).CopyTo(cropped.Samples.AsSpan(row * width, width));
        return cropped;
    }

    private (byte[][] Tiles, FrameContext End) Write(Av1FrameSearch shared, CdefParams? directions, int threads)
    {
        FrameHeader header = shared.Header;
        TileLayout tiles = _stream.Tiles;
        var written = new byte[tiles.Count][];
        FrameContext? end = null;
        Parallel.For(
            0,
            tiles.Count,
            new ParallelOptions { MaxDegreeOfParallelism = threads },
            i =>
            {
                var writer = new Av1TileWriter(shared, directions);
                (int row, int column) = (i / tiles.Cols, i % tiles.Cols);
                written[i] = writer.Write(
                    tiles.MiRowStarts[row],
                    tiles.MiColStarts[column],
                    Math.Min(tiles.MiRowStarts[row + 1], header.MiRows),
                    Math.Min(tiles.MiColStarts[column + 1], header.MiCols)
                );
                if (i == 0)
                    end = TileDecoder.WithoutCounts(writer.Odds);
            }
        );
        return (written, end!);
    }

    // A picture that others are made from, and its brightness with more around it.
    private sealed class Kept
    {
        internal DecodedFrame Frame { get; set; } = null!;

        internal PaddedPlane Padded { get; set; } = null!;
    }
}
