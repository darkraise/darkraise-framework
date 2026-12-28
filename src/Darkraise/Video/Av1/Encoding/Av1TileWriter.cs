using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Coefficients;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Filters;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Video.Av1.Encoding;

/// <summary>Writes the blocks of a tile.</summary>
internal sealed class Av1TileWriter
{
    private const int Planes = 3,
        // How many units of 4 x 4 samples a square of 64 x 64 has along a side.
        Side = 16;

    private readonly FrameHeader _header;
    private readonly ModeInfoReader _around;
    private readonly Av1ModeCoder _coder;
    private readonly CdefParams? _directions;
    private readonly RangeEncoder _writer = new();
    private readonly byte[][] _above;
    private readonly byte[][] _left = [new byte[Side], new byte[Side], new byte[Side]];
    private readonly int[] _levels = new int[32 * 32];
    private readonly int[] _starts = new int[Side * Side + Planes];
    private bool _isStrengthKnown;

    internal Av1TileWriter(Av1FrameSearch shared, CdefParams? directions)
    {
        (_header, _directions) = (shared.Header, directions);
        _around = new ModeInfoReader(shared.Around);
        _coder = new Av1ModeCoder(_around, _header) { Odds = new FrameContext((ushort[])shared.Odds.Words.Clone()) };
        int columns = _header.MiCols + 2 * Side;
        _above = [new byte[columns], new byte[columns], new byte[columns]];
    }

    /// <summary>The odds after the last block.</summary>
    internal FrameContext Odds => _coder.Odds;

    internal byte[] Write(int startRow, int startColumn, int endRow, int endColumn)
    {
        _around.ClearAbove(startColumn, endColumn - startColumn + Side - 1 & ~(Side - 1));
        for (int row = startRow; row < endRow; row += Side)
        {
            _around.EnterTile(startRow, startColumn, endRow, endColumn);
            foreach (byte[] left in _left)
                Array.Clear(left);
            for (int column = startColumn; column < endColumn; column += Side)
            {
                _isStrengthKnown = false;
                WriteSquare(row, column, BlockSize.Block64x64);
            }
        }

        return _writer.Finish();
    }

    private void WriteSquare(int row, int column, BlockSize size)
    {
        if (row >= _header.MiRows || column >= _header.MiCols)
            return;
        BlockInfo first = _around.Block(row, column)!;
        // A block tells how the square was cut that it was made from; another one is larger or smaller.
        PartitionType cut =
            ModeInfoReader.Subsize(size, first.Partition) == first.Mode.Size ? first.Partition : PartitionType.Split;
        int half = BlockSizes.MiWidth(size) >> 1;
        var writer = new SymbolWriter(_writer);
        _coder.CodePartition(ref writer, row, column, size, cut);
        if (cut == PartitionType.Split && size != BlockSize.Block8x8)
        {
            BlockSize part = ModeInfoReader.Subsize(size, cut)!.Value;
            for (int i = 0; i < 4; i++)
                WriteSquare(row + (i >> 1) * half, column + (i & 1) * half, part);
            return;
        }

        (int count, int down, int across) = cut switch
        {
            PartitionType.None => (1, 0, 0),
            PartitionType.Horz => (2, half, 0),
            PartitionType.Vert => (2, 0, half),
            PartitionType.Horz4 => (4, half >> 1, 0),
            PartitionType.Vert4 => (4, 0, half >> 1),
            _ => (4, 1, 1),
        };
        for (int i = 0; i < count; i++)
        {
            (int r, int c) =
                cut == PartitionType.Split ? (row + (i >> 1), column + (i & 1)) : (row + i * down, column + i * across);
            if (r < _header.MiRows && c < _header.MiCols)
                WriteBlock((CodedBlock)_around.Block(r, c)!);
        }

        _around.UpdatePartitionContext(row, column, ModeInfoReader.Subsize(size, cut)!.Value, size, cut);
    }

