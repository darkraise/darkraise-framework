using Darkraise.Video.Encoders;

namespace Darkraise.Video.Vp9.Encoding;

internal sealed partial class Vp9BlockSearch
{
    private readonly Way[] _ways = new Way[24];
    private readonly ushort[] _made = new ushort[64 * Stride + 64];

    // The vectors that were found last for blocks of each size, into each picture.
    private readonly Vector[] _found = new Vector[4 * 4];
    private int _count;
    private double _leastMoved = double.MaxValue;

    /// <summary>A way to make a block from other pictures.</summary>
    private struct Way
    {
        internal Vp9Block Block;

        /// <summary>What it costs to say so.</summary>
        internal int Side;

        /// <summary>About what it costs in all.</summary>
        internal double Estimate;
    }

    // Tries to make a block from other pictures.
    private void SearchMoved(ref Vp9Block best, in Vp9Around around, int row, int column, ref double bestCost, ref int side)
    {
        int size = best.Size,
            stride = _shared.Source.Sizes[0].Width,
            context = _vectors.ContextOf(size, row, column),
            ofFilter = around.FilterContext(),
            depth = Math.Min(size / 3, 4) - 1;
        Vp9Tile.Part part = Vp9Tile.PartOf(_frame, size, 0, row, column);
        _search.Begin(_shared.Source.Planes[0], stride, part.X, part.Y, 4 * part.Width, 4 * part.Height, _patternPrice);
        _count = 0;
        Vp9FrameModes modes = _frame.Modes;
        Span<Vector> found = stackalloc Vector[4];
        for (int reference = 1; reference < 4; reference++)
        {
            if (!IsFirstOfItsPicture(reference))
                continue;
            Vp9Block block = best;
            block.First = (sbyte)reference;
            int own = CostOfReferences(block, around);
            AddKnown(block, own, context, ofFilter, row, column, out Vector nearest, out Vector near);
            Vector guess = GuessFor(reference, size, row, column);
            Vector vector = _search.Find(
                _shared.References[reference]!,
                nearest,
                IsFine(nearest),
                [nearest, near, default, guess, _found[4 * Math.Min(depth + 1, 3) + reference], _found[4 * depth + reference]],
                _depth.Reach
            );
            (found[reference], _found[4 * depth + reference]) = (vector, vector);
            if (vector != nearest && vector != near)
                Add(block, Vp9Mode.New, vector, default, own, context, ofFilter, CostOfVector(vector, nearest));
        }

        for (int i = 0; i < 2 && modes.Pairs == Vp9Pairs.Some; i++)
        {
            int other = i == 0 ? modes.FirstOther : modes.SecondOther;
            if (!IsFirstOfItsPicture(other) || !IsFirstOfItsPicture(modes.Fixed))
                continue;
            Vp9Block block = best;
            bool isFixedSecond = _frame.Header.IsLater[modes.Fixed];
            (block.First, block.Second) = isFixedSecond ? ((sbyte)other, (sbyte)modes.Fixed) : ((sbyte)modes.Fixed, (sbyte)other);
            int own = CostOfReferences(block, around);
            AddKnownPairs(block, own, context, ofFilter, row, column, out Vector first, out Vector second);
            (Vector a, Vector b) = (found[block.First], found[block.Second]);
            Add(block, Vp9Mode.New, a, b, own, context, ofFilter, CostOfVector(a, first) + CostOfVector(b, second));
        }

        Finish(ref best, around, row, column, ref bestCost, ref side, ofFilter);
    }

    // Tries the best ways to the end.
    private void Finish(
        ref Vp9Block best,
        in Vp9Around around,
        int row,
        int column,
        ref double bestCost,
        ref int side,
        int ofFilter
    )
    {
        int ofKind = CostOfKind(around, true);
        _leastMoved = double.MaxValue;
        for (int i = 0; i < _depth.Moved; i++)
        {
            int least = -1;
            for (int k = 0; k < _count; k++)
            {
                if (_ways[k].Estimate < (least < 0 ? double.MaxValue : _ways[least].Estimate))
                    least = k;
            }

            if (least < 0)
                break;
            ref Way way = ref _ways[least];
            if (i == 0)
                _leastMoved = way.Estimate;
            else if (way.Estimate > 1.15 * _leastMoved)
                break;
            if (_depth.HasFilters && IsMixed(way.Block))
                TryFilters(ref way, ofFilter);
            double cost = TryMoved(ref way.Block, around, row, column, way.Side + ofKind);
            if (cost < bestCost)
                (best, bestCost, side) = (way.Block, cost, way.Side + ofKind);
            way.Estimate = double.MaxValue;
        }
    }

