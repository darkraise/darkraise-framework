using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Inter;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Hevc.Encoding;

/// <content>Finds from where in other pictures a block comes.</content>
internal sealed partial class HevcBlockSearch
{
    // The parameters of a vector's cost count 1/512 of a bit.
    private const double Fraction = 1 / 512.0;

    // How much worse a way can be at first sight than the best one, and is still tried.
    private const double MovedLimit = 1.1;

    private readonly ushort[] _made = new ushort[64 * VectorSearch.Stride];
    private readonly Way[] _ways = new Way[HevcStreamWriter.MergeCandidates + 7];
    private readonly Move[] _moves = new Move[2];

    // For each size of blocks, both lists and each reference the vector of the last whole block.
    private readonly Vector[][][] _whole =
    [
        .. Enumerable
            .Range(0, 4)
            .Select(_ => (Vector[][])[new Vector[HevcVideoEncoder.MostReferences], new Vector[HevcVideoEncoder.MostReferences]]),
    ];
    private int _count;
    private HevcMotionDerivation _derivation = null!;
    private HevcInterPredictor _predictor = null!;
    private HevcVectorSearch _search = null!;
    private int[] _references = [];

    // What the 1/512 of a bit is worth beside the differences of patterns.
    private double _patternPrice;

    /// <summary>A way to make a block from other pictures, and about what it costs.</summary>
    private record struct Way(HevcPartMode Parts, HevcPart First, HevcPart Second, double Estimate);

    // The best of one list for a part.
    private record struct Move(int Index, Vector Vector, HevcVector Difference, bool IsSecond, double Bits, double Estimate);

    private void BeginMoved()
    {
        if (_shared.References is not { } references)
            return;
        HevcInterHeader inter = _shared.Header.Inter!;
        _derivation = new HevcMotionDerivation(_maps) { Region = _maps.Region };
        _derivation.Begin(inter, references);
        _predictor = new HevcInterPredictor(_maps.Sps);
        _predictor.Begin(_picture, inter, references);
        _search = new HevcVectorSearch(_shared.VectorCosts!, _bits) { MostSample = (1 << _bits) - 1, Rounds = 3 };
        _search.LookIn(_shared.Planes[0][0]);
        _references = inter.ActiveReferences;
        _patternPrice = 0.3 * 0.625 * Math.Pow(2, _quantizer / 6.0) * (1 << _bits - 8) * Fraction;
    }

    // A block that is only tried in parts leaves them no vectors to begin from.
    private void ForgetVectors(int depth)
    {
        foreach (Vector[] vectors in _whole[depth])
            vectors.AsSpan().Clear();
    }

    // Tries to make a block from other pictures, and tells about what the best way costs; 0 when nothing else is to be tried.
    private double SearchMoved(int x, int y, int log2)
    {
        int size = 1 << log2,
            depth = Largest - log2;
        _count = 0;
        PutMotion(HevcMotion.Intra, x, y, size, size);
        _derivation.Enter(x, y, size, HevcPartMode.Whole);
        AddMerged(x, y, size);
        Sort(0);
        bool isEmpty = _count > 0 && Try(_ways[0], x, y, log2);
        if (_depth.StopsEarly && isEmpty)
            return 0;

        int merged = Math.Min(_count, _depth.Merged);
        _count = merged;
        _ways[_count++] = AddWhole(x, y, log2);
        double whole = _ways[_count - 1].Estimate;
        // Halves seldom help where the motion beside the block does, and not in the largest and smallest blocks.
        if (_depth.HasHalves && log2 is > Smallest and < Largest && !isEmpty && (merged == 0 || whole < _ways[0].Estimate))
        {
            double rows = AddHalves(HevcPartMode.TwoRows, x, y, size),
                columns = AddHalves(HevcPartMode.TwoColumns, x, y, size);
            if (_depth.HasUnevenHalves)
            {
                if (rows < whole)
                {
                    AddHalves(HevcPartMode.SmallAbove, x, y, size);
                    AddHalves(HevcPartMode.SmallBelow, x, y, size);
                }

                if (columns < whole)
                {
                    AddHalves(HevcPartMode.SmallLeft, x, y, size);
                    AddHalves(HevcPartMode.SmallRight, x, y, size);
                }
            }
        }

        double least = double.MaxValue;
        foreach (ref readonly Way way in _ways.AsSpan(0, _count))
            least = Math.Min(least, way.Estimate);
        int tried = 0;
        if (merged > 0)
        {
            tried++;
            _ways[0].Estimate = double.MaxValue;
        }

        Sort(0);
        for (int i = 0; i < _count && tried < _depth.Moved && _ways[i].Estimate <= MovedLimit * least; i++, tried++)
            Try(_ways[i], x, y, log2);
        PutMotion(HevcMotion.Intra, x, y, size, size);
        return Math.Max(least, double.Epsilon);
    }

