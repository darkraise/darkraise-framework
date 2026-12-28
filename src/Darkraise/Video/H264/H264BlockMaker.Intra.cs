using Darkraise.Imaging;

namespace Darkraise.Video.H264;

/// <content>Predicts samples from those beside them (ITU-T H.264, 8.3), and adds what the coefficients say.</content>
internal abstract partial class H264BlockMaker
{
    private protected const int DcMode = 2;

    // The samples around a block stand in one row: those to the left from below, the corner, and those above.
    private const int Corner = 16;
    private protected const int EdgeSize = 40;

    // Behind it there is room for the means of each two samples, beginning with each one, and the middles of three around each.
    private const int Means = EdgeSize;
    private const int Middles = 2 * EdgeSize;

    // For each plane 16 blocks of 16 coefficients in the order of the stream, or 4 of 64. Those of colours that are smaller than
    // the brightness stand row by row.
    private protected readonly int[] _coefficients = new int[3 * 256];

    // Which blocks have coefficients; of 64 only the first of four.
    private protected ulong _filled;

    private protected bool _isPlain;

    // The factors of the planes: of the first two dimensions the plane is told by three lists of intra and three of inter ones.
    private protected int[][] _scales4 = [];
    private protected int[][] _scales8 = [];

    private protected ushort[][] _planes = [];
    private readonly int[] _widths = new int[3];

    // Where the macroblock begins in each plane, and how far its rows are apart.
    private protected readonly int[] _starts = new int[3];
    private protected readonly int[] _strides = new int[3];
    private int _most;
    private protected int _colorHeight;

    // Whether the samples to the left of the upper and of the lower half of the macroblock can be used.
    private bool _hasUpperLeft;
    private bool _hasLowerLeft;
    private bool _hasAbove;
    private bool _hasAboveRight;

    /// <summary>The quantizer of a colour for that of the brightness (8.5.8).</summary>
    internal static int ColorQuantizer(int quantizer, int offset, int finer)
    {
        int index = Math.Clamp(quantizer + offset, -finer, 51);
        return index < 0 ? index : H264Tables.ColorQuantizers[index];
    }

    private protected int ListOf(int plane) => (_kind & H264BlockKind.Intra) != 0 ? plane : plane + 3;

    private void PrepareSamples()
    {
        H264Sequence sequence = _picture.Sequence;
        Picture<ushort> samples = _picture.Frame.Samples!;
        _planes = samples.Planes;
        for (int plane = 0; plane < samples.Sizes.Length; plane++)
            _widths[plane] = samples.Sizes[plane].Width;
        _most = (1 << sequence.Depth) - 1;
        _colorHeight = sequence.Chroma == 1 ? 8 : 16;
        _scales4 = _slice.Set.ScalesOf4(sequence);
        _scales8 = _slice.Set.ScalesOf8(sequence);
        // A slice that broke off may have left some.
        _coefficients.AsSpan().Clear();
    }

    private protected void LocateSamples()
    {
        for (int plane = 0; plane < _planes.Length; plane++)
        {
            bool isSmall = plane > 0 && _picture.Sequence.Chroma != 3;
            int width = isSmall ? 8 : 16,
                height = isSmall ? _colorHeight : 16,
                stride = _widths[plane],
                line = _isField ? (_row & ~1) * height + (_row & 1) : _row * height;
            _starts[plane] = line * stride + _column * width;
            _strides[plane] = _isField ? stride * 2 : stride;
        }
    }

    private bool IsUsable(int block) =>
        block >= 0 && (!_slice.Set.KeepsIntraApart || (_motion.Kinds[block] & H264BlockKind.Intra) != 0);

