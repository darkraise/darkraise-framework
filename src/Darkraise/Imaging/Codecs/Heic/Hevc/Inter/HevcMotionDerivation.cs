using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Inter;

// The motion of a prediction block from that of its neighbours and of the collocated picture, 8.5.3.2. The decoder and the
// encoder of video both ask it, so that they cannot differ. An instance serves one thread.
internal sealed class HevcMotionDerivation(HevcPictureMaps maps)
{
    private readonly HevcSps _sps = maps.Sps;
    private readonly int[] _reconstructed = maps.Reconstructed;
    private HevcPps _pps = null!;
    private HevcMotion[] _motion = [];
    private HevcInterHeader _inter = null!;
    private HevcSliceReferences _references = null!;
    private int _cuX;
    private int _cuY;
    private int _cuSize;
    private HevcPartMode _partMode;

    // The region of the blocks that are decoded, 6.4.1.
    internal int Region { get; set; }

    // Makes ready for a slice of the picture that the maps are of now.
    internal void Begin(HevcInterHeader inter, HevcSliceReferences references)
    {
        _pps = maps.Pps;
        _motion = maps.Picture.Motion!.Units;
        (_inter, _references) = (inter, references);
    }

    // The CU whose prediction blocks are asked for next.
    internal void Enter(int x, int y, int size, HevcPartMode partMode) =>
        (_cuX, _cuY, _cuSize, _partMode) = (x, y, size, partMode);

    // The pairs of candidates of 8.5.3.2.4 that are put together, Table 8-7.
    private static ReadOnlySpan<byte> FirstOfPair => [0, 1, 0, 2, 1, 2, 0, 3, 1, 3, 2, 3];

    private static ReadOnlySpan<byte> SecondOfPair => [1, 0, 2, 0, 2, 1, 3, 0, 3, 1, 3, 2];

    // 6.4.2: the motion of the block that covers a place beside the prediction block, if it is decoded, in the same slice and tile,
    // and an inter one. A part of the CU that is not read yet still has the intra motion with which a picture begins.
    private bool TryNeighbour(int x, int y, out HevcMotion motion)
    {
        motion = HevcMotion.Intra;
        if (x < 0 || y < 0 || x >= _sps.Width || y >= _sps.Height)
            return false;
        int unit = ((y >> 2) * maps.UnitsWide) + (x >> 2);
        bool isInside = x >= _cuX && y >= _cuY && x < _cuX + _cuSize && y < _cuY + _cuSize;
        if (!isInside && _reconstructed[unit] != Region)
            return false;
        motion = _motion[unit];
        return motion.IsInter;
    }

    // 8.5.3.2.2: the candidate that merge_idx chooses.
    internal HevcMotion MergeMotion(int x, int y, int width, int height, int part, int index)
    {
        bool isSmall = width + height == 12;
        int level = _pps.Log2ParallelMergeLevel;
        HevcPartMode mode = _partMode;
        if (level > 2 && _cuSize == 8)
        {
            // The parts of the smallest CUs share the candidates of the whole one.
            (x, y, width, height, part, mode) = (_cuX, _cuY, _cuSize, _cuSize, 0, HevcPartMode.Whole);
        }

        HevcMotion motion = MergeCandidate(x, y, width, height, part, mode, level, index);
        return isSmall && motion.IsBi ? motion with { Vector1 = default, Index1 = -1 } : motion;
    }

