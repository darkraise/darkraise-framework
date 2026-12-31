namespace Darkraise.Audio.Opus.Celt;

/// <summary>Reads the shapes of all bands of a frame, whose energies are 1.</summary>
internal sealed class CeltBands
{
    internal const int Count = 21;
    private const int One = 1 << 3;
    private const int Quarter = 16_384;
    private const int LastEdge = 78;
    private const int MostBlocks = 8;
    private const int MostWidth = 22 * MostBlocks;

    private readonly float[] _before = new float[2 * LastEdge * MostBlocks];
    private readonly float[] _scratch = new float[MostWidth];
    private readonly byte[] _masks = new byte[2 * Count];
    private OpusRangeDecoder _range = new();
    private int _band;
    private int _joint;
    private int _spread;
    private int _change;
    private int _left;
    private bool _keepsPhase;

    /// <summary>What the noise in place of missing pulses is made of.</summary>
    internal uint Seed { get; set; }

    /// <summary>Reads them.</summary>
    /// <param name="range">The frame.</param>
    /// <param name="allocation">The bits for each band.</param>
    /// <param name="spectrum">Gets the shapes, those of the second channel behind those of the first.</param>
    /// <param name="changes">For each band how much finer it is in time or in pitch than the others.</param>
    /// <param name="start">The first band.</param>
    /// <param name="end">The band behind the last.</param>
    /// <param name="coded">The band behind the last that has bits.</param>
    /// <param name="channels">How many channels.</param>
    /// <param name="size">0 for 120 samples, 1 for 240 and so on.</param>
    /// <param name="isShort">Whether the frame is made of blocks of 120 samples.</param>
    /// <param name="spread">How far few pulses are spread, 0 to 3.</param>
    /// <param name="total">All bits of the frame, in eighths.</param>
    /// <param name="keepsPhase">Whether no channel is ever the reverse of the other.</param>
    internal void Read(
        OpusRangeDecoder range,
        CeltAllocation allocation,
        Span<float> spectrum,
        ReadOnlySpan<int> changes,
        int start,
        int end,
        int coded,
        int channels,
        int size,
        bool isShort,
        int spread,
        int total,
        bool keepsPhase
    )
    {
        ReadOnlySpan<int> edges = CeltTables.Edges;
        (_range, _joint, _spread, _keepsPhase) = (range, allocation.Joint, spread, keepsPhase);
        int offset = edges[start] << size,
            most = (LastEdge << size) - offset,
            blocks = isShort ? 1 << size : 1,
            foldFrom = 0,
            balance = allocation.Rest;
        bool isDual = allocation.IsDual,
            canMove = true;
        Span<float> first = _before.AsSpan(0, most),
            second = _before.AsSpan(most, most),
            left = spectrum[..(spectrum.Length / channels)],
            right = channels == 2 ? spectrum[left.Length..] : [];
        for (int i = start; i < end; i++)
        {
            int at = edges[i] << size,
                length = (edges[i + 1] << size) - at,
                used = range.EighthsUsed,
                bits = 0;
            bool isLast = i == end - 1;
            _band = i;
            if (i != start)
                balance -= used;
            _left = total - used - 1;
            if (i < coded)
                bits = Math.Clamp(Math.Min(_left + 1, allocation.Shapes[i] + balance / Math.Min(3, coded - i)), 0, Quarter - 1);
            if ((at - length >= offset || i == start + 1) && (canMove || foldFrom == 0))
                foldFrom = i;
            if (i == start + 1)
            {
                Widen(first, start, size);
                if (isDual)
                    Widen(second, start, size);
            }

            _change = changes[i];
            Span<float> firstFold = [],
                secondFold = [];
            uint firstMask = (1u << blocks) - 1,
                secondMask = firstMask;
            if (foldFrom != 0 && (spread != 3 || blocks > 1 || _change < 0))
            {
                int fold = Math.Max(0, (edges[foldFrom] << size) - offset - length);
                FindMasks(fold + offset, length, foldFrom, i, channels, size, out firstMask, out secondMask);
                firstFold = first.Slice(fold, length);
                secondFold = second.Slice(fold, length);
            }

            if (isDual && i == allocation.Joint)
            {
                isDual = false;
                for (int k = 0; k < at - offset; k++)
                    first[k] = .5f * (first[k] + second[k]);
            }

            Span<float> firstOut = isLast ? [] : first.Slice(at - offset, length),
                own = left.Slice(at, length);
            if (isDual)
            {
                Span<float> secondOut = isLast ? [] : second.Slice(at - offset, length);
                firstMask = ReadBand(own, bits / 2, blocks, firstFold, size, firstOut, 1, !isLast, firstMask);
                secondMask = ReadBand(
                    right.Slice(at, length),
                    bits / 2,
                    blocks,
                    secondFold,
                    size,
                    secondOut,
                    1,
                    !isLast,
                    secondMask
                );
            }
            else
            {
                firstMask |= secondMask;
                firstMask =
                    channels == 2
                        ? ReadPair(own, right.Slice(at, length), bits, blocks, firstFold, size, firstOut, !isLast, firstMask)
                        : ReadBand(own, bits, blocks, firstFold, size, firstOut, 1, !isLast, firstMask);
                secondMask = firstMask;
            }

            _masks[i * channels] = (byte)firstMask;
            _masks[i * channels + channels - 1] = (byte)secondMask;
            balance += allocation.Shapes[i] + used;
            canMove = bits > length << 3;
        }
    }

