using System.Numerics;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Codecs.Avif.Av1.Entropy;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Video.Av1.Encoding;

/// <summary>Says how blocks are cut and made, in the symbols of AV1.</summary>
/// <remarks>
/// The same code writes the symbols and tells what they would cost, so that the two never differ. What the blocks around a block are
/// is asked of the decoder's own <see cref="ModeInfoReader"/>, whose reading this mirrors.
/// </remarks>
internal sealed class Av1ModeCoder(ModeInfoReader around, FrameHeader header)
{
    /// <summary>The odds of all symbols.</summary>
    internal FrameContext Odds { get; set; } = null!;

    internal void CodePartition<T>(ref T to, int row, int column, BlockSize size, PartitionType partition)
        where T : struct, ISymbols
    {
        int half = BlockSizes.MiWidth(size) >> 1;
        bool hasLower = row + half < header.MiRows,
            hasRight = column + half < header.MiCols;
        if (!hasLower && !hasRight)
            return;
        Span<ushort> odds = Odds.PartitionCdf(around.PartitionContext(row, column, size));
        if (hasLower && hasRight)
        {
            to.Add((int)partition, odds, ModeInfoReader.PartitionCount(size));
            return;
        }

        Span<ushort> gathered = [ModeInfoReader.SplitWord(odds, size, hasRight), 0, 0];
        to.Add(partition == PartitionType.Split ? 1 : 0, gathered, 2);
    }

    internal void CodeSkipMode<T>(ref T to, BlockInfo block, BlockInfo? above, BlockInfo? left)
        where T : struct, ISymbols
    {
        if (!header.SkipModePresent || !IsWide(block.Mode.Size))
            return;
        int context = (above?.SkipMode == true ? 1 : 0) + (left?.SkipMode == true ? 1 : 0);
        to.Add(block.SkipMode ? 1 : 0, Odds.SkipModeCdfs(context), 2);
    }

    internal void CodeSkip<T>(ref T to, bool isSkipped, BlockInfo? above, BlockInfo? left)
        where T : struct, ISymbols => to.Add(isSkipped ? 1 : 0, Odds.SkipTxfmCdfs(ModeInfoReader.SkipContext(above, left)), 2);

    /// <summary>Says whether a block is made from other pictures.</summary>
    internal void CodeKind<T>(ref T to, bool isMoved, BlockInfo? above, BlockInfo? left)
        where T : struct, ISymbols
    {
        if (header.IsInter)
            to.Add(isMoved ? 1 : 0, Odds.IntraInterCdf(ModeInfoReader.IntraInterContext(above, left)), 2);
    }

    internal void CodeReferences<T>(ref T to, BlockInfo block, BlockInfo? above, BlockInfo? left)
        where T : struct, ISymbols
    {
        int[] n = around.CountReferences(above, left);
        int forward = n[1] + n[2] + n[3] + n[4],
            backward = n[5] + n[6] + n[7],
            first = block.Ref0,
            second = block.Ref1;
        if (header.ReferenceSelect && IsWide(block.Mode.Size))
            to.Add(block.IsCompound ? 1 : 0, Odds.CompInterCdf(ModeInfoReader.ReferenceModeContext(above, left)), 2);
        if (!block.IsCompound)
        {
            bool isBackward = first >= ModeInfoReader.BackwardRef;
            Add(ref to, isBackward, Odds.SingleRefCdf(ModeInfoReader.Compare(forward, backward), 0));
            if (isBackward)
            {
                bool isLast = first == ModeInfoReader.AltRef;
                Add(ref to, isLast, Odds.SingleRefCdf(ModeInfoReader.Compare(n[5] + n[6], n[7]), 1));
                if (!isLast)
                    Add(ref to, first == 6, Odds.SingleRefCdf(ModeInfoReader.Compare(n[5], n[6]), 5));
                return;
            }

            Add(ref to, first > 2, Odds.SingleRefCdf(ModeInfoReader.Compare(n[1] + n[2], n[3] + n[4]), 2));
            if (first > 2)
                Add(ref to, first == 4, Odds.SingleRefCdf(ModeInfoReader.Compare(n[3], n[4]), 4));
            else
                Add(ref to, first == 2, Odds.SingleRefCdf(ModeInfoReader.Compare(n[1], n[2]), 3));
            return;
        }

        bool isTwoSided = first < ModeInfoReader.BackwardRef && second >= ModeInfoReader.BackwardRef;
        Add(ref to, isTwoSided, Odds.CompRefTypeCdf(ModeInfoReader.CompoundRefContext(above, left)));
        if (!isTwoSided)
        {
            bool isBackward = first == ModeInfoReader.BackwardRef;
            Add(ref to, isBackward, Odds.UniCompRefCdf(ModeInfoReader.Compare(forward, backward), 0));
            if (isBackward)
                return;
            Add(ref to, second != 2, Odds.UniCompRefCdf(ModeInfoReader.Compare(n[2], n[3] + n[4]), 1));
            if (second != 2)
                Add(ref to, second == 4, Odds.UniCompRefCdf(ModeInfoReader.Compare(n[3], n[4]), 2));
            return;
        }

        Add(ref to, first > 2, Odds.CompRefCdf(ModeInfoReader.Compare(n[1] + n[2], n[3] + n[4]), 0));
        if (first > 2)
            Add(ref to, first == 4, Odds.CompRefCdf(ModeInfoReader.Compare(n[3], n[4]), 2));
        else
            Add(ref to, first == 2, Odds.CompRefCdf(ModeInfoReader.Compare(n[1], n[2]), 1));
        Add(ref to, second == ModeInfoReader.AltRef, Odds.CompBwdrefCdf(ModeInfoReader.Compare(n[5] + n[6], n[7]), 0));
        if (second != ModeInfoReader.AltRef)
            Add(ref to, second == 6, Odds.CompBwdrefCdf(ModeInfoReader.Compare(n[5], n[6]), 1));
    }

