using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;

namespace Darkraise.Video.Vp9;

/// <summary>Decodes the frames of a video of VP9.</summary>
/// <remarks>After vp9_decodeframe.c and vp9_decoder.c of libvpx 1.15.0 (BSD-3-Clause).</remarks>
internal sealed class Vp9FrameDecoder(VideoLimits limits, int threads)
{
    private readonly Vp9Frame _frame = new();
    private readonly Vp9Reference?[] _kept = new Vp9Reference?[8];
    private readonly Vp9Odds[] _odds = [new(), new(), new(), new()];
    private readonly List<Vp9Tile> _tiles = [];
    private readonly List<(int At, int Length)> _parts = [];
    private PicturePool<ushort>? _pool;
    private bool _isLost = true;
    private bool _wasShown;
    private (int Width, int Height) _former;

    internal bool IsKey => _frame.Header is { Shown: < 0, IsKey: true };

    /// <summary>Decodes a frame.</summary>
    /// <param name="data">What holds it.</param>
    /// <param name="shown">The picture to show, if any.</param>
    /// <returns>How many bytes the frame takes.</returns>
    /// <exception cref="MalformedFileException">The frame is damaged, or needs others that are missing.</exception>
    /// <exception cref="LimitExceededException">Its picture is over the limit.</exception>
    internal int Decode(ReadOnlySpan<byte> data, out Vp9Reference? shown)
    {
        shown = null;
        Vp9Header header = _frame.Header;
        var bits = new HeaderBits(data);
        header.Read(ref bits, _kept, limits, _isLost);
        if (header.Shown >= 0)
        {
            shown = _kept[header.Shown] ?? throw new MalformedFileException("A frame that is to be shown again is missing.");
            return bits.Bytes;
        }

        if (bits.Bytes + header.OddsLength > data.Length)
            throw new MalformedFileException("A frame ends in its odds.");
        Begin();
        _frame.SetData(data);
        var values = new BoolReader(_frame.Data, bits.Bytes, header.OddsLength);
        _frame.Odds.CopyFrom(_odds[header.Odds]);
        if (!_frame.Odds.IsSet || values.Read())
            throw new MalformedFileException("The odds of a frame are damaged.");
        _frame.Odds.Read(ref values, header, _frame.Modes);
        if (values.IsOver)
            throw new MalformedFileException("The odds of a frame are damaged.");
        _frame.HasTraces =
            !header.IsResilient
            && _former == (header.Width, header.Height)
            && !header.WasKey
            && !header.WasWithinOnly
            && _wasShown;
        _frame.Prepare();
        for (int i = 0; i < 3; i++)
            _frame.References[i + 1] = header.IsStill ? null : _kept[header.References[i]];

        Vp9Format format = header.Format;
        int width = header.Columns + 7 & ~7,
            height = header.Rows + 7 & ~7;
        (int, int) whole = (8 * width, 8 * height),
            colour = (8 * width >> (format.IsHalfWide ? 1 : 0), 8 * height >> (format.IsHalfHigh ? 1 : 0));
        if (_pool is null || _pool.Sizes[0] != whole || _pool.Sizes[1] != colour)
            _pool = new PicturePool<ushort>(whole, colour, colour);
        Picture<ushort> picture = _pool.Take();
        try
        {
            _frame.Picture = picture;
            int end = DecodeTiles(data.Length, bits.Bytes + header.OddsLength);
            if (header.Level != 0)
                Vp9EdgeFilter.Smooth(_frame, Vp9Frame.Planes, threads);
            if (header.Learns)
                Learn();
            if (header.KeepsOdds)
                _odds[header.Odds].CopyFrom(_frame.Odds);
            var made = new Vp9Reference(picture, header.Width, header.Height, format, header.Color);
            Keep(made);
            if (header.IsShown)
                shown = made;
            _isLost = false;
            _former = (header.Width, header.Height);
            _wasShown = header.IsShown;
            _frame.Grid.KeepTraces();
            if (header.HasSegments)
                _frame.Grid.KeepSegments();
            return end;
        }
        finally
        {
            picture.Release();
        }
    }

    /// <summary>Forgets all frames, so that only one goes on that needs no other.</summary>
    internal void Forget()
    {
        _isLost = true;
        for (int i = 0; i < _kept.Length; i++)
        {
            _kept[i]?.Picture.Release();
            _kept[i] = null;
        }
    }

    // Prepares what depends on the size, and what a frame without others begins anew.
    private void Begin()
    {
        Vp9Header header = _frame.Header;
        if (_frame.Grid.Columns != header.Columns || _frame.Grid.Rows != header.Rows)
            _frame.SetGrid(header.Columns, header.Rows);
        if (!header.IsFresh)
            return;
        _frame.Grid.ForgetSegments();
        if (header.IsKey || header.IsResilient || header.Reset == 3)
        {
            foreach (Vp9Odds odds in _odds)
                odds.Begin();
        }
        else if (header.Reset == 2)
        {
            _odds[header.OddsToReset].Begin();
        }
    }

    private void Keep(Vp9Reference made)
    {
        for (int i = 0; i < _kept.Length; i++)
        {
            if ((_frame.Header.Kept >> i & 1) == 0)
                continue;
            made.Picture.Keep();
            _kept[i]?.Picture.Release();
            _kept[i] = made;
        }
    }

    private int DecodeTiles(int length, int at)
    {
        Vp9Header header = _frame.Header;
        int columns = 1 << header.TileColumns,
            rows = 1 << header.TileRows;
        _parts.Clear();
        for (int i = 0; i < rows * columns; i++)
        {
            int own = length - at;
            if (i < rows * columns - 1)
            {
                if (own < 4)
                    throw new MalformedFileException("A frame ends before its tiles.");
                uint size = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(_frame.Data.AsSpan(at));
                at += 4;
                if (size > (uint)(own - 4))
                    throw new MalformedFileException("A tile of a frame is longer than the frame.");
                own = (int)size;
            }

            if (own == 0)
                throw new MalformedFileException("A tile of a frame is empty.");
            _parts.Add((at, own));
            at += own;
        }

        while (_tiles.Count < columns)
            _tiles.Add(new Vp9Tile(_frame));
        if (threads > 1 && columns > 1)
        {
            Parallel.For(0, columns, new ParallelOptions { MaxDegreeOfParallelism = threads }, DecodeColumn);
        }
        else
        {
            for (int column = 0; column < columns; column++)
                DecodeColumn(column);
        }

        for (int column = 0; column < columns; column++)
        {
            if (_tiles[column].IsDamaged)
                throw new MalformedFileException("The values of a frame are damaged.");
        }

        return at;

        void DecodeColumn(int column)
        {
            Vp9Tile tile = _tiles[column];
            tile.Begin(header.BorderOf(column), header.BorderOf(column + 1));
            for (int row = 0; row < rows; row++)
            {
                (int from, int size) = _parts[row * columns + column];
                tile.Decode(
                    from,
                    size,
                    Vp9Header.BorderOf(row, header.Rows, header.TileRows),
                    Vp9Header.BorderOf(row + 1, header.Rows, header.TileRows)
                );
            }
        }
    }

    private void Learn()
    {
        Vp9Header header = _frame.Header;
        Vp9Counts counts = _tiles[0].Counts;
        for (int i = 1; i < 1 << header.TileColumns; i++)
            counts.Add(_tiles[i].Counts);
        counts.Learn(_frame.Odds, _odds[header.Odds], header, _frame.Modes);
    }
}