    /// <summary>Fills blocks without any pulse with noise, so that a short sound does not make a hole.</summary>
    internal void FillHoles(
        Span<float> spectrum,
        ReadOnlySpan<int> shapes,
        ReadOnlySpan<float> loudness,
        ReadOnlySpan<float> before,
        ReadOnlySpan<float> earlier,
        int start,
        int end,
        int channels,
        int size
    )
    {
        ReadOnlySpan<int> edges = CeltTables.Edges;
        int length = spectrum.Length / channels;
        uint seed = Seed;
        for (int i = start; i < end; i++)
        {
            int width = edges[i + 1] - edges[i],
                depth = (1 + shapes[i]) / width >> size;
            float most = .5f * CeltMath.PowerOfTwo(-.125f * depth),
                scale = CeltMath.InverseRoot(width << size);
            for (int c = 0; c < channels; c++)
            {
                float first = before[c * Count + i],
                    second = earlier[c * Count + i];
                if (channels == 1)
                {
                    first = Math.Max(first, before[Count + i]);
                    second = Math.Max(second, earlier[Count + i]);
                }

                float gain = 2f * CeltMath.PowerOfTwo(-Math.Max(0, loudness[c * Count + i] - Math.Min(first, second)));
                if (size == 3)
                    gain *= 1.41421356f;
                gain = Math.Min(most, gain) * scale;
                Span<float> own = spectrum.Slice(c * length + (edges[i] << size), width << size);
                bool isFilled = false;
                for (int k = 0; k < 1 << size; k++)
                {
                    if ((_masks[i * channels + c] & 1 << k) != 0)
                        continue;
                    isFilled = true;
                    for (int j = 0; j < width; j++)
                    {
                        seed = CeltMath.NextRandom(seed);
                        own[(j << size) + k] = (seed & 0x8000) != 0 ? gain : -gain;
                    }
                }

                if (isFilled)
                    CeltMath.Normalize(own, 1);
            }
        }
    }

    // The first band of the upper half of a hybrid frame is narrower than the one that is made of it.
    private static void Widen(Span<float> before, int start, int size)
    {
        ReadOnlySpan<int> edges = CeltTables.Edges;
        int first = (edges[start + 1] - edges[start]) << size,
            second = (edges[start + 2] - edges[start + 1]) << size;
        before.Slice(2 * first - second, second - first).CopyTo(before[first..]);
    }

