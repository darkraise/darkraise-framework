using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.WebP;

namespace Darkraise.Video.Vp8;

/// <summary>Decodes the frames of VP8 after RFC 6386, with the kernels of the WebP decoder.</summary>
/// <remarks>After decodeframe.c, detokenize.c and vp8_loopfilter.c of libvpx 1.15.0 (BSD-3-Clause).</remarks>
internal sealed class Vp8FrameDecoder
{
    private const int Parts = Vp8Modes.Parts,
        AllParts = 24,
        Second = 24,
        Bps = Vp8Dsp.Bps;

    // Where the samples of a block are made: the brightness, and below it the two colours beside each other, with room for what
    // stands above and to the left.
    private const int LightAt = Bps + 8,
        FirstColourAt = LightAt + 17 * Bps,
        SecondColourAt = FirstColourAt + 16;

    private readonly Vp8Motion _motion = new();
    private readonly byte[] _block = new byte[27 * Bps + 32];
    private readonly short[] _values = new short[16 * (AllParts + 1)];
    private readonly byte[] _ends = new byte[AllParts + 1];
    private readonly byte[] _left = new byte[9];

    // By a picture's number: none, the last, the golden and the alternative one.
    private readonly Picture<byte>?[] _pictures = new Picture<byte>?[4];
    private PicturePool<byte>? _pool;
    private Picture<byte>? _made;
    private Vp8Modes? _modes;
    private byte[] _above = [];
    private int _columns;
    private int _rows;

    internal Vp8Header Header { get; } = new();

    /// <summary>The picture that was decoded.</summary>
    internal Picture? Picture => _made;

    /// <summary>Decodes a frame; false when it is damaged, and then those behind it cannot be decoded up to a key frame.</summary>
    /// <param name="data">What holds the frame.</param>
    /// <param name="length">How long it is.</param>
    internal bool TryDecode(byte[] data, int length)
    {
        if (!Header.TryRead(data, length, out BoolReader bits))
            return false;
        int columns = (Header.Width + 15) / 16,
            rows = (Header.Height + 15) / 16;
        if (_modes is null || columns != _columns || rows != _rows)
        {
            (_columns, _rows, _modes) = (columns, rows, new Vp8Modes(columns, rows));
            _above = new byte[9 * columns];
            Forget();
            _pool = new PicturePool<byte>((16 * columns, 16 * rows), (8 * columns, 8 * rows), (8 * columns, 8 * rows));
        }

        if (!Header.IsKey && Array.IndexOf(_pictures, null, 1) >= 0)
            return false;
        _modes.Read(ref bits, Header);
        if (bits.IsOver)
            return false;
        Replace(ref _made, _pool!.Take());
        _made!.Release();
        Picture<byte> picture = _made;
        _motion.IsBilinear = Header.IsBilinear;
        Array.Clear(_above);
        for (int row = 0; row < rows; row++)
        {
            ref BoolReader part = ref Header.Parts[row % Header.Parts.Length];
            BoolReader values = part;
            Array.Clear(_left);
            for (int column = 0; column < columns; column++)
                Make(ref values, picture, column, row);
            if (values.IsOver)
                return false;
            part = values;
            // The row above is not needed any more as it was before its edges were smoothed.
            if (Header.Level != 0 && row > 0)
                Smooth(picture, row - 1);
        }

        if (Header.Level != 0)
            Smooth(picture, rows - 1);
        Update(picture);
        Header.Finish();
        return true;
    }

    internal void Forget()
    {
        for (int i = 1; i < _pictures.Length; i++)
            Replace(ref _pictures[i], null);
        Replace(ref _made, null);
    }

    private static void Replace(ref Picture<byte>? picture, Picture<byte>? other)
    {
        other?.Keep();
        picture?.Release();
        picture = other;
    }

    private void Update(Picture<byte> made)
    {
        const int Last = 1,
            Golden = 2,
            Alternative = 3;
        if (Header.ToAlternative is 1 or 2)
            Replace(ref _pictures[Alternative], _pictures[Header.ToAlternative == 1 ? Last : Golden]);
        if (Header.ToGolden is 1 or 2)
            Replace(ref _pictures[Golden], _pictures[Header.ToGolden == 1 ? Last : Alternative]);
        if (Header.IsGolden)
            Replace(ref _pictures[Golden], made);
        if (Header.IsAlternative)
            Replace(ref _pictures[Alternative], made);
        if (Header.IsLast)
            Replace(ref _pictures[Last], made);
    }

