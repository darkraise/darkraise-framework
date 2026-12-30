// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/decoder/decodemv.c, av1/common/pred_common.c, av1/common/pred_common.h, av1/common/blockd.h, av1/common/mvref_common.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

// The contexts for an encoder, which puts blocks into the grid itself and asks for what a reader would find around them.
internal sealed partial class ModeInfoReader
{
    // newmv_ctx, zeromv_ctx and refmv_ctx of the block FindMotionVectors was called for last.
    internal int NewVectorContext => _modeContext & 7;

    internal int GlobalVectorContext => (_modeContext >> GlobalContext) & 1;

    internal int RefVectorContext => _modeContext >> RefContext;

    // Its candidates, the likeliest first.
    internal int CandidateCount => _stackCount;

    internal (MotionVector First, MotionVector Second) Candidate(int i) => (_stack[i], _stackSecond[i]);

    internal (MotionVector First, MotionVector Second) Global => (_global, _globalSecond);

    // The tile that blocks lie in from now on, with nothing to the left.
    internal void EnterTile(int miRow, int miCol, int miRowEnd, int miColEnd)
    {
        (_tileRow, _tileCol, _tileRowEnd, _tileColEnd) = (miRow, miCol, miRowEnd, miColEnd);
        StartSuperblockRow();
    }

    // Nothing lies above these columns.
    internal void ClearAbove(int c, int count)
    {
        _abovePartition.AsSpan(c, count).Clear();
        _aboveTxfm.AsSpan(c, count).Fill(LargestTxSide);
    }

    internal void Place(BlockInfo block)
    {
        int xMis = Math.Min(BlockSizes.MiWidth(block.Mode.Size), _miCols - block.MiCol);
        int yMis = Math.Min(BlockSizes.MiHeight(block.Mode.Size), _miRows - block.MiRow);
        for (int y = 0; y < yMis; y++)
            _grid.AsSpan((block.MiRow + y) * _miCols + block.MiCol, xMis).Fill(block);
    }

    internal void Record(BlockInfo block) =>
        Motion?.Record(
            block,
            Math.Min(BlockSizes.MiWidth(block.Mode.Size), _miCols - block.MiCol),
            Math.Min(BlockSizes.MiHeight(block.Mode.Size), _miRows - block.MiRow)
        );

    internal BlockInfo? Above(int r, int c) => Up(r) ? _grid[(r - 1) * _miCols + c] : null;

    internal BlockInfo? LeftOf(int r, int c) => Left(c) ? _grid[r * _miCols + c - 1] : null;

    // A row of the grid from (r, c) on.
    internal Span<BlockInfo?> Row(int r, int c, int count) => _grid.AsSpan(r * _miCols + c, count);

    // The contexts of a block, whose sides are in 4x4 units: partitions and transform sizes, above and to the left.
    internal void SaveContexts(int r, int c, int width, int height, Span<byte> to)
    {
        int row = r & (MaxMib - 1);
        _abovePartition.AsSpan(c, width).CopyTo(to);
        _aboveTxfm.AsSpan(c, width).CopyTo(to[width..]);
        _leftPartition.AsSpan(row, height).CopyTo(to[(2 * width)..]);
        _leftTxfm.AsSpan(row, height).CopyTo(to[(2 * width + height)..]);
    }

    internal void RestoreContexts(int r, int c, int width, int height, ReadOnlySpan<byte> from)
    {
        int row = r & (MaxMib - 1);
        from[..width].CopyTo(_abovePartition.AsSpan(c));
        from.Slice(width, width).CopyTo(_aboveTxfm.AsSpan(c));
        from.Slice(2 * width, height).CopyTo(_leftPartition.AsSpan(row));
        from.Slice(2 * width + height, height).CopyTo(_leftTxfm.AsSpan(row));
    }

    // txfm_partition_update for a transform at (r, c) of the frame.
    internal void SetTxContexts(int r, int c, TxSize txSize, TxSize region)
    {
        _aboveTxfm.AsSpan(c, TxSizes.Width(region) >> 2).Fill((byte)TxSizes.Width(txSize));
        _leftTxfm.AsSpan(r & (MaxMib - 1), TxSizes.Height(region) >> 2).Fill((byte)TxSizes.Height(txSize));
    }
}
