using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Inter;
using Darkraise.Imaging.Codecs.Heic.Hevc.Intra;
using Darkraise.Imaging.Codecs.Heic.Hevc.Transform;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Hevc.Encoding;

/// <content>Makes blocks from the samples beside them.</content>
internal sealed partial class HevcBlockSearch
{
    private const int AsBrightness = 4;

    // In place of a direction: made from other pictures.
    private const int AsMoved = -1;

    private readonly short[] _otherLevels = new short[32 * 32];
    private readonly ushort[] _other = new ushort[32 * 32];
    private readonly ushort[][] _otherColors = [new ushort[32 * 32], new ushort[32 * 32]];
    private readonly HevcValues _otherValues = new(32 * 32);

    // What other pictures give of the block that is tried.
    private readonly ushort[][] _predicted = [new ushort[64 * 64], new ushort[32 * 32], new ushort[32 * 32]];
    private int _predictedX;
    private int _predictedY;
    private int _predictedSize;

    // Tries the block from the samples beside it, unless these look much worse than other pictures do at first sight.
    private void SearchWithin(int x, int y, int log2, double moved)
    {
        FindModes(x, y, log2, out int expected0, out int expected1, out int expected2);
        if (_shared.References is not null && Estimate(_modes.Modes[0]) > _depth.WithinLimit * moved)
            return;
        // Every mode is tried by its brightness alone, and the best then with colours.
        Span<int> modes = stackalloc int[_depth.Within + 3];
        int count = Math.Min(_depth.Within, _modes.Modes.Length);
        _modes.Modes[..count].CopyTo(modes);
        if (_depth.Within > 1)
        {
            foreach (int one in (ReadOnlySpan<int>)[expected0, expected1, expected2])
            {
                if (!modes[..count].Contains(one) && count < _depth.Within + 1)
                    modes[count++] = one;
            }
        }

        Found found = _tried[Largest - log2];
        BeginWithin(found, log2, HevcPartMode.Whole);
        int best = modes[0];
        if (count > 1)
        {
            double cost = double.MaxValue;
            foreach (int mode in modes[..count])
            {
                double own =
                    CodeBrightness(found.Values, 0, x, y, log2, mode, 0, out _)
                    + _price * BitsOfMode(mode, expected0, expected1, expected2);
                if (own < cost)
                    (cost, best) = (own, mode);
            }
        }

        double error = SearchCut(found.Values, x, y, log2, best);
        found.Block.Modes = (uint)best;
        error += CodeColors(found, x, y, log2);
        PutModes(found.Block, x, y, 1 << log2);
        Weigh(found, x, y, log2, error);
        Mark(x, y, log2, 0);
        if (log2 == Smallest && (_depth.Within > 1 || _shared.References is null))
            SearchQuarters(x, y);

        // In the measure by which other pictures are judged.
        double Estimate(int mode)
        {
            Span<ushort> samples = _picture.Y.AsSpan(PlaceOf(0, x, y));
            _intra.Predict(0, x, y, log2, mode, samples, _strides[0]);
            return SampleMatch.Patterns(
                    _shared.Source.Planes[0].AsSpan(PlaceOf(0, x, y)),
                    _strides[0],
                    samples,
                    _strides[0],
                    1 << log2,
                    1 << log2
                )
                + _patternPrice / Fraction * (BitsOfMode(mode, expected0, expected1, expected2) + 2);
        }
    }

    private static void BeginWithin(Found found, int log2, HevcPartMode parts)
    {
        found.Block = new HevcCodingBlock
        {
            Depth = (byte)(Largest - log2),
            Kind = HevcBlockKind.Intra,
            Parts = parts,
            ColorCode = AsBrightness,
        };
        found.Values.Clear(0, 1 << 2 * log2);
    }

