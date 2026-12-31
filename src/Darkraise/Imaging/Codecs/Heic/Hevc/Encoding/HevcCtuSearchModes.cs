// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/search_intra.c, src/search.c, src/intra.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Intra;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// The predictions of one luma block after another, each made once however often it is asked for, and the rough search
// among them. An instance reuses its buffers.
internal sealed class HevcCtuSearchModes(int bitDepth)
{
    private const int MaxSize = 32;
    private const int FirstAngular = 2;
    private const int FirstVertical = 18;
    private const int LastAngular = HevcIntraPredictor.Modes - 1;

    private readonly ushort[] _line = new ushort[HevcIntraReferences.Length(MaxSize)];
    private readonly ushort[] _filteredLine = new ushort[HevcIntraReferences.Length(MaxSize)];
    private readonly ushort[] _predictions = new ushort[HevcIntraPredictor.Modes * MaxSize * MaxSize];

    // The block's source transposed, both lines reversed, and the prediction from one of them.
    private readonly ushort[] _mirroredSource = new ushort[MaxSize * MaxSize];
    private readonly ushort[] _mirroredLine = new ushort[HevcIntraReferences.Length(MaxSize)];
    private readonly ushort[] _mirroredFilteredLine = new ushort[HevcIntraReferences.Length(MaxSize)];
    private readonly ushort[] _mirroredPrediction = new ushort[MaxSize * MaxSize];

    private readonly int[] _modes = new int[HevcIntraPredictor.Modes];
    private readonly double[] _costs = new double[HevcIntraPredictor.Modes];
    private int _log2Size;
    private int _count;
    private bool _isFiltered;
    private ulong _predicted;

    // The modes the rough search tried and the cost of each, in the order it tried them until SortByCost.
    internal ReadOnlySpan<int> Modes => _modes.AsSpan(0, _count);

    internal ReadOnlySpan<double> Costs => _costs.AsSpan(0, _count);

    // The tried mode of the lowest cost, the first of several.
    internal int Best => _modes[IndexOfLowest()];

    // Turns to a block of 1 << log2Size samples, 4 to 32, whose reference line the caller writes into the result, in
    // HevcIntraReferences' layout.
    internal Span<ushort> Start(int log2Size)
    {
        _log2Size = log2Size;
        _count = 0;
        _isFiltered = false;
        _predicted = 0;
        return _line.AsSpan(0, HevcIntraReferences.Length(1 << log2Size));
    }

    // The block's prediction with mode, row by row without padding.
    internal ReadOnlySpan<ushort> Predict(int mode)
    {
        int size = 1 << _log2Size;
        int samples = size * size;
        Span<ushort> prediction = _predictions.AsSpan(mode * samples, samples);
        if ((_predicted >> mode & 1) == 0)
        {
            ReadOnlySpan<ushort> line = HevcIntraReferences.ShouldFilter(mode, _log2Size, luma: true) ? FilteredLine() : _line;
            HevcIntraPredictor.Predict(line, prediction, size, _log2Size, mode, luma: true, bitDepth);
            _predicted |= 1UL << mode;
        }

        return prediction;
    }

    // search_intra_rough: angular modes at even steps, then ever closer to the best of them, then the candidates, planar
    // and DC; a cost is the prediction's SATD and what the mode takes to code. contexts are only read.
    internal void Search(
        ReadOnlySpan<ushort> source,
        int stride,
        scoped ReadOnlySpan<int> candidates,
        double sqrtLambda,
        Span<byte> contexts
    )
    {
        Mirror(source, stride);
        int step = Math.Min(8, 1 << (_log2Size - 1));
        double lowest = double.MaxValue;
        double highest = 0;
        int best = 0;
        for (int mode = FirstAngular; mode <= LastAngular; mode += step)
        {
            double cost = Try(mode, source, stride);
            highest = Math.Max(highest, cost);
            if (cost < lowest)
                (lowest, best) = (cost, mode);
        }

        // Halving the step about the best mode finds nothing where every direction costs the same.
        while (step > 1 && lowest != highest)
        {
            step >>= 1;
            int centre = best;
            for (int mode = centre - step; mode <= centre + step; mode += 2 * step)
            {
                if (mode is < FirstAngular or > LastAngular)
                    continue;
                double cost = Try(mode, source, stride);
                if (cost < lowest)
                    (lowest, best) = (cost, mode);
            }
        }

        ReadOnlySpan<int> others =
        [
            candidates[0],
            candidates[1],
            candidates[2],
            HevcIntraPredictor.Planar,
            HevcIntraPredictor.Dc,
        ];
        foreach (int mode in others)
        {
            if (!Modes.Contains(mode))
                Try(mode, source, stride);
        }

        for (int i = 0; i < _count; i++)
            _costs[i] += sqrtLambda * Bits(_modes[i], candidates, contexts);
    }

