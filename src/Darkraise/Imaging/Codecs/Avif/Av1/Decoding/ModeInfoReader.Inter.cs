// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/decoder/decodemv.c, av1/common/pred_common.c, av1/common/pred_common.h, av1/common/blockd.h, av1/common/mvref_common.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Decoding;

// read_inter_frame_mode_info: a block of an inter frame, which predicts from other frames or, as in an intra frame,
// from its own.
internal sealed partial class ModeInfoReader
{
    // BWDREF_FRAME and ALTREF_FRAME.
    internal const int BackwardRef = 5;
    internal const int AltRef = 7;

    // SEG_LVL_REF_FRAME and SEG_LVL_GLOBALMV.
    private const int SegmentRef = 5;
    private const int SegmentGlobal = 7;

    internal const int ModeCount = 13;

    internal const int CompoundModes = 8;

    private const int WedgeTypes = 16;

    // SWITCHABLE_FILTERS.
    internal const int SwitchableFilters = 3;

    // LEAST_SQUARES_SAMPLES_MAX.
    private const int MaxWarpSamples = 8;

    private readonly FrameReferences? _references;

    // neighbors_ref_counts: how often the blocks above and to the left use each reference.
    private readonly int[] _refCounts = new int[AltRef + 1];

    // size_group_lookup.
    internal static ReadOnlySpan<byte> SizeGroup => [0, 0, 0, 1, 1, 1, 2, 2, 2, 3, 3, 3, 3, 3, 3, 3, 0, 0, 1, 1, 2, 2];

    private void ReadInterFrameBlock(BlockInfo block, int xMis, int yMis, BlockInfo? above, BlockInfo? left)
    {
        RangeDecoder reader = _reader!;
        FrameContext fc = _fc!;
        int r = block.MiRow;
        int c = block.MiCol;
        if (_header.SegmentationEnabled && (_header.SegIdPreSkip || !_header.SegmentationUpdateMap))
            ReadInterSegment(block, xMis, yMis, above, left);

        int segment = block.SegmentId;
        BlockSize size = block.Mode.Size;
        bool isWide = BlockSizes.MiWidth(size) >= 2 && BlockSizes.MiHeight(size) >= 2;
        if (
            _header.SkipModePresent
            && isWide
            && !HasFeature(segment, SegmentSkip)
            && !HasFeature(segment, SegmentRef)
            && !HasFeature(segment, SegmentGlobal)
        )
        {
            int context = (above?.SkipMode == true ? 1 : 0) + (left?.SkipMode == true ? 1 : 0);
            block.SkipMode = reader.ReadSymbol(fc.SkipModeCdfs(context), 2) != 0;
        }

        block.Mode.Skip = block.SkipMode || ReadSkip(segment, above, left);
        if (_header.SegmentationEnabled && _header.SegmentationUpdateMap && !_header.SegIdPreSkip)
            ReadInterSegment(block, xMis, yMis, above, left);
        ReadCdef(r, c, xMis, yMis, block.Mode.Skip);
        ReadDeltaQ(block, r, c);
        block.QIndex = _currentQIndex;

        segment = block.SegmentId;
        bool lossless = _header.Lossless[segment];
        bool isInter =
            block.SkipMode
            || (
                HasFeature(segment, SegmentRef)
                    ? _header.FeatureData[segment, SegmentRef] > 0
                    : HasFeature(segment, SegmentGlobal)
                        || reader.ReadSymbol(fc.IntraInterCdf(IntraInterContext(above, left)), 2) != 0
            );
        if (isInter)
        {
            block.Mode.YMode = PredictionMode.Dc;
            block.Mode.UvMode = UvPredictionMode.Dc;
            ReadInterModes(block, isWide, above, left);
            ReadInterTxSize(block, lossless);
        }
        else
        {
            block.Mode.YMode = (PredictionMode)reader.ReadSymbol(fc.YModeCdf(SizeGroup[(int)size]), ModeCount);
            ReadIntraModes(block, lossless, above, left);
        }
    }

    private bool HasFeature(int segment, int feature) => _header.SegmentationEnabled && _header.FeatureEnabled[segment, feature];