    // Goes to the samples, and finds which of those beside them can be used.
    private protected void LocateEdges()
    {
        LocateSamples();
        _hasUpperLeft = IsUsable(_leftBlocks[0] < 0 ? NotThere : _leftBlocks[0] >> 4);
        _hasLowerLeft = IsUsable(_leftBlocks[2] < 0 ? NotThere : _leftBlocks[2] >> 4);
        if (_isAdaptive && _leftBlocks[0] >= 0 && !_isField && IsOfField(_leftBlocks[0] >> 4))
        {
            // The rows beside a frame come from both fields.
            int upper = _leftBlocks[0] >> 4,
                pair = upper / _picture.Columns % 2 == 0 ? upper : upper - _picture.Columns;
            _hasUpperLeft = _hasLowerLeft = IsUsable(pair) && IsUsable(pair + _picture.Columns);
        }

        _hasAbove = IsUsable(_above);
        _hasAboveRight = IsUsable(_aboveRight);
    }

    private protected void ReconstructIntra(int wholeMode, int colorMode)
    {
        LocateEdges();
        int planes = _picture.Sequence.Chroma == 3 ? 3 : 1;
        for (int plane = 0; plane < planes; plane++)
        {
            if (wholeMode >= 0)
            {
                PredictWhole(plane, wholeMode);
                AddWhole(plane, wholeMode);
            }
            else if ((_kind & H264BlockKind.Intra8) != 0)
                PredictLarge(plane);
            else
                PredictSmall(plane);
        }

        if (_picture.Sequence.Chroma is not (1 or 2))
            return;
        for (int plane = 1; plane <= 2; plane++)
        {
            PredictColor(plane, colorMode);
            // Colours name the modes in another order.
            AddColor(
                plane,
                colorMode switch
                {
                    1 => 1,
                    2 => 0,
                    _ => DcMode,
                }
            );
        }
    }

    // Reads the samples around a block of 4 by 4 or 8 by 8; what is missing at the right and at the ends is the last one.
    private void ReadEdge(Span<ushort> edge, int plane, int at, int size, Edges around, bool hasRight)
    {
        (bool hasLeft, bool hasAbove, bool hasCorner) = around;
        ReadOnlySpan<ushort> samples = _planes[plane];
        int stride = _strides[plane];
        if (hasCorner)
            edge[Corner] = samples[at - stride - 1];
        if (hasLeft)
        {
            for (int y = 0; y < size; y++)
                edge[Corner - 1 - y] = samples[at + y * stride - 1];
        }

        if (!hasAbove)
            return;
        int count = hasRight ? size * 2 : size;
        for (int x = 0; x < count; x++)
            edge[Corner + 1 + x] = samples[at - stride + x];
        edge[(Corner + 1 + count)..EdgeSize].Fill(edge[Corner + count]);
    }

    private bool HasLeft(int x, int y) => x > 0 || (y < 2 ? _hasUpperLeft : _hasLowerLeft);

    private bool HasCorner(int x, int y) =>
        x > 0 ? y > 0 || _hasAbove : IsUsable(_cornerBlocks[y] < 0 ? NotThere : _cornerBlocks[y] >> 4);

    private void PredictSmall(int plane)
    {
        Span<ushort> edge = stackalloc ushort[3 * EdgeSize];
        for (int i = 0; i < 16; i++)
        {
            int place = H264Blocks.Places[i],
                mode = _picture.Modes[_block * 16 + place];
            Edges around = ReadSmallEdge(edge, plane, place, out int at);
            if (mode > DcMode)
                Blend(edge, 4);
            Predict(edge, plane, at, 4, mode, around);
            Add(plane, i, at, 4, mode, begins: true);
        }
    }

    // Reads what is around a block of 4 by 4, and tells where the block begins.
    private protected Edges ReadSmallEdge(Span<ushort> edge, int plane, int place, out int at)
    {
        int x = place & 3,
            y = place >> 2;
        at = _starts[plane] + y * 4 * _strides[plane] + x * 4;
        var around = new Edges(HasLeft(x, y), y > 0 || _hasAbove, HasCorner(x, y));
        bool hasRight =
            y == 0
                ? x == 3
                    ? _hasAboveRight
                    : _hasAbove
                : x != 3 && (x != 1 || y == 2);
        ReadEdge(edge, plane, at, 4, around, hasRight);
        return around;
    }

