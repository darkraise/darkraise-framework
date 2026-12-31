// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/encode_coding_tree.c, src/strategies/generic/encode_coding_tree-generic.c, src/encoderstate.c, src/cabac.c, src/context.c, src/intra.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Intra;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;
using Darkraise.Imaging.Codecs.Heic.Hevc.Transform;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// The slice data syntax of 7.3.8, written once for counting and for coding.
internal static partial class HevcEncoderSyntax
{
    // The depth of a CU of 8 samples, the smallest, and of the 4x4 units it may be split into.
    private const int MaxDepth = 3;
    private const int UnitDepth = 4;

    // Within HevcContexts.QtCbf, where the chroma flags' contexts start.
    private const int ChromaCbf = 5;

    private const int Luma = 0;
    private const int Cb = 1;
    private const int Cr = 2;

    // prev_intra_luma_pred_flag, mpm_idx and rem_intra_luma_pred_mode of one unit, in the order Kvazaar's search counts
    // them: together. candidates holds the three most probable modes.
    internal static void LumaMode<TSink>(ref TSink sink, int mode, scoped ReadOnlySpan<int> candidates)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        int index = candidates[..3].IndexOf(mode);
        sink.Bin(HevcContexts.IntraPredMode, index >= 0 ? 1 : 0);
        LumaModeIndex(ref sink, mode, index, candidates);
    }

    // coding_tree_unit: the SAO syntax, then the coding quadtree with every residual, from the picture's Cells and the
    // CTU's levels and SAO.
    internal static void CodingTreeUnit<TSink>(ref TSink sink, HevcEncoderPicture picture, HevcCtu ctu)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        Sao(ref sink, picture, ctu);
        CodingQuadtree(ref sink, picture, ctu, ctu.X, ctu.Y, 0);
    }

    // The three most probable modes of 8.4.2 for the luma unit at (x, y); a neighbour above the CTU row counts as DC.
    internal static void MostProbableModes(HevcEncoderPicture picture, int x, int y, Span<int> candidates)
    {
        int left = x > 0 ? picture.CellAt(x - 1, y).LumaMode : HevcIntraPredictor.Dc;
        int above = y % HevcCtu.Size != 0 ? picture.CellAt(x, y - 1).LumaMode : HevcIntraPredictor.Dc;
        if (left != above)
        {
            candidates[0] = left;
            candidates[1] = above;
            if (left != HevcIntraPredictor.Planar && above != HevcIntraPredictor.Planar)
                candidates[2] = HevcIntraPredictor.Planar;
            else
                candidates[2] = left + above < 2 ? HevcIntraPredictor.Vertical : HevcIntraPredictor.Dc;
        }
        else if (left > HevcIntraPredictor.Dc)
        {
            candidates[0] = left;
            candidates[1] = ((left + 29) % 32) + 2;
            candidates[2] = ((left - 1) % 32) + 2;
        }
        else
        {
            candidates[0] = HevcIntraPredictor.Planar;
            candidates[1] = HevcIntraPredictor.Dc;
            candidates[2] = HevcIntraPredictor.Vertical;
        }
    }

    // The scan of a TU, luma or chroma, by its prediction mode and its luma unit's depth: diagonal but in 8x8 and 4x4 luma
    // and in 4x4 chroma.
    internal static int ScanIndex(int mode, int transformDepth) =>
        transformDepth < MaxDepth ? HevcScan.DiagonalIndex
        : mode is >= 6 and <= 14 ? HevcScan.VerticalIndex
        : mode is >= 22 and <= 30 ? HevcScan.HorizontalIndex
        : HevcScan.DiagonalIndex;

    private static void Sao<TSink>(ref TSink sink, HevcEncoderPicture picture, HevcCtu ctu)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        if (ctu.X > 0)
            sink.Bin(HevcContexts.SaoMergeFlag, ctu.MergeLeft ? 1 : 0);
        if (ctu.Y > 0 && !ctu.MergeLeft)
            sink.Bin(HevcContexts.SaoMergeFlag, ctu.MergeUp ? 1 : 0);
        if (ctu.MergeLeft || ctu.MergeUp)
            return;
        int maxOffset = (1 << (picture.Settings.BitDepth - 5)) - 1;
        for (int component = 0; component < picture.Source.Length; component++)
            SaoComponent(ref sink, ctu.Sao[component], component, maxOffset);
    }

    // Cr has Cb's type and edge class, which are not coded again.
    internal static void SaoComponent<TSink>(ref TSink sink, in HevcSaoParameters sao, int component, int maxOffset)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        if (component != Cr)
        {
            sink.Bin(HevcContexts.SaoTypeIdx, sao.Type != HevcSaoParameters.Off ? 1 : 0);
            if (sao.Type != HevcSaoParameters.Off)
                sink.Bypass(sao.Type == HevcSaoParameters.Edge ? 1u : 0u, 1);
        }

        if (sao.Type == HevcSaoParameters.Off)
            return;

        ReadOnlySpan<int> offsets = [sao.Offset0, sao.Offset1, sao.Offset2, sao.Offset3];
        foreach (int offset in offsets)
        {
            int size = Math.Abs(offset);
            int end = size < maxOffset ? 1 : 0;
            sink.Bypass(((1u << size) - 1) << end, size + end);
        }

        if (sao.Type == HevcSaoParameters.Edge)
        {
            if (component != Cr)
                sink.Bypass((uint)sao.EdgeClass, 2);
            return;
        }

        foreach (int offset in offsets)
        {
            if (offset != 0)
                sink.Bypass(offset < 0 ? 1u : 0u, 1);
        }

        sink.Bypass((uint)sao.BandPosition, 5);
    }

    private static void CodingQuadtree<TSink>(ref TSink sink, HevcEncoderPicture picture, HevcCtu ctu, int x, int y, int depth)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        bool isSplit = picture.CellAt(x, y).Depth > depth;
        if (depth < MaxDepth)
        {
            if (IsInside(picture, x, y, depth))
                sink.Bin(SplitContext(picture, x, y, depth), isSplit ? 1 : 0);
            else
                isSplit = true;
        }

        if (!isSplit)
        {
            CodingUnit(ref sink, picture, x, y, depth);
            TransformTree(ref sink, picture, ctu, x, y, depth, 0, true, true);
            return;
        }

        int half = HevcCtu.Size >> (depth + 1);
        for (int i = 0; i < 4; i++)
        {
            int childX = x + ((i & 1) * half);
            int childY = y + ((i >> 1) * half);
            if (childX < picture.Width && childY < picture.Height)
                CodingQuadtree(ref sink, picture, ctu, childX, childY, depth + 1);
        }
    }

    private static bool IsInside(HevcEncoderPicture picture, int x, int y, int depth)
    {
        int size = HevcCtu.Size >> depth;
        return x + size <= picture.Width && y + size <= picture.Height;
    }

    internal static int SplitContext(HevcEncoderPicture picture, int x, int y, int depth)
    {
        int context = HevcContexts.SplitCuFlag;
        if (x > 0 && picture.CellAt(x - 1, y).Depth > depth)
            context++;
        if (y > 0 && picture.CellAt(x, y - 1).Depth > depth)
            context++;
        return context;
    }

    // part_mode and the prediction modes; the flags of four units come before their indexes.
    private static void CodingUnit<TSink>(ref TSink sink, HevcEncoderPicture picture, int x, int y, int depth)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        bool isSplit = picture.CellAt(x, y).IsSplit;
        if (depth == MaxDepth)
            sink.Bin(HevcContexts.PartSize, isSplit ? 0 : 1);

        int units = isSplit ? 4 : 1;
        Span<int> candidates = stackalloc int[12];
        Span<int> modes = stackalloc int[4];
        Span<int> indexes = stackalloc int[4];
        for (int i = 0; i < units; i++)
        {
            int unitX = x + ((i & 1) * 4);
            int unitY = y + ((i >> 1) * 4);
            Span<int> own = candidates.Slice(3 * i, 3);
            MostProbableModes(picture, unitX, unitY, own);
            modes[i] = picture.CellAt(unitX, unitY).LumaMode;
            indexes[i] = own.IndexOf(modes[i]);
            sink.Bin(HevcContexts.IntraPredMode, indexes[i] >= 0 ? 1 : 0);
        }

        for (int i = 0; i < units; i++)
            LumaModeIndex(ref sink, modes[i], indexes[i], candidates.Slice(3 * i, 3));

        // intra_chroma_pred_mode 4: the mode of the first luma unit.
        if (picture.HasChroma)
            sink.Bin(HevcContexts.ChromaPredMode, 0);
    }

    // mpm_idx for index 0 to 2, rem_intra_luma_pred_mode for -1.
    private static void LumaModeIndex<TSink>(ref TSink sink, int mode, int index, scoped ReadOnlySpan<int> candidates)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        if (index == 0)
        {
            sink.Bypass(0, 1);
        }
        else if (index > 0)
        {
            sink.Bypass((uint)index + 1, 2);
        }
        else
        {
            int remaining = mode;
            foreach (int candidate in candidates[..3])
            {
                if (mode > candidate)
                    remaining--;
            }

            sink.Bypass((uint)remaining, 5);
        }
    }

    // transform_tree. split_transform_flag is never coded: a CU of 64 samples and one of four units are split by
    // inference, and max_transform_hierarchy_depth_intra 0 ends every other tree. transformDepth counts from the CTU,
    // level from the CU.
    private static void TransformTree<TSink>(
        ref TSink sink,
        HevcEncoderPicture picture,
        HevcCtu ctu,
        int x,
        int y,
        int transformDepth,
        int level,
        bool parentCb,
        bool parentCr
    )
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        // Chroma's flags and mode are those of the CU's first unit.
        ref readonly HevcCell cu = ref picture.CellAt(x & ~7, y & ~7);
        bool codesCb = cu.IsCoded(Cb, transformDepth);
        bool codesCr = cu.IsCoded(Cr, transformDepth);
        if (transformDepth < UnitDepth && picture.HasChroma)
        {
            if (parentCb)
                sink.Bin(HevcContexts.QtCbf + ChromaCbf + level, codesCb ? 1 : 0);
            if (parentCr)
                sink.Bin(HevcContexts.QtCbf + ChromaCbf + level, codesCr ? 1 : 0);
        }

        if (cu.TransformDepth > transformDepth)
        {
            int half = HevcCtu.Size >> (transformDepth + 1);
            for (int i = 0; i < 4; i++)
            {
                int childX = x + ((i & 1) * half);
                int childY = y + ((i >> 1) * half);
                TransformTree(ref sink, picture, ctu, childX, childY, transformDepth + 1, level + 1, codesCb, codesCr);
            }

            return;
        }

        ref readonly HevcCell unit = ref picture.CellAt(x, y);
        bool codesLuma = unit.IsCoded(Luma, transformDepth);
        sink.Bin(HevcContexts.QtCbf + (level == 0 ? 1 : 0), codesLuma ? 1 : 0);

        int log2Size = 6 - transformDepth;
        int left = x - ctu.X;
        int top = y - ctu.Y;
        if (codesLuma)
        {
            ReadOnlySpan<short> levels = ctu.LevelsY.AsSpan(HevcCtu.LevelsAt(left, top), 1 << (2 * log2Size));
            Residual(ref sink, levels, log2Size, true, ScanIndex(unit.LumaMode, transformDepth));
        }

        if (transformDepth == UnitDepth)
        {
            // The one 4x4 block a component has for the CU's four units follows the last of them.
            if ((x & 4) == 0 || (y & 4) == 0)
                return;
            left -= 4;
            top -= 4;
            log2Size++;
        }

        int chromaAt = HevcCtu.LevelsAt(left / 2, top / 2);
        int chromaLog2Size = log2Size - 1;
        int chromaSamples = 1 << (2 * chromaLog2Size);
        int chromaScan = ScanIndex(cu.LumaMode, transformDepth);
        if (codesCb)
            Residual(ref sink, ctu.LevelsCb.AsSpan(chromaAt, chromaSamples), chromaLog2Size, false, chromaScan);
        if (codesCr)
            Residual(ref sink, ctu.LevelsCr.AsSpan(chromaAt, chromaSamples), chromaLog2Size, false, chromaScan);
    }
}