    // read_inter_segment_id.
    private void ReadInterSegment(BlockInfo block, int xMis, int yMis, BlockInfo? above, BlockInfo? left)
    {
        int r = block.MiRow;
        int c = block.MiCol;
        byte[]? previous = _references!.Segments;
        if (_header.SegmentationUpdateMap)
        {
            bool isRead = _header.SegIdPreSkip || !block.Mode.Skip;
            if (isRead && _header.SegmentationTemporalUpdate)
            {
                int context = (above?.IsSegmentPredicted == true ? 1 : 0) + (left?.IsSegmentPredicted == true ? 1 : 0);
                block.IsSegmentPredicted = _reader!.ReadSymbol(_fc!.SegPredCdf(context), 2) != 0;
            }

            if (!block.IsSegmentPredicted)
            {
                block.SegmentId = ReadSegmentId(r, c, xMis, yMis, skip: !isRead);
                return;
            }
        }

        int segment = previous is null ? 0 : FrameHeader.MaxSegments - 1;
        for (int y = 0; previous is not null && y < yMis; y++)
        {
            foreach (byte id in previous.AsSpan((r + y) * _miCols + c, xMis))
                segment = Math.Min(segment, id);
        }

        block.SegmentId = segment;
        for (int y = 0; y < yMis; y++)
        {
            int at = (r + y) * _miCols + c;
            if (_header.SegmentationUpdateMap || previous is null)
                _segmentMap.AsSpan(at, xMis).Fill((byte)segment);
            else
                previous.AsSpan(at, xMis).CopyTo(_segmentMap.AsSpan(at));
        }
    }

    // read_inter_block_mode_info.
    private void ReadInterModes(BlockInfo block, bool isWide, BlockInfo? above, BlockInfo? left)
    {
        RangeDecoder reader = _reader!;
        FrameContext fc = _fc!;
        BlockSize size = block.Mode.Size;
        int segment = block.SegmentId;
        ReadReferences(block, isWide, above, left);
        FindMotionVectors(block);

        int listed = 0;
        if (block.SkipMode)
        {
            block.InterMode = InterMode.NearestNearest;
        }
        else if (HasFeature(segment, SegmentSkip) || HasFeature(segment, SegmentGlobal))
        {
            block.InterMode = InterMode.Global;
        }
        else
        {
            block.InterMode = block.IsCompound
                ? InterMode.NearestNearest + (byte)reader.ReadSymbol(fc.InterCompoundModeCdf(CompoundContext()), CompoundModes)
                : ReadInterMode();
            listed = ReadListIndex(block.InterMode);
        }

        ReadVectors(block, listed);

        if (_sequence.EnableInterintraCompound && !block.SkipMode && !block.IsCompound && IsInterIntraSize(size))
        {
            int group = SizeGroup[(int)size];
            if (reader.ReadSymbol(fc.InterintraCdf(group), 2) != 0)
            {
                block.Ref1 = 0;
                block.InterIntra = (InterIntraMode)reader.ReadSymbol(fc.InterintraModeCdf(group), 4);
                block.UsesWedge = reader.ReadSymbol(fc.WedgeInterintraCdf((int)size), 2) != 0;
                if (block.UsesWedge)
                    block.WedgeIndex = (byte)reader.ReadSymbol(fc.WedgeIdxCdf((int)size), WedgeTypes);
            }
        }

        Span<int> points = stackalloc int[4 * MaxWarpSamples];
        int samples = 0;
        if (_header.IsMotionModeSwitchable && !block.SkipMode && block.Ref1 < 0 && isWide)
            block.Motion = ReadMotionMode(block, points, out samples);
        if (block.IsCompound && !block.SkipMode)
            ReadCompound(block, above, left);
        ReadFilters(block, isWide, above, left);
        if (block.Motion == MotionMode.Warped)
        {
            if (samples > 1)
                samples = SelectWarpSamples(points[..(4 * samples)], block);
            block.Warp = WarpModel.Estimate(
                points[..(4 * samples)],
                BlockSizes.MiWidth(size),
                BlockSizes.MiHeight(size),
                block.Mv0,
                block.MiCol,
                block.MiRow
            );
        }
    }