    /// <summary>Says how the vectors of a block come about. Its candidates were found before.</summary>
    internal void CodeMode<T>(ref T to, BlockInfo block)
        where T : struct, ISymbols
    {
        InterMode mode = block.InterMode;
        if (block.IsCompound)
        {
            to.Add(
                mode - InterMode.NearestNearest,
                Odds.InterCompoundModeCdf(around.CompoundContext()),
                ModeInfoReader.CompoundModes
            );
        }
        else
        {
            Add(ref to, mode != InterMode.New, Odds.NewmvCdf(around.NewVectorContext));
            if (mode != InterMode.New)
            {
                Add(ref to, mode != InterMode.Global, Odds.ZeromvCdf(around.GlobalVectorContext));
                if (mode != InterMode.Global)
                    Add(ref to, mode != InterMode.Nearest, Odds.RefmvCdf(around.RefVectorContext));
            }
        }

        int first = FirstListed(mode);
        for (int i = first; first >= 0 && i < first + 2; i++)
        {
            if (around.CandidateCount <= i + 1)
                continue;
            bool isLater = block.ListIndex > i - first;
            Add(ref to, isLater, Odds.DrlCdf(around.ListContext(i)));
            if (!isLater)
                break;
        }
    }

    /// <summary>From which candidate on a mode takes one that is named, or -1.</summary>
    internal static int FirstListed(InterMode mode) =>
        mode switch
        {
            InterMode.Near or InterMode.NearNear or InterMode.NearNew or InterMode.NewNear => 1,
            InterMode.New or InterMode.NewNew => 0,
            _ => -1,
        };

    /// <summary>From where the vectors of a mode are told, or what they are.</summary>
    internal (MotionVector First, MotionVector Second) PredictVectors(InterMode mode, bool isCompound, int listed)
    {
        (MotionVector First, MotionVector Second) global = around.Global;
        int count = around.CandidateCount;
        if (mode is InterMode.Global or InterMode.GlobalGlobal)
            return global;
        if (!isCompound)
        {
            MotionVector nearest = around.LowerPrecision(count > 0 ? around.Candidate(0).First : global.First);
            return (
                mode switch
                {
                    InterMode.Nearest => nearest,
                    InterMode.Near when listed > 0 => around.Candidate(1 + listed).First,
                    InterMode.Near => around.LowerPrecision(count > 1 ? around.Candidate(1).First : global.First),
                    _ => count > 1 ? around.Candidate(listed).First : nearest,
                },
                default
            );
        }

        bool isNewFirst = mode is InterMode.NewNearest or InterMode.NewNear or InterMode.NewNew,
            isNewSecond = mode is InterMode.NearestNew or InterMode.NearNew or InterMode.NewNew;
        int near = mode is InterMode.NearNear or InterMode.NearNew or InterMode.NewNear ? 1 + listed : 0,
            coded = mode == InterMode.NewNew ? listed : near;
        return (
            isNewFirst ? around.Candidate(coded).First : around.LowerPrecision(around.Candidate(near).First),
            isNewSecond ? around.Candidate(coded).Second : around.LowerPrecision(around.Candidate(near).Second)
        );
    }

