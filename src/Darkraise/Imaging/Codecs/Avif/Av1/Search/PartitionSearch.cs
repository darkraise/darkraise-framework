// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/partition_search.c, av1/encoder/partition_strategy.c, av1/encoder/encodeframe_utils.h, av1/encoder/rd.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.Imaging.Codecs.Avif.Av1.Rd;
using Darkraise.Imaging.Codecs.Avif.Av1.Search;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Imaging.Codecs.Avif.Av1;

// The search's winner for one block: its mode info and its luma transform types by 4x4 unit of the block.
internal sealed record BlockChoice(BlockModeInfo Mode, TxType[]? Types);

// Speed 6's partition search, av1_rd_pick_partition for a key frame: PARTITION_NONE, _SPLIT, _HORZ and _VERT with the
// all-intra prunes the speed features turn on (the intra CNN prune included), then encode_sb of the chosen tree. The AB
// and 4-way shapes are not searched: with ext_partition_eval_thresh at BLOCK_128X128 libaom enters them only when no
// partition beat an unbounded cost, which the split recursion rules out. Not ported, each an RD loss where libaom would
// have picked it: blocks of a side of 4 in a subsampled layout, the must_find_valid_partition retry, and libaom's edge
// partitions (a block not wholly inside the coded area splits, at no cost).
internal sealed partial class Av1FrameEncoder
{
    private const int SplitParts = 4;

    // RD_STATS.
    private record struct RdStats(int Rate, long Distortion, long RdCost)
    {
        internal static readonly RdStats Invalid = new(int.MaxValue, long.MaxValue, long.MaxValue);
    }

    // PC_TREE: the partition chosen for a square block and the winners of the candidates it searched.
    private sealed class SearchNode
    {
        internal PartitionType Partition = PartitionType.None;
        internal BlockChoice? None;
        internal readonly BlockChoice?[] Horizontal = new BlockChoice?[2];
        internal readonly BlockChoice?[] Vertical = new BlockChoice?[2];
        internal readonly SearchNode?[] Split = new SearchNode?[SplitParts];
    }

    // PartitionSearchState's switches.
    private struct PartitionState
    {
        internal bool NoneAllowed;
        internal bool DoSquareSplit;
        internal bool DoRectangularSplit;
        internal bool HorzAllowed;
        internal bool VertAllowed;
        internal bool PruneHorz;
        internal bool PruneVert;
        internal bool Terminate;

        internal void DisableRect()
        {
            DoRectangularSplit = false;
            HorzAllowed = false;
            VertAllowed = false;
        }

        internal void SquareSplitOnly()
        {
            NoneAllowed = false;
            DoSquareSplit = true;
            DisableRect();
        }
    }

    // One context snapshot per square size from 64x64 down to 4x4 (av1_save_context), and the source's zero
    // reference for the 4x4 variances.
    private byte[][]? _snapshots;
    private readonly ushort[] _zeros = new ushort[4];

    // PartitionSearchInfo: the superblock's CNN outputs once computed, their log_q feature, and the quad_tree_idx of the
    // block being searched (0 at the superblock, 4 * parent + index + 1 below it).
    private float[]? _cnn;
    private bool _cnnValid;
    private float _cnnLogQ;
    private int _quadTreeIdx;

    // av1_rd_pick_partition at the superblock, then encode_sb with OUTPUT_ENABLED over the tree it chose.
    private void EncodeSearchedSuperblock(int sbRow, int sbCol)
    {
        _snapshots ??= [.. Enumerable.Range(0, 5).Select(level => new byte[SnapshotBytes(SuperblockMi >> level)])];

        // intra_sb_rdmult_modifier from the superblock's 4x4 log variances, applied by setup_block_rdmult.
        (double varMin, double varMax) = LogSubBlockVariance(sbRow, sbCol, BlockSize.Block64x64);
        int modifier = 128;
        if (varMin < 2.0 && varMax > 4.0)
            modifier -= varMax - varMin > 8.0 ? 48 : (int)((varMax - varMin) * 6);
        _blockRdMult = Math.Max((int)(((long)_rdMult * modifier) >> 7), 1);

        _quadTreeIdx = 0;
        _cnnValid = false;
        var root = new SearchNode();
        RdPickPartition(sbRow, sbCol, BlockSize.Block64x64, RdStats.Invalid, root, 0, out _);
        EncodeTree(sbRow, sbCol, BlockSize.Block64x64, root, dryRun: false);
    }

