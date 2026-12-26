// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/search_intra.c, src/search.c, src/transform.c, src/rdo.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Intra;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// Coding one unit with a mode, and what it costs.
internal sealed partial class HevcCtuSearch
{
    // How many of the rough search's modes Slow codes, most probable modes apart; three for a 4x4 unit.
    private const int CodedModes = 2;

    // kvz_search_cu_intra: the unit at (x, y) coded with its best mode, in _units[depth].
    private HevcCtuSearchUnit ChooseMode(int x, int y, int depth)
    {
        Span<int> candidates = stackalloc int[3];
        HevcEncoderSyntax.MostProbableModes(_picture, x, y, candidates);
        HevcCtuSearchUnit best = _units[depth];
        Start(best, x, y, depth);
        _modes.Search(Source(Luma, x, y), _picture.Width, candidates, _sqrtLambda, _states);
        if (_settings.Effort == HevcSearchEffort.Fast)
        {
            CodeLuma(best, x, y, depth, _modes.Best, 0);
            if (best.HasChroma)
                CodeChroma(best, x, y, depth, _modes.Best, 0);
            return best;
        }

        // search_intra_rdo, but for the chroma of a mode whose luma alone costs as much as the best mode: it could not win.
        _modes.SortByCost();
        Span<int> tried = stackalloc int[CodedModes + 1 + 3];
        int count = depth == UnitDepth ? CodedModes + 1 : CodedModes;
        _modes.Modes[..count].CopyTo(tried);
        foreach (int candidate in candidates)
        {
            if (!tried[..count].Contains(candidate))
                tried[count++] = candidate;
        }

        double lowest = double.MaxValue;
        HevcCtuSearchUnit trial = _trial;
        trial.Start(best.HasChroma);
        foreach (int mode in tried[..count])
        {
            double modeCost = HevcCtuSearchModes.Bits(mode, candidates, _states) * _lambda;
            CodeLuma(trial, x, y, depth, mode, 0);
            double cost = LumaCost(trial, depth);
            if (modeCost + cost >= lowest)
                continue;
            if (trial.HasChroma)
            {
                CodeChroma(trial, x, y, depth, mode, 0);
                cost += ChromaCost(trial, depth);
            }

            cost = modeCost + cost;
            if (cost < lowest)
            {
                lowest = cost;
                (best, trial) = (trial, best);
            }
        }

        _trial = trial;
        _units[depth] = best;
        return best;
    }

    // Turns to the unit at (x, y): the reference lines of every component, before any mode is coded.
    private void Start(HevcCtuSearchUnit unit, int x, int y, int transformDepth)
    {
        FillReferences(Luma, x, y, _modes.Start(Log2Size(Luma, transformDepth)));
        unit.Start(_picture.HasChroma && ((x | y) & 4) == 0);
        if (!unit.HasChroma)
            return;
        int length = HevcIntraReferences.Length(1 << Log2Size(1, transformDepth));
        FillReferences(1, x, y, _chromaLines[0].AsSpan(0, length));
        FillReferences(2, x, y, _chromaLines[1].AsSpan(0, length));
    }

    // level is the transform depth counted from the CU.
    private void CodeLuma(HevcCtuSearchUnit unit, int x, int y, int transformDepth, int mode, int level)
    {
        unit.Mode = mode;
        CodeUnit(unit, Luma, x, y, transformDepth, level, _modes.Predict(mode));
    }

    // Chroma takes the luma mode, from references that are never filtered.
    private void CodeChroma(HevcCtuSearchUnit unit, int x, int y, int transformDepth, int mode, int level)
    {
        int log2Size = Log2Size(1, transformDepth);
        Span<ushort> prediction = _chromaPrediction.AsSpan(0, 1 << (2 * log2Size));
        for (int component = 1; component < 3; component++)
        {
            HevcIntraPredictor.Predict(
                _chromaLines[component - 1],
                prediction,
                1 << log2Size,
                log2Size,
                mode,
                luma: false,
                _settings.BitDepth
            );
            CodeUnit(unit, component, x, y, transformDepth, level, prediction);
        }
    }

    private void CodeUnit(
        HevcCtuSearchUnit unit,
        int component,
        int x,
        int y,
        int transformDepth,
        int level,
        ReadOnlySpan<ushort> prediction
    )
    {
        int log2Size = Log2Size(component, transformDepth);
        int size = 1 << log2Size;
        ReadOnlySpan<ushort> source = Source(component, x, y);
        int stride = component == Luma ? _picture.Width : _picture.Width / 2;
        ushort[] samples = unit.Samples[component];
        var parameters = new HevcTuParameters(
            component,
            log2Size,
            HevcEncoderSyntax.ScanIndex(unit.Mode, transformDepth),
            level,
            _settings.Qp,
            _settings.BitDepth,
            _lambda
        );
        unit.IsCoded[component] = HevcResidualCoder.Code(
            source,
            stride,
            prediction,
            size,
            samples,
            size,
            unit.Levels[component],
            parameters,
            _committed
        );
        unit.Distortion[component] = HevcDistortion.Ssd(source, stride, samples, size, size, _settings.BitDepth);
    }