    private void Make(ref BoolReader bits, Picture<byte> picture, int column, int row)
    {
        int place = _modes!.PlaceOf(column, row);
        ref Vp8Modes.Block block = ref _modes.At(place);
        if (block.IsEmpty)
        {
            // What says of parts beside others whether they have values stays for the one of the brightness as a whole.
            _above.AsSpan(9 * column, block.HasParts ? 8 : 9).Clear();
            _left.AsSpan(0, block.HasParts ? 8 : 9).Clear();
        }
        else
        {
            block.IsEmpty = !ReadValues(ref bits, column, block.HasParts, Header.Steps[block.Segment]);
        }

        bool isWithin = block.Reference == 0;
        if (isWithin)
        {
            Surround(picture, column, row);
            Vp8Dsp.PredChroma8(ModeAt(block.ColourMode, column, row), _block, FirstColourAt);
            Vp8Dsp.PredChroma8(ModeAt(block.ColourMode, column, row), _block, SecondColourAt);
        }
        else
        {
            Move(_pictures[block.Reference]!, block, place, column, row);
        }

        if (isWithin && block.HasParts)
        {
            MakeParts(place, block.IsEmpty);
        }
        else
        {
            if (isWithin)
                Vp8Dsp.PredLuma16(ModeAt(block.Mode, column, row), _block, LightAt);
            for (int i = 0; !block.IsEmpty && i < Parts; i++)
                Add(i, LightAt + i / 4 * 4 * Bps + i % 4 * 4);
        }

        for (int i = 0; !block.IsEmpty && i < 8; i++)
            Add(Parts + i, (i < 4 ? FirstColourAt : SecondColourAt) + i % 4 / 2 * 4 * Bps + i % 2 * 4);
        if (!block.IsEmpty)
            Array.Clear(_values);
        Store(LightAt, picture.Planes[0], picture.Sizes[0].Width, 16 * column, 16 * row, 16);
        Store(FirstColourAt, picture.Planes[1], picture.Sizes[0].Width / 2, 8 * column, 8 * row, 8);
        Store(SecondColourAt, picture.Planes[2], picture.Sizes[0].Width / 2, 8 * column, 8 * row, 8);
    }

    private void Store(int from, byte[] plane, int stride, int x, int y, int size)
    {
        for (int i = 0; i < size; i++)
            _block.AsSpan(from + i * Bps, size).CopyTo(plane.AsSpan((y + i) * stride + x));
    }

    private void Add(int part, int at)
    {
        ReadOnlySpan<short> values = _values.AsSpan(16 * part, 16);
        if (_ends[part] > 1)
            Vp8Dsp.Transform(values, _block, at);
        else if (values[0] != 0)
            Vp8Dsp.TransformDc(values, _block, at);
    }

    // The mean is made of what there is above and to the left.
    private static int ModeAt(int mode, int column, int row) =>
        mode != Vp8Decoder.DcPred ? mode
        : row == 0
            ? column == 0 ? 6
                : 4
        : column == 0 ? 5
        : mode;

    // Takes the samples above and to the left. Outside of the picture they are 127 and 129.
    private void Surround(Picture<byte> picture, int column, int row)
    {
        const byte Above = 127,
            Left = 129;
        for (int plane = 0; plane < 3; plane++)
        {
            int at = plane == 0 ? LightAt
                : plane == 1 ? FirstColourAt
                : SecondColourAt,
                size = plane == 0 ? 16 : 8,
                more = plane == 0 ? 4 : 0,
                stride = plane == 0 ? picture.Sizes[0].Width : picture.Sizes[0].Width / 2,
                from = row * size * stride + column * size;
            ReadOnlySpan<byte> samples = picture.Planes[plane];
            Span<byte> above = _block.AsSpan(at - Bps, size + more);
            if (row == 0)
            {
                above.Fill(Above);
            }
            else
            {
                samples.Slice(from - stride, size).CopyTo(above);
                if (more != 0 && column + 1 < _columns)
                    samples.Slice(from - stride + size, more).CopyTo(above[size..]);
                else
                    above[size..].Fill(above[size - 1]);
            }

            _block[at - Bps - 1] =
                row == 0 ? Above
                : column == 0 ? Left
                : samples[from - stride - 1];
            for (int i = 0; i < size; i++)
                _block[at + i * Bps - 1] = column == 0 ? Left : samples[from + i * stride - 1];
        }
    }