    // Tells which blocks of the bands a band is folded from have pulses.
    private void FindMasks(int from, int length, int foldFrom, int band, int channels, int size, out uint first, out uint second)
    {
        ReadOnlySpan<int> edges = CeltTables.Edges;
        int start = foldFrom - 1,
            end = foldFrom;
        while (edges[start] << size > from)
            start--;
        while (end < band && edges[end] << size < from + length)
            end++;
        first = second = 0;
        do
        {
            first |= _masks[start * channels];
            second |= _masks[start * channels + channels - 1];
        } while (++start < end);
    }

    // Reads how a band is divided into two halves or into middle and side.
    private Split ReadSplit(int length, ref int bits, int blocks, int allBlocks, int size, bool isPair, ref uint fill)
    {
        const int Offset = 4,
            PairOffset = 16;
        int cap = CeltTables.Widths[_band] + size * One,
            steps = CountSteps(length, bits, (cap >> 1) - (isPair && length == 2 ? PairOffset : Offset), cap, isPair),
            before = _range.EighthsUsed,
            angle = 0;
        bool isReversed = false;
        if (isPair && _band >= _joint)
            steps = 1;
        if (steps != 1)
        {
            angle =
                isPair && length > 2 ? ReadPairAngle(steps)
                : allBlocks > 1 || isPair ? (int)_range.ReadNumber((uint)steps + 1)
                : ReadAngle(steps);
            angle = angle * Quarter / steps;
        }
        else if (isPair && bits > 2 * One && _left > 2 * One)
        {
            isReversed = _range.ReadBit(2) && !_keepsPhase;
        }

        int used = _range.EighthsUsed - before;
        bits -= used;
        uint mask = (1u << blocks) - 1;
        switch (angle)
        {
            case 0:
                fill &= mask;
                return new Split(isReversed, short.MaxValue, 0, -Quarter, 0, used);
            case Quarter:
                fill &= mask << blocks;
                return new Split(false, 0, short.MaxValue, Quarter, Quarter, used);
            default:
                int middle = CeltMath.Cosine(angle),
                    side = CeltMath.Cosine(Quarter - angle),
                    difference = CeltMath.Multiply((length - 1) << 7, CeltMath.LogarithmOfTangent(side, middle));
                return new Split(false, middle, side, difference, angle, used);
        }
    }

    internal static int CountSteps(int length, int bits, int offset, int cap, bool isPair)
    {
        ReadOnlySpan<short> powers = [16_384, 17_866, 19_483, 21_247, 23_170, 25_267, 27_554, 30_048];
        int numbers = 2 * length - (isPair && length == 2 ? 2 : 1),
            each = Math.Min(Math.Min(bits - cap - 4 * One, (bits + numbers * offset) / numbers), 8 * One);
        return each < One >> 1 ? 1 : ((powers[each & 7] >> (14 - (each >> 3))) + 1) >> 1 << 1;
    }

    // Angles nearer to the middle than to the side are three times as likely.
    private int ReadPairAngle(int steps)
    {
        int half = steps / 2,
            total = 3 * (half + 1) + half,
            place = (int)_range.Peek((uint)total),
            angle = place < (half + 1) * 3 ? place / 3 : half + 1 + (place - (half + 1) * 3),
            low = angle <= half ? 3 * angle : angle - 1 - half + (half + 1) * 3;
        _range.Take((uint)low, (uint)(low + (angle <= half ? 3 : 1)), (uint)total);
        return angle;
    }

    // Angles are the likelier the nearer to an eighth of a circle.
    private int ReadAngle(int steps)
    {
        int half = steps >> 1,
            total = (half + 1) * (half + 1),
            place = (int)_range.Peek((uint)total),
            angle,
            low,
            width;
        if (place < half * (half + 1) >> 1)
        {
            angle = (int)(CeltMath.SquareRoot(8 * (uint)place + 1) - 1) >> 1;
            width = angle + 1;
            low = angle * (angle + 1) >> 1;
        }
        else
        {
            angle = (2 * (steps + 1) - (int)CeltMath.SquareRoot(8 * (uint)(total - place - 1) + 1)) >> 1;
            width = steps + 1 - angle;
            low = total - ((steps + 1 - angle) * (steps + 2 - angle) >> 1);
        }

        _range.Take((uint)low, (uint)(low + width), (uint)total);
        return angle;
    }