    // Four parts of 4 by 4 pixels, each with a direction.
    private void SearchQuarters(int x, int y)
    {
        const int Half = 4;
        Found found = _tried[Largest - Smallest];
        BeginWithin(found, Smallest, HevcPartMode.Quarters);
        double error = 0;
        for (int part = 0; part < 4; part++)
        {
            int left = x + (part & 1) * Half,
                above = y + (part >> 1) * Half;
            FindModes(left, above, SmallestTransform, out int expected0, out int expected1, out int expected2);
            double least = double.MaxValue,
                own = 0;
            int best = 0;
            foreach (int mode in _modes.Modes[..Math.Min(_depth.Within, _modes.Modes.Length)])
                Try(mode);
            if (_depth.Within > 1 && !_modes.Modes[..Math.Min(_depth.Within, _modes.Modes.Length)].Contains(expected0))
                Try(expected0);
            Put(_other, _otherLevels, found.Values, part, left, above, SmallestTransform);
            found.Values.Depths[part] = 1;
            found.Values.Coded[part] = _otherCoded;
            found.Block.Modes |= (uint)best << 8 * part;
            Fill(_maps.IntraMode, left, above, Half, Half, (byte)best);
            Mark(left, above, SmallestTransform, _maps.Region);
            error += own;

            void Try(int mode)
            {
                double cost =
                    CodeBrightness(found.Values, part, left, above, SmallestTransform, mode, 1, out double ofMode)
                    + _price * BitsOfMode(mode, expected0, expected1, expected2);
                if (cost >= least)
                    return;
                (least, best, own) = (cost, mode, ofMode);
                Keep(found.Values, part, left, above, SmallestTransform);
            }
        }

        error += CodeColors(found, x, y, Smallest);
        Weigh(found, x, y, Smallest, error);
        Mark(x, y, Smallest, 0);
    }

    // Finds the directions that look best at first sight, and tells about what the best one costs.
    private void FindModes(int x, int y, int log2, out int expected0, out int expected1, out int expected2)
    {
        Span<int> three = stackalloc int[3];
        _syntax.Expect(x, y, three);
        (expected0, expected1, expected2) = (three[0], three[1], three[2]);
        _intra.Load(0, x, y, log2, _modes.Start(log2));
        _modes.Search(
            _shared.Source.Planes[0].AsSpan(PlaceOf(0, x, y)),
            _strides[0],
            three,
            Math.Sqrt(_price),
            _before[_contextsOf]
        );
        _modes.SortByCost();
    }

    private double BitsOfMode(int mode, int expected0, int expected1, int expected2) =>
        HevcCtuSearchModes.Bits(mode, [expected0, expected1, expected2], _before[_contextsOf]);

    // Which of the kept states are those before the block that is tried.
    private int _contextsOf;

    private byte _otherCoded;

    private static int ScanOf(int mode, int log2) =>
        mode == AsMoved ? HevcScan.DiagonalIndex : HevcBlockSyntax.ScanOf(mode, log2);

    // Puts into the picture what a transform adds to.
    private void Predict(int plane, int x, int y, int log2, int mode, Span<ushort> samples)
    {
        if (mode != AsMoved)
        {
            _intra.Predict(plane, x, y, log2, mode, samples, _strides[plane]);
            return;
        }

        int shift = plane == 0 ? 0 : 1,
            stride = _predictedSize >> shift,
            at = (y - (_predictedY >> shift)) * stride + x - (_predictedX >> shift);
        Copy(_predicted[plane].AsSpan(at), stride, samples, _strides[plane], 1 << log2);
    }

    // Puts what stands in the picture beside it.
    private void Keep(HevcValues values, int place, int x, int y, int log2)
    {
        int size = 1 << log2;
        Copy(_picture.Y.AsSpan(PlaceOf(0, x, y)), _strides[0], _other, size, size);
        values.Levels[0].AsSpan(place * 16, size * size).CopyTo(_otherLevels);
        _otherCoded = values.Coded[place];
    }

    private void Put(ushort[] samples, short[] levels, HevcValues values, int place, int x, int y, int log2)
    {
        int size = 1 << log2;
        Copy(samples, size, _picture.Y.AsSpan(PlaceOf(0, x, y)), _strides[0], size);
        levels.AsSpan(0, size * size).CopyTo(values.Levels[0].AsSpan(place * 16));
    }