    // av1_rd_pick_partition for the square block at (r, c): whether a partition beat bestRdc, with its stats.
    private bool RdPickPartition(int r, int c, BlockSize size, RdStats bestRdc, SearchNode node, int index, out RdStats rdCost)
    {
        SpeedFeatures sf = _features!;
        rdCost = RdStats.Invalid;
        if (bestRdc.RdCost < 0)
            return false;

        int n4 = BlockSizes.MiWidth(size);
        int miStep = n4 / 2;
        bool hasRows = r + miStep < _miRows;
        bool hasCols = c + miStep < _miCols;
        bool atLeast8x8 = size >= BlockSize.Block8x8;
        int rdmult = _blockRdMult;
        bool found = false;

        var state = new PartitionState
        {
            NoneAllowed = hasRows && hasCols,
            DoSquareSplit = atLeast8x8,
            DoRectangularSplit = atLeast8x8,
        };
        state.HorzAllowed = state.DoRectangularSplit && hasCols && ChromaSizeValid(size, PartitionType.Horz);
        state.VertAllowed = state.DoRectangularSplit && hasRows && ChromaSizeValid(size, PartitionType.Vert);
        if (size > sf.UseSquarePartitionOnlyThreshold)
        {
            state.HorzAllowed &= !hasRows;
            state.VertAllowed &= !hasCols;
        }

        int partitionContext = atLeast8x8 ? _modeInfo.PartitionContext(r, c, size) : 0;
        int PartitionCost(PartitionType type) =>
            atLeast8x8 ? _modeCosts.Partition[partitionContext * ModeCosts.PartitionTypes + (int)type] : 0;

        bestRdc = RdCostUpdate(rdmult, bestRdc);
        byte[] snapshot = _snapshots![Level(size)];
        SaveContexts(r, c, size, snapshot);

        PrunePartitionsBeforeSearch(r, c, size, ref state);
        PruneByMaxMinSize(size, hasRows && hasCols, ref state);
        // A block reaching past the coded area splits (8x8 blocks never do: MiUnits is even), where libaom keeps one
        // half of which fits.
        if (r + n4 > _miRows || c + n4 > _miCols)
        {
            state.SquareSplitOnly();
        }
        else if (size == BlockSize.Block8x8 && (_subX | _subY) != 0)
        {
            // libaom would search the 4x4 split a split-only prune asks for; without it NONE stays, so that a block
            // under an unbounded cost always finds a partition.
            state.NoneAllowed = true;
            state.DoSquareSplit = false;
            state.DisableRect();
        }

        // The all-intra 4x4 variance deviation prune.
        if (size >= BlockSize.Block16x16 || sf.PruneRectPartUsing4x4VarDeviation)
        {
            (double varMin, double varMax) = LogSubBlockVariance(r, c, size);
            if (size >= BlockSize.Block16x16 && varMin < 0.272 && varMax - varMin > 3.0)
            {
                state.NoneAllowed = false;
                state.Terminate = false;
                state.DoSquareSplit = true;
            }
            else if (sf.PruneRectPartUsing4x4VarDeviation && varMax - varMin < 3.0)
            {
                state.DoRectangularSplit = false;
            }
        }

        // none_partition_search.
        long noneRd = 0;
        long partNoneRd = long.MaxValue;
        if (!state.Terminate && state.NoneAllowed)
        {
            int ptCost = atLeast8x8 ? PartitionCost(PartitionType.None) : 0;
            RdStats partitionRd = RdCostUpdate(rdmult, new RdStats(ptCost, 0, 0));
            RdStats bestRemain = Subtract(rdmult, bestRdc, partitionRd);
            RdStats thisRdc = RdCostUpdate(rdmult, PickBlock(r, c, size, PartitionType.None, bestRemain, out node.None));
            noneRd = thisRdc.RdCost;
            if (thisRdc.Rate != int.MaxValue)
            {
                if (atLeast8x8)
                    thisRdc = thisRdc with { Rate = thisRdc.Rate + ptCost };
                thisRdc = thisRdc with { RdCost = IntraModeSearch.RdCost(rdmult, thisRdc.Rate, thisRdc.Distortion) };
                partNoneRd = thisRdc.RdCost;
                if (thisRdc.RdCost < bestRdc.RdCost)
                {
                    bestRdc = thisRdc;
                    found = true;
                    if (atLeast8x8)
                        node.Partition = PartitionType.None;
                }

                if (sf.PruneRectPartUsingNonePredMode)
                    PruneRectByNoneMode(r, c, size, node.None!.Mode.YMode, ref state);
            }

            RestoreContexts(r, c, size, snapshot);
        }

        // split_partition_search.
        long partSplitRd = long.MaxValue;
        if (!state.Terminate && state.DoSquareSplit)
        {
            BlockSize subsize = ModeInfoWriter.Subsize(size, PartitionType.Split);
            int splitCost = hasRows && hasCols ? PartitionCost(PartitionType.Split) : 0;
            var sum = new RdStats(splitCost, 0, IntraModeSearch.RdCost(rdmult, splitCost, 0));
            int idx;
            for (idx = 0; idx < SplitParts && sum.RdCost < bestRdc.RdCost; idx++)
            {
                int rowOffset = (idx >> 1) * miStep;
                int colOffset = (idx & 1) * miStep;
                if (r + rowOffset >= _miRows || c + colOffset >= _miCols)
                    continue;
                RdStats bestRemain = Subtract(rdmult, bestRdc, sum);
                var child = new SearchNode();
                node.Split[idx] = child;
                int quadTreeIdx = _quadTreeIdx;
                _quadTreeIdx = 4 * quadTreeIdx + idx + 1;
                if (!RdPickPartition(r + rowOffset, c + colOffset, subsize, bestRemain, child, idx, out RdStats childRdc))
                {
                    sum = RdStats.Invalid;
                    break;
                }

                _quadTreeIdx = quadTreeIdx;

                sum = RdCostUpdate(
                    rdmult,
                    sum with
                    {
                        Rate = sum.Rate + childRdc.Rate,
                        Distortion = sum.Distortion + childRdc.Distortion,
                    }
                );
            }

            partSplitRd = sum.RdCost;
            if (idx == SplitParts && sum.RdCost < bestRdc.RdCost)
            {
                sum = sum with { RdCost = IntraModeSearch.RdCost(rdmult, sum.Rate, sum.Distortion) };
                if (sum.RdCost < bestRdc.RdCost)
                {
                    bestRdc = sum;
                    found = true;
                    node.Partition = PartitionType.Split;
                }
            }
            else if (sf.LessRectangularCheckLevel > 0 && (sf.LessRectangularCheckLevel == 2 || idx <= 2))
            {
                state.DoRectangularSplit &= !(noneRd > 0 && noneRd < sum.RdCost);
            }

            if (size <= sf.DefaultMaxPartitionSize || size == BlockSize.Block64x64)
                RestoreContexts(r, c, size, snapshot);
        }

        if (
            sf.EarlyTermAfterNoneSplit
            && partNoneRd == long.MaxValue
            && partSplitRd == long.MaxValue
            && size != BlockSize.Block64x64
        )
        {
            state.Terminate = true;
        }

        // rectangular_partition_search: HORZ, then VERT.
        for (int i = 0; i < 2; i++)
        {
            bool horizontal = i == 0;
            bool allowed = horizontal ? state.HorzAllowed : state.VertAllowed;
            bool pruned = horizontal ? state.PruneHorz : state.PruneVert;
            bool activeEdge = horizontal ? ActiveEdge(r, miStep, _miRows) : ActiveEdge(c, miStep, _miCols);
            if (state.Terminate || !allowed || pruned || !(state.DoRectangularSplit || activeEdge))
                continue;
            PartitionType type = horizontal ? PartitionType.Horz : PartitionType.Vert;
            BlockSize subsize = ModeInfoWriter.Subsize(size, type);
            BlockChoice?[] choices = horizontal ? node.Horizontal : node.Vertical;
            int cost = PartitionCost(type);
            var sum = new RdStats(cost, 0, IntraModeSearch.RdCost(rdmult, cost, 0));
            PickRect(r, c, 0);
            if (sum.RdCost < bestRdc.RdCost && (horizontal ? hasRows : hasCols))
            {
                EncodeBlock(r, c, subsize, type, choices[0], dryRun: true);
                PickRect(horizontal ? r + miStep : r, horizontal ? c : c + miStep, 1);
            }

            if (sum.RdCost < bestRdc.RdCost)
            {
                sum = sum with { RdCost = IntraModeSearch.RdCost(rdmult, sum.Rate, sum.Distortion) };
                if (sum.RdCost < bestRdc.RdCost)
                {
                    bestRdc = sum;
                    found = true;
                    node.Partition = type;
                }
            }

            RestoreContexts(r, c, size, snapshot);

            // rd_pick_rect_partition.
            void PickRect(int row, int col, int part)
            {
                RdStats bestRemain = Subtract(rdmult, bestRdc, sum);
                RdStats thisRdc = RdCostUpdate(rdmult, PickBlock(row, col, subsize, type, bestRemain, out choices[part]));
                sum =
                    thisRdc.Rate == int.MaxValue
                        ? sum with
                        {
                            RdCost = long.MaxValue,
                        }
                        : RdCostUpdate(
                            rdmult,
                            sum with
                            {
                                Rate = sum.Rate + thisRdc.Rate,
                                Distortion = sum.Distortion + thisRdc.Distortion,
                            }
                        );
            }
        }

        rdCost = bestRdc;
        if (found && size != BlockSize.Block64x64 && ShouldDryRun(size, index, sf.DefaultMaxPartitionSize))
            EncodeTree(r, c, size, node, dryRun: true);
        return found;
    }