    // is_interintra_allowed_bsize; each of those sizes has wedges too.
    private static bool IsInterIntraSize(BlockSize size) => size is >= BlockSize.Block8x8 and <= BlockSize.Block32x32;

    // av1_is_wedge_used.
    private static bool HasWedges(BlockSize size) => IsInterIntraSize(size) || size is BlockSize.Block8x32 or BlockSize.Block32x8;

    // read_ref_frames.
    private void ReadReferences(BlockInfo block, bool isWide, BlockInfo? above, BlockInfo? left)
    {
        int segment = block.SegmentId;
        if (block.SkipMode)
        {
            block.Ref0 = (sbyte)(_header.SkipModeRefs[0] + 1);
            block.Ref1 = (sbyte)(_header.SkipModeRefs[1] + 1);
            return;
        }

        if (HasFeature(segment, SegmentRef))
        {
            block.Ref0 = (sbyte)_header.FeatureData[segment, SegmentRef];
            return;
        }

        if (HasFeature(segment, SegmentSkip) || HasFeature(segment, SegmentGlobal))
        {
            block.Ref0 = 1;
            return;
        }

        int[] n = CountReferences(above, left);
        int forward = n[1] + n[2] + n[3] + n[4];
        int backward = n[5] + n[6] + n[7];
        RangeDecoder reader = _reader!;
        FrameContext fc = _fc!;
        if (isWide && _header.ReferenceSelect && reader.ReadSymbol(fc.CompInterCdf(ReferenceModeContext(above, left)), 2) != 0)
        {
            if (reader.ReadSymbol(fc.CompRefTypeCdf(CompoundRefContext(above, left)), 2) == 0)
            {
                if (Read(fc.UniCompRefCdf(Compare(forward, backward), 0)))
                    (block.Ref0, block.Ref1) = (BackwardRef, AltRef);
                else if (!Read(fc.UniCompRefCdf(Compare(n[2], n[3] + n[4]), 1)))
                    (block.Ref0, block.Ref1) = (1, 2);
                else
                    (block.Ref0, block.Ref1) = (1, (sbyte)(Read(fc.UniCompRefCdf(Compare(n[3], n[4]), 2)) ? 4 : 3));
                return;
            }

            if (!Read(fc.CompRefCdf(Compare(n[1] + n[2], n[3] + n[4]), 0)))
                block.Ref0 = (sbyte)(Read(fc.CompRefCdf(Compare(n[1], n[2]), 1)) ? 2 : 1);
            else
                block.Ref0 = (sbyte)(Read(fc.CompRefCdf(Compare(n[3], n[4]), 2)) ? 4 : 3);
            if (Read(fc.CompBwdrefCdf(Compare(n[5] + n[6], n[7]), 0)))
                block.Ref1 = AltRef;
            else
                block.Ref1 = (sbyte)(Read(fc.CompBwdrefCdf(Compare(n[5], n[6]), 1)) ? 6 : 5);
            return;
        }

        if (Read(fc.SingleRefCdf(Compare(forward, backward), 0)))
        {
            if (Read(fc.SingleRefCdf(Compare(n[5] + n[6], n[7]), 1)))
                block.Ref0 = AltRef;
            else
                block.Ref0 = (sbyte)(Read(fc.SingleRefCdf(Compare(n[5], n[6]), 5)) ? 6 : 5);
        }
        else if (Read(fc.SingleRefCdf(Compare(n[1] + n[2], n[3] + n[4]), 2)))
        {
            block.Ref0 = (sbyte)(Read(fc.SingleRefCdf(Compare(n[3], n[4]), 4)) ? 4 : 3);
        }
        else
        {
            block.Ref0 = (sbyte)(Read(fc.SingleRefCdf(Compare(n[1], n[2]), 3)) ? 2 : 1);
        }

        bool Read(Span<ushort> cdf) => reader.ReadSymbol(cdf, 2) != 0;
    }

    // The contexts of what av1_get_pred_context_* compare: how often two sorts of references are used nearby.
    internal static int Compare(int a, int b) =>
        a == b ? 1
        : a < b ? 0
        : 2;