    private void MakeParts(int place, bool isEmpty)
    {
        ReadOnlySpan<byte> modes = _modes!.PartModes.AsSpan(place * Parts, Parts);
        // To the right above the lower parts there is nothing yet, and what is above the block serves for them too.
        for (int i = 1; i < 4; i++)
            _block.AsSpan(LightAt - Bps + 16, 4).CopyTo(_block.AsSpan(LightAt - Bps + 16 + 4 * i * Bps));
        for (int i = 0; i < Parts; i++)
        {
            int at = LightAt + i / 4 * 4 * Bps + i % 4 * 4;
            Vp8Dsp.PredLuma4(modes[i], _block, at);
            if (!isEmpty)
                Add(i, at);
        }
    }

    private void Move(Picture<byte> from, in Vp8Modes.Block block, int place, int column, int row)
    {
        // How far beyond the picture a movement still makes a difference, and where it is put when it goes farther.
        Reach reach = new(-(column * 128), (_columns - 1 - column) * 128, -(row * 128), (_rows - 1 - row) * 128);
        int x = 16 * column,
            y = 16 * row,
            width = from.Sizes[0].Width,
            height = from.Sizes[0].Height;
        if (!block.HasParts)
        {
            Vector vector = block.IsFar ? reach.Limit(block.Vector) : block.Vector;
            _motion.Copy(from.Planes[0], width, height, x, y, vector, _block, LightAt, Bps, 16, 16);
            vector = new Vector(Halve(vector.X), Halve(vector.Y));
            CopyColours(vector, 0, 0, 8);
            return;
        }

        ReadOnlySpan<Vector> vectors = _modes!.VectorsOf(place);
        int size = block.HasSmallParts ? 4 : 8;
        for (int i = 0; i < 16; i += size)
        {
            for (int j = 0; j < 16; j += size)
            {
                Vector vector = vectors[i + j / 4];
                if (block.IsFar)
                    vector = reach.Limit(vector);
                _motion.Copy(from.Planes[0], width, height, x + j, y + i, vector, _block, LightAt + i * Bps + j, Bps, size, size);
            }
        }

        for (int i = 0; i < 4; i++)
        {
            int part = i / 2 * 8 + i % 2 * 2;
            Vector first = vectors[part],
                second = vectors[part + 1],
                third = vectors[part + 4],
                fourth = vectors[part + 5];
            Vector vector = new(Mean(first.X + second.X + third.X + fourth.X), Mean(first.Y + second.Y + third.Y + fourth.Y));
            if (block.IsFar)
                vector = reach.LimitColour(vector);
            CopyColours(vector, i % 2 * 4, i / 2 * 4, 4);
        }

        // The colours have half as many samples, so that the same number stands for half of the way.
        short Halve(int way) => (short)(((short)(way + (way < 0 ? -1 : 1)) / 2) & (Header.IsWhole ? ~7 : ~0));

        short Mean(int sum) => (short)((sum + (sum < 0 ? -4 : 4)) / 8 & (Header.IsWhole ? ~7 : ~0));

        void CopyColours(Vector vector, int right, int down, int size)
        {
            for (int i = 1; i < 3; i++)
            {
                _motion.Copy(
                    from.Planes[i],
                    width / 2,
                    height / 2,
                    x / 2 + right,
                    y / 2 + down,
                    vector,
                    _block,
                    (i == 1 ? FirstColourAt : SecondColourAt) + down * Bps + right,
                    Bps,
                    size,
                    size
                );
            }
        }
    }

    // Reads the values of a block; false when there are none.
    private bool ReadValues(ref BoolReader source, int column, bool hasParts, in Vp8QuantMatrix steps)
    {
        BoolReader bits = source;
        Span<byte> above = _above.AsSpan(9 * column, 9),
            left = _left;
        ReadOnlySpan<byte> odds = Header.Now.Values;
        bool isAny = false;
        int first = 0,
            kind = 3;
        if (!hasParts)
        {
            Span<short> means = _values.AsSpan(16 * Second, 16);
            int end = ReadPart(ref bits, odds, 1, above[8] + left[8], 0, steps.Y2Dc, steps.Y2Ac, means);
            above[8] = left[8] = (byte)(end > 0 ? 1 : 0);
            isAny = end > 0;
            SpreadMeans(means, end > 1);
            (first, kind) = (1, 0);
        }

        for (int i = 0; i < AllParts; i++)
        {
            bool isColour = i >= Parts;
            int place = i - Parts,
                aboveAt = isColour ? 4 + place / 4 * 2 + place % 2 : i % 4,
                leftAt = isColour ? 4 + place / 4 * 2 + place % 4 / 2 : i / 4;
            Span<short> values = _values.AsSpan(16 * i, 16);
            int end = isColour
                ? ReadPart(ref bits, odds, 2, above[aboveAt] + left[leftAt], 0, steps.UvDc, steps.UvAc, values)
                : ReadPart(ref bits, odds, kind, above[aboveAt] + left[leftAt], first, steps.Y1Dc, steps.Y1Ac, values);
            above[aboveAt] = left[leftAt] = (byte)(end > 0 ? 1 : 0);
            isAny |= end > 0;
            _ends[i] = (byte)end;
        }

        source = bits;
        return isAny;
    }