    private uint ReadSigns(Span<float> first, Span<float> second, Span<float> output)
    {
        first[0] = ReadSign();
        if (!second.IsEmpty)
            second[0] = ReadSign();
        if (!output.IsEmpty)
            output[0] = first[0];
        return 1;

        float ReadSign()
        {
            if (_left < One)
                return 1;
            _left -= One;
            return _range.ReadBits(1) != 0 ? -1 : 1;
        }
    }

    private uint ReadPart(Span<float> target, int bits, int blocks, Span<float> fold, int size, float gain, uint fill)
    {
        int cache = CeltTables.CostAt[(size + 1) * Count + _band];
        ReadOnlySpan<byte> costs = CeltTables.Costs[cache..];
        if (size == -1 || bits <= costs[costs[0]] + 12 || target.Length <= 2)
            return ReadShape(target, bits, blocks, fold, gain, fill, costs);
        int length = target.Length >> 1,
            allBlocks = blocks;
        size--;
        if (blocks == 1)
            fill = fill & 1 | fill << 1;
        blocks = (blocks + 1) >> 1;
        Split split = ReadSplit(length, ref bits, blocks, allBlocks, size, false, ref fill);
        int difference = split.Difference;
        // A later block hides less of an earlier one than the other way round.
        if (allBlocks > 1 && (split.Angle & Quarter - 1) != 0)
        {
            difference =
                split.Angle > Quarter / 2
                    ? difference - (difference >> (4 - size))
                    : Math.Min(0, difference + (length << 3 >> (5 - size)));
        }

        int first = Math.Max(0, Math.Min(bits, (bits - difference) / 2)),
            second = bits - first;
        _left -= split.Used;
        int before = _left;
        Span<float> firstFold = fold.IsEmpty ? [] : fold[..length],
            secondFold = fold.IsEmpty ? [] : fold[length..];
        float firstGain = gain * (1f / 32_768 * split.Middle),
            secondGain = gain * (1f / 32_768 * split.Side);
        uint mask;
        if (first >= second)
        {
            mask = ReadPart(target[..length], first, blocks, firstFold, size, firstGain, fill);
            int rest = first - (before - _left);
            if (rest > 3 * One && split.Angle != 0)
                second += rest - 3 * One;
            return mask
                | ReadPart(target[length..], second, blocks, secondFold, size, secondGain, fill >> blocks) << (allBlocks >> 1);
        }

        mask = ReadPart(target[length..], second, blocks, secondFold, size, secondGain, fill >> blocks) << (allBlocks >> 1);
        int left = second - (before - _left);
        if (left > 3 * One && split.Angle != Quarter)
            first += left - 3 * One;
        return mask | ReadPart(target[..length], first, blocks, firstFold, size, firstGain, fill);
    }

    private uint ReadShape(
        Span<float> target,
        int bits,
        int blocks,
        ReadOnlySpan<float> fold,
        float gain,
        uint fill,
        ReadOnlySpan<byte> costs
    )
    {
        int step = FindStep(costs, bits),
            cost = step == 0 ? 0 : costs[step] + 1;
        _left -= cost;
        while (_left < 0 && step > 0)
        {
            _left += cost;
            step--;
            cost = step == 0 ? 0 : costs[step] + 1;
            _left -= cost;
        }

        if (step != 0)
        {
            int count = step < 8 ? step : (8 + (step & 7)) << ((step >> 3) - 1);
            return CeltPulses.Read(_range, target, count, _spread, blocks, gain);
        }

        uint mask = (1u << blocks) - 1;
        fill &= mask;
        if (fill == 0)
        {
            target.Clear();
            return 0;
        }

        uint seed = Seed;
        for (int i = 0; i < target.Length; i++)
        {
            seed = CeltMath.NextRandom(seed);
            target[i] =
                fold.IsEmpty ? (int)seed >> 20
                : (seed & 0x8000) != 0 ? fold[i] + 1f / 256
                : fold[i] + -(1f / 256);
        }

        Seed = seed;
        CeltMath.Normalize(target, gain);
        return fold.IsEmpty ? mask : fill;
    }

