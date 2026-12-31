using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Inter;
using Darkraise.Imaging.Codecs.Heic.Hevc.Intra;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;
using Darkraise.Imaging.Codecs.Heic.Hevc.Transform;

namespace Darkraise.Video.Hevc.Encoding;

/// <summary>Tells the blocks of a picture to a decoder (ITU-T H.265, 7.3.8), or counts what that costs.</summary>
/// <param name="maps">What is known of the blocks before.</param>
/// <param name="references">For both lists how many pictures there are; none in a picture that is made from no other.</param>
internal sealed class HevcBlockSyntax(HevcPictureMaps maps, int[] references)
{
    internal const int Smallest = 3,
        Largest = 6,
        LargestTransform = 5,
        SmallestTransform = 2;

    // Where the contexts of the flags of colours begin among those of the values.
    private const int ColorFlags = 5;

    private readonly int _width = maps.Sps.Width;
    private readonly int _height = maps.Sps.Height;

    private bool HasMotion => references[0] > 0;

    private int UnitOf(int x, int y) => (y >> 2) * maps.UnitsWide + (x >> 2);

    /// <summary>Tells 64 by 64 pixels.</summary>
    internal void Tree<TSink>(ref TSink sink, HevcTree tree, int x, int y)
        where TSink : struct, IHevcBinSink, allows ref struct => Tree(ref sink, tree, x, y, Largest, 0);

    private void Tree<TSink>(ref TSink sink, HevcTree tree, int x, int y, int log2, int place)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        if (x >= _width || y >= _height)
            return;
        ref HevcCodingBlock block = ref tree.Blocks[place >> 2];
        bool isCut = Largest - log2 < block.Depth;
        Cut(ref sink, x, y, log2, isCut);
        if (!isCut)
        {
            Block(ref sink, block, tree.Values, place, x, y);
            return;
        }

