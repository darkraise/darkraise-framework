using Darkraise.Imaging.Codecs;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Vp9.Encoding;

/// <summary>What a frame is, as whoever plans the frames of a video says it.</summary>
internal sealed record Vp9FramePlan
{
    /// <summary>Whether it needs no other.</summary>
    internal bool IsKey { get; init; }

    /// <summary>Whether it is shown at once.</summary>
    internal bool IsShown { get; init; } = true;

    /// <summary>The places of the pictures it is made from.</summary>
    internal (int First, int Second, int Third) References { get; init; }

    /// <summary>Whether each of these is shown later than it.</summary>
    internal (bool First, bool Second, bool Third) IsLater { get; init; }

    /// <summary>Vectors into these that were found before, for squares of 16 x 16 pixels, in pixels; null where there are none.</summary>
    internal (Vector[]? First, Vector[]? Second, Vector[]? Third) Guesses { get; init; }

    /// <summary>In which places its picture is kept, as bits.</summary>
    internal int Kept { get; init; }

    /// <summary>Which of the four sets of odds it takes and changes.</summary>
    internal int Odds { get; init; }

    /// <summary>How coarse its values are, from 0 to 255.</summary>
    internal int Step { get; init; }
}

/// <summary>Encodes the frames of a video of VP9.</summary>
internal sealed class Vp9FrameEncoder
{
    private const int Kept = 8;

    private readonly Vp9Frame _frame = new();
    private readonly Vp9Odds[] _odds = [new(), new(), new(), new()];
    private readonly Vp9Reference?[] _kept = new Vp9Reference?[Kept];
    private readonly PaddedPlane?[] _padded = new PaddedPlane?[Kept];
    private readonly Vp9Costs _costs = new();
    private readonly Vp9OddsWriter _oddsWriter = new();
    private readonly BoolWriter _tile = new();
    private readonly PicturePool<ushort> _pool;
    private readonly Vp9Levels _levels;
    private readonly Vp9TileWriter _writer;
    private readonly Vp9SearchDepth _depth;
    private readonly CicpColour? _color;
    private readonly int _threads;
    private readonly int _width;
    private readonly int _height;
    private readonly ushort[] _unsmoothed;
    private bool _wasShown;

    internal Vp9FrameEncoder(int width, int height, Vp9Format format, CicpColour? color, Vp9SearchDepth depth, int threads)
    {
        (_width, _height, _color, _depth, _threads) = (width, height, color, depth, threads);
        Vp9Header header = _frame.Header;
        (header.Width, header.Height, header.Format, header.Color) = (width, height, format, color);
        _frame.SetGrid(header.Columns, header.Rows);
        (Size, Size2) = SizesOf(width, height);
        _pool = new PicturePool<ushort>(Size, Size2, Size2);
        _unsmoothed = new ushort[Size.Width * Size.Height + 64];
        _levels = new Vp9Levels(Size.Width / 64, Size.Height / 64);
        _writer = new Vp9TileWriter(_frame, _levels);
    }

    /// <summary>How large the planes are that a frame is encoded from.</summary>
    internal (int Width, int Height) Size { get; }

    internal (int Width, int Height) Size2 { get; }

    /// <summary>The picture that a decoder makes of the last frame.</summary>
    internal Vp9Reference Made { get; private set; } = null!;

    /// <summary>Tells how large the planes of a frame are that is encoded: whole squares of 64 x 64 pixels.</summary>
    internal static ((int Width, int Height) Bright, (int Width, int Height) Colour) SizesOf(int width, int height)
    {
        (int Width, int Height) size = (width + 63 & ~63, height + 63 & ~63);
        return (size, (size.Width / 2, size.Height / 2));
    }

    /// <summary>Encodes a frame.</summary>
    /// <param name="source">What it is to look like; beyond the picture its last samples are repeated.</param>
    /// <param name="plan">What it is.</param>
    internal byte[] Encode(Picture<ushort> source, Vp9FramePlan plan)
    {
        Vp9Header header = _frame.Header;
        Prepare(plan);
        _frame.Odds.CopyFrom(_odds[header.Odds]);
        _frame.Prepare();
        _costs.Prepare(_frame);
        _frame.HasTraces = !header.WasKey && !header.IsKey && _wasShown;
        Picture<ushort> picture = _pool.Take();
        _frame.Picture = picture;
        Search(source, plan);
        KeepTraces();
        Smooth(source);
        byte[] data = Write();
        _writer.Counts.Learn(_frame.Odds, _odds[header.Odds], header, _frame.Modes);
        _odds[header.Odds].CopyFrom(_frame.Odds);
        Keep(new Vp9Reference(picture, _width, _height, header.Format, _color));
        picture.Release();
        _wasShown = header.IsShown;
        _frame.Grid.KeepTraces();
        return data;
    }