    // Finds how many pulses cost next to so many bits.
    internal static int FindStep(ReadOnlySpan<byte> costs, int bits)
    {
        const int Rounds = 6;
        int low = 0,
            high = costs[0];
        bits--;
        for (int i = 0; i < Rounds; i++)
        {
            int middle = (low + high + 1) >> 1;
            if (costs[middle] >= bits)
                high = middle;
            else
                low = middle;
        }

        return bits - (low == 0 ? -1 : costs[low]) <= costs[high] - bits ? low : high;
    }

    private uint ReadBand(
        Span<float> target,
        int bits,
        int blocks,
        Span<float> fold,
        int size,
        Span<float> output,
        float gain,
        bool canCopy,
        uint fill
    )
    {
        ReadOnlySpan<byte> joined = [0, 1, 1, 1, 2, 3, 3, 3, 2, 3, 3, 3, 2, 3, 3, 3],
            parted = [0, 3, 12, 15, 48, 51, 60, 63, 192, 195, 204, 207, 240, 243, 252, 255];
        int length = target.Length,
            each = length / blocks,
            change = _change,
            divided = 0;
        if (length == 1)
            return ReadSigns(target, [], output);
        bool isLong = blocks == 1;
        int recombined = Math.Max(change, 0);
        if (canCopy && !fold.IsEmpty && (recombined > 0 || (each & 1) == 0 && change < 0 || blocks > 1))
        {
            fold.CopyTo(_scratch);
            fold = _scratch.AsSpan(0, length);
        }

        for (int k = 0; k < recombined; k++)
        {
            if (!fold.IsEmpty)
                Exchange(fold, length >> k, 1 << k);
            fill = joined[(int)(fill & 15)] | (uint)joined[(int)(fill >> 4)] << 2;
        }

        blocks >>= recombined;
        each <<= recombined;
        while ((each & 1) == 0 && change < 0)
        {
            if (!fold.IsEmpty)
                Exchange(fold, each, blocks);
            fill |= fill << blocks;
            blocks <<= 1;
            each >>= 1;
            divided++;
            change++;
        }

        if (blocks > 1 && !fold.IsEmpty)
            Reorder(fold, each >> recombined, blocks << recombined, isLong, false);
        uint mask = ReadPart(target, bits, blocks, fold, size, gain, fill);
        if (blocks > 1)
            Reorder(target, each >> recombined, blocks << recombined, isLong, true);
        for (int k = 0; k < divided; k++)
        {
            blocks >>= 1;
            each <<= 1;
            mask |= mask >> blocks;
            Exchange(target, each, blocks);
        }

        for (int k = 0; k < recombined; k++)
        {
            mask = parted[(int)mask];
            Exchange(target, length >> k, 1 << k);
        }

        blocks <<= recombined;
        if (!output.IsEmpty)
        {
            float scale = CeltMath.SquareRoot((float)length);
            for (int i = 0; i < target.Length; i++)
                output[i] = scale * target[i];
        }

        return mask & (1u << blocks) - 1;
    }