        int half = 1 << log2 - 1,
            quarter = 1 << 2 * (log2 - 3);
        for (int i = 0; i < 4; i++)
            Tree(ref sink, tree, x + (i & 1) * half, y + (i >> 1) * half, log2 - 1, place + i * quarter);
    }

    /// <summary>Tells whether pixels are cut into four blocks, where they need not be.</summary>
    internal void Cut<TSink>(ref TSink sink, int x, int y, int log2, bool isCut)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        if (log2 == Smallest || !IsInside(x, y, log2))
            return;
        int depth = Largest - log2,
            context = HevcContexts.SplitCuFlag;
        if (x > 0 && maps.CtDepth[UnitOf(x - 1, y)] > depth)
            context++;
        if (y > 0 && maps.CtDepth[UnitOf(x, y - 1)] > depth)
            context++;
        sink.Bin(context, isCut ? 1 : 0);
    }

    /// <summary>Whether a block lies in the picture; one that does not is cut.</summary>
    internal bool IsInside(int x, int y, int log2) => x + (1 << log2) <= _width && y + (1 << log2) <= _height;

    /// <summary>Tells a block.</summary>
    /// <param name="sink">Where it goes.</param>
    /// <param name="block">What it is.</param>
    /// <param name="values">What is added to it.</param>
    /// <param name="place">Where its values begin, counted in parts of 4 by 4 pixels.</param>
    /// <param name="x">Where it is.</param>
    /// <param name="y">In which row it begins.</param>
    internal void Block<TSink>(ref TSink sink, in HevcCodingBlock block, HevcValues values, int place, int x, int y)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        int log2 = Largest - block.Depth;
        Kind(ref sink, block.Kind, x, y);
        if (block.Kind == HevcBlockKind.Skipped)
        {
            Merged(ref sink, block.First.Merged);
            return;
        }

        if (block.Kind == HevcBlockKind.Intra)
        {
            Directions(ref sink, block, x, y);
            bool isQuartered = block.Parts != HevcPartMode.Whole;
            Transforms(ref sink, block, values, place, log2, log2, isQuartered ? 2 : 1, 0);
            return;
        }

        Motion(ref sink, block);
        bool hasValues = HasValues(values, place, 1 << 2 * (log2 - 2));
        if (block.Parts != HevcPartMode.Whole || block.First.Merged < 0)
            sink.Bin(HevcContexts.RqtRootCbf, hasValues ? 1 : 0);
        if (hasValues)
            Transforms(ref sink, block, values, place, log2, log2, 1, 0);
    }

    internal static bool HasValues(HevcValues values, int place, int count) =>
        values.Coded.AsSpan(place, count).ContainsAnyExcept((byte)0);

    /// <summary>Tells what kind of block it is.</summary>
    internal void Kind<TSink>(ref TSink sink, HevcBlockKind kind, int x, int y)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        if (!HasMotion)
            return;
        int context = HevcContexts.CuSkipFlag;
        if (x > 0 && (maps.Flags[UnitOf(x - 1, y)] & HevcPictureMaps.SkippedFlag) != 0)
            context++;
        if (y > 0 && (maps.Flags[UnitOf(x, y - 1)] & HevcPictureMaps.SkippedFlag) != 0)
            context++;
        sink.Bin(context, kind == HevcBlockKind.Skipped ? 1 : 0);
        if (kind != HevcBlockKind.Skipped)
            sink.Bin(HevcContexts.PredModeFlag, kind == HevcBlockKind.Intra ? 1 : 0);
    }

    private static void Merged<TSink>(ref TSink sink, int index)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        const int Last = HevcStreamWriter.MergeCandidates - 1;
        sink.Bin(HevcContexts.MergeIdx, index > 0 ? 1 : 0);
        for (int i = 1; i < Last && i <= index; i++)
            sink.Bypass(index > i ? 1u : 0, 1);
    }

    /// <summary>Tells the parts and the motion of a block that is not skipped.</summary>
    internal void Motion<TSink>(ref TSink sink, in HevcCodingBlock block)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        Parts(ref sink, block.Parts, Largest - block.Depth);
        // Parts of 32 pixels have motion from one picture.
        bool isSmall = block.Depth == Largest - Smallest && block.Parts != HevcPartMode.Whole;
        Part(ref sink, block.First, block.Depth, isSmall);
        if (block.Parts != HevcPartMode.Whole)
            Part(ref sink, block.Second, block.Depth, isSmall);
    }

    // Table 9-45.
    private static void Parts<TSink>(ref TSink sink, HevcPartMode parts, int log2)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        sink.Bin(HevcContexts.PartSize, parts == HevcPartMode.Whole ? 1 : 0);
        if (parts == HevcPartMode.Whole)
            return;
        bool isRows = parts is HevcPartMode.TwoRows or HevcPartMode.SmallAbove or HevcPartMode.SmallBelow;
        sink.Bin(HevcContexts.PartSize + 1, isRows ? 1 : 0);
        if (log2 == Smallest)
            return;
        bool isEven = parts is HevcPartMode.TwoRows or HevcPartMode.TwoColumns;
        sink.Bin(HevcContexts.PartSize + 3, isEven ? 1 : 0);
        if (!isEven)
            sink.Bypass(parts is HevcPartMode.SmallBelow or HevcPartMode.SmallRight ? 1u : 0, 1);
    }

    /// <summary>Tells the motion of a part.</summary>
    internal void Part<TSink>(ref TSink sink, in HevcPart part, int depth, bool isSmall)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        sink.Bin(HevcContexts.MergeFlag, part.Merged >= 0 ? 1 : 0);
        if (part.Merged >= 0)
        {
            Merged(ref sink, part.Merged);
            return;
        }

        HevcMotion motion = part.Motion;
        Lists(ref sink, motion.Index0 >= 0, motion.Index1 >= 0, depth, isSmall);
        if (motion.Index0 >= 0)
            Vector(ref sink, 0, motion.Index0, part.Difference0, part.IsSecond0);
        if (motion.Index1 >= 0)
            Vector(ref sink, 1, motion.Index1, part.Difference1, part.IsSecond1);
    }

    /// <summary>Tells from which lists a part is made.</summary>
    internal void Lists<TSink>(ref TSink sink, bool isFirst, bool isSecond, int depth, bool isSmall)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        if (references[1] == 0)
            return;
        bool isBoth = isFirst && isSecond;
        if (!isSmall)
            sink.Bin(HevcContexts.InterPredIdc + depth, isBoth ? 1 : 0);
        if (!isBoth)
            sink.Bin(HevcContexts.InterPredIdc + 4, isSecond ? 1 : 0);
    }

    /// <summary>Tells one picture that a part is made from, and from where in it.</summary>
    internal void Vector<TSink>(ref TSink sink, int list, int index, HevcVector difference, bool isSecond)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        int last = references[list] - 1;
        for (int i = 0; i < last && i <= index; i++)
        {
            int more = index > i ? 1 : 0;
            if (i < 2)
                sink.Bin(HevcContexts.RefIdx + i, more);
            else
                sink.Bypass((uint)more, 1);
        }

        int across = Math.Abs((int)difference.X),
            down = Math.Abs((int)difference.Y);
        sink.Bin(HevcContexts.AbsMvdGreater0Flag, across > 0 ? 1 : 0);
        sink.Bin(HevcContexts.AbsMvdGreater0Flag, down > 0 ? 1 : 0);
        if (across > 0)
            sink.Bin(HevcContexts.AbsMvdGreater1Flag, across > 1 ? 1 : 0);
        if (down > 0)
            sink.Bin(HevcContexts.AbsMvdGreater1Flag, down > 1 ? 1 : 0);
        Side(ref sink, across, difference.X < 0);
        Side(ref sink, down, difference.Y < 0);
        sink.Bin(HevcContexts.MvpFlag, isSecond ? 1 : 0);

        static void Side(ref TSink sink, int size, bool isNegative)
        {
            if (size == 0)
                return;
            if (size > 1)
            {
                // An Exp-Golomb code of the first order.
                int rest = size - 2 + 2,
                    length = 31 - int.LeadingZeroCount(rest);
                sink.Bypass((1u << length) - 2, length);
                sink.Bypass((uint)(rest - (1 << length)), length);
            }

            sink.Bypass(isNegative ? 1u : 0, 1);
        }
    }

    // The directions in which the samples beside a block go on.
    private void Directions<TSink>(ref TSink sink, in HevcCodingBlock block, int x, int y)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        int log2 = Largest - block.Depth,
            count = block.Parts == HevcPartMode.Whole ? 1 : 4,
            half = 1 << log2 - 1;
        if (log2 == Smallest)
            sink.Bin(HevcContexts.PartSize, count == 1 ? 1 : 0);
        Span<int> expected = stackalloc int[4 * 3];
        for (int i = 0; i < count; i++)
        {
            Span<int> three = expected.Slice(3 * i, 3);
            Expect(x + (i & 1) * half, y + (i >> 1) * half, three);
            sink.Bin(HevcContexts.IntraPredMode, three.Contains(block.Mode(i)) ? 1 : 0);
        }

        for (int i = 0; i < count; i++)
            Direction(ref sink, block.Mode(i), expected.Slice(3 * i, 3));
        ColorDirection(ref sink, block.ColorCode);
    }

    /// <summary>Tells a direction behind the flag whether it is one of the expected ones.</summary>
    internal static void Direction<TSink>(ref TSink sink, int mode, scoped ReadOnlySpan<int> expected)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        int index = expected.IndexOf(mode);
        if (index >= 0)
        {
            sink.Bypass(index > 0 ? 1u : 0, 1);
            if (index > 0)
                sink.Bypass(index > 1 ? 1u : 0, 1);
            return;
        }

        int rest = mode;
        foreach (int one in expected)
        {
            if (one < mode)
                rest--;
        }

        sink.Bypass((uint)rest, 5);
    }

    internal static void ColorDirection<TSink>(ref TSink sink, int code)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        const int AsBrightness = 4;
        sink.Bin(HevcContexts.ChromaPredMode, code == AsBrightness ? 0 : 1);
        if (code != AsBrightness)
            sink.Bypass((uint)code, 2);
    }

    /// <summary>Finds the three expected directions of a part (8.4.2).</summary>
    internal void Expect(int x, int y, Span<int> three)
    {
        // The rows of blocks above are not looked at.
        int left = x > 0 ? maps.IntraMode[UnitOf(x - 1, y)] : HevcIntraPredictor.Dc,
            above = (y & (1 << Largest) - 1) != 0 ? maps.IntraMode[UnitOf(x, y - 1)] : HevcIntraPredictor.Dc;
        if (left == above)
        {
            if (left > HevcIntraPredictor.Dc)
                (three[0], three[1], three[2]) = (left, (left + 29) % 32 + 2, (left - 1) % 32 + 2);
            else
                (three[0], three[1], three[2]) = (HevcIntraPredictor.Planar, HevcIntraPredictor.Dc, HevcIntraPredictor.Vertical);
            return;
        }

        (three[0], three[1]) = (left, above);
        three[2] =
            left != HevcIntraPredictor.Planar && above != HevcIntraPredictor.Planar ? HevcIntraPredictor.Planar
            : left + above < 2 ? HevcIntraPredictor.Vertical
            : HevcIntraPredictor.Dc;
    }

    /// <summary>Tells the values of a block or a part of it.</summary>
    /// <param name="sink">Where they go.</param>
    /// <param name="block">The block.</param>
    /// <param name="values">Its values.</param>
    /// <param name="place">Where those of the part begin.</param>
    /// <param name="log2">How large the part is.</param>
    /// <param name="whole">How large the block is.</param>
    /// <param name="most">How often it can be cut.</param>
    /// <param name="before">Which planes have values in the part around it.</param>
    internal void Transforms<TSink>(
        ref TSink sink,
        in HevcCodingBlock block,
        HevcValues values,
        int place,
        int log2,
        int whole,
        int most,
        int before
    )
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        int depth = whole - log2,
            count = 1 << 2 * (log2 - 2);
        bool isCut = values.Depths[place] > depth,
            isQuartered = depth == 0 && block.Kind == HevcBlockKind.Intra && block.Parts != HevcPartMode.Whole;
        if (log2 <= LargestTransform && log2 > SmallestTransform && depth < most && !isQuartered)
            sink.Bin(HevcContexts.TransSubdivFlag + 5 - log2, isCut ? 1 : 0);

        int coded = values.Coded[place];
        if (log2 > SmallestTransform)
        {
            if (isCut)
            {
                foreach (byte one in values.Coded.AsSpan(place + 1, count - 1))
                    coded |= one;
            }

            for (int plane = 1; plane < 3; plane++)
            {
                if (depth == 0 || (before >> plane & 1) != 0)
                    sink.Bin(HevcContexts.QtCbf + ColorFlags + depth, coded >> plane & 1);
            }
        }

        if (isCut)
        {
            for (int i = 0; i < 4; i++)
                Transforms(ref sink, block, values, place + i * (count >> 2), log2 - 1, whole, most, coded);
            // The colours of four parts of 4 by 4 pixels come behind them.
            if (log2 - 1 == SmallestTransform)
                Colors(ref sink, block, values, place, log2, coded);
            return;
        }

        int colors = log2 > SmallestTransform ? coded : before;
        if (block.Kind == HevcBlockKind.Intra || depth > 0 || (colors & (HevcValues.Blue | HevcValues.Red)) != 0)
            sink.Bin(HevcContexts.QtCbf + (depth == 0 ? 1 : 0), coded & 1);
        if ((coded & 1) != 0)
        {
            // Of four directions each has its own quarter.
            int part = block.Parts == HevcPartMode.Whole ? 0 : (place >> 2 * (whole - 3)) & 3;
            HevcEncoderSyntax.Residual(
                ref sink,
                values.Levels[0].AsSpan(place * 16, count * 16),
                log2,
                true,
                block.Kind == HevcBlockKind.Intra ? ScanOf(block.Mode(part), log2) : HevcScan.DiagonalIndex
            );
        }

        if (log2 > SmallestTransform)
            Colors(ref sink, block, values, place, log2, coded);
    }

    private static void Colors<TSink>(ref TSink sink, in HevcCodingBlock block, HevcValues values, int place, int log2, int coded)
        where TSink : struct, IHevcBinSink, allows ref struct
    {
        int count = 1 << 2 * (log2 - 1),
            scan = block.Kind == HevcBlockKind.Intra ? ScanOf(ColorMode(block), log2) : HevcScan.DiagonalIndex;
        for (int plane = 1; plane < 3; plane++)
        {
            if ((coded >> plane & 1) != 0)
                HevcEncoderSyntax.Residual(ref sink, values.Levels[plane].AsSpan(place * 4, count), log2 - 1, false, scan);
        }
    }

    /// <summary>In which order the values of a transform come, by the direction and the size in pixels.</summary>
    internal static int ScanOf(int mode, int log2) => HevcEncoderSyntax.ScanIndex(mode, Largest - log2);

    /// <summary>The direction of the colours (8.4.3).</summary>
    internal static int ColorMode(in HevcCodingBlock block) => ColorMode(block.ColorCode, block.Mode(0));

    internal static int ColorMode(int code, int brightness)
    {
        const int Instead = 34;
        if (code == 4)
            return brightness;
        int mode = code switch
        {
            0 => HevcIntraPredictor.Planar,
            1 => HevcIntraPredictor.Vertical,
            2 => 10,
            _ => HevcIntraPredictor.Dc,
        };
        return mode == brightness ? Instead : mode;
    }
}
