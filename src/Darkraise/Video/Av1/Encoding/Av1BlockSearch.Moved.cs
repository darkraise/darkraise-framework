using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Video.Av1.Encoding;

/// <content>Blocks that are made from other pictures.</content>
internal sealed partial class Av1BlockSearch
{
    private const int MostListed = 3;

    // How much worse a way can be at first sight than the best one, and is still tried.
    private const double MovedLimit = 1.06;

    private readonly Way[] _ways = new Way[96];
    private readonly ushort[] _made = new ushort[64 * Stride + 64];

    // The vectors that were found last for blocks of each size, into each picture.
    private readonly MotionVector[] _found = new MotionVector[5 * FrameHeader.RefFrames];
    private int _count;
    private double _leastMoved;

    private struct Way
    {
        internal sbyte First;

        internal sbyte Second;

        internal InterMode Mode;

        internal byte Listed;

        internal byte Filter;

        internal MotionVector FirstVector;

        internal MotionVector SecondVector;

        internal int Side;

        internal double Estimate;

        internal readonly bool IsMixed => IsBetween(FirstVector) || Second > 0 && IsBetween(SecondVector);

        private static bool IsBetween(MotionVector vector) => ((vector.Row | vector.Col) & 7) != 0;
    }

    // Tries to make a block from other pictures.
    private void SearchMoved()
    {
        CodedBlock block = _tried;
        BlockSize size = block.Mode.Size;
        int width = BlockSizes.Width(size),
            height = BlockSizes.Height(size),
            level = Math.Clamp((BlockSizes.MiWidthLog2(size) + BlockSizes.MiHeightLog2(size)) / 2, 0, 4);
        _search!.Begin(
            _shared.Source.Planes[0],
            _shared.Source.Sizes[0].Width,
            4 * block.MiCol,
            4 * block.MiRow,
            width,
            height,
            _patternPrice
        );
        _count = 0;
        Span<MotionVector> found = stackalloc MotionVector[FrameHeader.RefFrames];
        Span<double> least = stackalloc double[FrameHeader.RefFrames];
        least.Fill(double.MaxValue);
        int own = 0;
        for (int reference = 1; reference < FrameHeader.RefFrames; reference++)
        {
            if (_shared.Pictures[reference] is not { } picture)
                continue;
            (block.Ref0, block.Ref1) = ((sbyte)reference, -1);
            _around.FindMotionVectors(block);
            own = CostOfReferences(block);
            int from = _count;
            AddKnown(block, own);
            (MotionVector near, _) = _coder.PredictVectors(InterMode.New, false, 0);
            MotionVector second = _around.CandidateCount > 1 ? _around.Candidate(1).First : near;
            Vector motion = _search.Find(
                picture,
                ToVector(near),
                _header.AllowHighPrecisionMv,
                [
                    ToVector(near),
                    ToVector(second),
                    default,
                    GuessFor(reference),
                    ToVector(_found[8 * Math.Min(level + 1, 4) + reference]),
                    ToVector(_found[8 * level + reference]),
                ],
                _shared.Depth.Reach
            );
            var vector = new MotionVector(motion.Y, motion.X);
            (found[reference], _found[8 * level + reference]) = (vector, vector);
            AddNew(block, InterMode.New, vector, default, own);
            for (int i = from; i < _count; i++)
                least[reference] = Math.Min(least[reference], _ways[i].Estimate);
        }

        if (_header.ReferenceSelect && Av1ModeCoder.IsWide(size))
            SearchPairs(block, found, least);
        Finish();
        if (_header.SkipModePresent && Av1ModeCoder.IsWide(size))
            TrySkipMode();
    }