    // Codes the brightness of a transform, and tells what it costs, and how large the error is.
    private double CodeBrightness(HevcValues values, int place, int x, int y, int log2, int mode, int level, out double error)
    {
        int at = PlaceOf(0, x, y),
            size = 1 << log2;
        Span<ushort> samples = _picture.Y.AsSpan(at);
        Predict(0, x, y, log2, mode, samples);
        byte[] contexts = _before[_contextsOf];
        int scan = ScanOf(mode, log2);
        ReadOnlySpan<ushort> source = _shared.Source.Planes[0].AsSpan(at);
        Span<short> levels = values.Levels[0].AsSpan(place * 16, size * size);
        bool isCoded = HevcResidualCoder.Code(
            source,
            _strides[0],
            samples,
            _strides[0],
            samples,
            _strides[0],
            levels,
            new HevcTuParameters(0, log2, scan, level, _quantizer, _bits, _price, mode == AsMoved),
            contexts
        );
        values.Coded[place] = isCoded ? HevcValues.Brightness : (byte)0;
        values.Depths[place] = (byte)level;
        error = HevcDistortion.Ssd(source, _strides[0], samples, _strides[0], size, _bits);
        var counter = new HevcBitCounter(contexts, false);
        counter.Bin(HevcContexts.QtCbf + (level == 0 ? 1 : 0), isCoded ? 1 : 0);
        if (isCoded)
            HevcEncoderSyntax.Residual(ref counter, levels, log2, true, scan);
        return error + _price * BitsOf(counter);
    }

    // Codes the brightness with a direction in one transform or in four, whichever costs less, and tells the error.
    private double SearchCut(HevcValues values, int x, int y, int log2, int mode)
    {
        double cost = CodeBrightness(values, 0, x, y, log2, mode, 0, out double error);
        if (!_depth.CutsTransforms || (values.Coded[0] & HevcValues.Brightness) == 0)
            return error;
        Keep(values, 0, x, y, log2);
        var counter = new HevcBitCounter(_before[_contextsOf], false);
        counter.Bin(HevcContexts.TransSubdivFlag + 5 - log2, 1);
        double ofCut = _price * BitsOf(counter);
        counter = new HevcBitCounter(_before[_contextsOf], false);
        counter.Bin(HevcContexts.TransSubdivFlag + 5 - log2, 0);
        cost += _price * BitsOf(counter);

        int half = 1 << log2 - 1,
            quarter = 1 << 2 * (log2 - 3);
        double errors = 0;
        for (int part = 0; part < 4 && ofCut < cost; part++)
        {
            int left = x + (part & 1) * half,
                above = y + (part >> 1) * half;
            ofCut += CodeBrightness(values, part * quarter, left, above, log2 - 1, mode, 1, out double own);
            errors += own;
            Mark(left, above, log2 - 1, _maps.Region);
        }

        Mark(x, y, log2, 0);
        if (ofCut < cost)
            return errors;
        values.Clear(0, 1 << 2 * log2);
        Put(_other, _otherLevels, values, 0, x, y, log2);
        values.Coded[0] = _otherCoded;
        return error;
    }