    // What was found before, at half the size, for what lies at the lower right end of a block: vectors from above and the left are tried
    // anyway.
    private Vector GuessFor(int reference, int size, int row, int column)
    {
        if (_shared.Guesses[reference] is not { } guesses)
            return default;
        int columns = (_frame.Header.Width + 15) / 16,
            rows = (_frame.Header.Height + 15) / 16,
            x = Math.Min(4 * column + (2 << Vp9Sizes.Widths[size]) >> 3, columns - 1),
            y = Math.Min(4 * row + (2 << Vp9Sizes.Heights[size]) >> 3, rows - 1);
        Vector guess = guesses[y * columns + x];
        return new Vector((short)(8 * guess.X), (short)(8 * guess.Y));
    }

    private bool IsFine(Vector near) => _frame.Header.HasFinePrecision && Vp9Vectors.CanBeFine(near);

    // Whether no other number stands for the same picture before.
    private bool IsFirstOfItsPicture(int reference)
    {
        for (int i = 1; i < reference; i++)
        {
            if (_shared.References[i] == _shared.References[reference])
                return false;
        }

        return true;
    }

    private int CostOfVector(Vector vector, Vector near) => _costs.OfVector(vector.Y - near.Y, vector.X - near.X, IsFine(near));

    private int CostOfReferences(in Vp9Block block, in Vp9Around around)
    {
        Vp9FrameModes modes = _frame.Modes;
        int cost = 0;
        if (modes.Pairs == Vp9Pairs.Some)
            cost += _costs.OfChoice(Vp9Odds.Pairs + around.PairContext(modes), block.HasTwo);
        if (block.HasTwo)
        {
            bool isFixedSecond = _frame.Header.IsLater[modes.Fixed];
            int other = isFixedSecond ? block.First : block.Second,
                context = around.PairReferenceContext(modes, isFixedSecond);
            return cost + _costs.OfChoice(Vp9Odds.PairReferences + context, other == modes.SecondOther);
        }

        cost += _costs.OfChoice(Vp9Odds.References + 2 * around.LastContext(), block.First != 1);
        if (block.First != 1)
            cost += _costs.OfChoice(Vp9Odds.References + 2 * around.GoldenContext() + 1, block.First == 3);
        return cost;
    }

    // Adds the ways that take a vector over, or have none.
    private void AddKnown(
        in Vp9Block block,
        int side,
        int context,
        int ofFilter,
        int row,
        int column,
        out Vector nearest,
        out Vector near
    )
    {
        _vectors.Find(block, row, column, 0, true, -1, out nearest, out near);
        (nearest, near) = (_vectors.Coarser(nearest), _vectors.Coarser(near));
        Add(block, Vp9Mode.Nearest, nearest, default, side, context, ofFilter, 0);
        if (near != nearest)
            Add(block, Vp9Mode.Near, near, default, side, context, ofFilter, 0);
        if (!nearest.IsZero && !near.IsZero)
            Add(block, Vp9Mode.Still, default, default, side, context, ofFilter, 0);
    }

    private void AddKnownPairs(
        in Vp9Block block,
        int side,
        int context,
        int ofFilter,
        int row,
        int column,
        out Vector first,
        out Vector second
    )
    {
        _vectors.Find(block, row, column, 0, true, -1, out first, out Vector firstNear);
        _vectors.Find(block, row, column, 1, true, -1, out second, out Vector secondNear);
        (first, second) = (_vectors.Coarser(first), _vectors.Coarser(second));
        (firstNear, secondNear) = (_vectors.Coarser(firstNear), _vectors.Coarser(secondNear));
        Add(block, Vp9Mode.Nearest, first, second, side, context, ofFilter, 0);
        if ((first, second) != (firstNear, secondNear))
            Add(block, Vp9Mode.Near, firstNear, secondNear, side, context, ofFilter, 0);
        if (!first.IsZero || !second.IsZero)
            Add(block, Vp9Mode.Still, default, default, side, context, ofFilter, 0);
    }

