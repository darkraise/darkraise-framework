namespace Darkraise.Audio.Opus.Celt;

/// <summary>Writes the shapes of all bands of a frame, which <see cref="CeltBands"/> reads.</summary>
internal sealed class CeltBandWriter
{
    private const int One = 1 << 3;
    private const int Quarter = 16_384;

    private OpusRangeEncoder _range = new(0);
    private float[] _energies = [];
    private int _band;
    private int _joint;
    private int _spread;
    private int _change;
    private int _left;
    private bool _isUnfilled;

    /// <summary>Writes them.</summary>
    /// <param name="range">The frame.</param>
    /// <param name="allocation">The bits for each band.</param>
    /// <param name="shapes">The shapes, those of the second channel behind those of the first; they are changed.</param>
    /// <param name="energies">How loud the bands are, as the root of the sum of the squares.</param>
    /// <param name="changes">For each band how much finer it is in time or in pitch than the others.</param>
    /// <param name="end">The band behind the last.</param>
    /// <param name="coded">The band behind the last that has bits.</param>
    /// <param name="channels">How many channels.</param>
    /// <param name="size">0 for 120 samples, 1 for 240 and so on.</param>
    /// <param name="isShort">Whether the frame is made of blocks of 120 samples.</param>
    /// <param name="spread">How far few pulses are spread, 0 to 3.</param>
    /// <param name="total">All bits of the frame, in eighths.</param>
    internal void Write(
        OpusRangeEncoder range,
        CeltAllocation allocation,
        Span<float> shapes,
        float[] energies,
        ReadOnlySpan<int> changes,
        int end,
        int coded,
        int channels,
        int size,
        bool isShort,
        int spread,
        int total
    )
    {
        ReadOnlySpan<int> edges = CeltTables.Edges;
        (_range, _energies, _joint, _spread) = (range, energies, allocation.Joint, spread);
        int blocks = isShort ? 1 << size : 1,
            balance = allocation.Rest;
        Span<float> left = shapes[..(shapes.Length / channels)],
            right = shapes[left.Length..];
        for (int i = 0; i < end; i++)
        {
            int at = edges[i] << size,
                length = (edges[i + 1] << size) - at,
                used = range.EighthsUsed,
                bits = 0;
            if (i != 0)
                balance -= used;
            (_band, _change, _left) = (i, changes[i], total - used - 1);
            _isUnfilled = isShort && i == 0;
            if (i < coded)
                bits = Math.Clamp(Math.Min(_left + 1, allocation.Shapes[i] + balance / Math.Min(3, coded - i)), 0, Quarter - 1);
            Span<float> own = left.Slice(at, length);
            if (channels == 1)
            {
                WriteBand(own, bits, blocks, size);
            }
            else if (allocation.IsDual && i < allocation.Joint)
            {
                WriteBand(own, bits / 2, blocks, size);
                WriteBand(right.Slice(at, length), bits / 2, blocks, size);
            }
            else
            {
                WritePair(own, right.Slice(at, length), bits, blocks, size);
            }

            balance += allocation.Shapes[i] + used;
        }
    }

    private void WriteSign(float value)
    {
        if (_left < One)
            return;
        _range.WriteBits(value < 0 ? 1u : 0, 1);
        _left -= One;
    }

    private void WriteBand(Span<float> shape, int bits, int blocks, int size)
    {
        if (shape.Length == 1)
        {
            WriteSign(shape[0]);
            return;
        }

        int change = _change,
            each = shape.Length / blocks,
            recombined = Math.Max(change, 0);
        bool isLong = blocks == 1;
        for (int k = 0; k < recombined; k++)
            CeltBands.Exchange(shape, shape.Length >> k, 1 << k);
        blocks >>= recombined;
        each <<= recombined;
        for (; (each & 1) == 0 && change < 0; change++)
        {
            CeltBands.Exchange(shape, each, blocks);
            blocks <<= 1;
            each >>= 1;
        }

        if (blocks > 1)
            CeltBands.Reorder(shape, each >> recombined, blocks << recombined, isLong, false);
        WritePart(shape, bits, blocks, size);
    }

