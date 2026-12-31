using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Coefficients;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Av1.Encoding;

/// <content>What is left of a block, as values.</content>
internal sealed partial class Av1BlockSearch
{
    // A transform has at most 32 x 32 values, and a block at most those of 64 x 64 samples with colours of half the size.
    private const int MostValues = 32 * 32;

    private readonly short[][] _differences = [new short[64 * Stride], new short[32 * Stride], new short[32 * Stride]];
    private readonly short[] _own = new short[64 * Stride];
    private readonly Av1ForwardTransforms _transforms = new();
    private readonly Trial[] _trials = [new(), new()];
    private readonly byte[] _aboveTried = new byte[Side];
    private readonly byte[] _leftTried = new byte[Side];
    private readonly int[] _values = new int[6 * MostValues];
    private readonly ushort[] _ends = new ushort[Side + 2];
    private readonly byte[] _kinds = new byte[Side + 2];
    private int _valueCount;

    private struct Weight
    {
        internal int Rate;
        internal double Error;
    }

    // One way to transform samples.
    private sealed class Trial
    {
        internal int[] Transformed { get; } = new int[MostValues];

        internal int[] Levels { get; } = new int[MostValues];

        internal int[] Values { get; } = new int[MostValues];
    }

    // Makes a block as it was chosen, with the best values, and gives what it costs with what it says besides.
    private double Make()
    {
        var block = new CodedBlock();
        _best.CopyTo(block);
        int planes = block.ChromaReference ? Planes : 1,
            count = CodedBlock.CountTransforms(block.Mode.Size, block.Mode.TxSize);
        _valueCount = 0;
        _ends.AsSpan().Clear();
        _kinds.AsSpan().Clear();
        double cost;
        if (block.IsInter)
        {
            Predict(block);
            double energy = 0;
            for (int plane = 0; plane < planes; plane++)
                energy += MakeDifferences(PartOf(block, plane));
            Weight all = default;
            bool hasValues = false;
            if (!block.SkipMode)
            {
                for (int plane = 0; plane < planes; plane++)
                    hasValues |= Make(block, plane, ref all);
            }

            double empty = energy + _price * (_bestSide + (block.SkipMode ? 0 : CostOfSkip(true)));
            cost = hasValues
                ? all.Error + _price * (all.Rate + _bestSide + CostOfSkip(false) + CostOfMovedTransforms(block))
                : double.MaxValue;
            if (cost >= empty)
            {
                cost = empty;
                if (hasValues)
                    Predict(block);
                (block.Mode.Skip, block.Mode.TxSize) = (true, ModeInfoWriter.MaxTxSize(block.Mode.Size));
                (count, _valueCount) = (0, 0);
                for (int plane = 0; plane < planes; plane++)
                {
                    Part part = PartOf(block, plane);
                    AboveOf(part).Clear();
                    LeftOf(part).Clear();
                }
            }

            _coder.CodeMovedTransforms(ref Unused, block, true);
        }
        else
        {
            Weight all = default;
            bool hasValues = Make(block, 0, ref all);
            if (block.ChromaReference)
            {
                if (block.Mode.UvMode == UvPredictionMode.Cfl)
                    KeepBrightness(block);
                hasValues |= Make(block, 1, ref all);
                hasValues |= Make(block, 2, ref all);
            }

            block.Mode.Skip = !hasValues;
            cost = all.Error + _price * ((hasValues ? all.Rate : 0) + _bestSide + CostOfSkip(!hasValues));
            _around.SetTxContexts(block, TxSizes.Width(block.Mode.TxSize), TxSizes.Height(block.Mode.TxSize));
            if (!hasValues)
                (count, _valueCount) = (0, 0);
        }

        if (count > 0)
        {
            int transforms = count + planes - 1;
            (block.Ends, block.Kinds) = (_ends[..transforms], _kinds[..transforms]);
            block.Values = _values[.._valueCount];
        }

        _around.Place(block);
        return cost;
    }

    private SymbolCosts _unused;

    private ref SymbolCosts Unused => ref _unused;

    private bool Make(CodedBlock block, int plane, ref Weight weight)
    {
        Part part = PartOf(block, plane);
        return Code(block, part, true, AboveOf(part), LeftOf(part), ref weight) > 0;
    }

    private void Predict(CodedBlock block) => _motion!.Predict(block);