    private void Add(Vp9Block block, int mode, Vector first, Vector second, int side, int context, int ofFilter, int ofVector)
    {
        block.Mode = (byte)mode;
        for (int part = 0; part < 4; part++)
        {
            (block.Vectors[2 * part], block.Vectors[2 * part + 1]) = (first, second);
            block.Modes[part] = (byte)mode;
        }

        block.Filter = 0;
        if (!IsMixed(block))
        {
            // The kind of mixing makes no difference then.
            for (int filter = 1; filter < 3; filter++)
            {
                if (_costs.OfFilter(ofFilter, filter) < _costs.OfFilter(ofFilter, block.Filter))
                    block.Filter = (byte)filter;
            }
        }

        ref Way way = ref _ways[_count++];
        way.Block = block;
        way.Side = side + _costs.OfMoved(context, mode) + _costs.OfFilter(ofFilter, block.Filter) + ofVector;
        way.Estimate = EstimateMoved(block) + _patternPrice * way.Side;
    }

    private static bool IsMixed(in Vp9Block block) => IsBetween(block.FirstVector) || IsBetween(block.SecondVector);

    private static bool IsBetween(Vector vector) => (vector.X & 7) != 0 || (vector.Y & 7) != 0;

    private double EstimateMoved(in Vp9Block block)
    {
        _search.Make(_shared.References[block.First]!, block.FirstVector, block.Filter, _made, false);
        if (block.HasTwo)
            _search.Make(_shared.References[block.Second]!, block.SecondVector, block.Filter, _made, true);
        return _search.Compare(_made);
    }

    private void TryFilters(ref Way way, int ofFilter)
    {
        Way best = way;
        for (int filter = 0; filter < 3; filter++)
        {
            if (filter == way.Block.Filter)
                continue;
            Way other = way;
            other.Block.Filter = (byte)filter;
            other.Side += _costs.OfFilter(ofFilter, filter) - _costs.OfFilter(ofFilter, way.Block.Filter);
            other.Estimate = EstimateMoved(other.Block) + _patternPrice * other.Side;
            if (other.Estimate < best.Estimate)
                best = other;
        }

        way = best;
    }

    // Finds the transform for a way, and tells what it costs.
    private double TryMoved(ref Vp9Block block, in Vp9Around around, int row, int column, int side)
    {
        double energy = 0;
        for (int plane = 0; plane < Vp9Frame.Planes; plane++)
            energy += MakeDifferences(block, Vp9Tile.PartOf(_frame, block.Size, plane, row, column), row, column);
        int most = Vp9Sizes.Transform(block.Size),
            context = around.TransformContext(most),
            empty = Vp9Odds.Empty + around.EmptyContext,
            bestTransform = most,
            lastColour = -1;
        double best = double.MaxValue;
        Weight colour = default;
        for (int transform = most; transform >= Math.Max(0, most - _depth.Transforms); transform--)
        {
            block.Transform = (byte)transform;
            Weight weight = default;
            CodeTried(block, Vp9Tile.PartOf(_frame, block.Size, 0, row, column), transform, around, ref weight);
            int ofColour = Vp9Sizes.ColourTransform(block, _frame.Header.Format);
            if (ofColour != lastColour)
            {
                (lastColour, colour) = (ofColour, default);
                CodeTried(block, Vp9Tile.PartOf(_frame, block.Size, 1, row, column), ofColour, around, ref colour);
                CodeTried(block, Vp9Tile.PartOf(_frame, block.Size, 2, row, column), ofColour, around, ref colour);
            }

            int rate = weight.Rate + colour.Rate + side + _costs.OfTransform(most, context, transform);
            double cost = weight.Error + colour.Error + _price * (rate + _costs.OfChoice(empty, false));
            if (cost >= best)
                break;
            (best, bestTransform) = (cost, transform);
        }

        block.Transform = (byte)bestTransform;
        return Math.Min(best, energy + _price * (side + _costs.OfChoice(empty, true)));
    }
}