    // kvz_sort_modes: equal costs keep their order.
    internal void SortByCost()
    {
        for (int i = 1; i < _count; i++)
        {
            double cost = _costs[i];
            int mode = _modes[i];
            int at = i;
            for (; at > 0 && cost < _costs[at - 1]; at--)
            {
                _costs[at] = _costs[at - 1];
                _modes[at] = _modes[at - 1];
            }

            _costs[at] = cost;
            _modes[at] = mode;
        }
    }

    // kvz_luma_mode_bits, without adapting contexts.
    internal static double Bits(int mode, scoped ReadOnlySpan<int> candidates, Span<byte> contexts)
    {
        var counter = new HevcBitCounter(contexts, isAdapting: false);
        HevcEncoderSyntax.LumaMode(ref counter, mode, candidates);
        return counter.Bits / HevcCtuSearch.BitUnits;
    }

    private double Try(int mode, ReadOnlySpan<ushort> source, int stride)
    {
        int size = 1 << _log2Size;
        ReadOnlySpan<ushort> prediction;
        if (mode is >= FirstAngular and < FirstVertical)
        {
            // A horizontal mode is the vertical mode as far from the diagonal, transposed, along the reversed line. A SATD
            // is the same for two transposed blocks, so neither is transposed back.
            int mirrored = FirstAngular + LastAngular - mode;
            HevcIntraPredictor.Predict(
                HevcIntraReferences.ShouldFilter(mode, _log2Size, luma: true) ? _mirroredFilteredLine : _mirroredLine,
                _mirroredPrediction,
                size,
                _log2Size,
                mirrored,
                luma: true,
                bitDepth
            );
            prediction = _mirroredPrediction;
            source = _mirroredSource;
            stride = size;
        }
        else
        {
            prediction = Predict(mode);
        }

        double cost = HevcDistortion.Satd(source, stride, prediction, size, size, bitDepth);
        _modes[_count] = mode;
        _costs[_count] = cost;
        _count++;
        return cost;
    }

    private void Mirror(ReadOnlySpan<ushort> source, int stride)
    {
        int size = 1 << _log2Size;
        for (int y = 0; y < size; y++)
        {
            ReadOnlySpan<ushort> row = source.Slice(y * stride, size);
            for (int x = 0; x < row.Length; x++)
                _mirroredSource[(x * size) + y] = row[x];
        }

        Reverse(_line, _mirroredLine);
        if (_log2Size > 2)
            Reverse(FilteredLine(), _mirroredFilteredLine);

        void Reverse(ReadOnlySpan<ushort> line, ushort[] reversed)
        {
            Span<ushort> target = reversed.AsSpan(0, HevcIntraReferences.Length(size));
            line[..target.Length].CopyTo(target);
            target.Reverse();
        }
    }

    private int IndexOfLowest()
    {
        int lowest = 0;
        for (int i = 1; i < _count; i++)
        {
            if (_costs[i] < _costs[lowest])
                lowest = i;
        }

        return lowest;
    }

    private ReadOnlySpan<ushort> FilteredLine()
    {
        if (!_isFiltered)
            HevcIntraReferences.Filter(_line, _filteredLine, _log2Size, strong: false);
        _isFiltered = true;
        return _filteredLine;
    }
}