    private void WritePair(Span<float> left, Span<float> right, int bits, int blocks, int size)
    {
        int length = left.Length;
        if (length == 1)
        {
            WriteSign(left[0]);
            WriteSign(right[0]);
            return;
        }

        Split split = WriteSplit(left, right, ref bits, blocks, size, true);
        if (length == 2)
        {
            int forSign = split.Angle is 0 or Quarter ? 0 : One;
            _left -= split.Used + forSign;
            Span<float> first = split.Angle > Quarter / 2 ? right : left,
                second = split.Angle > Quarter / 2 ? left : right;
            if (forSign > 0)
                _range.WriteBits(first[0] * second[1] - first[1] * second[0] < 0 ? 1u : 0, 1);
            WriteBand(first, bits - forSign, blocks, size);
            return;
        }

        int forMiddle = Math.Max(0, Math.Min(bits, (bits - split.Difference) / 2)),
            forSide = bits - forMiddle;
        _left -= split.Used;
        int before = _left;
        if (forMiddle >= forSide)
        {
            WriteBand(left, forMiddle, blocks, size);
            int rest = forMiddle - (before - _left);
            if (rest > 3 * One && split.Angle != 0)
                forSide += rest - 3 * One;
            WriteBand(right, forSide, blocks, size);
        }
        else
        {
            WriteBand(right, forSide, blocks, size);
            int rest = forSide - (before - _left);
            if (rest > 3 * One && split.Angle != Quarter)
                forMiddle += rest - 3 * One;
            WriteBand(left, forMiddle, blocks, size);
        }
    }

    private void WritePart(Span<float> shape, int bits, int blocks, int size)
    {
        int cache = CeltTables.CostAt[(size + 1) * CeltBands.Count + _band];
        ReadOnlySpan<byte> costs = CeltTables.Costs[cache..];
        if (size == -1 || bits <= costs[costs[0]] + 12 || shape.Length <= 2)
        {
            WriteShape(shape, bits, blocks, costs);
            return;
        }

        int length = shape.Length >> 1,
            allBlocks = blocks;
        size--;
        blocks = (blocks + 1) >> 1;
        Span<float> early = shape[..length],
            late = shape[length..];
        Split split = WriteSplit(early, late, ref bits, allBlocks, size, false);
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
        if (first >= second)
        {
            WritePart(early, first, blocks, size);
            int rest = first - (before - _left);
            if (rest > 3 * One && split.Angle != 0)
                second += rest - 3 * One;
            WritePart(late, second, blocks, size);
            return;
        }

        WritePart(late, second, blocks, size);
        int left = second - (before - _left);
        if (left > 3 * One && split.Angle != Quarter)
            first += left - 3 * One;
        WritePart(early, first, blocks, size);
    }

    private void WriteShape(Span<float> shape, int bits, int blocks, ReadOnlySpan<byte> costs)
    {
        int step = CeltBands.FindStep(costs, bits),
            cost = step == 0 ? 0 : costs[step] + 1;
        _left -= cost;
        while (_left < 0 && step > 0)
        {
            _left += cost;
            step--;
            cost = step == 0 ? 0 : costs[step] + 1;
            _left -= cost;
        }

        if (step == 0)
            return;
        int count = step < 8 ? step : (8 + (step & 7)) << ((step >> 3) - 1);
        CeltPulses.Write(_range, shape, count, _spread, blocks);
    }