    // pick_sb_modes for a key frame block: av1_rd_pick_intra_mode_sb under bestRd (use_best_rd_for_pruning), with
    // the block's winner in choice (null where no mode beat bestRd).
    private RdStats PickBlock(int r, int c, BlockSize size, PartitionType partition, RdStats bestRd, out BlockChoice? choice)
    {
        choice = null;
        if (bestRd.RdCost < 0)
            return RdStats.Invalid;
        bestRd = RdCostUpdate(_blockRdMult, bestRd);

        (PredictionMode above, PredictionMode left, int skipContext) = _modeInfo.Neighbours(r, c);
        IntraBlock block = Geometry(0, r, c, size, partition, _modeInfo.EdgeFilterType(r, c, size, 0));
        Av1Plane source = _source[0];
        int stride = source.Width;
        int width = BlockSizes.Width(size);
        int height = BlockSizes.Height(size);
        uint variance = IntraModeSearch.SourceVariance(
            source.Samples.AsSpan(r * 4 * stride + c * 4),
            stride,
            width,
            height,
            _settings.BitDepth
        );
        var inputs = new IntraSearchInputs(
            _settings.BitDepth,
            _quantizer,
            _blockRdMult,
            _modeCosts,
            above,
            left,
            skipContext,
            variance,
            _features!
        );
        var luma = new LumaRdContext(
            _settings.BaseQIndex,
            _coefficientCosts,
            _modeInfo.TxSizeContext(r, c, size),
            EntropySlice(_aboveEntropy[0], c, width >> 2),
            EntropySlice(_leftEntropy[0], r & (SuperblockMi - 1), height >> 2)
        );
        ChromaRdContext? chroma = null;
        if (_planes > 1 && ModeInfoWriter.IsChromaReference(r, c, size, _subX, _subY))
        {
            BlockSize planeSize = BlockSizes.PlaneSize(size, _subX, _subY)!.Value;
            int x4 = ((c * 4) >> _subX) >> 2;
            int y4 = (((r * 4) >> _subY) >> 2) & ((SuperblockMi >> _subY) - 1);
            int w4 = BlockSizes.Width(planeSize) >> 2;
            int h4 = BlockSizes.Height(planeSize) >> 2;
            bool cflAllowed = ModeInfoWriter.CflAllowed(size, _lossless, _subX, _subY);
            chroma = new ChromaRdContext(
                Geometry(1, r, c, size, partition, _modeInfo.EdgeFilterType(r, c, size, 1)),
                _source[1].Samples,
                _source[2].Samples,
                _reconstruction[1].Samples,
                _reconstruction[2].Samples,
                _source[1].Width,
                EntropySlice(_aboveEntropy[1], x4, w4),
                EntropySlice(_leftEntropy[1], y4, h4),
                EntropySlice(_aboveEntropy[2], x4, w4),
                EntropySlice(_leftEntropy[2], y4, h4),
                cflAllowed,
                cflAllowed ? _cfl : null
            );
        }

        IntraSearchResult result = IntraModeSearch.PickRd(
            block,
            source.Samples,
            _reconstruction[0].Samples,
            stride,
            inputs,
            luma,
            chroma,
            bestRd.RdCost
        );
        if (result.Rate == int.MaxValue)
            return RdStats.Invalid;
        choice = new BlockChoice(
            new BlockModeInfo
            {
                Size = size,
                YMode = result.Mode,
                YAngleDelta = result.AngleDelta,
                Filter = result.Filter,
                UvMode = result.UvMode,
                UvAngleDelta = result.UvAngleDelta,
                CflAlphaIndex = result.CflAlphaIndex,
                CflAlphaSigns = result.CflAlphaSigns,
                TxSize = result.TxSize,
            },
            result.TxTypes
        );
        return new RdStats(result.Rate, result.Distortion, result.RdCost);
    }