    // kvz_cu_rd_cost_luma for the trial of a mode, whose bits do not adapt.
    private double LumaCost(HevcCtuSearchUnit unit, int depth)
    {
        var counter = new HevcBitCounter(_states, isAdapting: false);
        counter.Bin(LumaCbfContext(depth), unit.IsCoded[Luma] ? 1 : 0);
        CountLevels(ref counter, unit, Luma, depth);
        return (unit.Distortion[Luma] * LumaWeight) + (counter.Bits / BitUnits * _lambda);
    }

    // kvz_cu_rd_cost_chroma for the trial of a mode, which leaves the flags of a 4x4 unit's chroma out.
    private double ChromaCost(HevcCtuSearchUnit unit, int depth)
    {
        var counter = new HevcBitCounter(_states, isAdapting: false);
        if (depth < UnitDepth)
        {
            counter.Bin(HevcContexts.QtCbf + ChromaCbf, unit.IsCoded[1] ? 1 : 0);
            counter.Bin(HevcContexts.QtCbf + ChromaCbf, unit.IsCoded[2] ? 1 : 0);
        }

        CountLevels(ref counter, unit, 1, depth);
        CountLevels(ref counter, unit, 2, depth);
        return ((unit.Distortion[1] + unit.Distortion[2]) * ChromaWeight) + (counter.Bits / BitUnits * _lambda);
    }

    // What the decision to split compares: the CU, or one of an 8x8 CU's four units, with adapting states.
    private double Cost(HevcCtuSearchUnit unit, int x, int y, int depth)
    {
        var counter = new HevcBitCounter(_states, isAdapting: true);
        if (depth < MaxDepth)
            counter.Bin(HevcEncoderSyntax.SplitContext(_picture, x, y, depth), 0);
        else if (depth == MaxDepth)
            counter.Bin(HevcContexts.PartSize, 1);
        CountMode(ref counter, unit, x, y, isCodingUnit: depth < UnitDepth);

        long header = counter.Bits;
        if (unit.HasChroma)
        {
            // Four units' chroma flags are coded for the CU and only again for the first unit when they are set.
            for (int component = 1; component < 3; component++)
            {
                if (depth < UnitDepth)
                    counter.Bin(HevcContexts.QtCbf + ChromaCbf, unit.IsCoded[component] ? 1 : 0);
                else if (unit.IsCoded[component])
                    counter.Bin(HevcContexts.QtCbf + ChromaCbf + 1, 1);
            }
        }

        counter.Bin(LumaCbfContext(depth), unit.IsCoded[Luma] ? 1 : 0);
        for (int component = 0; component < 3; component++)
            CountLevels(ref counter, unit, component, depth);
        return (header / BitUnits * _lambda) + UnitCost(unit, counter.Bits - header);
    }

    // The same for a CU of 64 samples at (x, y), given as its four units, with the states from before the CTU, which do
    // not adapt.
    private double WholeCost(ReadOnlySpan<HevcCtuSearchUnit> quarters, int x, int y)
    {
        var counter = new HevcBitCounter(_committed, isAdapting: false);
        counter.Bin(HevcEncoderSyntax.SplitContext(_picture, x, y, 0), 0);
        CountMode(ref counter, quarters[0], x, y, isCodingUnit: false);
        double cost = counter.Bits / BitUnits * _lambda;

        long before = counter.Bits;
        if (_picture.HasChroma)
        {
            counter.Bin(HevcContexts.QtCbf + ChromaCbf, IsCoded(quarters, 1) ? 1 : 0);
            counter.Bin(HevcContexts.QtCbf + ChromaCbf, IsCoded(quarters, 2) ? 1 : 0);
        }

        double treeCost = (counter.Bits - before) / BitUnits * _lambda;
        double sum = 0;
        foreach (HevcCtuSearchUnit quarter in quarters)
        {
            before = counter.Bits;
            for (int component = 1; component < 3; component++)
            {
                if (IsCoded(quarters, component))
                    counter.Bin(HevcContexts.QtCbf + ChromaCbf + 1, quarter.IsCoded[component] ? 1 : 0);
            }

            counter.Bin(HevcContexts.QtCbf, quarter.IsCoded[Luma] ? 1 : 0);
            for (int component = 0; component < 3; component++)
                CountLevels(ref counter, quarter, component, 1);
            sum += UnitCost(quarter, counter.Bits - before);
        }

        return cost + (sum + treeCost);
    }

    private double UnitCost(HevcCtuSearchUnit unit, long bits) =>
        (unit.Distortion[Luma] * LumaWeight)
        + ((unit.Distortion[1] + unit.Distortion[2]) * ChromaWeight)
        + (bits / BitUnits * _lambda);