    // Writes how a band is divided into two halves, or into middle and side, and makes these of left and right.
    private Split WriteSplit(Span<float> first, Span<float> second, ref int bits, int allBlocks, int size, bool isPair)
    {
        const int Offset = 4,
            PairOffset = 16;
        int length = first.Length,
            cap = CeltTables.Widths[_band] + size * One,
            offset = (cap >> 1) - (isPair && length == 2 ? PairOffset : Offset),
            steps = isPair && _band >= _joint ? 1 : CeltBands.CountSteps(length, bits, offset, cap, isPair),
            exact = FindAngle(first, second, isPair),
            before = _range.EighthsUsed,
            angle = 0;
        if (steps != 1)
        {
            int step = (exact * steps + 8192) >> 14;
            if (!isPair && _isUnfilled && step > 0 && step < steps)
            {
                // The decoder has no band below the first to fill a half that gets no bits, which is heard between short blocks.
                int difference = DifferenceOf(step * Quarter / steps, length);
                step =
                    difference > bits ? steps
                    : difference < -bits ? 0
                    : step;
            }

            WriteAngle(step, steps, isPair, isPair && length > 2, allBlocks > 1);
            angle = step * Quarter / steps;
            if (isPair && angle != 0)
                Join(first, second);
            else if (isPair)
                Mix(first, second);
        }
        else if (isPair)
        {
            bool isReversed = exact > Quarter / 2;
            if (isReversed)
            {
                foreach (ref float value in second)
                    value = -value;
            }

            Mix(first, second);
            if (bits > 2 * One && _left > 2 * One)
                _range.WriteBit(isReversed, 2);
        }

        int used = _range.EighthsUsed - before;
        bits -= used;
        return new Split(
            angle switch
            {
                0 => -Quarter,
                Quarter => Quarter,
                _ => DifferenceOf(angle, length),
            },
            angle,
            used
        );
    }

    private static int DifferenceOf(int angle, int length) =>
        CeltMath.Multiply(
            (length - 1) << 7,
            CeltMath.LogarithmOfTangent(CeltMath.Cosine(Quarter - angle), CeltMath.Cosine(angle))
        );

    private void WriteAngle(int step, int steps, bool isPair, bool isWide, bool isShort)
    {
        int half = steps >> 1;
        if (isWide)
        {
            // Angles nearer to the middle than to the side are three times as likely.
            int total = 3 * (half + 1) + half,
                low = step <= half ? 3 * step : step - 1 - half + (half + 1) * 3;
            _range.Write((uint)low, (uint)(low + (step <= half ? 3 : 1)), (uint)total);
        }
        else if (isPair || isShort)
        {
            _range.WriteNumber((uint)step, (uint)steps + 1);
        }
        else
        {
            // Angles are the likelier the nearer to an eighth of a circle.
            int total = (half + 1) * (half + 1),
                width = step <= half ? step + 1 : steps + 1 - step,
                low = step <= half ? step * (step + 1) >> 1 : total - ((steps + 1 - step) * (steps + 2 - step) >> 1);
            _range.Write((uint)low, (uint)(low + width), (uint)total);
        }
    }

    // How much is in the first of two and how much in the second, or in the middle and the side of both.
    private static int FindAngle(ReadOnlySpan<float> first, ReadOnlySpan<float> second, bool isPair)
    {
        float middle = CeltMath.Tiny,
            side = CeltMath.Tiny;
        if (isPair)
        {
            for (int i = 0; i < first.Length; i++)
            {
                float sum = first[i] + second[i],
                    difference = first[i] - second[i];
                middle += sum * sum;
                side += difference * difference;
            }
        }
        else
        {
            middle += CeltMath.Sum(first, first);
            side += CeltMath.Sum(second, second);
        }

        return (int)MathF.Floor(.5f + 16_384 * .63662f * CeltMath.Angle(CeltMath.SquareRoot(side), CeltMath.SquareRoot(middle)));
    }

    // One shape for both, in which each counts as much as it is loud.
    private void Mix(Span<float> left, ReadOnlySpan<float> right)
    {
        float first = _energies[_band],
            second = _energies[CeltBands.Count + _band],
            both = CeltMath.Tiny + CeltMath.SquareRoot(CeltMath.Tiny + first * first + second * second);
        first /= both;
        second /= both;
        for (int i = 0; i < left.Length; i++)
            left[i] = first * left[i] + second * right[i];
    }

    private static void Join(Span<float> left, Span<float> right)
    {
        const float Half = .70710678f;
        for (int i = 0; i < left.Length; i++)
        {
            float first = Half * left[i],
                second = Half * right[i];
            left[i] = first + second;
            right[i] = second - first;
        }
    }

    private readonly record struct Split(int Difference, int Angle, int Used);
}