    // Codes the colours in the direction that costs least, and tells their error.
    private double CodeColors(Found found, int x, int y, int log2)
    {
        int brightness = found.Block.Mode(0),
            count = 1 << 2 * (log2 - 2);
        double least = double.MaxValue,
            error = 0;
        bool isKept = false;
        ReadOnlySpan<byte> codes = _depth.Within > 1 ? [AsBrightness, 0, 1, 2, 3] : [AsBrightness];
        foreach (byte code in codes)
        {
            double cost = CodeColors(found, x, y, log2, HevcBlockSyntax.ColorMode(code, brightness), out double own);
            var counter = new HevcBitCounter(_before[_contextsOf], false);
            HevcBlockSyntax.ColorDirection(ref counter, code);
            cost += _price * BitsOf(counter);
            if (cost >= least)
                continue;
            (least, error, found.Block.ColorCode) = (cost, own, code);
            if (code != codes[^1])
                KeepColors();
            isKept = code != codes[^1];
        }

        if (isKept)
            PutColors();
        return error;

        void KeepColors()
        {
            int size = 1 << log2 - 1;
            for (int plane = 1; plane < 3; plane++)
            {
                Copy(_picture.Plane(plane).AsSpan(PlaceOf(plane, x, y)), _strides[plane], _otherColors[plane - 1], size, size);
                found.Values.Levels[plane].AsSpan(0, size * size).CopyTo(_otherValues.Levels[plane]);
            }

            found.Values.Coded.AsSpan(0, count).CopyTo(_otherValues.Coded);
        }

        void PutColors()
        {
            int size = 1 << log2 - 1;
            for (int plane = 1; plane < 3; plane++)
            {
                Copy(_otherColors[plane - 1], size, _picture.Plane(plane).AsSpan(PlaceOf(plane, x, y)), _strides[plane], size);
                _otherValues.Levels[plane].AsSpan(0, size * size).CopyTo(found.Values.Levels[plane]);
            }

            _otherValues.Coded.AsSpan(0, count).CopyTo(found.Values.Coded);
        }
    }

    // Codes both colours in a direction, cut as the brightness is.
    private double CodeColors(Found found, int x, int y, int log2, int mode, out double error)
    {
        bool isCut = found.Values.Depths[0] > 0 && log2 > Smallest;
        int parts = isCut ? 4 : 1,
            size = log2 - (isCut ? 1 : 0),
            quarter = 1 << 2 * (size - 2);
        double cost = 0;
        error = 0;
        for (int part = 0; part < parts; part++)
        {
            int left = x + (part & 1) * (1 << size),
                above = y + (part >> 1) * (1 << size);
            for (int plane = 1; plane < 3; plane++)
            {
                Span<ushort> samples = _picture.Plane(plane).AsSpan(PlaceOf(plane, left, above));
                Predict(plane, left >> 1, above >> 1, size - 1, mode, samples);
                cost += CodeColor(
                    found.Values,
                    part * quarter,
                    plane,
                    left,
                    above,
                    size,
                    isCut ? 1 : 0,
                    ScanOf(mode, size),
                    out double own
                );
                error += own;
            }

            Mark(left, above, size, _maps.Region);
        }

        Mark(x, y, log2, 0);
        return cost;
    }

    // Codes a colour of a transform, whose prediction stands in the picture.
    private double CodeColor(
        HevcValues values,
        int place,
        int plane,
        int x,
        int y,
        int log2,
        int level,
        int scan,
        out double error
    )
    {
        int at = PlaceOf(plane, x, y),
            size = 1 << log2 - 1;
        byte[] contexts = _before[_contextsOf];
        Span<ushort> samples = _picture.Plane(plane).AsSpan(at);
        ReadOnlySpan<ushort> source = _shared.Source.Planes[plane].AsSpan(at);
        Span<short> levels = values.Levels[plane].AsSpan(place * 4, size * size);
        bool isCoded = HevcResidualCoder.Code(
            source,
            _strides[plane],
            samples,
            _strides[plane],
            samples,
            _strides[plane],
            levels,
            new HevcTuParameters(plane, log2 - 1, scan, level, _quantizer, _bits, _price / _colorWeight),
            contexts
        );
        values.Coded[place] = (byte)(values.Coded[place] & ~(1 << plane) | (isCoded ? 1 << plane : 0));
        error = _colorWeight * HevcDistortion.Ssd(source, _strides[plane], samples, _strides[plane], size, _bits);
        var counter = new HevcBitCounter(contexts, false);
        counter.Bin(HevcContexts.QtCbf + 5 + level, isCoded ? 1 : 0);
        if (isCoded)
            HevcEncoderSyntax.Residual(ref counter, levels, log2 - 1, false, scan);
        return error + _price * BitsOf(counter);
    }
}