    // Tries to mix a picture from before and one from behind: those that are best alone.
    private void SearchPairs(CodedBlock block, ReadOnlySpan<MotionVector> found, ReadOnlySpan<double> least)
    {
        int before = BestOf(1, ModeInfoReader.BackwardRef, least),
            behind = BestOf(ModeInfoReader.BackwardRef, FrameHeader.RefFrames, least);
        if (before == 0 || behind == 0)
            return;
        AddPair(before, behind, found);
        int nearBefore = _header.SkipModeRefs[0] + 1,
            nearBehind = _header.SkipModeRefs[1] + 1;
        if (
            _header.SkipModePresent
            && (nearBefore, nearBehind) != (before, behind)
            // Others than one of each side have names for a few pairs alone.
            && nearBefore < ModeInfoReader.BackwardRef
            && nearBehind >= ModeInfoReader.BackwardRef
            && least[nearBefore] < double.MaxValue
            && least[nearBehind] < double.MaxValue
        )
            AddPair(nearBefore, nearBehind, found);

        static int BestOf(int from, int to, ReadOnlySpan<double> least)
        {
            int best = 0;
            for (int i = from; i < to; i++)
            {
                if (least[i] < (best == 0 ? double.MaxValue : least[best]))
                    best = i;
            }

            return best;
        }

        void AddPair(int first, int second, ReadOnlySpan<MotionVector> found)
        {
            (block.Ref0, block.Ref1) = ((sbyte)first, (sbyte)second);
            _around.FindMotionVectors(block);
            int own = CostOfReferences(block),
                from = _count;
            Add(block, InterMode.NearestNearest, 0, own, from);
            for (int listed = 0; listed < MostListed && (listed == 0 || _around.CandidateCount > listed + 1); listed++)
                Add(block, InterMode.NearNear, listed, own, from);
            Add(block, InterMode.GlobalGlobal, 0, own, from);
            (MotionVector a, MotionVector b) = (found[first], found[second]);
            AddNew(block, InterMode.NewNew, a, b, own);
            (MotionVector nearA, MotionVector nearB) = _coder.PredictVectors(InterMode.NearestNearest, true, 0);
            AddNew(block, InterMode.NearestNew, nearA, b, own);
            AddNew(block, InterMode.NewNearest, a, nearB, own);
        }
    }