    // av1_collect_neighbors_ref_counts.
    internal int[] CountReferences(BlockInfo? above, BlockInfo? left)
    {
        Array.Clear(_refCounts);
        Count(above);
        Count(left);
        return _refCounts;

        void Count(BlockInfo? neighbour)
        {
            if (neighbour is not { Ref0: > 0 })
                return;
            _refCounts[neighbour.Ref0]++;
            if (neighbour.IsCompound)
                _refCounts[neighbour.Ref1]++;
        }
    }

    // av1_get_intra_inter_context.
    internal static int IntraInterContext(BlockInfo? above, BlockInfo? left)
    {
        if (above is not null && left is not null)
            return !above.IsInter && !left.IsInter ? 3
                : !above.IsInter || !left.IsInter ? 1
                : 0;
        return (above ?? left) is { IsInter: false } ? 2 : 0;
    }

    private static bool IsBackward(BlockInfo block) => block.Ref0 >= BackwardRef;

    // av1_get_reference_mode_context.
    internal static int ReferenceModeContext(BlockInfo? above, BlockInfo? left)
    {
        if (above is not null && left is not null)
        {
            if (!above.IsCompound && !left.IsCompound)
                return IsBackward(above) != IsBackward(left) ? 1 : 0;
            if (above.IsCompound && left.IsCompound)
                return 4;
            BlockInfo single = above.IsCompound ? left : above;
            return IsBackward(single) || !single.IsInter ? 3 : 2;
        }

        if ((above ?? left) is not BlockInfo edge)
            return 1;
        return edge.IsCompound ? 3
            : IsBackward(edge) ? 1
            : 0;
    }

    // has_uni_comp_refs: both references lie on one side of the frame.
    private static bool IsOneSided(BlockInfo block) => block.IsCompound && IsBackward(block) == block.Ref1 >= BackwardRef;

    // av1_get_comp_reference_type_context.
    internal static int CompoundRefContext(BlockInfo? above, BlockInfo? left)
    {
        if (above is not null && left is not null)
        {
            if (!above.IsInter && !left.IsInter)
                return 2;
            if (!above.IsInter || !left.IsInter)
            {
                BlockInfo inter = above.IsInter ? above : left;
                return !inter.IsCompound ? 2
                    : IsOneSided(inter) ? 3
                    : 1;
            }

            bool isSameSide = IsBackward(above) == IsBackward(left);
            if (!above.IsCompound && !left.IsCompound)
                return isSameSide ? 3 : 1;
            if (!above.IsCompound || !left.IsCompound)
            {
                if (!IsOneSided(above.IsCompound ? above : left))
                    return 1;
                return isSameSide ? 4 : 3;
            }

            if (!IsOneSided(above) && !IsOneSided(left))
                return 0;
            if (!IsOneSided(above) || !IsOneSided(left))
                return 2;
            return above.Ref0 == BackwardRef == (left.Ref0 == BackwardRef) ? 4 : 3;
        }

        if ((above ?? left) is not { IsInter: true, IsCompound: true } edge)
            return 2;
        return IsOneSided(edge) ? 4 : 0;
    }

    // av1_mode_context_analyzer of a compound block.
    internal int CompoundContext()
    {
        ReadOnlySpan<byte> map = [0, 1, 1, 1, 1, 1, 2, 3, 4, 4, 4, 4, 5, 6, 7];
        return map[(_modeContext >> RefContext >> 1) * 5 + Math.Min(_modeContext & 7, 4)];
    }

    // read_inter_mode.
    private InterMode ReadInterMode()
    {
        RangeDecoder reader = _reader!;
        FrameContext fc = _fc!;
        if (reader.ReadSymbol(fc.NewmvCdf(_modeContext & 7), 2) == 0)
            return InterMode.New;
        if (reader.ReadSymbol(fc.ZeromvCdf((_modeContext >> GlobalContext) & 1), 2) == 0)
            return InterMode.Global;
        return reader.ReadSymbol(fc.RefmvCdf(_modeContext >> RefContext), 2) == 0 ? InterMode.Nearest : InterMode.Near;
    }