    private void WriteBlock(CodedBlock block)
    {
        var writer = new SymbolWriter(_writer);
        int strength = -1;
        if (!block.Mode.Skip && !_isStrengthKnown)
        {
            int columns = _header.MiCols + Side - 1 >> 4;
            strength = _directions?.Units[(block.MiRow >> 4) * columns + (block.MiCol >> 4)] ?? 0;
            _isStrengthKnown = true;
        }

        _coder.CodeBlock(ref writer, block, strength);
        _around.Record(block);
        int planes = block.ChromaReference ? Planes : 1;
        if (block.Mode.Skip)
        {
            for (int plane = 0; plane < planes; plane++)
            {
                BlockSize own = PlaneSizeOf(block, plane);
                AboveOf(block, plane)[..BlockSizes.MiWidth(own)].Clear();
                LeftOf(block, plane)[..BlockSizes.MiHeight(own)].Clear();
            }

            return;
        }

        int at = 0;
        for (int i = 0; i < block.Ends.Length; i++)
        {
            _starts[i] = at;
            at += block.Ends[i];
        }

        TxSize size = block.Mode.TxSize;
        int brightness = CodedBlock.CountTransforms(block.Mode.Size, size);
        for (int plane = 0; plane < planes; plane++)
        {
            TxSize largest =
                plane > 0 ? ModeInfoWriter.ChromaTxSize(block.Mode.Size, 1, 1)
                : block.IsInter ? ModeInfoWriter.MaxTxSize(block.Mode.Size)
                : size;
            (int width, int height) = SeenOf(block, plane);
            for (int y = 0; y < height; y += TxSizes.Height(largest) >> 2)
            {
                for (int x = 0; x < width; x += TxSizes.Width(largest) >> 2)
                {
                    if (plane == 0)
                        WriteBrightness(block, x, y, largest, width, height);
                    else
                        WriteValues(block, plane, x, y, largest, brightness + plane - 1, width, height);
                }
            }
        }
    }

    // Transforms that are cut again are written part by part.
    private void WriteBrightness(CodedBlock block, int x, int y, TxSize size, int width, int height)
    {
        if (x >= width || y >= height)
            return;
        TxSize last = block.Mode.TxSize;
        if (size == last)
        {
            int own = TxSizes.Width(size) >> 2,
                across = BlockSizes.MiWidth(block.Mode.Size) / own;
            WriteValues(block, 0, x, y, size, y / (TxSizes.Height(size) >> 2) * across + x / own, width, height);
            return;
        }

        TxSize part = TxSizes.Sub(size);
        for (int row = 0; row < TxSizes.Height(size) >> 2; row += TxSizes.Height(part) >> 2)
        {
            for (int column = 0; column < TxSizes.Width(size) >> 2; column += TxSizes.Width(part) >> 2)
                WriteBrightness(block, x + column, y + row, part, width, height);
        }
    }

    private void WriteValues(CodedBlock block, int plane, int x, int y, TxSize size, int index, int seenWidth, int seenHeight)
    {
        Span<byte> above = AboveOf(block, plane)[x..],
            left = LeftOf(block, plane)[y..];
        BlockSize own = PlaneSizeOf(block, plane);
        int width = TxSizes.Width(size),
            height = TxSizes.Height(size),
            end = block.Ends[index];
        var kind = (TxType)block.Kinds[index];
        bool isPart = BlockSizes.Width(own) * BlockSizes.Height(own) > width * height;
        (int ofEmpty, int ofMean) = CoefficientWriter.Contexts(plane, size, isPart, above, left);
        var contexts = new EntropyContexts
        {
            Plane = plane,
            SkipContext = ofEmpty,
            DcSignContext = ofMean,
            IntraDirection = (int)block.Mode.YMode,
            BaseQIndex = _header.BaseQIdx,
            IsInter = block.IsInter,
        };
        ReadOnlySpan<short> places = TxSizes.Scan(size, kind);
        ReadOnlySpan<int> values = block.Values.AsSpan(_starts[index], end);
        for (int i = 0; i < end; i++)
            _levels[places[i]] = values[i];
        CoefficientWriter.Write(_writer, _coder.Odds, size, kind, _levels.AsSpan(0, TxSizes.CodedArea(size)), end, ref contexts);
        for (int i = 0; i < end; i++)
            _levels[places[i]] = 0;
        // Nothing beyond the picture counts.
        int seen = Math.Min(width >> 2, seenWidth - x);
        above[..seen].Fill(contexts.Context);
        above[seen..(width >> 2)].Clear();
        seen = Math.Min(height >> 2, seenHeight - y);
        left[..seen].Fill(contexts.Context);
        left[seen..(height >> 2)].Clear();
    }

    private static BlockSize PlaneSizeOf(CodedBlock block, int plane) =>
        plane == 0 ? block.Mode.Size : BlockSizes.PlaneSize(block.Mode.Size, 1, 1)!.Value;

    private (int Width, int Height) SeenOf(CodedBlock block, int plane)
    {
        int width = Math.Min(BlockSizes.MiWidth(block.Mode.Size), _header.MiCols - block.MiCol),
            height = Math.Min(BlockSizes.MiHeight(block.Mode.Size), _header.MiRows - block.MiRow);
        return plane == 0 ? (width, height) : (width + 1 >> 1, height + 1 >> 1);
    }

    private Span<byte> AboveOf(CodedBlock block, int plane) => _above[plane].AsSpan(block.MiCol >> (plane > 0 ? 1 : 0));

    private Span<byte> LeftOf(CodedBlock block, int plane) =>
        _left[plane].AsSpan((block.MiRow & Side - 1) >> (plane > 0 ? 1 : 0));
}