    private void PredictLarge(int plane)
    {
        Span<ushort> edge = stackalloc ushort[3 * EdgeSize];
        for (int i = 0; i < 4; i++)
        {
            int mode = _picture.Modes[_block * 16 + H264Blocks.Places[4 * i]];
            Edges around = ReadLargeEdge(edge, plane, i, out int at);
            if (mode > DcMode)
                Blend(edge, 8);
            Predict(edge, plane, at, 8, mode, around);
            Add(plane, i * 4, at, 8, mode, begins: true);
        }
    }

    // The same for one of 8 by 8, with the samples made smoother.
    private protected Edges ReadLargeEdge(Span<ushort> edge, int plane, int part, out int at)
    {
        Span<ushort> raw = stackalloc ushort[EdgeSize];
        int x = (part & 1) * 2,
            y = (part >> 1) * 2;
        at = _starts[plane] + y * 4 * _strides[plane] + x * 4;
        var around = new Edges(HasLeft(x, y), y > 0 || _hasAbove, HasCorner(x, y));
        bool hasRight = part switch
        {
            0 => _hasAbove,
            1 => _hasAboveRight,
            2 => true,
            _ => false,
        };
        ReadEdge(raw, plane, at, 8, around, hasRight);
        Even(raw, edge, around);
        return around;
    }

    // Makes the samples around a block of 8 by 8 smoother (8.3.2.2.1).
    private static void Even(ReadOnlySpan<ushort> raw, Span<ushort> edge, Edges around)
    {
        (bool hasLeft, bool hasAbove, bool hasCorner) = around;
        int corner = raw[Corner];
        if (hasAbove)
        {
            const int Last = Corner + 16;
            int before = hasCorner ? corner : raw[Corner + 1];
            edge[Corner + 1] = (ushort)(before + 2 * raw[Corner + 1] + raw[Corner + 2] + 2 >> 2);
            for (int i = Corner + 2; i < Last; i++)
                edge[i] = (ushort)(raw[i - 1] + 2 * raw[i] + raw[i + 1] + 2 >> 2);
            edge[Last] = (ushort)(raw[Last - 1] + 3 * raw[Last] + 2 >> 2);
            edge[(Last + 1)..EdgeSize].Fill(edge[Last]);
        }

        if (hasLeft)
        {
            const int Last = Corner - 8;
            int before = hasCorner ? corner : raw[Corner - 1];
            edge[Corner - 1] = (ushort)(before + 2 * raw[Corner - 1] + raw[Corner - 2] + 2 >> 2);
            for (int i = Corner - 2; i > Last; i--)
                edge[i] = (ushort)(raw[i + 1] + 2 * raw[i] + raw[i - 1] + 2 >> 2);
            edge[Last] = (ushort)(raw[Last + 1] + 3 * raw[Last] + 2 >> 2);
        }

        edge[Corner] = (ushort)(
            hasLeft && hasAbove ? raw[Corner - 1] + 2 * corner + raw[Corner + 1] + 2 >> 2
            : hasAbove ? 3 * corner + raw[Corner + 1] + 2 >> 2
            : hasLeft ? 3 * corner + raw[Corner - 1] + 2 >> 2
            : corner
        );
    }

    private static MalformedFileException NothingBeside() =>
        new("A macroblock of H.264 follows from samples that are not there.");

    // Which samples there are around a block.
    private protected readonly record struct Edges(bool HasLeft, bool HasAbove, bool HasCorner)
    {
        // Whether a mode of blocks of 4 by 4 and 8 by 8 has what it needs.
        internal bool Allow(int mode) =>
            mode switch
            {
                0 or 3 or 7 => HasAbove,
                1 or 8 => HasLeft,
                DcMode => true,
                _ => HasLeft && HasAbove && HasCorner,
            };
    }

