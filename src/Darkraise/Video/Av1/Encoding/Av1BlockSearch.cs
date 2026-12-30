using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Av1.Encoding;

/// <summary>Finds how the squares of a picture are cut and made, and makes them. Each thread has its own.</summary>
internal sealed partial class Av1BlockSearch
{
    private const int Stride = VectorSearch.Stride,
        Planes = 3,
        // How many units of 4 x 4 samples a square of 64 x 64 has along a side.
        Side = 16;

    private static readonly BlockSize[] Squares =
    [
        BlockSize.Block8x8,
        BlockSize.Block16x16,
        BlockSize.Block32x32,
        BlockSize.Block64x64,
    ];

    private readonly Av1FrameSearch _shared;
    private readonly FrameHeader _header;
    private readonly ModeInfoReader _around;
    private readonly Av1ModeCoder _coder;
    private readonly InterPredictor? _motion;
    private readonly Av1VectorSearch? _search;
    private readonly ChromaFromLuma _following = new(1, 1);
    private readonly Quantizer _quantizer;
    private readonly byte[][] _leftValues = [new byte[Side], new byte[Side], new byte[Side]];
    private readonly Saved[] _saved = [new(0), new(1), new(2), new(3)];
    private readonly CodedBlock _tried = new();
    private readonly CodedBlock _best = new();
    private readonly CodedBlock _within = new();
    private readonly int _depth;

    // What 1/512 of a bit is worth, in squares of errors and as patterns of differences.
    private readonly double _price;
    private readonly double _patternPrice;
    private readonly long _valuePrice;
    private BlockInfo? _above;
    private BlockInfo? _left;
    private double _bestCost;
    private int _bestSide;
    private int _tileRowEnd;
    private int _tileColumnEnd;

    internal Av1BlockSearch(Av1FrameSearch shared)
    {
        (_shared, _header, _depth) = (shared, shared.Header, shared.Sequence.BitDepth);
        _around = new ModeInfoReader(shared.Around, true);
        _coder = new Av1ModeCoder(_around, _header) { Odds = shared.Odds };
        _quantizer = Quantizer.For(_header.BaseQIdx, _depth);
        // The steps are eight times those of patterns of length 1.
        double step = _quantizer.AcDequant / 8.0;
        _price = 0.07 * step * step / SymbolCosts.Bit;
        _patternPrice = 0.22 * step / SymbolCosts.Bit;
        _valuePrice = Math.Max((long)(_price * SymbolCosts.Bit * 8192), 1);
        if (!_header.IsInter)
            return;
        _motion = new InterPredictor(
            shared.Sequence,
            _header,
            shared.References!,
            _around,
            shared.Planes,
            static (_, _) => throw new InvalidOperationException()
        );
        _search = new Av1VectorSearch(shared.VectorCosts!) { MostSample = (1 << _depth) - 1 };
    }

    /// <summary>Begins with a row of squares in a tile.</summary>
    internal void BeginRow(int row, int column, int endRow, int endColumn)
    {
        (_tileRowEnd, _tileColumnEnd) = (endRow, endColumn);
        _around.EnterTile(row, column, endRow, endColumn);
        foreach (byte[] values in _leftValues)
            Array.Clear(values);
    }

    /// <summary>Finds and makes a square of 64 x 64 pixels.</summary>
    internal void Search(int row, int column)
    {
        Array.Clear(_found);
        SearchSquare(row, column, 3);
    }

