using Darkraise.Video.Encoders;

namespace Darkraise.Video.H264.Encoding;

/// <content>Finds from where in other pictures a macroblock comes.</content>
internal sealed partial class H264BlockSearch
{
    private const int First = 0,
        Second = 1,
        Both = 2;

    // How much worse a way can be at first sight than the best one, and is still tried.
    private const double MovedLimit = 1.1;

    // The kinds of macroblocks of B in halves, by from which lists the first and the second come (table 7-14).
    private static ReadOnlySpan<byte> Pairs => [0, 2, 4, 3, 1, 5, 6, 7, 8];

    private readonly Way[] _ways = new Way[5];
    private readonly H264VectorSearch _search = null!;
    private readonly ushort[] _made = new ushort[16 * VectorSearch.Stride + 64];

    // What is found for a part: for both lists the best reference, its vector, and what it costs to say so.
    private readonly Move[] _moves = new Move[2];

    // For both lists the vector of the whole macroblock into each reference, and which of these is the best.
    private readonly Vector[][] _whole =
    [
        new Vector[H264VideoEncoder.MostReferences],
        new Vector[H264VideoEncoder.MostReferences],
    ];
    private readonly int[] _references = new int[2];
    private readonly double[] _direct = new double[4];
    private int _count;

    /// <summary>A way to make the macroblock from other pictures.</summary>
    private sealed class Way
    {
        internal H264Macroblock Motion { get; } = new();

        /// <summary>About what it costs.</summary>
        internal double Estimate { get; set; }

        /// <summary>Whether it is what is taken when nothing is told.</summary>
        internal bool IsExpected { get; set; }
    }

    private record struct Move(int Index, Vector Vector, int Bits, double Estimate);

    private bool IsB => _slice.Kind == H264SliceKind.B;

    // Tries to make the macroblock from other pictures, and tells about what the best way costs. Gives true when nothing else is to be
    // tried.
    private bool SearchMoved(out double least)
    {
        LocateSamples();
        _count = 0;
        AddExpected();
        if (_depth.StopsEarly && Try(_ways[0]) && _best.IsSkipped)
        {
            least = _ways[0].Estimate;
            return true;
        }

        LoadMotion();
        AddWhole();
        if (_depth.HasHalves)
        {
            AddHalves(1);
            AddHalves(2);
        }

        // Smaller parts seldom help where the expected motion does.
        if (_ways[0].Estimate > _ways[1].Estimate)
            AddQuarters();
        least = double.MaxValue;
        for (int i = 0; i < _count; i++)
            least = Math.Min(least, _ways[i].Estimate);
        double limit = MovedLimit * least;
        if (!_depth.StopsEarly)
            Try(_ways[0]);
        _ways[0].Estimate = double.MaxValue;
        for (int tried = 0; tried < _depth.Moved; tried++)
        {
            int next = 0;
            for (int i = 1; i < _count; i++)
            {
                if (_ways[i].Estimate < _ways[next].Estimate)
                    next = i;
            }

            if (next == 0 || _ways[next].Estimate > limit)
                break;
            Try(_ways[next]);
            _ways[next].Estimate = double.MaxValue;
        }

        return false;
    }

    private Way NextWay()
    {
        Way way = _ways[_count++];
        way.IsExpected = false;
        way.Motion.Kind = H264BlockKind.None;
        return way;
    }

    // Adds the motion that is taken when a macroblock is left out.
    private void AddExpected()
    {
        Way way = NextWay();
        way.IsExpected = true;
        H264Macroblock motion = way.Motion;
        motion.Code = 0;
        LoadMotion();
        if (IsB)
        {
            motion.Kind = H264BlockKind.Direct;
            PredictDirect(15);
        }
        else
            PredictSkipped();
        TakeMotion(motion);
        PredictInter();
        double sum = 0;
        for (int part = 0; part < 4; part++)
        {
            _direct[part] = Compare(0, (part & 1) * 8, (part >> 1) * 8, 8);
            sum += _direct[part];
        }

        way.Estimate = sum + _patternPrice * CostOf(SkippedContext, 1);
    }

    private void TakeMotion(H264Macroblock to)
    {
        to.Indexes[1].AsSpan().Fill(NotThere);
        for (int list = 0; list < Lists; list++)
        {
            for (int part = 0; part < 4; part++)
                to.Indexes[list][part] = _indexes[list][PlaceOfPart(part)];
            for (int y = 0; y < 4; y++)
                _vectors[list].AsSpan(CacheStart + y * CacheRow, 4).CopyTo(to.Vectors[list].AsSpan(y * 4));
        }
    }

    private void ForgetOwn()
    {
        for (int list = 0; list < Lists; list++)
        {
            for (int y = 0; y < 4; y++)
            {
                int row = CacheStart + y * CacheRow;
                _indexes[list].AsSpan(row, 4).Fill(Unknown);
                _differences[list].AsSpan(row, 4).Clear();
                _told[list].AsSpan(row, 4).Clear();
            }
        }
    }