    private HevcMotion MergeCandidate(int x, int y, int width, int height, int part, HevcPartMode mode, int level, int index)
    {
        Span<HevcMotion> list = stackalloc HevcMotion[5];
        int count = 0;

        // 8.5.3.2.3. A second part does not take the motion of the first, or the CU could have been one block.
        bool isRight = part == 1 && mode is (HevcPartMode.TwoColumns or HevcPartMode.SmallLeft or HevcPartMode.SmallRight);
        bool isLower = part == 1 && mode is (HevcPartMode.TwoRows or HevcPartMode.SmallAbove or HevcPartMode.SmallBelow);
        bool hasA1 = TryMergeNeighbour(x - 1, y + height - 1, out HevcMotion a1) && !isRight;
        if (hasA1)
            list[count++] = a1;
        bool hasB1 = TryMergeNeighbour(x + width - 1, y - 1, out HevcMotion b1) && !isLower;
        if (hasB1 && !(hasA1 && a1 == b1))
            list[count++] = b1;
        if (TryMergeNeighbour(x + width, y - 1, out HevcMotion b0) && !(hasB1 && b0 == b1))
            list[count++] = b0;
        if (TryMergeNeighbour(x - 1, y + height, out HevcMotion a0) && !(hasA1 && a0 == a1))
            list[count++] = a0;
        if (count < 4 && TryMergeNeighbour(x - 1, y - 1, out HevcMotion b2) && !(hasA1 && b2 == a1) && !(hasB1 && b2 == b1))
            list[count++] = b2;
        if (index < count)
            return list[index];

        HevcReferenceOrders orders = _references.Orders;
        bool isB = _inter.ActiveReferences[1] > 0;
        bool has0 = TryTemporal(x, y, width, height, 0, 0, out HevcVector vector0);
        HevcVector vector1 = default;
        bool has1 = isB && TryTemporal(x, y, width, height, 1, 0, out vector1);
        if (has0 || has1)
            list[count++] = new HevcMotion(vector0, vector1, (sbyte)(has0 ? 0 : -1), (sbyte)(has1 ? 0 : -1));
        if (index < count)
            return list[index];

        // 8.5.3.2.4.
        int found = count;
        for (int pair = 0; isB && found > 1 && pair < found * (found - 1) && count < _inter.MaxNumMergeCand; pair++)
        {
            HevcMotion first = list[FirstOfPair[pair]];
            HevcMotion second = list[SecondOfPair[pair]];
            if (first.Index0 < 0 || second.Index1 < 0)
                continue;
            if (orders.Orders[0][first.Index0] == orders.Orders[1][second.Index1] && first.Vector0 == second.Vector1)
                continue;
            list[count++] = new HevcMotion(first.Vector0, second.Vector1, first.Index0, second.Index1);
        }

        if (index < count)
            return list[index];

        // 8.5.3.2.5.
        int references = isB ? Math.Min(_inter.ActiveReferences[0], _inter.ActiveReferences[1]) : _inter.ActiveReferences[0];
        int zero = index - count;
        sbyte reference = (sbyte)(zero < references ? zero : 0);
        return new HevcMotion(default, default, reference, isB ? reference : (sbyte)-1);

        // Blocks of one merge estimation region do not wait for each other.
        bool TryMergeNeighbour(int xN, int yN, out HevcMotion motion)
        {
            motion = HevcMotion.Intra;
            return (x >> level != xN >> level || y >> level != yN >> level) && TryNeighbour(xN, yN, out motion);
        }
    }

