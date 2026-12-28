using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Inter;
using Darkraise.Imaging.Codecs.Heic.Hevc.Intra;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;

// What P and B slices add to the syntax of 7.3.8: skipped and inter CUs, their prediction units and motion vector
// differences.
internal sealed partial class HevcPictureDecoder
{
    private HevcMotion[] _motion = [];

    // Null until a slice has motion, which those of HEIC never do.
    private HevcMotionDerivation? _derivation;
    private HevcInterPredictor? _predictor;
    private bool _isInter;

    // interSplitFlag, 7.4.9.8.
    private bool _isInterSplit;
    private HevcPartMode _partMode;
    private int _cuDepth;

    private void BeginInter()
    {
        if (_references is null)
            return;
        (_derivation ??= new HevcMotionDerivation(_maps)).Begin(_header.Inter!, _references);
        (_predictor ??= new HevcInterPredictor(_sps)).Begin(_picture, _header.Inter!, _references);
    }

    // cu_skip_flag and pred_mode_flag of 7.3.8.5, and the whole CU when it is an inter one; false when it is intra.
    private bool TryInterUnit(int x0, int y0, int log2Size, int depth)
    {
        int size = 1 << log2Size;
        int context = (IsSkipped(x0 - 1, y0) ? 1 : 0) + (IsSkipped(x0, y0 - 1) ? 1 : 0);
        bool skipped = Bin(HevcContexts.CuSkipFlag + context);
        if (!skipped && Bin(HevcContexts.PredModeFlag))
            return false;

        _isInter = true;
        _cuDepth = depth;
        byte flags = (byte)((skipped ? HevcPictureMaps.SkippedFlag : 0) | (_bypass ? HevcPictureMaps.BypassFlag : 0));
        Fill(_ctDepth, x0, y0, size, (byte)depth);
        Fill(_flags, x0, y0, size, flags);
        Fill(_intraMode, x0, y0, size, (byte)HevcIntraPredictor.Dc);
        MarkEdges(x0, y0, size);

        _partMode = skipped ? HevcPartMode.Whole : ReadPartMode(log2Size);
        _derivation!.Region = _region;
        _derivation.Enter(x0, y0, size, _partMode);
        bool merged = false;
        int half = size >> 1;
        int quarter = size >> 2;
        switch (_partMode)
        {
            case HevcPartMode.Whole:
                merged = PredictionUnit(x0, y0, size, size, 0, skipped);
                break;
            case HevcPartMode.TwoRows:
                Rows(half);
                break;
            case HevcPartMode.SmallAbove:
                Rows(quarter);
                break;
            case HevcPartMode.SmallBelow:
                Rows(size - quarter);
                break;
            case HevcPartMode.TwoColumns:
                Columns(half);
                break;
            case HevcPartMode.SmallLeft:
                Columns(quarter);
                break;
            case HevcPartMode.SmallRight:
                Columns(size - quarter);
                break;
            default:
                PredictionUnit(x0, y0, half, half, 0, false);
                PredictionUnit(x0 + half, y0, half, half, 1, false);
                PredictionUnit(x0, y0 + half, half, half, 2, false);
                PredictionUnit(x0 + half, y0 + half, half, half, 3, false);
                MarkParts(x0 + half, y0, size, isVertical: true);
                MarkParts(x0, y0 + half, size, isVertical: false);
                break;
        }

        // rqt_root_cbf.
        if (!skipped && ((_partMode == HevcPartMode.Whole && merged) || Bin(HevcContexts.RqtRootCbf)))
        {
            int maxDepth = _sps.MaxTransformHierarchyDepthInter;
            _isInterSplit = maxDepth == 0 && _partMode != HevcPartMode.Whole;
            TransformTree(x0, y0, x0, y0, log2Size, 0, 0, false, maxDepth, false, false);
        }

        MarkReconstructed(x0, y0, size);
        KeepQpY(x0, y0, size);
        return true;

        void Rows(int first)
        {
            PredictionUnit(x0, y0, size, first, 0, false);
            PredictionUnit(x0, y0 + first, size, size - first, 1, false);
            MarkParts(x0, y0 + first, size, isVertical: false);
        }

        void Columns(int first)
        {
            PredictionUnit(x0, y0, first, size, 0, false);
            PredictionUnit(x0 + first, y0, size - first, size, 1, false);
            MarkParts(x0 + first, y0, size, isVertical: true);
        }
    }

    private bool Bin(int context) => _cabac.DecodeBin(ref _contexts[context]) != 0;

    private bool IsSkipped(int x, int y) => Parsed(x, y) && (_flags[Unit(x, y)] & HevcPictureMaps.SkippedFlag) != 0;

    // Table 9-45.
    private HevcPartMode ReadPartMode(int log2Size)
    {
        if (Bin(HevcContexts.PartSize))
            return HevcPartMode.Whole;
        bool isRows = Bin(HevcContexts.PartSize + 1);
        if (log2Size == _sps.Log2MinCbSize)
        {
            if (isRows)
                return HevcPartMode.TwoRows;
            return log2Size == 3 || Bin(HevcContexts.PartSize + 2) ? HevcPartMode.TwoColumns : HevcPartMode.Quarters;
        }

        if (!_sps.AmpEnabled || Bin(HevcContexts.PartSize + 3))
            return isRows ? HevcPartMode.TwoRows : HevcPartMode.TwoColumns;
        bool isSecond = _cabac.DecodeBypass() != 0;
        if (isRows)
            return isSecond ? HevcPartMode.SmallBelow : HevcPartMode.SmallAbove;
        return isSecond ? HevcPartMode.SmallRight : HevcPartMode.SmallLeft;
    }