    // Tries all ways to cut a square of 8 x 8 (0) to 64 x 64 (3) pixels.
    private double SearchSquare(int row, int column, int level)
    {
        if (row >= _header.MiRows || column >= _header.MiCols)
            return 0;
        int half = 1 << level,
            slice = half >> 1;
        BlockSize size = Squares[level];
        bool hasLower = row + half < _header.MiRows,
            hasRight = column + half < _header.MiCols,
            isWhole = hasLower && hasRight;
        Span<int> ofCuts = stackalloc int[(int)PartitionType.Vert4 + 1];
        for (int cut = 0; cut < ofCuts.Length; cut++)
        {
            if (level == 0 && cut > (int)PartitionType.Split || !isWhole && cut is not (1 or 2 or 3))
                continue;
            var costs = new SymbolCosts();
            _coder.CodePartition(ref costs, row, column, size, (PartitionType)cut);
            ofCuts[cut] = costs.Sum;
        }

        Saved saved = _saved[level];
        KeepContexts(saved.Before, row, column, level);
        double best = double.MaxValue,
            ofWhole = double.MaxValue;
        PartitionType bestCut = default,
            lastCut = default;
        bool isEasy = false;
        if (isWhole)
        {
            ofWhole = SearchBlock(row, column, size, PartitionType.None);
            Take(PartitionType.None, ofWhole, ofCuts);
            BlockInfo block = _around.Block(row, column)!;
            isEasy = block.Mode.Skip && block.IsInter;
        }

        if (!isEasy && (level > 0 || best > 30 * SymbolCosts.Bit * _price))
        {
            RestoreContexts(saved.Before, row, column, level);
            double cost = 0;
            for (int i = 0; i < 4 && cost < best; i++)
            {
                (int r, int c) = (row + (i >> 1) * half, column + (i & 1) * half);
                cost += level > 0 ? SearchSquare(r, c, level - 1) : SearchBlock(r, c, BlockSize.Block4x4, PartitionType.Split);
            }

            Take(PartitionType.Split, cost, ofCuts);
            // Halves seldom help where a whole block or quarters are much better than the other.
            bool canBeHalves = !isWhole || _shared.Depth.HasHalves && cost < 1.12 * ofWhole && ofWhole < 1.12 * cost;
            double ofHalves = double.MaxValue;
            if (canBeHalves && hasRight)
                ofHalves = TryParts(PartitionType.Horz, hasLower ? 2 : 1, half, 0, ofCuts);
            if (canBeHalves && hasLower)
                ofHalves = Math.Min(ofHalves, TryParts(PartitionType.Vert, hasRight ? 2 : 1, 0, half, ofCuts));
            if (isWhole && level > 0 && _shared.Depth.HasSlices && ofHalves < 1.02 * best)
            {
                TryParts(PartitionType.Horz4, 4, slice, 0, ofCuts);
                TryParts(PartitionType.Vert4, 4, 0, slice, ofCuts);
            }
        }

        if (lastCut != bestCut)
            Restore(saved, row, column, level);
        if (bestCut != PartitionType.Split || level == 0)
            _around.UpdatePartitionContext(row, column, ModeInfoReader.Subsize(size, bestCut)!.Value, size, bestCut);
        return best;

        double TryParts(PartitionType cut, int count, int down, int across, Span<int> ofCuts)
        {
            RestoreContexts(saved.Before, row, column, level);
            BlockSize part = ModeInfoReader.Subsize(size, cut)!.Value;
            double cost = 0;
            for (int i = 0; i < count && cost < best; i++)
            {
                (int r, int c) = (row + i * down, column + i * across);
                // The last slice may lie beyond the picture.
                if (r < _header.MiRows && c < _header.MiCols)
                    cost += SearchBlock(r, c, part, cut);
            }

            Take(cut, cost, ofCuts);
            return cost;
        }

        void Take(PartitionType cut, double cost, Span<int> ofCuts)
        {
            lastCut = cut;
            cost += _price * ofCuts[(int)cut];
            if (cost < best)
            {
                (best, bestCut) = (cost, cut);
                Keep(saved, row, column, level);
            }
        }
    }

    // Finds how a block is made, and makes it.
    private double SearchBlock(int row, int column, BlockSize size, PartitionType partition)
    {
        (_tried.MiRow, _tried.MiCol, _tried.Partition) = (row, column, partition);
        _tried.Mode = new BlockModeInfo { Size = size };
        _tried.QIndex = _header.BaseQIdx;
        _tried.ChromaReference = ModeInfoWriter.IsChromaReference(row, column, size, 1, 1);
        _tried.CopyTo(_within);
        (_above, _left) = (_around.Above(row, column), _around.LeftOf(row, column));
        (_bestCost, _leastMoved) = (double.MaxValue, double.MaxValue);
        if (_header.IsInter)
            SearchMoved();
        SearchWithin();
        return Make();
    }

    private Part PartOf(CodedBlock block, int plane)
    {
        BlockSize size = block.Mode.Size;
        int width = Math.Min(BlockSizes.MiWidth(size), _header.MiCols - block.MiCol),
            height = Math.Min(BlockSizes.MiHeight(size), _header.MiRows - block.MiRow);
        if (plane == 0)
            return new Part(
                0,
                4 * block.MiCol,
                4 * block.MiRow,
                BlockSizes.Width(size),
                BlockSizes.Height(size),
                width,
                height,
                block.Mode.TxSize
            );
        BlockSize own = BlockSizes.PlaneSize(size, 1, 1)!.Value;
        return new Part(
            plane,
            4 * (block.MiCol >> 1),
            4 * (block.MiRow >> 1),
            BlockSizes.Width(own),
            BlockSizes.Height(own),
            width + 1 >> 1,
            height + 1 >> 1,
            ModeInfoWriter.ChromaTxSize(size, 1, 1)
        );
    }