    private int CostOfKind(int code)
    {
        var costs = new H264SymbolCosts(_contexts);
        CodeInterKind(ref costs, code);
        return costs.Sum + CostOf(SkippedContext, 0);
    }

    private void AddWhole()
    {
        Way way = NextWay();
        int use = SearchPart(0, 4, 4, 0, _depth.Reach, out double estimate);
        Put(way.Motion, 0, 4, 4, use);
        way.Motion.Code = IsB ? 1 + use : 0;
        way.Estimate = estimate + _patternPrice * CostOfKind(way.Motion.Code);
    }

    // Cuts it into two rows (1) or columns (2).
    private void AddHalves(int shape)
    {
        ForgetOwn();
        Way way = NextWay();
        int width = shape == 2 ? 2 : 4,
            height = shape == 1 ? 2 : 4,
            second = shape == 1 ? 2 : 1,
            reach = Math.Max(_depth.Reach / 4, 1);
        int first = SearchPart(0, width, height, shape, reach, out double estimate);
        Put(way.Motion, 0, width, height, first);
        int other = SearchPart(second, width, height, shape, reach, out double ofOther);
        Put(way.Motion, second, width, height, other);
        way.Motion.Code = IsB ? 4 + 2 * Pairs[3 * first + other] + shape - 1 : shape;
        way.Estimate = estimate + ofOther + _patternPrice * CostOfKind(way.Motion.Code);
    }

    private void AddQuarters()
    {
        ForgetOwn();
        Way way = NextWay();
        H264Macroblock motion = way.Motion,
            expected = _ways[0].Motion;
        int directs = 0;
        double sum = 0;
        for (int part = 0; part < 4; part++)
        {
            int use = SearchPart(part, 2, 2, 0, Math.Max(_depth.Reach / 4, 1), out double estimate),
                code = IsB ? 1 + use : 0;
            estimate += _patternPrice * CostOfPart(code);
            double ofDirect = _direct[part] + _patternPrice * CostOfPart(0);
            if (IsB && ofDirect <= estimate)
            {
                directs++;
                (code, estimate) = (0, ofDirect);
                for (int list = 0; list < 2; list++)
                {
                    motion.Indexes[list][part] = expected.Indexes[list][part];
                    for (int i = 0; i < 4; i++)
                    {
                        int at = ((part >> 1) * 2 + (i >> 1)) * 4 + (part & 1) * 2 + (i & 1);
                        motion.Vectors[list][at] = expected.Vectors[list][at];
                        int cache = PlaceOfPart(part) + (i >> 1) * CacheRow + (i & 1);
                        (_indexes[list][cache], _vectors[list][cache]) = (motion.Indexes[list][part], motion.Vectors[list][at]);
                    }
                }
            }
            else
                Put(motion, part, 2, 2, use);
            motion.PartCodes[part] = code;
            sum += estimate;
        }

        motion.Code = IsB ? 22 : 3;
        way.Estimate = directs == 4 ? double.MaxValue : sum + _patternPrice * CostOfKind(motion.Code);

        int CostOfPart(int code)
        {
            var costs = new H264SymbolCosts(_contexts);
            CodePartKind(ref costs, code);
            return costs.Sum;
        }
    }

    // Writes what was found for a part where the next parts and the macroblock look for it.
    private void Put(H264Macroblock to, int quarter, int width, int height, int use)
    {
        int at = PlaceOfPart(quarter),
            x = (quarter & 1) * 2,
            y = (quarter >> 1) * 2;
        to.Indexes[1].AsSpan().Fill(NotThere);
        for (int list = 0; list < Lists; list++)
        {
            bool isUsed = use == Both || use == list;
            Move move = isUsed ? _moves[list] : new Move(NotThere, default, 0, 0);
            Place(list, at, width, height, move.Index, move.Vector);
            Tell(list, at, width, height, move.Index);
            for (int row = 0; row < height; row++)
                to.Vectors[list].AsSpan((y + row) * 4 + x, width).Fill(move.Vector);
        }

        // The other list may have parts from before.
        for (int list = 0; list < Lists; list++)
        {
            for (int part = 0; part < 4; part++)
                to.Indexes[list][part] = _indexes[list][PlaceOfPart(part)] is var index and >= 0 ? index : (sbyte)NotThere;
        }
    }