    // encode_sb over a searched tree: the partition (coded unless a dry run), its blocks, then
    // update_ext_partition_context.
    private void EncodeTree(int r, int c, BlockSize size, SearchNode node, bool dryRun)
    {
        if (r >= _miRows || c >= _miCols)
            return;
        PartitionType partition = size >= BlockSize.Block8x8 ? node.Partition : PartitionType.None;
        if (!dryRun && size >= BlockSize.Block8x8)
            _modeInfo.WritePartition(r, c, size, partition);
        BlockSize subsize = ModeInfoWriter.Subsize(size, partition);
        int half = BlockSizes.MiWidth(size) / 2;
        switch (partition)
        {
            case PartitionType.None:
                EncodeBlock(r, c, subsize, partition, node.None, dryRun);
                break;
            case PartitionType.Horz:
                EncodeBlock(r, c, subsize, partition, node.Horizontal[0], dryRun);
                if (r + half < _miRows)
                    EncodeBlock(r + half, c, subsize, partition, node.Horizontal[1], dryRun);
                break;
            case PartitionType.Vert:
                EncodeBlock(r, c, subsize, partition, node.Vertical[0], dryRun);
                if (c + half < _miCols)
                    EncodeBlock(r, c + half, subsize, partition, node.Vertical[1], dryRun);
                break;
            default:
                int step = Math.Max(half, 1);
                for (int i = 0; i < SplitParts; i++)
                {
                    if (node.Split[i] is SearchNode child)
                        EncodeTree(r + (i >> 1) * step, c + (i & 1) * step, subsize, child, dryRun);
                }

                break;
        }

        if (partition != PartitionType.Split || size == BlockSize.Block8x8)
            _modeInfo.UpdatePartitionContext(r, c, size, partition);
    }