    // read_drl_idx: which of the candidates the mode takes.
    private int ReadListIndex(InterMode mode)
    {
        bool isNear = mode is InterMode.Near or InterMode.NearNear or InterMode.NearNew or InterMode.NewNear;
        if (!isNear && mode is not (InterMode.New or InterMode.NewNew))
            return 0;
        int first = isNear ? 1 : 0;
        int index = 0;
        for (int i = first; i < first + 2; i++)
        {
            if (_stackCount <= i + 1)
                continue;
            int more = _reader!.ReadSymbol(_fc!.DrlCdf(ListContext(i)), 2);
            index = i - first + more;
            if (more == 0)
                break;
        }

        return index;
    }

    // av1_drl_ctx.
    internal int ListContext(int i)
    {
        bool isThis = _stackWeight[i] >= RefCatLevel;
        bool isNext = _stackWeight[i + 1] >= RefCatLevel;
        return isThis && !isNext ? 1
            : !isThis && !isNext ? 2
            : 0;
    }

    // The candidates as read_inter_block_mode_info takes them, and assign_mv.
    private void ReadVectors(BlockInfo block, int listed)
    {
        InterMode mode = block.InterMode;
        if (mode is InterMode.Global or InterMode.GlobalGlobal)
        {
            block.Mv0 = _global;
            block.Mv1 = _globalSecond;
        }
        else if (!block.IsCompound)
        {
            MotionVector nearest = LowerPrecision(_stackCount > 0 ? _stack[0] : _global);
            block.Mv0 = mode switch
            {
                InterMode.Nearest => nearest,
                InterMode.Near when listed > 0 => _stack[1 + listed],
                InterMode.Near => LowerPrecision(_stackCount > 1 ? _stack[1] : _global),
                _ => ReadVector(_stackCount > 1 ? _stack[listed] : nearest),
            };
        }
        else
        {
            bool isNewFirst = mode is InterMode.NewNearest or InterMode.NewNear or InterMode.NewNew;
            bool isNewSecond = mode is InterMode.NearestNew or InterMode.NearNew or InterMode.NewNew;
            int near = mode is InterMode.NearNear or InterMode.NearNew or InterMode.NewNear ? 1 + listed : 0;
            int coded = mode == InterMode.NewNew ? listed : near;
            block.Mv0 = isNewFirst ? ReadVector(_stack[coded]) : LowerPrecision(_stack[near]);
            block.Mv1 = isNewSecond ? ReadVector(_stackSecond[coded]) : LowerPrecision(_stackSecond[near]);
        }

        if (!IsInRange(block.Mv0) || !IsInRange(block.Mv1))
            throw new MalformedFileException("An AV1 motion vector is too long.");

        static bool IsInRange(MotionVector v) => v.Row is > MvLow and < MvUpp && v.Col is > MvLow and < MvUpp;
    }

    // read_mv with the nmvc CDFs.
    private MotionVector ReadVector(MotionVector from)
    {
        int joint = _reader!.ReadSymbol(_fc!.NmvcJointsCdf(), MvJoints);
        int row = from.Row + (joint is 2 or 3 ? ReadMvComponent(row: true) : 0);
        int col = from.Col + (joint is 1 or 3 ? ReadMvComponent(row: false) : 0);
        return new MotionVector((short)row, (short)col);
    }