    private void Prepare(Vp9FramePlan plan)
    {
        Vp9Header header = _frame.Header;
        (header.WasKey, header.IsKey, header.IsShown) = (header.IsKey, plan.IsKey, plan.IsShown);
        (header.KeepsOdds, header.Learns, header.Odds) = (true, true, plan.Odds);
        header.Kept = plan.IsKey ? 0xFF : plan.Kept;
        if (plan.IsKey)
        {
            header.Forget();
            foreach (Vp9Odds odds in _odds)
                odds.Begin();
        }
        else
        {
            (header.References[0], header.References[1], header.References[2]) = plan.References;
            (header.IsLater[1], header.IsLater[2], header.IsLater[3]) = plan.IsLater;
        }

        header.Step = plan.Step;
        header.HasLevelChanges = true;
        header.HasFinePrecision = plan.Step < 128;
        header.Filter = Vp9Header.ChosenFilter;
        // The smallest level with two columns of tiles has 480 x 256 pixels or more.
        int tiles = _width * _height > 122_880 ? _width / 640 : 0;
        header.TileColumns = Math.Clamp(tiles, header.TileLimits.Least, Math.Min(header.TileLimits.Most, 2));
        Vp9FrameModes modes = _frame.Modes;
        modes.Transform = Vp9Header.ChosenTransform;
        modes.SetPairs(header.IsLater);
        modes.Pairs = modes.CanHavePairs && !plan.IsKey ? Vp9Pairs.Some : Vp9Pairs.None;
        for (int i = 0; i < 3; i++)
            _frame.References[i + 1] = plan.IsKey ? null : _kept[header.References[i]];
    }

    /// <summary>The sizes of the steps between values.</summary>
    internal static ReadOnlySpan<short> StepsOf(int depth) => depth == 8 ? Vp9Tables.Ac8 : Vp9Tables.Ac10;

    /// <summary>Finds the first step that is as large.</summary>
    internal static int StepOf(double size, int depth)
    {
        // The first is for pictures that are kept exactly, with transforms of their own.
        int step = 1;
        ReadOnlySpan<short> steps = StepsOf(depth);
        while (step < 255 && steps[step] < size)
            step++;
        return step;
    }

    private void Keep(Vp9Reference made)
    {
        Made = made;
        PaddedPlane? padded = null;
        for (int i = 0; i < Kept; i++)
        {
            if ((_frame.Header.Kept >> i & 1) == 0)
                continue;
            if (padded is null)
            {
                padded = new PaddedPlane(_width, _height);
                padded.CopyFrom(made.Picture.Planes[0], made.Picture.Sizes[0].Width);
            }

            made.Picture.Keep();
            _kept[i]?.Picture.Release();
            (_kept[i], _padded[i]) = (made, padded);
        }
    }

    // A square needs those to its left, above it, and above and to the right. So one row follows the other at a distance.
    private void Search(Picture<ushort> source, Vp9FramePlan plan)
    {
        Vp9Header header = _frame.Header;
        var shared = new Vp9FrameSearch(_frame, source, _levels, _costs, _depth);
        for (int i = 0; i < 3 && !plan.IsKey; i++)
            shared.References[i + 1] = _padded[header.References[i]];
        (shared.Guesses[1], shared.Guesses[2], shared.Guesses[3]) = plan.Guesses;
        int rows = (header.Rows + 7) / 8,
            columns = (header.Columns + 7) / 8;
        RowsInTurn.Run(
            rows,
            columns,
            0,
            _threads,
            () => new Vp9BlockSearch(shared),
            (search, row, column) =>
            {
                int tile = header.TileOf(8 * column);
                if (8 * column == header.BorderOf(tile))
                    search.BeginRow(8 * column, header.BorderOf(tile + 1));
                search.Search(8 * row, 8 * column);
            }
        );
    }