    // Tells how far a part of a block that was made from other pictures is from what it is to be.
    private double MakeDifferences(in Part part)
    {
        if (part.Plane > 0 && !_tried.ChromaReference)
            return 0;
        int stride = _shared.Planes[part.Plane].Width,
            at = part.Y * stride + part.X;
        ReadOnlySpan<ushort> source = _shared.Source.Planes[part.Plane].AsSpan(at),
            made = _shared.Planes[part.Plane].Samples.AsSpan(at);
        SampleMatch.Subtract(source, stride, made, stride, _differences[part.Plane], Stride, part.Width, part.Height);
        return SampleMatch.Squares(source, stride, made, stride, part.Width, part.Height);
    }

    // Codes a plane without keeping it.
    private void CodeTried(CodedBlock block, in Part part, ref Weight weight)
    {
        AboveOf(part).CopyTo(_aboveTried);
        LeftOf(part).CopyTo(_leftTried);
        Code(block, part, false, _aboveTried, _leftTried, ref weight);
    }

    // Codes a plane of a block. What is made from around it is made on the way.
    private int Code(CodedBlock block, in Part part, bool isLast, Span<byte> above, Span<byte> left, ref Weight weight)
    {
        int width = TxSizes.Width(part.Transform) >> 2,
            height = TxSizes.Height(part.Transform) >> 2,
            across = part.Width / 4 / width,
            all = 0,
            first = part.Plane == 0 ? 0 : CodedBlock.CountTransforms(block.Mode.Size, block.Mode.TxSize) + part.Plane - 1;
        for (int y = 0; y < part.SeenHeight; y += height)
        {
            for (int x = 0; x < part.SeenWidth; x += width)
            {
                int index = first + y / height * across + x / width;
                all += CodeOne(block, part, x, y, index, isLast, above, left, ref weight, out byte context);
                int seenWidth = Math.Min(width, part.SeenWidth - x),
                    seenHeight = Math.Min(height, part.SeenHeight - y);
                above.Slice(x, seenWidth).Fill(context);
                above[(x + seenWidth)..Math.Min(x + width, above.Length)].Clear();
                left.Slice(y, seenHeight).Fill(context);
                left[(y + seenHeight)..Math.Min(y + height, left.Length)].Clear();
            }
        }

        return all;
    }

    // Codes one transform, and gives behind which value it ends.
    private int CodeOne(
        CodedBlock block,
        in Part part,
        int x,
        int y,
        int index,
        bool isLast,
        ReadOnlySpan<byte> above,
        ReadOnlySpan<byte> left,
        ref Weight weight,
        out byte context
    )
    {
        TxSize size = part.Transform;
        int plane = part.Plane,
            width = TxSizes.Width(size),
            height = TxSizes.Height(size),
            stride = _shared.Planes[plane].Width,
            at = (part.Y + 4 * y) * stride + part.X + 4 * x,
            from = 4 * (y * Stride + x);
        bool isMoved = block.IsInter;
        ushort[] samples = _shared.Planes[plane].Samples;
        ReadOnlySpan<ushort> source = _shared.Source.Planes[plane].AsSpan(at);
        short[] differences = _differences[plane];
        if (!isMoved)
        {
            PredictWithin(block, part, x, y);
            if (plane > 0 && block.Mode.UvMode == UvPredictionMode.Cfl)
            {
                int factor = ChromaFromLuma.Alpha(block.Mode.CflAlphaIndex, block.Mode.CflAlphaSigns, plane);
                _following.Predict(samples, at, stride, size, factor, _depth);
            }

            (differences, from) = (_own, 0);
            SampleMatch.Subtract(source, stride, samples.AsSpan(at), stride, differences, Stride, width, height);
        }

        double energy = SampleMatch.Squares(source, stride, samples.AsSpan(at), stride, width, height);
        (int ofEmpty, int ofMean) = CoefficientWriter.Contexts(
            plane,
            size,
            part.Width * part.Height > width * height,
            above[x..],
            left[y..]
        );
        TxbCosts costs = _shared.ValueCosts.For(size, plane > 0 ? 1 : 0);
        TxType usual = UsualKind(block, plane, size);
        int length = TxSizes.CodedArea(size);
        Trial best = _trials[0];
        _transforms.Transform(differences.AsSpan(from), Stride, best.Transformed.AsSpan(0, length), size, usual);
        (double Cost, int Rate, double Error, int Count, TxType Kind) chosen = Try(best, usual, false);
        if (isLast && plane == 0 && _shared.Depth.HasKinds && chosen.Count > 0)
        {
            Trial other = _trials[1];
            foreach (byte kind in KindsOf(size, isMoved))
            {
                if (kind == (byte)usual)
                    continue;
                _transforms.Transform(differences.AsSpan(from), Stride, other.Transformed.AsSpan(0, length), size, (TxType)kind);
                var tried = Try(other, (TxType)kind, false);
                if (tried.Cost < chosen.Cost)
                {
                    chosen = tried;
                    (best, other) = (other, best);
                }
            }
        }

        if (isLast && chosen.Count > 0)
            chosen = Try(best, chosen.Kind, true);
        weight.Rate += chosen.Rate;
        weight.Error += chosen.Error;
        context = CoefficientWriter.EntropyContextByte(best.Levels, TxSizes.Scan(size, chosen.Kind), chosen.Count);
        if (isLast)
            KeepValues(best.Levels, chosen.Count, index, size, chosen.Kind);
        if (chosen.Count > 0 && (isLast || !isMoved))
            InverseTransform.AddTo(best.Values, samples.AsSpan(at), stride, size, chosen.Kind, _depth, chosen.Count);
        return chosen.Count;

        (double Cost, int Rate, double Error, int Count, TxType Kind) Try(Trial trial, TxType kind, bool isBest)
        {
            Span<int> transformed = trial.Transformed.AsSpan(0, length),
                levels = trial.Levels.AsSpan(0, length),
                values = trial.Values.AsSpan(0, length);
            int count = _quantizer.Quantize(transformed, levels, values, size, kind, isBest ? QuantizerKind.Fp : QuantizerKind.B),
                ofKind = plane == 0 ? CostOfKindOf(block, size, kind) : 0,
                rate = costs.TxbSkip[ofEmpty * 2 + 1];
            if (count > 0 && isBest)
                count = Trellis.Optimize(
                    transformed,
                    levels,
                    values,
                    count,
                    size,
                    kind,
                    _quantizer,
                    costs,
                    ofEmpty,
                    ofMean,
                    _valuePrice,
                    0,
                    ofKind,
                    out rate
                );
            else if (count > 0)
                rate = Trellis.CostCoefficients(levels, count, size, kind, costs, ofEmpty, ofMean, ofKind);

            // How much of the squares of the values is one of the samples'.
            double error = energy - (count > 0 ? Gain(transformed, values) : 0) / (double)(64 >> 2 * TxSizes.Scale(size));
            return (error + _price * rate, rate, error, count, kind);
        }
    }