    // The edge between two parts, which deblocking filters where it is on its 8x8 grid.
    private void MarkParts(int x, int y, int size, bool isVertical)
    {
        int unit = Unit(x, y);
        for (int i = 0; i < size >> 2; i++)
        {
            if (isVertical)
                _flags[unit + (i * _unitsWide)] |= HevcPictureMaps.LeftPartFlag;
            else
                _flags[unit + i] |= HevcPictureMaps.TopPartFlag;
        }
    }

    // prediction_unit(), 7.3.8.6, its motion (8.5.3.2) and its samples (8.5.3.3). Returns merge_flag.
    private bool PredictionUnit(int x, int y, int width, int height, int part, bool skipped)
    {
        HevcInterHeader inter = _header.Inter!;
        bool merged = skipped || Bin(HevcContexts.MergeFlag);
        HevcMotion motion;
        if (merged)
        {
            int index = 0;
            if (inter.MaxNumMergeCand > 1 && Bin(HevcContexts.MergeIdx))
            {
                index = 1;
                while (index < inter.MaxNumMergeCand - 1 && _cabac.DecodeBypass() != 0)
                    index++;
            }

            motion = _derivation!.MergeMotion(x, y, width, height, part, index);
        }
        else
        {
            motion = ReadMotion(inter, x, y, width, height);
        }

        for (int row = 0; row < height >> 2; row++)
            _motion.AsSpan(Unit(x, y + (row << 2)), width >> 2).Fill(motion);
        _predictor!.Predict(x, y, width, height, motion);
        return merged;
    }

    private HevcMotion ReadMotion(HevcInterHeader inter, int x, int y, int width, int height)
    {
        // inter_pred_idc, Table 9-47: 8x4 and 4x8 blocks have one direction.
        bool uses0 = true;
        bool uses1 = false;
        if (inter.ActiveReferences[1] > 0)
        {
            uses1 = width + height != 12 && Bin(HevcContexts.InterPredIdc + _cuDepth);
            if (!uses1)
            {
                uses1 = Bin(HevcContexts.InterPredIdc + 4);
                uses0 = !uses1;
            }
        }

        HevcVector vector0 = default;
        HevcVector vector1 = default;
        int index0 = -1;
        int index1 = -1;
        if (uses0)
        {
            index0 = ReadRefIdx(inter.ActiveReferences[0]);
            HevcVector difference = ReadMvd();
            bool isSecond = Bin(HevcContexts.MvpFlag);
            vector0 = Sum(_derivation!.PredictVector(x, y, width, height, 0, index0, isSecond), difference);
        }

        if (uses1)
        {
            index1 = ReadRefIdx(inter.ActiveReferences[1]);
            HevcVector difference = inter.MvdL1Zero && uses0 ? default : ReadMvd();
            bool isSecond = Bin(HevcContexts.MvpFlag);
            vector1 = Sum(_derivation!.PredictVector(x, y, width, height, 1, index1, isSecond), difference);
        }

        return new HevcMotion(vector0, vector1, (sbyte)index0, (sbyte)index1);

        // (8-94) and the equations after it: vectors wrap at 16 bits.
        static HevcVector Sum(HevcVector a, HevcVector b) => new((short)(a.X + b.X), (short)(a.Y + b.Y));
    }

    // ref_idx_l0 and ref_idx_l1: a truncated unary code whose first two bins have contexts.
    private int ReadRefIdx(int active)
    {
        int index = 0;
        while (index < active - 1 && (index < 2 ? Bin(HevcContexts.RefIdx + index) : _cabac.DecodeBypass() != 0))
            index++;
        return index;
    }

    // mvd_coding(), 7.3.8.9.
    private HevcVector ReadMvd()
    {
        bool hasX = Bin(HevcContexts.AbsMvdGreater0Flag);
        bool hasY = Bin(HevcContexts.AbsMvdGreater0Flag);
        bool isLongX = hasX && Bin(HevcContexts.AbsMvdGreater1Flag);
        bool isLongY = hasY && Bin(HevcContexts.AbsMvdGreater1Flag);
        short x = ReadMvdPart(hasX, isLongX);
        return new HevcVector(x, ReadMvdPart(hasY, isLongY));
    }

    private short ReadMvdPart(bool isSet, bool isLong)
    {
        if (!isSet)
            return 0;
        int magnitude = isLong ? 2 + HevcBinarization.ReadExpGolomb(_cabac, 1) : 1;
        int value = _cabac.DecodeBypass() != 0 ? -magnitude : magnitude;
        if (value is < short.MinValue or > short.MaxValue)
            throw Malformed("An HEVC motion vector difference is outside its range.");
        return (short)value;
    }
}