    private void Sort(int from) => _ways.AsSpan(from, _count - from).Sort((a, b) => a.Estimate.CompareTo(b.Estimate));

    // The motions near a block, which it can take as they are.
    private void AddMerged(int x, int y, int size)
    {
        BeginPart(x, y, size, size);
        for (int index = 0; index < HevcStreamWriter.MergeCandidates; index++)
        {
            HevcMotion motion = _derivation.MergeMotion(x, y, size, size, 0, index);
            if (IsAmong(motion) || !TryCompare(motion, out double difference))
                continue;
            var part = new HevcPart { Motion = motion, Merged = (sbyte)index };
            double estimate = difference + _patternPrice / Fraction * (index + 1);
            _ways[_count++] = new Way(HevcPartMode.Whole, part, default, estimate);
        }

        bool IsAmong(HevcMotion motion)
        {
            foreach (ref readonly Way way in _ways.AsSpan(0, _count))
            {
                if (way.First.Motion == motion)
                    return true;
            }

            return false;
        }
    }

    private void BeginPart(int x, int y, int width, int height) =>
        _search.Begin(_shared.Source.Planes[0], _strides[0], x, y, width, height, _patternPrice);

    // Tells how far a block with a motion is from what it is to be, unless it leads too far beyond the picture.
    private bool TryCompare(in HevcMotion motion, out double difference)
    {
        difference = 0;
        for (int list = 0; list < 2; list++)
        {
            if (motion.Index(list) >= 0 && !IsAllowed(motion.Vector(list)))
                return false;
        }

        if (motion.IsBi)
            _search.MakeBoth(PlaneOf(0, motion), Double(motion.Vector0), PlaneOf(1, motion), Double(motion.Vector1), _made);
        else
        {
            int list = motion.Index0 >= 0 ? 0 : 1;
            _search.Make(PlaneOf(list, motion), Double(motion.Vector(list)), 0, _made, false);
        }

        difference = _search.Compare(_made);
        return true;
    }

    private PaddedPlane PlaneOf(int list, in HevcMotion motion) => _shared.Planes[list][motion.Index(list)];

    // The search counts eighths of a pixel.
    private static Vector Double(HevcVector vector)
    {
        const int Most = short.MaxValue / 2;
        return new Vector(
            (short)(2 * Math.Clamp((int)vector.X, -Most, Most)),
            (short)(2 * Math.Clamp((int)vector.Y, -Most, Most))
        );
    }

    private bool IsAllowed(HevcVector vector) => _search.IsAllowed(Double(vector));

    private static HevcVector Halve(Vector vector) => new((short)(vector.X >> 1), (short)(vector.Y >> 1));

    private Way AddWhole(int x, int y, int log2)
    {
        int size = 1 << log2;
        HevcPart part = SearchPart(x, y, size, size, 0, Largest - log2, true, out double estimate);
        return new Way(HevcPartMode.Whole, part, default, estimate);
    }

    // Cuts a block into two, and tells about what that costs.
    private double AddHalves(HevcPartMode parts, int x, int y, int size)
    {
        (int width, int height) = SizeOfFirst(parts, size);
        int left = width < size ? width : 0,
            above = height < size ? height : 0,
            depth = Largest - int.Log2(size);
        _derivation.Enter(x, y, size, parts);
        HevcPart first = SearchPart(x, y, width, height, 0, depth, false, out double estimate);
        PutMotion(first.Motion, x, y, width, height);
        HevcPart second = SearchPart(x + left, y + above, size - left, size - above, 1, depth, false, out double ofSecond);
        PutMotion(HevcMotion.Intra, x, y, size, size);
        estimate += ofSecond + 3 * _patternPrice / Fraction;
        _ways[_count++] = new Way(parts, first, second, estimate);
        return estimate;
    }

    private static (int Width, int Height) SizeOfFirst(HevcPartMode parts, int size) =>
        parts switch
        {
            HevcPartMode.TwoRows => (size, size / 2),
            HevcPartMode.SmallAbove => (size, size / 4),
            HevcPartMode.SmallBelow => (size, size - size / 4),
            HevcPartMode.TwoColumns => (size / 2, size),
            HevcPartMode.SmallLeft => (size / 4, size),
            HevcPartMode.SmallRight => (size - size / 4, size),
            _ => (size, size),
        };