    // 8.5.3.2.6: mvpListLX[mvp_lX_flag].
    internal HevcVector PredictVector(int x, int y, int width, int height, int list, int index, bool isSecond)
    {
        HevcReferenceOrders orders = _references.Orders;
        int order = orders.Orders[list][index];
        bool isLongTerm = orders.IsLongTerm[list][index];

        // 8.5.3.2.7.
        bool hasA0 = TryNeighbour(x - 1, y + height, out HevcMotion a0);
        bool hasA1 = TryNeighbour(x - 1, y + height - 1, out HevcMotion a1);
        HevcVector a = default;
        bool hasA =
            (hasA0 && TrySame(a0, out a))
            || (hasA1 && TrySame(a1, out a))
            || (hasA0 && TryScaled(a0, out a))
            || (hasA1 && TryScaled(a1, out a));

        bool hasB0 = TryNeighbour(x + width, y - 1, out HevcMotion b0);
        bool hasB1 = TryNeighbour(x + width - 1, y - 1, out HevcMotion b1);
        bool hasB2 = TryNeighbour(x - 1, y - 1, out HevcMotion b2);
        HevcVector b = default;
        bool hasB = (hasB0 && TrySame(b0, out b)) || (hasB1 && TrySame(b1, out b)) || (hasB2 && TrySame(b2, out b));
        if (!hasA0 && !hasA1)
        {
            if (hasB)
                (hasA, a) = (true, b);
            hasB = (hasB0 && TryScaled(b0, out b)) || (hasB1 && TryScaled(b1, out b)) || (hasB2 && TryScaled(b2, out b));
        }

        Span<HevcVector> candidates = stackalloc HevcVector[3];
        candidates.Clear();
        int count = 0;
        if (hasA)
            candidates[count++] = a;
        if (hasB && !(hasA && a == b))
            candidates[count++] = b;
        if (count < 2 && count <= (isSecond ? 1 : 0) && TryTemporal(x, y, width, height, list, index, out HevcVector temporal))
            candidates[count] = temporal;
        return candidates[isSecond ? 1 : 0];

        // A vector of the neighbour to the same picture, the one of the same list first.
        bool TrySame(in HevcMotion neighbour, out HevcVector vector)
        {
            for (int k = 0; k < 2; k++)
            {
                int other = k == 0 ? list : 1 - list;
                int reference = neighbour.Index(other);
                if (reference < 0 || orders.Orders[other][reference] != order)
                    continue;
                vector = neighbour.Vector(other);
                return true;
            }

            vector = default;
            return false;
        }

        // A vector to another picture, made longer or shorter for its distance.
        bool TryScaled(in HevcMotion neighbour, out HevcVector vector)
        {
            for (int k = 0; k < 2; k++)
            {
                int other = k == 0 ? list : 1 - list;
                int reference = neighbour.Index(other);
                if (reference < 0 || orders.IsLongTerm[other][reference] != isLongTerm)
                    continue;
                vector = neighbour.Vector(other);
                int current = _references.Order;
                if (!isLongTerm)
                    vector = Scale(vector, current - orders.Orders[other][reference], current - order);
                return true;
            }

            vector = default;
            return false;
        }
    }

    // 8.5.3.2.8: the motion of the collocated picture at the lower right of the block, else in its middle.
    private bool TryTemporal(int x, int y, int width, int height, int list, int index, out HevcVector vector)
    {
        vector = default;
        if (_references.Collocated is not { } picture)
            return false;
        int right = x + width;
        int below = y + height;
        return (
                _cuY >> _sps.Log2CtbSize == below >> _sps.Log2CtbSize
                && below < _sps.Height
                && right < _sps.Width
                && TryCollocated(picture, right, below, list, index, out vector)
            ) || TryCollocated(picture, x + (width >> 1), y + (height >> 1), list, index, out vector);
    }

    // 8.5.3.2.9. The motion of a picture is read at every sixteenth place.
    private bool TryCollocated(HevcPicture picture, int x, int y, int list, int index, out HevcVector vector)
    {
        vector = default;
        (x, y) = (x & ~15, y & ~15);
        HevcMotionField field = picture.Motion!;
        HevcMotion motion = field.At(x, y);
        if (!motion.IsInter || field.OrdersAt(x, y) is not { } others)
            return false;

        int from =
            motion.Index0 < 0 ? 1
            : motion.Index1 < 0 ? 0
            : _references.HasNoBackward ? list
            : _references.IsCollocatedFromList0 ? 1
            : 0;
        HevcReferenceOrders orders = _references.Orders;
        bool isLongTerm = orders.IsLongTerm[list][index];
        if (others.IsLongTerm[from][motion.Index(from)] != isLongTerm)
            return false;
        vector = motion.Vector(from);
        int distance = picture.Order - others.Orders[from][motion.Index(from)];
        int wanted = _references.Order - orders.Orders[list][index];
        if (!isLongTerm && distance != wanted)
            vector = Scale(vector, distance, wanted);
        return true;
    }

    // (8-179) to (8-183): a vector over a distance of td for one of tb.
    private static HevcVector Scale(HevcVector vector, int distance, int wanted)
    {
        int td = Math.Clamp(distance, -128, 127);
        int tb = Math.Clamp(wanted, -128, 127);
        if (td == 0)
            return vector;
        int tx = (16384 + (Math.Abs(td) >> 1)) / td;
        int factor = Math.Clamp(((tb * tx) + 32) >> 6, -4096, 4095);
        return new HevcVector(Part(vector.X, factor), Part(vector.Y, factor));

        static short Part(int value, int factor)
        {
            int product = factor * value;
            return (short)Math.Clamp(Math.Sign(product) * ((Math.Abs(product) + 127) >> 8), short.MinValue, short.MaxValue);
        }
    }
}