    private Span<byte> AboveOf(in Part part) => _shared.AboveValues[part.Plane].AsSpan(part.X >> 2, part.Width >> 2);

    private Span<byte> LeftOf(in Part part) =>
        _leftValues[part.Plane].AsSpan((part.Y >> 2) & (part.Plane > 0 ? Side / 2 : Side) - 1, part.Height >> 2);

    private void KeepContexts(byte[] to, int row, int column, int level)
    {
        int width = 2 << level,
            at = 4 * width;
        _around.SaveContexts(row, column, width, width, to);
        for (int plane = 0; plane < Planes; plane++)
        {
            int shift = plane > 0 ? 1 : 0,
                own = width >> shift;
            _shared.AboveValues[plane].AsSpan(column >> shift, own).CopyTo(to.AsSpan(at));
            _leftValues[plane].AsSpan((row & Side - 1) >> shift, own).CopyTo(to.AsSpan(at + own));
            at += 2 * own;
        }
    }

    private void RestoreContexts(byte[] from, int row, int column, int level)
    {
        int width = 2 << level,
            at = 4 * width;
        _around.RestoreContexts(row, column, width, width, from);
        for (int plane = 0; plane < Planes; plane++)
        {
            int shift = plane > 0 ? 1 : 0,
                own = width >> shift;
            from.AsSpan(at, own).CopyTo(_shared.AboveValues[plane].AsSpan(column >> shift));
            from.AsSpan(at + own, own).CopyTo(_leftValues[plane].AsSpan((row & Side - 1) >> shift));
            at += 2 * own;
        }
    }

    // Keeps all that was found for a square.
    private void Keep(Saved to, int row, int column, int level)
    {
        KeepContexts(to.After, row, column, level);
        for (int plane = 0; plane < Planes; plane++)
        {
            int shift = plane > 0 ? 1 : 0,
                own = 8 << level >> shift,
                stride = _shared.Planes[plane].Width;
            ReadOnlySpan<ushort> samples = _shared
                .Planes[plane]
                .Samples.AsSpan((row * 4 >> shift) * stride + (column * 4 >> shift));
            for (int y = 0; y < own; y++)
                samples.Slice(y * stride, own).CopyTo(to.Samples[plane].AsSpan(y * own));
        }

        int width = 2 << level,
            columns = Math.Min(width, _header.MiCols - column),
            rows = Math.Min(width, _header.MiRows - row);
        for (int y = 0; y < rows; y++)
            _around.Row(row + y, column, columns).CopyTo(to.Blocks.AsSpan(y * width));
    }

    private void Restore(Saved from, int row, int column, int level)
    {
        RestoreContexts(from.After, row, column, level);
        for (int plane = 0; plane < Planes; plane++)
        {
            int shift = plane > 0 ? 1 : 0,
                own = 8 << level >> shift,
                stride = _shared.Planes[plane].Width;
            Span<ushort> samples = _shared.Planes[plane].Samples.AsSpan((row * 4 >> shift) * stride + (column * 4 >> shift));
            for (int y = 0; y < own; y++)
                from.Samples[plane].AsSpan(y * own, own).CopyTo(samples[(y * stride)..]);
        }

        int width = 2 << level,
            columns = Math.Min(width, _header.MiCols - column),
            rows = Math.Min(width, _header.MiRows - row);
        for (int y = 0; y < rows; y++)
            from.Blocks.AsSpan(y * width, columns).CopyTo(_around.Row(row + y, column, columns));
    }

    // A block in a plane: where it is and how large, in samples, how many units of 4 x 4 samples of it are seen, and its transforms.
    private readonly record struct Part(
        int Plane,
        int X,
        int Y,
        int Width,
        int Height,
        int SeenWidth,
        int SeenHeight,
        Darkraise.Imaging.Codecs.Avif.Av1.Transform.TxSize Transform
    );

    private sealed class Saved(int level)
    {
        // Four sorts for all, and two for each plane.
        internal byte[] Before { get; } = new byte[(2 << level) * 8];

        internal byte[] After { get; } = new byte[(2 << level) * 8];

        internal ushort[][] Samples { get; } =
        [new ushort[64 << 2 * level], new ushort[16 << 2 * level], new ushort[16 << 2 * level]];

        internal BlockInfo?[] Blocks { get; } = new BlockInfo?[4 << 2 * level];
    }
}