    /// <summary>Whether the vectors of a block that are not taken over can be written.</summary>
    internal bool CanSayVectors(BlockInfo block)
    {
        (bool isNewFirst, bool isNewSecond) = NewVectorsOf(block.InterMode);
        (MotionVector first, MotionVector second) = PredictVectors(block.InterMode, block.IsCompound, block.ListIndex);
        return (!isNewFirst || CanSay(block.Mv0, first)) && (!isNewSecond || CanSay(block.Mv1, second));

        static bool CanSay(MotionVector vector, MotionVector from) =>
            Av1VectorCosts.CanSay(vector.Row - from.Row, vector.Col - from.Col);
    }

    private static (bool First, bool Second) NewVectorsOf(InterMode mode) =>
        (
            mode is InterMode.New or InterMode.NewNearest or InterMode.NewNear or InterMode.NewNew,
            mode is InterMode.NearestNew or InterMode.NearNew or InterMode.NewNew
        );

    /// <summary>Writes the vectors of a block that are not taken over.</summary>
    internal void CodeVectors<T>(ref T to, BlockInfo block)
        where T : struct, ISymbols
    {
        InterMode mode = block.InterMode;
        (bool isNewFirst, bool isNewSecond) = NewVectorsOf(mode);
        if (!isNewFirst && !isNewSecond)
            return;
        (MotionVector first, MotionVector second) = PredictVectors(mode, block.IsCompound, block.ListIndex);
        if (isNewFirst)
            CodeVector(ref to, block.Mv0, first);
        if (isNewSecond)
            CodeVector(ref to, block.Mv1, second);
    }

    internal void CodeVector<T>(ref T to, MotionVector vector, MotionVector from)
        where T : struct, ISymbols
    {
        int down = vector.Row - from.Row,
            across = vector.Col - from.Col;
        to.Add((down != 0 ? 2 : 0) + (across != 0 ? 1 : 0), Odds.NmvcJointsCdf(), ModeInfoReader.MvJoints);
        if (down != 0)
            CodeComponent(ref to, down, true);
        if (across != 0)
            CodeComponent(ref to, across, false);
    }

    internal void CodeComponent<T>(ref T to, int value, bool isDown)
        where T : struct, ISymbols
    {
        FrameContext odds = Odds;
        to.Add(value < 0 ? 1 : 0, isDown ? odds.NmvcComps0SignCdf() : odds.NmvcComps1SignCdf(), 2);
        int size = Math.Abs(value) - 1,
            group = size < 16 ? 0 : BitOperations.Log2((uint)size >> 3),
            rest = group == 0 ? size : size - (8 << group),
            whole = rest >> 3;
        to.Add(group, isDown ? odds.NmvcComps0ClassesCdf() : odds.NmvcComps1ClassesCdf(), ModeInfoReader.MvClasses);
        if (group == 0)
            to.Add(whole, isDown ? odds.NmvcComps0Class0Cdf() : odds.NmvcComps1Class0Cdf(), ModeInfoReader.Class0Size);
        for (int i = 0; i < group; i++)
            to.Add(whole >> i & 1, isDown ? odds.NmvcComps0BitsCdf(i) : odds.NmvcComps1BitsCdf(i), 2);
        Span<ushort> fractions = (group == 0, isDown) switch
        {
            (true, true) => odds.NmvcComps0Class0FpCdf(whole),
            (true, false) => odds.NmvcComps1Class0FpCdf(whole),
            (false, true) => odds.NmvcComps0FpCdf(),
            _ => odds.NmvcComps1FpCdf(),
        };
        to.Add(rest >> 1 & 3, fractions, 4);
        if (!header.AllowHighPrecisionMv)
            return;
        Span<ushort> eighths = (group == 0, isDown) switch
        {
            (true, true) => odds.NmvcComps0Class0HpCdf(),
            (true, false) => odds.NmvcComps1Class0HpCdf(),
            (false, true) => odds.NmvcComps0HpCdf(),
            _ => odds.NmvcComps1HpCdf(),
        };
        to.Add(rest & 1, eighths, 2);
    }