    // av1_prune_partitions_before_search's intra prunes: the rectangular evaluation threshold, the qindex prune and
    // the sub-8x8 prune.
    private void PrunePartitionsBeforeSearch(int r, int c, BlockSize size, ref PartitionState state)
    {
        SpeedFeatures sf = _features!;
        if (size > sf.RectPartitionEvalThresh)
            state.DisableRect();
        int qindex = _settings.BaseQIndex;
        if (sf.PruneRectangularSplitBasedOnQidx == 1)
        {
            if (size == BlockSize.Block8x8 && qindex < 35)
                state.DisableRect();
        }
        else if (sf.PruneRectangularSplitBasedOnQidx == 2)
        {
            const int squareStep = BlockSize.Block32x32 - BlockSize.Block16x16;
            int maxSize = Math.Max((int)BlockSize.Block32x32 - (qindex * 3 / 256) * squareStep, (int)BlockSize.Block4x4);
            if ((int)size < Math.Min(maxSize, (int)BlockSize.Block32x32))
                state.DisableRect();
        }

        if (sf.PruneSub8x8PartitionLevel != 0 && size == BlockSize.Block8x8)
        {
            (BlockSize? above, BlockSize? left) = _modeInfo.NeighbourSizes(r, c);
            bool prune =
                sf.PruneSub8x8PartitionLevel == 2
                || (above is BlockSize a && left is BlockSize l && (l > BlockSize.Block8x8 || a > BlockSize.Block8x8));
            if (prune)
            {
                state.DoSquareSplit = false;
                state.DisableRect();
            }
        }

        if (
            sf.IntraCnnBasedPartPruneLevel != 0
            && size >= BlockSize.Block8x8
            && r + BlockSizes.MiWidth(size) <= _miRows
            && c + BlockSizes.MiWidth(size) <= _miCols
        )
        {
            CnnPrune(r, c, size, sf.IntraCnnBasedPartPruneLevel, ref state);
        }
    }