    // The prediction modes. For a CU of 8 to 32 samples at the CTU's left edge the origin looks for the left neighbour in
    // the CTU's own last column (encode_intra_coding_unit), which is not decided yet and counts as DC.
    private void CountMode(ref HevcBitCounter counter, HevcCtuSearchUnit unit, int x, int y, bool isCodingUnit)
    {
        Span<int> candidates = stackalloc int[3];
        HevcEncoderSyntax.MostProbableModes(_picture, x, y, candidates);
        if (isCodingUnit && x > 0 && x % HevcCtu.Size == 0)
        {
            int above = y % HevcCtu.Size != 0 ? _picture.CellAt(x, y - 1).LumaMode : HevcIntraPredictor.Dc;
            ReadOnlySpan<int> besideDc = above switch
            {
                HevcIntraPredictor.Dc => [HevcIntraPredictor.Planar, HevcIntraPredictor.Dc, HevcIntraPredictor.Vertical],
                HevcIntraPredictor.Planar => [HevcIntraPredictor.Dc, HevcIntraPredictor.Planar, HevcIntraPredictor.Vertical],
                _ => [HevcIntraPredictor.Dc, above, HevcIntraPredictor.Planar],
            };
            besideDc.CopyTo(candidates);
        }

        HevcEncoderSyntax.LumaMode(ref counter, unit.Mode, candidates);
        if (unit.HasChroma)
            counter.Bin(HevcContexts.ChromaPredMode, 0);
    }

    private static void CountLevels(ref HevcBitCounter counter, HevcCtuSearchUnit unit, int component, int transformDepth)
    {
        if (!unit.IsCoded[component])
            return;
        int log2Size = Log2Size(component, transformDepth);
        ReadOnlySpan<short> levels = unit.Levels[component].AsSpan(0, 1 << (2 * log2Size));
        int scan = HevcEncoderSyntax.ScanIndex(unit.Mode, transformDepth);
        HevcEncoderSyntax.Residual(ref counter, levels, log2Size, component == Luma, scan);
    }

    private static int LumaCbfContext(int depth) => HevcContexts.QtCbf + (depth < UnitDepth ? 1 : 0);

    private ReadOnlySpan<ushort> Source(int component, int x, int y) =>
        component == Luma
            ? _picture.Source[Luma].AsSpan((y * _picture.Width) + x)
            : _picture.Source[component].AsSpan((y / 2 * (_picture.Width / 2)) + (x / 2));

    // kvz_intra_build_reference: line takes the reference samples of the component's block at luma sample (x, y), in
    // HevcIntraReferences' layout. What is not decoded yet or lies outside the picture repeats its neighbour.
    private void FillReferences(int component, int x, int y, Span<ushort> line)
    {
        int shift = component == Luma ? 0 : 1;
        ReadOnlySpan<ushort> plane = _picture.Unfiltered[component];
        int stride = _picture.Width >> shift;
        int at = ((y >> shift) * stride) + (x >> shift);
        int corner = line.Length / 2;
        ushort none = (ushort)(1 << (_settings.BitDepth - 1));

        if (x > 0)
        {
            int count = Math.Min(Math.Min(DecodedBelow(x, y), _picture.Height - y) >> shift, corner);
            for (int i = 0; i < count; i++)
                line[corner - 1 - i] = plane[at - 1 + (i * stride)];
            line[..(corner - count)].Fill(line[corner - count]);
        }
        else
        {
            line[..corner].Fill(y > 0 ? plane[at - stride] : none);
        }

        line[corner] = x > 0 && y > 0 ? plane[at - stride - 1] : line[corner - 1];
        Span<ushort> above = line[(corner + 1)..];
        if (y > 0)
        {
            int count = Math.Min(Math.Min(DecodedRight(x, y), _picture.Width - x) >> shift, corner);
            plane.Slice(at - stride, count).CopyTo(above);
            above[count..].Fill(above[count - 1]);
        }
        else
        {
            above.Fill(line[corner]);
        }
    }

    // num_ref_pixels_left: how many luma samples from (x, y) down have their left neighbour decoded, by z-order. The
    // column left of x belongs to a block as large as x is aligned; the CTU to the left is decoded whole.
    private static int DecodedBelow(int x, int y)
    {
        x &= HevcCtu.Size - 1;
        int size = x == 0 ? HevcCtu.Size : x & -x;
        return size - (y & (size - 1));
    }

    // num_ref_pixels_top: the same to the right along the row above, whose block is twice as wide, since the one right of
    // it comes first; past the CTU's upper edge everything is decoded.
    private static int DecodedRight(int x, int y)
    {
        y &= HevcCtu.Size - 1;
        if (y == 0)
            return HevcCtu.Size;
        int size = 2 * (y & -y);
        return size - (x & (size - 1));
    }
}