    // Makes the means of each two samples of the edge and the middles of each three, from which the modes with a slope follow.
    private protected static void Blend(Span<ushort> edge, int size)
    {
        // Behind the last one to the left there is only that.
        edge[..(Corner - size)].Fill(edge[Corner - size]);
        int from = Corner - size - size / 2 - 1,
            to = Corner + 2 * size;
        for (int i = from; i <= to; i++)
        {
            int sum = edge[i] + edge[i + 1];
            edge[Means + i] = (ushort)(sum + 1 >> 1);
            edge[Middles + i] = (ushort)(edge[i - 1] + edge[i] + sum + 2 >> 2);
        }
    }

    // The modes of blocks of 4 by 4 and 8 by 8 (8.3.1.2 and 8.3.2.2).
    private protected void Predict(Span<ushort> edge, int plane, int at, int size, int mode, Edges around)
    {
        const int Vertical = 0,
            Horizontal = 1,
            DownLeft = 3,
            DownRight = 4,
            VerticalRight = 5,
            HorizontalDown = 6,
            VerticalLeft = 7;
        if (!around.Allow(mode))
            throw NothingBeside();
        int stride = _strides[plane];
        Span<ushort> target = _planes[plane].AsSpan(at);
        ReadOnlySpan<ushort> means = edge[Means..],
            middles = edge[Middles..];
        switch (mode)
        {
            case Vertical:
                for (int y = 0; y < size; y++)
                    edge.Slice(Corner + 1, size).CopyTo(target[(y * stride)..]);
                return;
            case Horizontal:
                for (int y = 0; y < size; y++)
                    target.Slice(y * stride, size).Fill(edge[Corner - 1 - y]);
                return;
            case DcMode:
                (bool hasLeft, bool hasAbove, _) = around;
                int sum = 0;
                for (int i = 1; i <= size; i++)
                    sum += (hasLeft ? edge[Corner - i] : 0) + (hasAbove ? edge[Corner + i] : 0);
                int count = (hasLeft ? size : 0) + (hasAbove ? size : 0),
                    mean = count == 0 ? _most + 1 >> 1 : (sum + (count >> 1)) / count;
                for (int y = 0; y < size; y++)
                    target.Slice(y * stride, size).Fill((ushort)mean);
                return;
            case DownLeft:
                for (int y = 0; y < size; y++)
                    middles.Slice(Corner + 2 + y, size).CopyTo(target[(y * stride)..]);
                return;
            case DownRight:
                for (int y = 0; y < size; y++)
                    middles.Slice(Corner - y, size).CopyTo(target[(y * stride)..]);
                return;
            case VerticalRight:
                for (int y = 0; y < size; y++)
                {
                    Span<ushort> row = target.Slice(y * stride, size);
                    ((y & 1) == 0 ? means : middles).Slice(Corner - (y >> 1), size).CopyTo(row);
                    // At the left what is beside the block goes on.
                    for (int x = 0; 2 * x < y; x++)
                        row[x] = middles[Corner + 1 + 2 * x - y];
                }

                return;
            case VerticalLeft:
                for (int y = 0; y < size; y++)
                    ((y & 1) == 0 ? means[1..] : middles[2..]).Slice(Corner + (y >> 1), size).CopyTo(target[(y * stride)..]);
                return;
        }

        // Rows of the last two take turns of means and middles, each beginning two further.
        Span<ushort> turns = stackalloc ushort[EdgeSize];
        bool isDown = mode == HorizontalDown;
        for (int i = 0; i < (isDown ? size : size + size / 2); i++)
        {
            int place = isDown ? Corner - size + i : Corner - 2 - i;
            (turns[2 * i], turns[2 * i + 1]) = (means[place], middles[isDown ? place + 1 : place]);
        }

        if (isDown)
            middles.Slice(Corner + 1, size).CopyTo(turns[(2 * size)..]);
        for (int y = 0; y < size; y++)
            turns.Slice(isDown ? 2 * (size - 1 - y) : 2 * y, size).CopyTo(target[(y * stride)..]);
    }