    internal void CodeFilter<T>(ref T to, BlockInfo block, BlockInfo? above, BlockInfo? left)
        where T : struct, ISymbols
    {
        if (header.InterpolationFilter != InterpolationFilter.Switchable || IsUnmoved(block))
            return;
        to.Add(
            block.FilterY,
            Odds.SwitchableInterpCdf(ModeInfoReader.FilterContext(block, above, left, 0)),
            ModeInfoReader.SwitchableFilters
        );
    }

    /// <summary>Whether a block follows the motion of the whole picture, for which samples are mixed in one way only.</summary>
    internal static bool IsUnmoved(BlockInfo block) =>
        block.InterMode is InterMode.Global or InterMode.GlobalGlobal && IsWide(block.Mode.Size);

    /// <summary>Says how a block that is made from other pictures is cut into transforms, and keeps that for those behind it.</summary>
    internal void CodeMovedTransforms<T>(ref T to, BlockInfo block, bool isKept)
        where T : struct, ISymbols
    {
        BlockSize size = block.Mode.Size;
        int width = BlockSizes.MiWidth(size),
            height = BlockSizes.MiHeight(size);
        TxSize largest = ModeInfoWriter.MaxTxSize(size);
        if (size == BlockSize.Block4x4 || block.Mode.Skip)
        {
            if (isKept)
                around.SetTxContexts(block, 4 * width, 4 * height);
            return;
        }

        Span<byte> contexts = stackalloc byte[64];
        if (!isKept)
            around.SaveContexts(block.MiRow, block.MiCol, width, height, contexts);
        int down = TxSizes.Height(largest) >> 2,
            across = TxSizes.Width(largest) >> 2;
        for (int y = 0; y < height; y += down)
        {
            for (int x = 0; x < width; x += across)
                CodeTransforms(ref to, block, largest, 0, y, x);
        }

        if (!isKept)
            around.RestoreContexts(block.MiRow, block.MiCol, width, height, contexts);
    }

    private void CodeTransforms<T>(ref T to, BlockInfo block, TxSize size, int depth, int row, int column)
        where T : struct, ISymbols
    {
        int y = block.MiRow + row,
            x = block.MiCol + column;
        if (y >= header.MiRows || x >= header.MiCols)
            return;
        TxSize own = block.LumaTxSize(row, column);
        bool isCut = own != size;
        if (depth < ModeInfoReader.MaxVarTxDepth)
            Add(ref to, isCut, Odds.TxfmPartitionCdf(around.TxfmPartitionContext(x, y, block.Mode.Size, size)));
        TxSize sub = TxSizes.Sub(size);
        if (!isCut || sub == TxSize.Tx4x4)
        {
            around.SetTxContexts(y, x, isCut ? sub : size, size);
            return;
        }

        int down = TxSizes.Height(sub) >> 2,
            across = TxSizes.Width(sub) >> 2;
        for (int i = 0; i < TxSizes.Height(size) >> 2; i += down)
        {
            for (int k = 0; k < TxSizes.Width(size) >> 2; k += across)
                CodeTransforms(ref to, block, sub, depth + 1, row + i, column + k);
        }
    }

    internal void CodeBrightMode<T>(ref T to, BlockInfo block, BlockInfo? above, BlockInfo? left)
        where T : struct, ISymbols
    {
        BlockSize size = block.Mode.Size;
        PredictionMode mode = block.Mode.YMode;
        Span<ushort> odds = header.IsInter
            ? Odds.YModeCdf(ModeInfoReader.SizeGroup[(int)size])
            : Odds.KfYCdf(
                ModeInfoWriter.ModeContext[(int)(above?.Mode.YMode ?? PredictionMode.Dc)],
                ModeInfoWriter.ModeContext[(int)(left?.Mode.YMode ?? PredictionMode.Dc)]
            );
        to.Add((int)mode, odds, ModeInfoReader.ModeCount);
        CodeAngle(ref to, size, mode, block.Mode.YAngleDelta);
    }