    private uint ReadPair(
        Span<float> left,
        Span<float> right,
        int bits,
        int blocks,
        Span<float> fold,
        int size,
        Span<float> output,
        bool canCopy,
        uint fill
    )
    {
        int length = left.Length;
        if (length == 1)
            return ReadSigns(left, right, output);
        uint all = fill,
            mask;
        Split split = ReadSplit(length, ref bits, blocks, blocks, size, true, ref fill);
        float middle = 1f / 32_768 * split.Middle,
            side = 1f / 32_768 * split.Side;
        if (length == 2)
        {
            // The side of two samples is the middle turned by a right angle.
            int forSign = split.Angle is 0 or Quarter ? 0 : One;
            bool isSwapped = split.Angle > Quarter / 2;
            _left -= split.Used + forSign;
            Span<float> first = isSwapped ? right : left,
                second = isSwapped ? left : right;
            int sign = forSign != 0 && _range.ReadBits(1) != 0 ? -1 : 1;
            mask = ReadBand(first, bits - forSign, blocks, fold, size, output, 1, canCopy, all);
            second[0] = -sign * first[1];
            second[1] = sign * first[0];
            for (int i = 0; i < 2; i++)
            {
                float one = middle * left[i],
                    other = side * right[i];
                left[i] = one - other;
                right[i] = one + other;
            }
        }
        else
        {
            int forMiddle = Math.Max(0, Math.Min(bits, (bits - split.Difference) / 2)),
                forSide = bits - forMiddle;
            _left -= split.Used;
            int before = _left;
            if (forMiddle >= forSide)
            {
                mask = ReadBand(left, forMiddle, blocks, fold, size, output, 1, canCopy, fill);
                int rest = forMiddle - (before - _left);
                if (rest > 3 * One && split.Angle != 0)
                    forSide += rest - 3 * One;
                mask |= ReadBand(right, forSide, blocks, [], size, [], side, false, fill >> blocks);
            }
            else
            {
                mask = ReadBand(right, forSide, blocks, [], size, [], side, false, fill >> blocks);
                int rest = forSide - (before - _left);
                if (rest > 3 * One && split.Angle != Quarter)
                    forMiddle += rest - 3 * One;
                mask |= ReadBand(left, forMiddle, blocks, fold, size, output, 1, canCopy, fill);
            }

            Separate(left, right, middle);
        }

        if (split.IsReversed)
        {
            foreach (ref float sample in right)
                sample = -sample;
        }

        return mask;
    }

    // Makes left and right of middle and side.
    private static void Separate(Span<float> left, Span<float> right, float middle)
    {
        const float Least = 6e-4f;
        float both = middle * CeltMath.Sum(right, left),
            side = CeltMath.Sum(right, right),
            one = middle * middle + side - 2 * both,
            other = middle * middle + side + 2 * both;
        if (other < Least || one < Least)
        {
            left.CopyTo(right);
            return;
        }

        one = CeltMath.InverseRoot(one);
        other = CeltMath.InverseRoot(other);
        for (int i = 0; i < left.Length; i++)
        {
            float own = middle * left[i],
                difference = right[i];
            left[i] = one * (own - difference);
            right[i] = other * (own + difference);
        }
    }

    // Turns pairs of neighbours into their sum and difference: finer in time and coarser in pitch, or back.
    internal static void Exchange(Span<float> samples, int length, int stride)
    {
        const float Half = .70710678f;
        length >>= 1;
        for (int i = 0; i < stride; i++)
        {
            for (int k = 0; k < length; k++)
            {
                ref float first = ref samples[stride * 2 * k + i],
                    second = ref samples[stride * (2 * k + 1) + i];
                (first, second) = (Half * first + Half * second, Half * first - Half * second);
            }
        }
    }

    // Puts the samples of one block behind each other, or back.
    internal static void Reorder(Span<float> samples, int length, int stride, bool isSorted, bool isBack)
    {
        ReadOnlySpan<byte> order =
        [
            1,
            0,
            3,
            0,
            2,
            1,
            7,
            0,
            4,
            3,
            6,
            1,
            5,
            2,
            15,
            0,
            8,
            7,
            12,
            3,
            11,
            4,
            14,
            1,
            9,
            6,
            13,
            2,
            10,
            5,
        ];
        Span<float> copy = stackalloc float[MostWidth];
        copy = copy[..(length * stride)];
        samples[..copy.Length].CopyTo(copy);
        for (int i = 0; i < stride; i++)
        {
            int at = (isSorted ? order[stride - 2 + i] : i) * length;
            for (int k = 0; k < length; k++)
            {
                if (isBack)
                    samples[k * stride + i] = copy[at + k];
                else
                    samples[at + k] = copy[k * stride + i];
            }
        }
    }

    private readonly record struct Split(bool IsReversed, int Middle, int Side, int Difference, int Angle, int Used);
}