    private protected void PredictWhole(int plane, int mode)
    {
        const int Vertical = 0,
            Horizontal = 1,
            Size = 16;
        int at = _starts[plane],
            stride = _strides[plane];
        bool hasLeft = _hasUpperLeft && _hasLowerLeft;
        ushort[] samples = _planes[plane];
        switch (mode)
        {
            case Vertical:
                FillDown(plane, Size, Size);
                break;
            case Horizontal:
                FillAcross(plane, Size, Size);
                break;
            case DcMode:
                int sum = 0;
                for (int i = 0; i < Size; i++)
                    sum += (hasLeft ? samples[at + i * stride - 1] : 0) + (_hasAbove ? samples[at - stride + i] : 0);
                int mean =
                    hasLeft && _hasAbove ? sum + 16 >> 5
                    : hasLeft || _hasAbove ? sum + 8 >> 4
                    : _most + 1 >> 1;
                for (int y = 0; y < Size; y++)
                    samples.AsSpan(at + y * stride, Size).Fill((ushort)mean);
                break;
            default:
                FillPlane(plane, Size, Size);
                break;
        }
    }

    private void FillDown(int plane, int width, int height)
    {
        if (!_hasAbove)
            throw NothingBeside();
        int at = _starts[plane],
            stride = _strides[plane];
        ReadOnlySpan<ushort> above = _planes[plane].AsSpan(at - stride, width);
        for (int y = 0; y < height; y++)
            above.CopyTo(_planes[plane].AsSpan(at + y * stride));
    }

    private void FillAcross(int plane, int width, int height)
    {
        if (!_hasUpperLeft || !_hasLowerLeft)
            throw NothingBeside();
        for (int y = 0; y < height; y++)
        {
            int at = _starts[plane] + y * _strides[plane];
            _planes[plane].AsSpan(at, width).Fill(_planes[plane][at - 1]);
        }
    }

    // Whether the samples beside the macroblock are there that a slope needs, and those alone to the left or above.
    private protected Edges AroundAll =>
        new(_hasUpperLeft && _hasLowerLeft, _hasAbove, IsUsable(_cornerBlocks[0] < 0 ? NotThere : _cornerBlocks[0] >> 4));