    private void KeepTraces()
    {
        Vp9Grid grid = _frame.Grid;
        for (int i = 0; i < grid.Places.Length; i++)
        {
            ref readonly Vp9Block block = ref grid.Blocks[grid.Places[i]];
            grid.Traces[i] = new Vp9Grid.Trace(block.FirstVector, block.SecondVector, block.First, block.Second);
        }
    }

    // Finds how strongly the edges are smoothed, by what comes nearest to the source, and smooths them.
    private void Smooth(Picture<ushort> source)
    {
        Vp9Header header = _frame.Header;
        if (header.IsLossless)
        {
            header.Level = 0;
            return;
        }

        Picture<ushort> picture = _frame.Picture;
        int depth = header.Format.Depth;
        // About what a step needs, found by libvpx (vp9_picklpf.c).
        int guess = (int)((StepsOf(depth)[header.Step] >> depth - 8) * 0.079 + 3.9) - (header.IsKey ? 4 : 0);
        guess = Math.Clamp(guess, 0, 63);
        if (_depth.SearchesLevels)
        {
            picture.Planes[0].CopyTo(_unsmoothed.AsSpan());
            Span<double> errors = stackalloc double[64];
            errors.Clear();
            for (int step = guess < 16 ? 4 : 8; step > 0; step /= 2)
            {
                int middle = guess;
                double least = Try(middle, errors);
                foreach (int level in (ReadOnlySpan<int>)[middle - step, middle + step])
                {
                    if (level is >= 0 and < 64 && Try(level, errors) < least)
                        (least, guess) = (errors[level], level);
                }
            }
        }

        SetLevel(guess);
        if (guess > 0)
            Vp9EdgeFilter.Smooth(_frame, Vp9Frame.Planes, _threads);

        double Try(int level, Span<double> errors)
        {
            if (errors[level] > 0)
                return errors[level];
            SetLevel(level);
            if (level > 0)
                Vp9EdgeFilter.Smooth(_frame, 1, _threads);
            errors[level] = 1 + ErrorOf(source, picture);
            _unsmoothed.CopyTo(picture.Planes[0].AsSpan());
            return errors[level];
        }

        void SetLevel(int level)
        {
            header.Level = level;
            _frame.Prepare();
            Vp9Grid grid = _frame.Grid;
            for (int i = 0; i < grid.Places.Length; i++)
            {
                if (grid.Places[i] == i)
                    grid.Blocks[i].Level = (byte)_frame.LevelOf(grid.Blocks[i]);
            }
        }
    }

    private long ErrorOf(Picture<ushort> source, Picture<ushort> picture)
    {
        int stride = picture.Sizes[0].Width,
            rows = picture.Sizes[0].Height / 64;
        var sums = new long[rows];
        Parallel.For(
            0,
            rows,
            new ParallelOptions { MaxDegreeOfParallelism = _threads },
            row =>
            {
                int height = Math.Min(64, _height - 64 * row);
                for (int column = 0; column < _width; column += 64)
                {
                    int at = 64 * row * stride + column,
                        width = Math.Min(64, _width - column) + 15 & ~15;
                    sums[row] += SampleMatch.Squares(
                        source.Planes[0].AsSpan(at),
                        stride,
                        picture.Planes[0].AsSpan(at),
                        stride,
                        width,
                        height
                    );
                }
            }
        );
        return sums.Sum();
    }

    private byte[] Write()
    {
        Vp9Header header = _frame.Header;
        int tiles = 1 << header.TileColumns;
        _writer.Counts.Clear();
        for (int i = 0; i < tiles; i++)
            _writer.Count(header.BorderOf(i), header.BorderOf(i + 1));
        ReadOnlySpan<byte> odds = _oddsWriter.Write(_frame, _writer.Counts);
        header.OddsLength = odds.Length;
        // Writing counts again.
        _writer.Counts.Clear();
        var data = new List<byte>(Vp9HeaderWriter.Write(header));
        data.AddRange(odds);
        Span<byte> length = stackalloc byte[4];
        for (int i = 0; i < tiles; i++)
        {
            _writer.Write(_tile, header.BorderOf(i), header.BorderOf(i + 1));
            if (i < tiles - 1)
            {
                System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, _tile.Written.Length);
                data.AddRange(length);
            }

            data.AddRange(_tile.Written);
        }

        return [.. data];
    }
}