    // Reads the values of a part, and tells where they end; 0 when there are none.
    private static int ReadPart(
        ref BoolReader bits,
        ReadOnlySpan<byte> odds,
        int kind,
        int context,
        int at,
        int firstStep,
        int step,
        Span<short> values
    )
    {
        const int PerPlace = 11,
            PerBand = 3 * PerPlace;
        odds = odds.Slice(kind * 8 * PerBand, 8 * PerBand);
        ReadOnlySpan<byte> bands = Vp8Tables.Bands,
            order = Vp8Tables.Zigzag;
        int place = bands[at] * PerBand + context * PerPlace;
        if (!bits.Read(odds[place]))
            return 0;
        while (true)
        {
            at++;
            int next = bands[at] * PerBand;
            if (!bits.Read(odds[place + 1]))
            {
                if (at == 16)
                    return 16;
                place = next;
                continue;
            }

            int value = 1;
            if (bits.Read(odds[place + 2]))
            {
                value = ReadLarge(ref bits, odds.Slice(place, PerPlace));
                next += PerPlace;
            }

            place = next + PerPlace;
            value *= at == 1 ? firstStep : step;
            values[order[at - 1]] = (short)(bits.Read() ? -value : value);
            if (at == 16 || !bits.Read(odds[place]))
                return at;
        }
    }