    // How much less is left when values are taken for what was transformed.
    private static long Gain(ReadOnlySpan<int> transformed, ReadOnlySpan<int> values)
    {
        long sum = 0;
        for (int i = 0; i < values.Length; i++)
        {
            long value = values[i];
            if (value != 0)
                sum += value * (2L * transformed[i] - value);
        }

        return sum;
    }

    // The kind of a transform that is likely, or that follows from what was said before.
    private TxType UsualKind(CodedBlock block, int plane, TxSize size)
    {
        if (block.IsInter)
        {
            var kind = (TxType)_kinds[0];
            return plane > 0 && TxSizes.Allows(CoefficientReader.InterSetType(size, false), kind) ? kind : TxType.DctDct;
        }

        UvPredictionMode mode = plane > 0 ? block.Mode.UvMode : (UvPredictionMode)block.Mode.YMode;
        return CoefficientReader.ChromaTxType(mode, size, false, false);
    }

    private static ReadOnlySpan<byte> KindsOf(TxSize size, bool isMoved) =>
        isMoved ? CoefficientReader.InterTypes(size, out _) : CoefficientReader.IntraTypes(size, out _);

    private int CostOfKindOf(CodedBlock block, TxSize size, TxType kind)
    {
        int set;
        ReadOnlySpan<byte> kinds = block.IsInter
            ? CoefficientReader.InterTypes(size, out set)
            : CoefficientReader.IntraTypes(size, out set);
        if (kinds.Length <= 1)
            return 0;
        int square = CoefficientWriter.SquareIndex(size);
        ReadOnlySpan<ushort> odds = block.IsInter
            ? _shared.Odds.InterExtTxCdf(set, square)
            : _shared.Odds.IntraExtTxCdf(set, square, (int)block.Mode.YMode);
        return SymbolCosts.CostOf(kinds.IndexOf((byte)kind), odds);
    }

    private void KeepValues(ReadOnlySpan<int> levels, int count, int index, TxSize size, TxType kind)
    {
        (_ends[index], _kinds[index]) = ((ushort)count, (byte)(count > 0 ? kind : TxType.DctDct));
        ReadOnlySpan<short> places = TxSizes.Scan(size, kind);
        Span<int> to = _values.AsSpan(_valueCount, count);
        for (int i = 0; i < to.Length; i++)
            to[i] = levels[places[i]];
        _valueCount += count;
    }
}