    // read_mv_component.
    private int ReadMvComponent(bool row)
    {
        RangeDecoder reader = _reader!;
        FrameContext fc = _fc!;
        int sign = reader.ReadSymbol(row ? fc.NmvcComps0SignCdf() : fc.NmvcComps1SignCdf(), 2);
        int mvClass = reader.ReadSymbol(row ? fc.NmvcComps0ClassesCdf() : fc.NmvcComps1ClassesCdf(), MvClasses);
        int whole = 0;
        int magnitude = 0;
        if (mvClass == 0)
        {
            whole = reader.ReadSymbol(row ? fc.NmvcComps0Class0Cdf() : fc.NmvcComps1Class0Cdf(), Class0Size);
        }
        else
        {
            for (int i = 0; i < mvClass; i++)
                whole |= reader.ReadSymbol(row ? fc.NmvcComps0BitsCdf(i) : fc.NmvcComps1BitsCdf(i), 2) << i;
            magnitude = Class0Size << (mvClass + 2);
        }

        int fraction = 3;
        int eighth = 1;
        if (!_header.ForceIntegerMv)
        {
            Span<ushort> fractions =
                mvClass == 0
                    ? row
                        ? fc.NmvcComps0Class0FpCdf(whole)
                        : fc.NmvcComps1Class0FpCdf(whole)
                    : row
                        ? fc.NmvcComps0FpCdf()
                        : fc.NmvcComps1FpCdf();
            fraction = reader.ReadSymbol(fractions, 4);
            if (_header.AllowHighPrecisionMv)
            {
                Span<ushort> eighths =
                    mvClass == 0
                        ? row
                            ? fc.NmvcComps0Class0HpCdf()
                            : fc.NmvcComps1Class0HpCdf()
                        : row
                            ? fc.NmvcComps0HpCdf()
                            : fc.NmvcComps1HpCdf();
                eighth = reader.ReadSymbol(eighths, 2);
            }
        }

        magnitude += ((whole << 3) | (fraction << 1) | eighth) + 1;
        return sign != 0 ? -magnitude : magnitude;
    }

    // read_motion_mode, with the blocks around that a warp can be estimated from (av1_findSamples).
    private MotionMode ReadMotionMode(BlockInfo block, Span<int> points, out int samples)
    {
        samples = 0;
        if (!HasOverlap(block) || (!_header.ForceIntegerMv && block.InterMode == InterMode.Global && IsWarped(block.Ref0)))
            return MotionMode.Simple;
        samples = FindWarpSamples(block, points);
        int size = (int)block.Mode.Size;
        bool allowsWarp =
            samples > 0
            && _header.AllowWarpedMotion
            && !_header.ForceIntegerMv
            && !_references!.Frames[block.Ref0 - 1].IsScaled(_header);
        return (MotionMode)(
            allowsWarp ? _reader!.ReadSymbol(_fc!.MotionModeCdf(size), 3) : _reader!.ReadSymbol(_fc!.ObmcCdf(size), 2)
        );
    }

    // av1_count_overlappable_neighbors: whether any block above or to the left is an inter block. One 4 samples wide
    // counts by the second of its pair, which has their chroma.
    private bool HasOverlap(BlockInfo block)
    {
        int r = block.MiRow;
        int c = block.MiCol;
        if (Up(r))
        {
            int end = Math.Min(c + BlockSizes.MiWidth(block.Mode.Size), _miCols);
            for (int x = c; x < end; )
            {
                BlockInfo neighbour = _grid[(r - 1) * _miCols + x]!;
                int step = Math.Min(BlockSizes.MiWidth(neighbour.Mode.Size), 16);
                if (step == 1)
                {
                    x &= ~1;
                    neighbour = _grid[(r - 1) * _miCols + x + 1]!;
                    step = 2;
                }

                if (neighbour.IsInter)
                    return true;
                x += step;
            }
        }

        if (!Left(c))
            return false;
        int last = Math.Min(r + BlockSizes.MiHeight(block.Mode.Size), _miRows);
        for (int y = r; y < last; )
        {
            BlockInfo neighbour = _grid[y * _miCols + c - 1]!;
            int step = Math.Min(BlockSizes.MiHeight(neighbour.Mode.Size), 16);
            if (step == 1)
            {
                y &= ~1;
                neighbour = _grid[(y + 1) * _miCols + c - 1]!;
                step = 2;
            }

            if (neighbour.IsInter)
                return true;
            y += step;
        }

        return false;
    }