    private static int ReadLarge(ref BoolReader bits, ReadOnlySpan<byte> odds)
    {
        if (!bits.Read(odds[3]))
            return !bits.Read(odds[4]) ? 2 : 3 + One(ref bits, odds[5]);
        if (!bits.Read(odds[6]))
        {
            if (!bits.Read(odds[7]))
                return 5 + One(ref bits, 159);
            int two = 2 * One(ref bits, 165);
            return 7 + two + One(ref bits, 145);
        }

        int kind = 2 * One(ref bits, odds[8]);
        kind += One(ref bits, odds[9 + kind / 2]);
        int value = 0;
        foreach (
            byte zero in kind switch
            {
                0 => Vp8Tables.Cat3,
                1 => Vp8Tables.Cat4,
                2 => Vp8Tables.Cat5,
                _ => Vp8Tables.Cat6,
            }
        )
        {
            if (zero != 0)
                value = 2 * value + One(ref bits, zero);
        }

        return value + 3 + (8 << kind);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int One(ref BoolReader bits, int zero) => bits.Read(zero) ? 1 : 0;

    // The means of the parts are values of their own, which are put where each part has its mean.
    private void SpreadMeans(ReadOnlySpan<short> means, bool hasMore)
    {
        if (!hasMore)
        {
            for (int i = 0; i < Parts; i++)
                _values[16 * i] = (short)(means[0] + 3 >> 3);
            return;
        }

        Span<int> columns = stackalloc int[16];
        for (int i = 0; i < 4; i++)
        {
            int outer = means[i] + means[12 + i],
                inner = means[4 + i] + means[8 + i],
                innerLess = means[4 + i] - means[8 + i],
                outerLess = means[i] - means[12 + i];
            (columns[i], columns[4 + i], columns[8 + i], columns[12 + i]) = (
                outer + inner,
                outerLess + innerLess,
                outer - inner,
                outerLess - innerLess
            );
        }

        for (int i = 0; i < 4; i++)
        {
            ReadOnlySpan<int> row = columns.Slice(4 * i, 4);
            int outer = row[0] + row[3] + 3,
                inner = row[1] + row[2],
                innerLess = row[1] - row[2],
                outerLess = row[0] - row[3] + 3,
                to = 64 * i;
            _values[to] = (short)(outer + inner >> 3);
            _values[to + 16] = (short)(outerLess + innerLess >> 3);
            _values[to + 32] = (short)(outer - inner >> 3);
            _values[to + 48] = (short)(outerLess - innerLess >> 3);
        }
    }

    // Smooths the edges of a row of blocks, and of their parts.
    private void Smooth(Picture<byte> picture, int row)
    {
        int stride = picture.Sizes[0].Width,
            half = stride / 2,
            sharpness = Header.Sharpness;
        (byte[] light, byte[] blue, byte[] red) = (picture.Planes[0], picture.Planes[1], picture.Planes[2]);
        for (int column = 0; column < _columns; column++)
        {
            ref readonly Vp8Modes.Block block = ref _modes!.At(_modes.PlaceOf(column, row));
            int mode = block.Reference != 0 ? block.Mode
                : block.HasParts ? 0
                : 1,
                level = Header.LevelOf(block.Segment, block.Reference, mode);
            if (level == 0)
                continue;
            int inner =
                level
                >> (
                    sharpness > 4 ? 2
                    : sharpness > 0 ? 1
                    : 0
                );
            if (sharpness > 0)
                inner = Math.Min(inner, 9 - sharpness);
            inner = Math.Max(inner, 1);
            int limit = 2 * level + inner,
                outer = limit + 4,
                at = 16 * (row * stride + column),
                colour = 8 * (row * half + column),
                sudden = level >= 40
                    ? Header.IsKey
                        ? 2
                        : 3
                    : level >= 20
                        ? Header.IsKey
                            ? 1
                            : 2
                        : level >= 15
                            ? 1
                            : 0;
            bool hasInner = block.HasParts || !block.IsEmpty;
            if (Header.IsFilterSimple)
            {
                if (column > 0)
                    Vp8Dsp.SimpleHFilter16(light, at, stride, outer);
                if (hasInner)
                    Vp8Dsp.SimpleHFilter16i(light, at, stride, limit);
                if (row > 0)
                    Vp8Dsp.SimpleVFilter16(light, at, stride, outer);
                if (hasInner)
                    Vp8Dsp.SimpleVFilter16i(light, at, stride, limit);
                continue;
            }

            if (column > 0)
            {
                Vp8Dsp.HFilter16(light, at, stride, outer, inner, sudden);
                Vp8Dsp.HFilter8(blue, colour, half, outer, inner, sudden);
                Vp8Dsp.HFilter8(red, colour, half, outer, inner, sudden);
            }

            if (hasInner)
            {
                Vp8Dsp.HFilter16i(light, at, stride, limit, inner, sudden);
                Vp8Dsp.HFilter8i(blue, colour, half, limit, inner, sudden);
                Vp8Dsp.HFilter8i(red, colour, half, limit, inner, sudden);
            }

            if (row > 0)
            {
                Vp8Dsp.VFilter16(light, at, stride, outer, inner, sudden);
                Vp8Dsp.VFilter8(blue, colour, half, outer, inner, sudden);
                Vp8Dsp.VFilter8(red, colour, half, outer, inner, sudden);
            }

            if (hasInner)
            {
                Vp8Dsp.VFilter16i(light, at, stride, limit, inner, sudden);
                Vp8Dsp.VFilter8i(blue, colour, half, limit, inner, sudden);
                Vp8Dsp.VFilter8i(red, colour, half, limit, inner, sudden);
            }
        }
    }

    // How far a block may go past each edge, in eighths of a pixel. Farther out all is the same, but not what the colours make of it.
    private readonly record struct Reach(int Left, int Right, int Top, int Bottom)
    {
        private const int Before = 19 * 8,
            Behind = 18 * 8,
            To = 16 * 8;

        internal Vector Limit(Vector vector) => new(Limit(vector.X, Left, Right), Limit(vector.Y, Top, Bottom));

        internal Vector LimitColour(Vector vector) => new(LimitHalf(vector.X, Left, Right), LimitHalf(vector.Y, Top, Bottom));

        private static short Limit(int way, int low, int high) =>
            way < low - Before ? (short)(low - To)
            : way > high + Behind ? (short)(high + To)
            : (short)way;

        private static short LimitHalf(int way, int low, int high) =>
            2 * way < low - Before ? (short)(low - To >> 1)
            : 2 * way > high + Behind ? (short)(high + To >> 1)
            : (short)way;
    }
}