    // Finds the best motion of a part: its own, or for a half also one that is near it.
    private HevcPart SearchPart(int x, int y, int width, int height, int part, int depth, bool isWhole, out double estimate)
    {
        BeginPart(x, y, width, height);
        byte[] contexts = _before[_contextsOf];
        bool isSmall = width + height == 12;
        double bit = _patternPrice / Fraction;
        for (int list = 0; list < 2; list++)
        {
            int only = _moves[list].Index;
            _moves[list] = new Move(-1, default, default, false, 0, double.MaxValue);
            for (int index = 0; index < _references[list]; index++)
            {
                if (!isWhole && index != only)
                    continue;
                Move move = SearchReference(list, index);
                if (move.Estimate < _moves[list].Estimate)
                    _moves[list] = move;
            }
        }

        int best = _moves[1].Index >= 0 && _moves[1].Estimate < _moves[0].Estimate ? 1 : 0;
        estimate = _moves[best].Estimate + bit * BitsOfLists(best == 0, best == 1);
        HevcMotion motion = Make(best == 0, best == 1);
        if (_moves[1].Index >= 0 && !isSmall)
        {
            HevcMotion both = Make(true, true);
            TryCompare(both, out double difference);
            double own = difference + bit * (_moves[0].Bits + _moves[1].Bits + BitsOfLists(true, true));
            if (own < estimate)
                (estimate, motion) = (own, both);
        }

        var found = new HevcPart
        {
            Motion = motion,
            Merged = -1,
            Difference0 = _moves[0].Difference,
            Difference1 = _moves[1].Difference,
            IsSecond0 = _moves[0].IsSecond,
            IsSecond1 = _moves[1].IsSecond,
        };
        if (isWhole)
            return found;
        for (int index = 0; index < HevcStreamWriter.MergeCandidates; index++)
        {
            HevcMotion near = _derivation.MergeMotion(x, y, width, height, part, index);
            if (near == found.Motion && found.Merged >= 0 || !TryCompare(near, out double difference))
                continue;
            double own = difference + bit * (index + 1);
            if (own < estimate)
                (estimate, found) = (own, new HevcPart { Motion = near, Merged = (sbyte)index });
        }

        return found;

        HevcMotion Make(bool hasFirst, bool hasSecond) =>
            new(
                hasFirst ? Halve(_moves[0].Vector) : default,
                hasSecond ? Halve(_moves[1].Vector) : default,
                (sbyte)(hasFirst ? _moves[0].Index : -1),
                (sbyte)(hasSecond ? _moves[1].Index : -1)
            );

        double BitsOfLists(bool isFirst, bool isSecond)
        {
            var counter = new HevcBitCounter(contexts, false);
            _syntax.Lists(ref counter, isFirst, isSecond, depth, isSmall);
            return BitsOf(counter);
        }

        Move SearchReference(int list, int index)
        {
            HevcVector first = _derivation.PredictVector(x, y, width, height, list, index, false),
                second = _derivation.PredictVector(x, y, width, height, list, index, true);
            PaddedPlane plane = _shared.Planes[list][index];
            Vector near = Double(first);
            Vector[] whole = _whole[depth][list];
            Vector vector = isWhole
                ? _search.Find(
                    plane,
                    near,
                    false,
                    [
                        near,
                        Double(second),
                        default,
                        GuessFor(list, index, x + width / 2, y + height / 2),
                        depth > 0 ? _whole[depth - 1][list][index] : default,
                    ],
                    _depth.Reach
                )
                : _search.Find(plane, near, false, [near, Double(second), whole[index]], Math.Max(_depth.Reach / 4, 1));
            double cost = _search.Least;
            foreach (HevcVector one in (ReadOnlySpan<HevcVector>)[first, second])
            {
                if (IsAllowed(one) && Double(one) != vector && _search.TryPart(Double(one)) is var own && own < cost)
                    (vector, cost) = (Double(one), own);
            }

            if (isWhole)
                whole[index] = vector;
            HevcVector found = Halve(vector);
            cost -= _patternPrice * _search.BitsOf(vector, near);
            double ofFirst = BitsOfVector(first),
                ofSecond = first == second ? double.MaxValue : BitsOfVector(second),
                bits = Math.Min(ofFirst, ofSecond);
            bool isSecond = ofSecond < ofFirst;
            return new Move(
                index,
                vector,
                Difference(found, isSecond ? second : first),
                isSecond,
                bits,
                cost + _patternPrice / Fraction * bits
            );

            double BitsOfVector(HevcVector expected)
            {
                var counter = new HevcBitCounter(contexts, false);
                _syntax.Vector(ref counter, list, index, Difference(found, expected), false);
                return BitsOf(counter);
            }
        }
    }