    // intra_mode_cnn_partition for a whole square block of 8x8 to 64x64: the CNN runs at the superblock, and the block's
    // branch network may force a split or forbid one.
    private void CnnPrune(int r, int c, BlockSize size, int level, ref PartitionState state)
    {
        Av1Plane source = _source[0];
        if (size == BlockSize.Block64x64 && !_cnnValid)
        {
            _cnn ??= new float[IntraCnnPartition.OutputSize];
            IntraCnnPartition.Predict(
                source.Samples,
                source.Width,
                source.Width,
                source.Height,
                c * 4,
                r * 4,
                _settings.BitDepth,
                _cnn
            );
            int dcStep = Quantizer.DcStep(_settings.BaseQIndex, _settings.BitDepth) >> (_settings.BitDepth - 8);
            _cnnLogQ = IntraCnnPartition.LogQ(dcStep);
            _cnnValid = true;
        }

        if (!_cnnValid)
            return;
        CnnPartitionDecision decision = IntraCnnPartition.Decide(
            _cnn,
            BlockSizes.Width(size),
            _quadTreeIdx,
            _cnnLogQ,
            source.Width,
            source.Height
        );
        if ((decision & CnnPartitionDecision.SplitOnly) != 0)
        {
            if (level != 1)
                state.NoneAllowed = false;
            state.DoSquareSplit = true;
            state.DisableRect();
        }

        if ((decision & CnnPartitionDecision.NoSplit) != 0)
            state.DoSquareSplit = false;
    }

    // av1_prune_partitions_by_max_min_bsize with the speed's default limits.
    private void PruneByMaxMinSize(BlockSize size, bool whole, ref PartitionState state)
    {
        int side = BlockSizes.Width(size);
        if (side > BlockSizes.Width(_features!.DefaultMaxPartitionSize))
        {
            state.SquareSplitOnly();
        }
        else if (side <= BlockSizes.Width(_features.DefaultMinPartitionSize))
        {
            state.DisableRect();
            if (whole)
                state.DoSquareSplit = false;
            state.NoneAllowed = !state.DoSquareSplit;
        }
    }

    // prune_rect_part_using_none_pred_mode.
    private void PruneRectByNoneMode(int r, int c, BlockSize size, PredictionMode mode, ref PartitionState state)
    {
        switch (mode)
        {
            case PredictionMode.Dc or PredictionMode.Smooth:
                (BlockSize? above, BlockSize? left) = _modeInfo.NeighbourSizes(r, c);
                int area = BlockSizes.Width(size) * BlockSizes.Height(size);
                bool larger =
                    (left is BlockSize l && BlockSizes.Width(l) * BlockSizes.Height(l) > area)
                    || (above is BlockSize a && BlockSizes.Width(a) * BlockSizes.Height(a) > area);
                if (larger)
                {
                    state.PruneHorz = true;
                    state.PruneVert = true;
                }

                break;
            case PredictionMode.D67 or PredictionMode.V or PredictionMode.D113:
                state.PruneHorz = true;
                break;
            case PredictionMode.D157 or PredictionMode.H or PredictionMode.D203:
                state.PruneVert = true;
                break;
        }
    }

    // log_sub_block_var: the least and greatest log1p(variance / 16) over the block's 4x4 luma units inside the frame.
    private (double Min, double Max) LogSubBlockVariance(int r, int c, BlockSize size)
    {
        Av1Plane source = _source[0];
        int stride = source.Width;
        int width = Math.Min(BlockSizes.Width(size), (_miCols - c) * 4);
        int height = Math.Min(BlockSizes.Height(size), (_miRows - r) * 4);
        double min = int.MaxValue;
        double max = 0.0;
        for (int i = 0; i < height; i += 4)
        {
            for (int j = 0; j < width; j += 4)
            {
                ReadOnlySpan<ushort> unit = source.Samples.AsSpan((r * 4 + i) * stride + c * 4 + j);
                int variance = (int)Distortion.Variance(unit, stride, _zeros, 0, 4, 4, _settings.BitDepth, out _);
                min = Math.Min(min, variance);
                max = Math.Max(max, variance);
            }
        }

        return (Av1Math.Log1P(min / 16.0), Av1Math.Log1P(max / 16.0));
    }

    // get_plane_block_size of the partition's subsize is not BLOCK_INVALID.
    private bool ChromaSizeValid(BlockSize size, PartitionType partition) =>
        BlockSizes.PlaneSize(ModeInfoWriter.Subsize(size, partition), _subX, _subY) is not null;

    // av1_active_h_edge and av1_active_v_edge in one pass: whether the frame's first or last row (column) falls in
    // [position, position + step).
    private static bool ActiveEdge(int position, int step, int units) =>
        position == 0 || (units >= position && units < position + step);