    // av1_findSamples: the middles of the blocks around with the same single reference, here and in the reference, in
    // 1/8 samples from the block's origin.
    private int FindWarpSamples(BlockInfo block, Span<int> points)
    {
        int r = block.MiRow;
        int c = block.MiCol;
        int bw = BlockSizes.MiWidth(block.Mode.Size);
        int bh = BlockSizes.MiHeight(block.Mode.Size);
        int count = 0;
        bool takesTopLeft = true;
        bool takesTopRight = true;
        if (Up(r))
        {
            BlockInfo neighbour = _grid[(r - 1) * _miCols + c]!;
            int wide = BlockSizes.MiWidth(neighbour.Mode.Size);
            if (bw <= wide)
            {
                int offset = -(c % wide);
                takesTopLeft = offset >= 0;
                takesTopRight = offset + wide <= bw;
                Add(points, neighbour, 0, -1, offset, 1);
            }
            else
            {
                for (int i = 0; i < Math.Min(bw, _miCols - c) && count < MaxWarpSamples; i += wide)
                {
                    neighbour = _grid[(r - 1) * _miCols + c + i]!;
                    wide = BlockSizes.MiWidth(neighbour.Mode.Size);
                    Add(points, neighbour, 0, -1, i, 1);
                }
            }
        }

        if (Left(c) && count < MaxWarpSamples)
        {
            BlockInfo neighbour = _grid[r * _miCols + c - 1]!;
            int high = BlockSizes.MiHeight(neighbour.Mode.Size);
            if (bh <= high)
            {
                int offset = -(r % high);
                takesTopLeft &= offset >= 0;
                Add(points, neighbour, offset, 1, 0, -1);
            }
            else
            {
                for (int i = 0; i < Math.Min(bh, _miRows - r) && count < MaxWarpSamples; i += high)
                {
                    neighbour = _grid[(r + i) * _miCols + c - 1]!;
                    high = BlockSizes.MiHeight(neighbour.Mode.Size);
                    Add(points, neighbour, i, 1, 0, -1);
                }
            }
        }

        if (takesTopLeft && Up(r) && Left(c) && count < MaxWarpSamples)
            Add(points, _grid[(r - 1) * _miCols + c - 1]!, 0, -1, 0, -1);
        if (takesTopRight && count < MaxWarpSamples && IsInTile(r - 1, c + bw) && HasTopRight(block, r, c, Math.Max(bw, bh)))
            Add(points, _grid[(r - 1) * _miCols + c + bw]!, 0, -1, bw, 1);
        return count;

        void Add(Span<int> points, BlockInfo neighbour, int row, int rowSign, int col, int colSign)
        {
            if (neighbour.Ref0 != block.Ref0 || neighbour.Ref1 >= 0)
                return;
            int x = 8 * (col * 4 + colSign * BlockSizes.Width(neighbour.Mode.Size) / 2 - 1);
            int y = 8 * (row * 4 + rowSign * BlockSizes.Height(neighbour.Mode.Size) / 2 - 1);
            points[4 * count] = x;
            points[4 * count + 1] = y;
            points[4 * count + 2] = x + neighbour.Mv0.Col;
            points[4 * count + 3] = y + neighbour.Mv0.Row;
            count++;
        }
    }

    // av1_selectSamples: only those that move about as the block does, but at least one.
    private static int SelectWarpSamples(Span<int> points, BlockInfo block)
    {
        BlockSize size = block.Mode.Size;
        int most = Math.Clamp(Math.Max(BlockSizes.Width(size), BlockSizes.Height(size)), 16, 112);
        int count = 0;
        for (int i = 0; i < points.Length; i += 4)
        {
            int difference =
                Math.Abs(points[i + 2] - points[i] - block.Mv0.Col) + Math.Abs(points[i + 3] - points[i + 1] - block.Mv0.Row);
            if (difference <= most)
                points.Slice(i, 4).CopyTo(points[(4 * count++)..]);
        }

        return Math.Max(count, 1);
    }