    // What passes 16 bits comes back at the other end, as a decoder has it.
    private static HevcVector Difference(HevcVector a, HevcVector b) => new((short)(a.X - b.X), (short)(a.Y - b.Y));

    private Vector GuessFor(int list, int index, int x, int y)
    {
        if (_shared.Guesses[list][index] is not { } guesses)
            return default;
        Vector guess = guesses[(y >> 4) * (_picture.Width + 15 >> 4) + (x >> 4)];
        return new Vector((short)(8 * guess.X), (short)(8 * guess.Y));
    }

    // Tries a way to the end. Gives true when nothing is left that would be worth telling.
    private bool Try(in Way way, int x, int y, int log2)
    {
        int size = 1 << log2,
            depth = Largest - log2;
        var block = new HevcCodingBlock
        {
            Depth = (byte)depth,
            Kind = way.Parts == HevcPartMode.Whole && way.First.Merged >= 0 ? HevcBlockKind.Skipped : HevcBlockKind.Inter,
            Parts = way.Parts,
            First = way.First,
            Second = way.Second,
        };
        PredictMoved(block, x, y, size);
        Found found = _tried[depth];
        found.Block = block;
        found.Values.Clear(0, size * size);
        double error = 0;
        for (int plane = 0; plane < 3; plane++)
        {
            int own = plane == 0 ? size : size / 2,
                at = PlaceOf(plane, x, y);
            Copy(_picture.Plane(plane).AsSpan(at), _strides[plane], _predicted[plane], own, own);
            error +=
                (plane == 0 ? 1 : _colorWeight)
                * (
                    SampleMatch.Squares(
                        _shared.Source.Planes[plane].AsSpan(at),
                        _strides[plane],
                        _picture.Plane(plane).AsSpan(at),
                        _strides[plane],
                        own,
                        own
                    )
                    >> 2 * (_bits - 8)
                );
        }

        Weigh(found, x, y, log2, error);
        found = _tried[depth];
        found.Block = block with { Kind = HevcBlockKind.Inter };
        found.Values.Clear(0, size * size);
        (_predictedX, _predictedY, _predictedSize) = (x, y, size);
        if (log2 > LargestTransform)
        {
            int half = size / 2,
                count = half * half / 16;
            error = 0;
            for (int part = 0; part < 4; part++)
            {
                CodeBrightness(
                    found.Values,
                    part * count,
                    x + (part & 1) * half,
                    y + (part >> 1) * half,
                    log2 - 1,
                    AsMoved,
                    1,
                    out double own
                );
                error += own;
            }
        }
        else
            error = SearchCut(found.Values, x, y, log2, AsMoved);
        CodeColors(found, x, y, log2, AsMoved, out double ofColors);
        bool isEmpty = !HevcBlockSyntax.HasValues(found.Values, 0, size * size / 16);
        if (!isEmpty)
            Weigh(found, x, y, log2, error + ofColors);
        return isEmpty;
    }

    private void PredictMoved(in HevcCodingBlock block, int x, int y, int size)
    {
        (int width, int height) = SizeOfFirst(block.Parts, size);
        _predictor.Predict(x, y, width, height, block.First.Motion);
        if (block.Parts == HevcPartMode.Whole)
            return;
        int left = width < size ? width : 0,
            above = height < size ? height : 0;
        _predictor.Predict(x + left, y + above, size - left, size - above, block.Second.Motion);
    }

    private void PutMotion(in HevcMotion motion, int x, int y, int width, int height) =>
        Fill(_picture.Motion!.Units, x, y, width, height, motion);

    private void PutMotion(in HevcCodingBlock block, int x, int y, int size)
    {
        if (_shared.References is null)
            return;
        if (block.Kind == HevcBlockKind.Intra)
        {
            PutMotion(HevcMotion.Intra, x, y, size, size);
            return;
        }

        PutMotion(block.First.Motion, x, y, size, size);
        if (block.Parts == HevcPartMode.Whole)
            return;
        (int width, int height) = SizeOfFirst(block.Parts, size);
        int left = width < size ? width : 0,
            above = height < size ? height : 0;
        PutMotion(block.Second.Motion, x + left, y + above, size - left, size - above);
        int at = UnitOf(x + left, y + above);
        for (int i = 0; i < size >> 2; i++)
        {
            if (left > 0)
                _maps.Flags[at + i * _maps.UnitsWide] |= HevcPictureMaps.LeftPartFlag;
            else
                _maps.Flags[at + i] |= HevcPictureMaps.TopPartFlag;
        }
    }
}