    // should_do_dry_run_encode_for_current_block with 64x64 superblocks.
    private static bool ShouldDryRun(BlockSize size, int index, BlockSize maxPartitionSize)
    {
        if (size > maxPartitionSize)
            return false;
        if (index != 3)
            return true;
        return size == maxPartitionSize && maxPartitionSize != BlockSize.Block32x32;
    }

    // av1_rd_cost_update.
    private static RdStats RdCostUpdate(int rdmult, RdStats stats) =>
        stats.Rate < int.MaxValue && stats.Distortion < long.MaxValue && stats.RdCost < long.MaxValue
            ? stats with
            {
                RdCost = CalculateRdCost(rdmult, stats.Rate, stats.Distortion),
            }
            : RdStats.Invalid;

    // av1_rd_stats_subtraction.
    private static RdStats Subtract(int rdmult, RdStats left, RdStats right)
    {
        if (
            left.Rate == int.MaxValue
            || right.Rate == int.MaxValue
            || left.Distortion == long.MaxValue
            || right.Distortion == long.MaxValue
            || left.RdCost == long.MaxValue
            || right.RdCost == long.MaxValue
        )
        {
            return RdStats.Invalid;
        }

        int rate = left.Rate - right.Rate;
        long distortion = left.Distortion - right.Distortion;
        return new RdStats(rate, distortion, CalculateRdCost(rdmult, rate, distortion));
    }

    // av1_calculate_rd_cost: RDCOST, or RDCOST_NEG_R for a negative rate.
    private static long CalculateRdCost(int rdmult, int rate, long distortion) =>
        rate >= 0 ? IntraModeSearch.RdCost(rdmult, rate, distortion) : distortion * 128 - (((long)-rate * rdmult + 256) >> 9);

    // The snapshot index of a square size: 0 for 64x64 to 4 for 4x4.
    private static int Level(BlockSize size) => 4 - BlockSizes.MiWidthLog2(size);

    private int SnapshotBytes(int n4) => ModeInfoWriter.ContextBytes(n4) + _planes * (n4 + SuperblockMi);

    // av1_save_context: each plane's above entropy contexts over the block and its left contexts of the superblock
    // row, then the partition and transform size contexts.
    private void SaveContexts(int r, int c, BlockSize size, byte[] buffer)
    {
        int n4 = BlockSizes.MiWidth(size);
        int offset = 0;
        for (int p = 0; p < _planes; p++)
        {
            (int start, int count) = AboveRange(p, c, n4);
            _aboveEntropy[p].AsSpan(start, count).CopyTo(buffer.AsSpan(offset));
            offset += n4;
            _leftEntropy[p].CopyTo(buffer.AsSpan(offset));
            offset += SuperblockMi;
        }

        _modeInfo.SaveContexts(c, n4, buffer.AsSpan(offset));
    }

    // av1_restore_context of what SaveContexts copied.
    private void RestoreContexts(int r, int c, BlockSize size, byte[] buffer)
    {
        int n4 = BlockSizes.MiWidth(size);
        int offset = 0;
        for (int p = 0; p < _planes; p++)
        {
            (int start, int count) = AboveRange(p, c, n4);
            buffer.AsSpan(offset, count).CopyTo(_aboveEntropy[p].AsSpan(start));
            offset += n4;
            buffer.AsSpan(offset, _leftEntropy[p].Length).CopyTo(_leftEntropy[p]);
            offset += SuperblockMi;
        }

        _modeInfo.RestoreContexts(c, n4, buffer.AsSpan(offset));
    }

    // The plane's above entropy contexts a block n4 luma units wide at column c covers, within the frame.
    private (int Start, int Count) AboveRange(int plane, int c, int n4)
    {
        int sx = plane == 0 ? 0 : _subX;
        int start = c >> sx;
        int count = Math.Max(n4 >> sx, 1);
        return (start, Math.Max(Math.Min(count, _aboveEntropy[plane].Length - start), 0));
    }

    // A copy of count entropy bytes from start, zero past the array's end.
    private static byte[] EntropySlice(byte[] contexts, int start, int count)
    {
        var slice = new byte[Math.Max(count, 1)];
        int available = Math.Clamp(contexts.Length - start, 0, slice.Length);
        contexts.AsSpan(start, available).CopyTo(slice);
        return slice;
    }
}