    // A slope across the block (8.3.3.4 and 8.3.4.4).
    private void FillPlane(int plane, int width, int height)
    {
        int at = _starts[plane],
            stride = _strides[plane];
        ushort[] samples = _planes[plane];
        if (AroundAll is not { HasLeft: true, HasAbove: true, HasCorner: true })
            throw NothingBeside();
        int across = 0,
            down = 0,
            halfWidth = width / 2,
            halfHeight = height / 2;
        for (int i = 1; i <= halfWidth; i++)
            across += i * (samples[at - stride + halfWidth - 1 + i] - samples[at - stride + halfWidth - 1 - i]);
        for (int i = 1; i <= halfHeight; i++)
            down += i * (samples[at + (halfHeight - 1 + i) * stride - 1] - samples[at + (halfHeight - 1 - i) * stride - 1]);
        int a = 16 * (samples[at + (height - 1) * stride - 1] + samples[at - stride + width - 1]),
            b = (width == 16 ? 5 : 34) * across + 32 >> 6,
            c = (height == 16 ? 5 : 34) * down + 32 >> 6;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int value = a + b * (x - halfWidth + 1) + c * (y - halfHeight + 1) + 16 >> 5;
                samples[at + y * stride + x] = (ushort)Math.Clamp(value, 0, _most);
            }
        }
    }

    private protected void PredictColor(int plane, int mode)
    {
        const int Horizontal = 1,
            Vertical = 2,
            Slope = 3,
            Width = 8;
        switch (mode)
        {
            case Horizontal:
                FillAcross(plane, Width, _colorHeight);
                return;
            case Vertical:
                FillDown(plane, Width, _colorHeight);
                return;
            case Slope:
                FillPlane(plane, Width, _colorHeight);
                return;
        }

        int stride = _strides[plane];
        ushort[] samples = _planes[plane];
        for (int y = 0; y < _colorHeight; y += 4)
        {
            bool hasLeft = y < _colorHeight / 2 ? _hasUpperLeft : _hasLowerLeft;
            for (int x = 0; x < Width; x += 4)
            {
                int at = _starts[plane] + y * stride + x;
                // At the upper right and the lower left the nearer edge is enough.
                bool usesLeft = hasLeft && !(x > 0 && y == 0 && _hasAbove),
                    usesAbove = _hasAbove && !(x == 0 && y > 0 && hasLeft);
                int sum = 0;
                for (int i = 0; i < 4; i++)
                {
                    sum +=
                        (usesLeft ? samples[at - x + i * stride - 1] : 0)
                        + (usesAbove ? samples[_starts[plane] - stride + x + i] : 0);
                }

                int mean =
                    usesLeft && usesAbove ? sum + 4 >> 3
                    : usesLeft || usesAbove ? sum + 2 >> 2
                    : _most + 1 >> 1;
                for (int i = 0; i < 4; i++)
                    samples.AsSpan(at + i * stride, 4).Fill((ushort)mean);
            }
        }
    }

    // Adds a block to what was predicted. Without loss the samples of two modes follow one another.
    private protected void Add(int plane, int block, int at, int size, int mode, bool begins)
    {
        if ((_filled >> plane * 16 + block & 1) == 0 && (!_isPlain || begins || mode > 1))
            return;
        Span<int> coefficients = _coefficients.AsSpan(plane * 256 + block * 16, size * size);
        int stride = _strides[plane];
        if (_isPlain)
        {
            int step = mode switch
            {
                0 => stride,
                1 => 1,
                _ => 0,
            };
            H264Transform.AddPlain(_planes[plane], at, stride, coefficients, size, step, begins, _most);
        }
        else if (size == 8)
            H264Transform.AddLarge(_planes[plane].AsSpan(at), stride, coefficients, _most);
        else
            H264Transform.AddSmall(_planes[plane].AsSpan(at), stride, coefficients, _most);
    }

    private void AddWhole(int plane, int mode)
    {
        for (int i = 0; i < 16; i++)
        {
            int place = H264Blocks.Places[i];
            Add(plane, i, _starts[plane] + (place >> 2) * 4 * _strides[plane] + (place & 3) * 4, 4, mode, begins: false);
        }
    }

    private void AddColor(int plane, int mode)
    {
        for (int i = 0; i < _colorHeight / 2; i++)
            Add(plane, i, _starts[plane] + (i >> 1) * 4 * _strides[plane] + (i & 1) * 4, 4, mode, begins: false);
    }

    // Adds the coefficients to what was predicted from other pictures.
    private protected void AddResidual()
    {
        int planes = _picture.Sequence.Chroma == 3 ? 3 : 1;
        bool isLarge = (_kind & H264BlockKind.Large) != 0;
        for (int plane = 0; plane < planes; plane++)
        {
            for (int i = 0; i < 16; i += isLarge ? 4 : 1)
            {
                int place = H264Blocks.Places[i],
                    at = _starts[plane] + (place >> 2) * 4 * _strides[plane] + (place & 3) * 4;
                Add(plane, i, at, isLarge ? 8 : 4, DcMode, begins: false);
            }
        }

        if (_picture.Sequence.Chroma is not (1 or 2))
            return;
        AddColor(1, DcMode);
        AddColor(2, DcMode);
    }
}