    // Finds the best motion of a part in both lists, and tells which of them it is made from.
    private int SearchPart(int quarter, int width, int height, int shape, int reach, out double estimate)
    {
        int at = PlaceOfPart(quarter),
            x = _starts[0] % _strides[0] + (quarter & 1) * 8,
            y = _starts[0] / _strides[0] + (quarter >> 1) * 8;
        bool isWhole = width == 4 && height == 4;
        _search.Begin(_shared.Source.Planes[0], _strides[0], x, y, 4 * width, 4 * height, _patternPrice);
        for (int list = 0; list < Lists; list++)
        {
            _moves[list] = new Move(NotThere, default, 0, double.MaxValue);
            int left = _differences[list][at - 1],
                above = _differences[list][at - CacheRow];
            _search.Beside = (
                H264VectorCosts.KindOf((left & 0xFF) + (above & 0xFF)),
                H264VectorCosts.KindOf((left >> 8) + (above >> 8))
            );
            int count = _slice.References[list];
            for (int index = 0; index < count; index++)
            {
                if (!isWhole && index != _references[list])
                    continue;
                Vector expected =
                    shape == 0 ? Expect(list, at, width, index) : ExpectOfHalf(list, at, shape == 1, quarter != 0, index);
                Vector near = Double(expected);
                H264Halves halves = _shared.Halves[list][index];
                _search.Halves = halves;
                Vector vector = isWhole
                    ? _search.Find(
                        halves.Whole,
                        near,
                        false,
                        [near, default, GuessFor(list, index), Beside(list, at - 1), Beside(list, at - CacheRow)],
                        reach
                    )
                    : _search.Find(halves.Whole, near, false, [near, _whole[list][index]], reach);
                double cost = _search.Least;
                if (near != vector && _search.IsAllowed(near) && _search.TryPart(near) is var ofNear && ofNear <= cost)
                    (vector, cost) = (near, ofNear);
                if (isWhole)
                    _whole[list][index] = vector;
                var bits = new H264SymbolCosts(_contexts);
                CodeReference(ref bits, list, at, index);
                int ofVector = _search.BitsOf(vector, near);
                cost += _patternPrice * bits.Sum;
                if (cost < _moves[list].Estimate)
                    _moves[list] = new Move(index, Halve(vector), bits.Sum + ofVector, cost);
            }

            if (isWhole)
                _references[list] = _moves[list].Index;
        }

        int use = _moves[1].Index >= 0 && IsB && _moves[1].Estimate < _moves[0].Estimate ? Second : First;
        estimate = _moves[use].Estimate;
        if (!IsB)
            return use;
        double both = EstimateBoth() + _patternPrice * (_moves[0].Bits + _moves[1].Bits);
        if (both >= estimate)
            return use;
        estimate = both;
        return Both;

        Vector Beside(int list, int place) => _indexes[list][place] >= 0 ? Double(_vectors[list][place]) : default;
    }

    private double EstimateBoth()
    {
        for (int list = 0; list < 2; list++)
        {
            _search.Halves = _shared.Halves[list][_moves[list].Index];
            _search.Make(_search.Halves.Whole, Double(_moves[list].Vector), 0, _made, list == 1);
        }

        return _search.Compare(_made);
    }

    // The search counts eighths of a pixel.
    private static Vector Double(Vector vector) => new((short)(2 * vector.X), (short)(2 * vector.Y));

    private static Vector Halve(Vector vector) => new((short)(vector.X >> 1), (short)(vector.Y >> 1));

    private Vector GuessFor(int list, int index)
    {
        if (_shared.Guesses[list][index] is not { } guesses)
            return default;
        Vector guess = guesses[_block];
        return new Vector((short)(8 * guess.X), (short)(8 * guess.Y));
    }

    // Tries a way to the end. Gives true when nothing is left that would be worth telling.
    private bool Try(Way way)
    {
        H264Macroblock own = _tried;
        own.CopyMotion(way.Motion);
        own.ClearLevels();
        Keep(own.Kind);
        SetMotion(own);
        PredictInter();
        for (int plane = 0; plane < 3; plane++)
            TakeRest(plane);
        double square = _step * _step,
            energy = 0;
        foreach (short value in _rest.AsSpan(0, RestOfColors))
            energy += value * value;
        Brightness best = _small;
        CodeBrightness(_small, false);
        if (CanBeLarge(own))
        {
            CodeBrightness(_large, true);
            double price = _price / square;
            if (
                _large.Weight + (_large.Pattern != 0 ? price * CostOf(LargeContext, 1) : 0)
                < _small.Weight + (_small.Pattern != 0 ? price * CostOf(LargeContext, 0) : 0)
            )
                best = _large;
        }

        PutBrightness(best, own);
        if (best == _large && best.Pattern != 0)
            own.Kind |= H264BlockKind.Large;
        double error = best.Error * square + CodeColors(own, out double ofColors);
        bool isEmpty = own.Pattern == 0;
        if (!isEmpty)
        {
            Weigh(error);
            own = _tried;
            own.CopyMotion(way.Motion);
            own.ClearLevels();
        }

        if (way.IsExpected)
            own.Kind |= H264BlockKind.Skipped;
        Weigh(energy + ofColors);
        return isEmpty;
    }
}