    // How two predictions are put together: comp_group_idx, compound_idx and interinter_comp.
    private void ReadCompound(BlockInfo block, BlockInfo? above, BlockInfo? left)
    {
        RangeDecoder reader = _reader!;
        FrameContext fc = _fc!;
        int size = (int)block.Mode.Size;
        if (_sequence.EnableMaskedCompound)
        {
            int context = Math.Min(5, MaskContext(above) + MaskContext(left));
            block.IsCompoundMasked = reader.ReadSymbol(fc.CompGroupIdxCdf(context), 2) != 0;
        }

        if (!block.IsCompoundMasked)
        {
            if (!_sequence.EnableJntComp)
                return;
            block.IsCompoundAverage = reader.ReadSymbol(fc.CompoundIndexCdf(CompoundIndexContext(block, above, left)), 2) != 0;
            block.Compound = block.IsCompoundAverage ? CompoundType.Average : CompoundType.Distance;
            return;
        }

        bool isWedge = HasWedges(block.Mode.Size) && reader.ReadSymbol(fc.CompoundTypeCdf(size), 2) == 0;
        block.Compound = isWedge ? CompoundType.Wedge : CompoundType.Difference;
        if (isWedge)
        {
            block.WedgeIndex = (byte)reader.ReadSymbol(fc.WedgeIdxCdf(size), WedgeTypes);
            block.WedgeSign = reader.ReadBit() != 0;
        }
        else
        {
            block.IsMaskInverse = reader.ReadLiteral(1) != 0;
        }

        static int MaskContext(BlockInfo? neighbour) =>
            neighbour is null ? 0
            : neighbour.IsCompound ? (neighbour.IsCompoundMasked ? 1 : 0)
            : neighbour.Ref0 == AltRef ? 3
            : 0;
    }

    // get_comp_index_context.
    internal int CompoundIndexContext(BlockInfo block, BlockInfo? above, BlockInfo? left)
    {
        bool isEven = Math.Abs(DistanceTo(block.Ref0)) == Math.Abs(DistanceTo(block.Ref1));
        return AverageContext(above) + AverageContext(left) + (isEven ? 3 : 0);

        static int AverageContext(BlockInfo? neighbour) =>
            neighbour is null ? 0
            : neighbour.IsCompound ? (neighbour.IsCompoundAverage ? 1 : 0)
            : neighbour.Ref0 == AltRef ? 1
            : 0;
    }

    // read_mb_interp_filter.
    private void ReadFilters(BlockInfo block, bool isWide, BlockInfo? above, BlockInfo? left)
    {
        int filter = _header.InterpolationFilter;
        bool isNeeded = !block.SkipMode && block.Motion != MotionMode.Warped && !IsGlobalWarp();
        if (filter != InterpolationFilter.Switchable || !isNeeded)
        {
            block.FilterX = block.FilterY = (byte)(
                filter == InterpolationFilter.Switchable ? InterpolationFilter.Regular : filter
            );
            return;
        }

        block.FilterY = Read(0);
        block.FilterX = _sequence.EnableDualFilter ? Read(1) : block.FilterY;

        byte Read(int direction)
        {
            int context = FilterContext(block, above, left, direction);
            return (byte)_reader!.ReadSymbol(_fc!.SwitchableInterpCdf(context), SwitchableFilters);
        }

        // is_nontrans_global_motion: an unmoved reference counts.
        bool IsGlobalWarp() =>
            isWide
            && block.InterMode is InterMode.Global or InterMode.GlobalGlobal
            && _header.GlobalMotion[block.Ref0 - 1].Type != WarpType.Translation
            && (!block.IsCompound || _header.GlobalMotion[block.Ref1 - 1].Type != WarpType.Translation);
    }

    // av1_get_pred_context_switchable_interp.
    internal static int FilterContext(BlockInfo block, BlockInfo? above, BlockInfo? left, int direction)
    {
        int leftFilter = FilterOf(left);
        int aboveFilter = FilterOf(above);
        int context =
            leftFilter == aboveFilter ? leftFilter
            : leftFilter == SwitchableFilters ? aboveFilter
            : aboveFilter == SwitchableFilters ? leftFilter
            : SwitchableFilters;
        return context + (block.IsCompound ? 4 : 0) + direction * 8;

        int FilterOf(BlockInfo? neighbour) =>
            neighbour is null || (neighbour.Ref0 != block.Ref0 && neighbour.Ref1 != block.Ref0) ? SwitchableFilters
            : direction == 0 ? neighbour.FilterY
            : neighbour.FilterX;
    }
}