    // Tries the best ways to the end.
    private void Finish()
    {
        int ofKind = CostOfKind(true);
        _leastMoved = double.MaxValue;
        for (int i = 0; i < _shared.Depth.Moved; i++)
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
            else if (way.Estimate > MovedLimit * _leastMoved)
                break;
            Take(way, _tried);
            if (_shared.Depth.HasFilters && way.IsMixed)
                TryFilters(ref way);
            Take(way, _tried);
            int side = way.Side + ofKind;
            double cost = TryMoved(_tried, side);
            if (cost < _bestCost)
            {
                (_bestCost, _bestSide) = (cost, side);
                _tried.CopyTo(_best);
            }

            way.Estimate = double.MaxValue;
        }
    }

    // Tries what a single bit can say: a mix of the nearest pictures with the likeliest vectors, and no values.
    private void TrySkipMode()
    {
        CodedBlock block = _tried;
        (block.Ref0, block.Ref1) = ((sbyte)(_header.SkipModeRefs[0] + 1), (sbyte)(_header.SkipModeRefs[1] + 1));
        _around.FindMotionVectors(block);
        (block.InterMode, block.ListIndex, block.FilterX, block.FilterY) = (InterMode.NearestNearest, 0, 0, 0);
        (block.Mv0, block.Mv1) = _coder.PredictVectors(InterMode.NearestNearest, true, 0);
        (block.SkipMode, block.Mode.Skip) = (true, true);
        block.Mode.TxSize = ModeInfoWriter.MaxTxSize(block.Mode.Size);
        double energy = 0;
        Predict(block);
        for (int plane = 0; plane < Planes; plane++)
            energy += MakeDifferences(PartOf(block, plane));
        var costs = new SymbolCosts();
        _coder.CodeSkipMode(ref costs, block, _above, _left);
        double cost = energy + _price * costs.Sum;
        if (cost < _bestCost)
        {
            (_bestCost, _bestSide) = (cost, costs.Sum);
            block.CopyTo(_best);
        }

        (block.SkipMode, block.Mode.Skip, block.Ref1) = (false, false, -1);
    }

    // What was found before, at half the size, for what lies at the lower right end of a block: vectors from above and the left are tried
    // anyway.
    private Vector GuessFor(int reference)
    {
        if (_shared.Guesses[reference] is not { } guesses)
            return default;
        BlockSize size = _tried.Mode.Size;
        int columns = (_header.FrameWidth + 15) / 16,
            rows = (_header.FrameHeight + 15) / 16,
            x = Math.Min(_tried.MiCol + BlockSizes.MiWidth(size) >> 2, columns - 1),
            y = Math.Min(_tried.MiRow + BlockSizes.MiHeight(size) >> 2, rows - 1);
        Vector guess = guesses[y * columns + x];
        return new Vector((short)(8 * guess.X), (short)(8 * guess.Y));
    }

    private static Vector ToVector(MotionVector vector) => new(vector.Col, vector.Row);

    private int CostOfReferences(CodedBlock block)
    {
        var costs = new SymbolCosts();
        _coder.CodeReferences(ref costs, block, _above, _left);
        return costs.Sum;
    }

    // What it costs to say whether a block is made from other pictures.
    private int CostOfKind(bool isMoved)
    {
        if (!_header.IsInter)
            return 0;
        var costs = new SymbolCosts();
        _tried.SkipMode = false;
        _coder.CodeSkipMode(ref costs, _tried, _above, _left);
        _coder.CodeKind(ref costs, isMoved, _above, _left);
        return costs.Sum;
    }

    // Adds the ways that take a vector over, or have none.
    private void AddKnown(CodedBlock block, int own)
    {
        int from = _count;
        Add(block, InterMode.Nearest, 0, own, from);
        for (int listed = 0; listed < MostListed && (listed == 0 || _around.CandidateCount > listed + 1); listed++)
            Add(block, InterMode.Near, listed, own, from);
        Add(block, InterMode.Global, 0, own, from);
    }

    // Adds a way that tells no vector, but for those that were added before.
    private void Add(CodedBlock block, InterMode mode, int listed, int own, int from)
    {
        (block.InterMode, block.ListIndex) = (mode, (byte)listed);
        (block.Mv0, block.Mv1) = _coder.PredictVectors(mode, block.IsCompound, listed);
        for (int i = from; i < _count; i++)
        {
            if (_ways[i].FirstVector == block.Mv0 && _ways[i].SecondVector == block.Mv1)
                return;
        }

        Add(block, own);
    }

    // Adds a way that tells a vector or two, as differences from what is cheapest.
    private void AddNew(CodedBlock block, InterMode mode, MotionVector first, MotionVector second, int own)
    {
        (block.InterMode, block.Mv0, block.Mv1) = (mode, first, second);
        int listed = 0,
            least = int.MaxValue,
            from = Av1ModeCoder.FirstListed(mode);
        for (int i = 0; i < (from < 0 ? 1 : MostListed) && (i == 0 || _around.CandidateCount > from + i); i++)
        {
            block.ListIndex = (byte)i;
            if (!_coder.CanSayVectors(block))
                continue;
            var costs = new SymbolCosts();
            _coder.CodeMode(ref costs, block);
            _coder.CodeVectors(ref costs, block);
            if (costs.Sum < least)
                (least, listed) = (costs.Sum, i);
        }

        if (least == int.MaxValue)
            return;
        block.ListIndex = (byte)listed;
        Add(block, own);
    }

    private void Add(CodedBlock block, int own)
    {
        ref Way way = ref _ways[_count];
        way = new Way
        {
            First = block.Ref0,
            Second = block.Ref1,
            Mode = block.InterMode,
            Listed = block.ListIndex,
            FirstVector = block.Mv0,
            SecondVector = block.Mv1,
        };
        if (!way.IsMixed)
        {
            // The kind of mixing makes no difference then.
            int least = CostOfFilter(block, 0);
            for (int filter = 1; filter < ModeInfoReader.SwitchableFilters; filter++)
            {
                int other = CostOfFilter(block, filter);
                if (other < least)
                    (least, way.Filter) = (other, (byte)filter);
            }
        }

        var costs = new SymbolCosts();
        _coder.CodeMode(ref costs, block);
        _coder.CodeVectors(ref costs, block);
        way.Side = own + costs.Sum + CostOfFilter(block, way.Filter);
        way.Estimate = EstimateMoved(way) + _patternPrice * way.Side;
        _count++;
    }

    private int CostOfFilter(CodedBlock block, int filter)
    {
        (block.FilterX, block.FilterY) = ((byte)filter, (byte)filter);
        var costs = new SymbolCosts();
        _coder.CodeFilter(ref costs, block, _above, _left);
        return costs.Sum;
    }

    private static void Take(in Way way, CodedBlock block)
    {
        (block.Ref0, block.Ref1, block.InterMode, block.ListIndex) = (way.First, way.Second, way.Mode, way.Listed);
        (block.Mv0, block.Mv1, block.FilterX, block.FilterY) = (way.FirstVector, way.SecondVector, way.Filter, way.Filter);
    }

    private double EstimateMoved(in Way way)
    {
        _search!.Make(_shared.Pictures[way.First]!, ToVector(way.FirstVector), way.Filter, _made, false);
        if (way.Second > 0)
            _search.Make(_shared.Pictures[way.Second]!, ToVector(way.SecondVector), way.Filter, _made, true);
        return _search.Compare(_made);
    }

    private void TryFilters(ref Way way)
    {
        Way best = way;
        int own = CostOfFilter(_tried, way.Filter);
        for (int filter = 0; filter < ModeInfoReader.SwitchableFilters; filter++)
        {
            if (filter == way.Filter)
                continue;
            Way other = way;
            other.Filter = (byte)filter;
            other.Side += CostOfFilter(_tried, filter) - own;
            other.Estimate = EstimateMoved(other) + _patternPrice * other.Side;
            if (other.Estimate < best.Estimate)
                best = other;
        }

        way = best;
    }

    // Finds the transform for a way, and tells what it costs.
    private double TryMoved(CodedBlock block, int side)
    {
        double energy = 0;
        int planes = block.ChromaReference ? Planes : 1;
        // Colours follow the brightness, of which nothing is known yet.
        _kinds[0] = (byte)TxType.DctDct;
        Predict(block);
        TxSize largest = ModeInfoWriter.MaxTxSize(block.Mode.Size);
        block.Mode.TxSize = largest;
        for (int plane = 0; plane < planes; plane++)
            energy += MakeDifferences(PartOf(block, plane));
        Weight colour = default;
        for (int plane = 1; plane < planes; plane++)
            CodeTried(block, PartOf(block, plane), ref colour);
        double best = double.MaxValue;
        TxSize transform = largest,
            bestTransform = largest;
        int most = block.Mode.Size == BlockSize.Block4x4 ? 0 : _shared.Depth.Transforms;
        for (int i = 0; i <= most; i++)
        {
            block.Mode.TxSize = transform;
            Weight weight = colour;
            CodeTried(block, PartOf(block, 0), ref weight);
            double cost = weight.Error + _price * (weight.Rate + side + CostOfSkip(false) + CostOfMovedTransforms(block));
            if (cost >= best)
                break;
            (best, bestTransform) = (cost, transform);
            // Smaller transforms have nothing to add where none has any value.
            if (transform == TxSize.Tx4x4 || weight.Rate == 0)
                break;
            transform = TxSizes.Sub(transform);
        }

        block.Mode.TxSize = bestTransform;
        return Math.Min(best, energy + _price * (side + CostOfSkip(true)));
    }

    private int CostOfSkip(bool isSkipped)
    {
        var costs = new SymbolCosts();
        _coder.CodeSkip(ref costs, isSkipped, _above, _left);
        return costs.Sum;
    }

    private int CostOfMovedTransforms(CodedBlock block)
    {
        var costs = new SymbolCosts();
        _coder.CodeMovedTransforms(ref costs, block, false);
        return costs.Sum;
    }
}