    internal void CodeColourMode<T>(ref T to, BlockInfo block)
        where T : struct, ISymbols
    {
        BlockSize size = block.Mode.Size;
        bool canFollow = ModeInfoWriter.CflAllowed(size, false, 1, 1);
        UvPredictionMode mode = block.Mode.UvMode;
        to.Add((int)mode, Odds.UvModeCdf(canFollow ? 1 : 0, (int)block.Mode.YMode), canFollow ? 14 : 13);
        if (mode != UvPredictionMode.Cfl)
        {
            CodeAngle(ref to, size, ModeInfoWriter.UvIntraMode(mode), block.Mode.UvAngleDelta);
            return;
        }

        int signs = block.Mode.CflAlphaSigns,
            index = block.Mode.CflAlphaIndex;
        to.Add(signs, Odds.CflSignCdf(), ChromaFromLuma.JointSigns);
        if (ChromaFromLuma.SignU(signs) != 0)
            to.Add(index >> 4, Odds.CflAlphaCdf(ChromaFromLuma.ContextU(signs)), ChromaFromLuma.AlphabetSize);
        if (ChromaFromLuma.SignV(signs) != 0)
            to.Add(index & 15, Odds.CflAlphaCdf(ChromaFromLuma.ContextV(signs)), ChromaFromLuma.AlphabetSize);
    }

    private void CodeAngle<T>(ref T to, BlockSize size, PredictionMode mode, int delta)
        where T : struct, ISymbols
    {
        const int Most = IntraPredictor.MaxAngleDelta;
        if (ModeInfoWriter.UsesAngleDelta(size) && IntraPredictor.IsDirectional(mode))
            to.Add(delta + Most, Odds.AngleDeltaCdf(mode - PredictionMode.V), 2 * Most + 1);
    }

    /// <summary>Says how a block that is made from what is around it is cut into transforms.</summary>
    internal void CodeTransform<T>(ref T to, BlockInfo block, BlockInfo? above, BlockInfo? left)
        where T : struct, ISymbols
    {
        BlockSize size = block.Mode.Size;
        if (size == BlockSize.Block4x4)
            return;
        int context = around.TxSizeContext(block.MiRow, block.MiCol, size, above, left);
        to.Add(
            ModeInfoWriter.TxDepth(block.Mode.TxSize, size),
            Odds.TxSizeCdf(ModeInfoWriter.TxSizeCategory(size), context),
            ModeInfoWriter.MaxTxDepth(size) + 1
        );
    }

    /// <summary>Says how a block is made, and keeps what the ones behind it have to know.</summary>
    /// <param name="to">Takes the symbols.</param>
    /// <param name="block">The block, which stands in the grid.</param>
    /// <param name="strength">How strongly its square is smoothed along edges, or -1 where that was said before.</param>
    internal void CodeBlock<T>(ref T to, BlockInfo block, int strength)
        where T : struct, ISymbols
    {
        BlockInfo? above = around.Above(block.MiRow, block.MiCol),
            left = around.LeftOf(block.MiRow, block.MiCol);
        if (header.IsInter)
            CodeSkipMode(ref to, block, above, left);
        if (!block.SkipMode)
            CodeSkip(ref to, block.Mode.Skip, above, left);
        if (!block.Mode.Skip && strength >= 0)
            to.AddBits(strength, header.CdefBits);
        if (!block.SkipMode)
            CodeKind(ref to, block.IsInter, above, left);
        if (block.IsInter)
        {
            if (!block.SkipMode)
            {
                CodeReferences(ref to, block, above, left);
                around.FindMotionVectors(block);
                CodeMode(ref to, block);
                CodeVectors(ref to, block);
                CodeFilter(ref to, block, above, left);
            }

            CodeMovedTransforms(ref to, block, true);
            return;
        }

        CodeBrightMode(ref to, block, above, left);
        if (block.ChromaReference)
            CodeColourMode(ref to, block);
        CodeTransform(ref to, block, above, left);
        around.SetTxContexts(block, TxSizes.Width(block.Mode.TxSize), TxSizes.Height(block.Mode.TxSize));
    }

    /// <summary>Whether a block is at least 8 pixels wide and high.</summary>
    internal static bool IsWide(BlockSize size) => BlockSizes.MiWidth(size) >= 2 && BlockSizes.MiHeight(size) >= 2;

    private static void Add<T>(ref T to, bool value, Span<ushort> odds)
        where T : struct, ISymbols => to.Add(value ? 1 : 0, odds, 2);
}
