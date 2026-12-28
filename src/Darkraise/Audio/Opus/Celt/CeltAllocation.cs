namespace Darkraise.Audio.Opus.Celt;

/// <summary>Divides the bits of a frame among its bands, in the encoder as in the decoder; all of it is in eighths of a bit.</summary>
internal sealed class CeltAllocation
{
    private const int Bands = CeltBands.Count;
    private const int One = 1 << 3;
    private const int MostFineBits = 8;

    private readonly int[] _least = new int[Bands];
    private readonly int[] _tilt = new int[Bands];
    private readonly int[] _base = new int[Bands];
    private readonly int[] _more = new int[Bands];

    /// <summary>For the shape of each band.</summary>
    internal int[] Shapes { get; } = new int[Bands];

    /// <summary>Whole bits for the finer loudness of each band and channel.</summary>
    internal int[] Fine { get; } = new int[Bands];

    /// <summary>Whether a band is only of the second turn when bits are left.</summary>
    internal bool[] IsLater { get; } = new bool[Bands];

    /// <summary>What is left of them.</summary>
    internal int Rest { get; private set; }

    /// <summary>The band from which on both channels have one shape.</summary>
    internal int Joint { get; private set; }

    internal bool IsDual { get; private set; }

    /// <summary>Divides them, as the encoder tells.</summary>
    /// <returns>The band behind the last with a shape.</returns>
    internal int Divide(
        OpusRangeDecoder range,
        int start,
        int end,
        int channels,
        int size,
        int total,
        int trim,
        ReadOnlySpan<int> boosts,
        ReadOnlySpan<int> caps
    ) => Divide(new Choices(range), start, end, channels, size, total, trim, boosts, caps);

    /// <summary>Divides them and tells how.</summary>
    /// <param name="range">The frame.</param>
    /// <param name="joint">The band from which on both channels are to have one shape.</param>
    /// <param name="isDual">Whether the bands below are two shapes of their own.</param>
    /// <param name="before">The band behind the last with a shape in the frame before.</param>
    /// <param name="start">The first band.</param>
    /// <param name="end">The band behind the last.</param>
    /// <param name="channels">How many channels.</param>
    /// <param name="size">0 for 120 samples, 1 for 240 and so on.</param>
    /// <param name="total">The bits there are.</param>
    /// <param name="trim">Whether low or high bands get more, 0 to 10.</param>
    /// <param name="boosts">What single bands get besides.</param>
    /// <param name="caps">The most a band can use.</param>
    /// <returns>The band behind the last with a shape.</returns>
    internal int Divide(
        OpusRangeEncoder range,
        int joint,
        bool isDual,
        int before,
        int start,
        int end,
        int channels,
        int size,
        int total,
        int trim,
        ReadOnlySpan<int> boosts,
        ReadOnlySpan<int> caps
    ) => Divide(new Choices(range, joint, isDual, before), start, end, channels, size, total, trim, boosts, caps);

    private int Divide(
        Choices choices,
        int start,
        int end,
        int channels,
        int size,
        int total,
        int trim,
        ReadOnlySpan<int> boosts,
        ReadOnlySpan<int> caps
    )
    {
        const int Qualities = 11;
        ReadOnlySpan<int> edges = CeltTables.Edges;
        ReadOnlySpan<byte> table = CeltTables.Allocation;
        total = Math.Max(total, 0);
        int skipStart = start,
            forSkip = total >= One ? One : 0,
            forJoint = 0,
            forDual = 0;
        total -= forSkip;
        if (channels == 2)
        {
            forJoint = CeltTables.LogarithmCosts[end - start];
            if (forJoint > total)
            {
                forJoint = 0;
            }
            else
            {
                total -= forJoint;
                forDual = total >= One ? One : 0;
                total -= forDual;
            }
        }

        for (int i = start; i < end; i++)
        {
            int width = edges[i + 1] - edges[i];
            _least[i] = Math.Max(channels * One, ((3 * width) << size << 3) >> 4);
            _tilt[i] = (channels * width * (trim - 5 - size) * (end - i - 1) * (1 << (size + 3))) >> 6;
            if (width << size == 1)
                _tilt[i] -= channels * One;
        }

        int low = 1,
            high = Qualities - 1;
        do
        {
            bool isUsed = false;
            int sum = 0,
                middle = (low + high) >> 1;
            for (int i = end - 1; i >= start; i--)
            {
                int bits = GetBits(table, middle, i) + boosts[i];
                sum += Count(bits, i, ref isUsed, caps);
            }

            if (sum > total)
                high = middle - 1;
            else
                low = middle + 1;
        } while (low <= high);

        high = low--;
        for (int i = start; i < end; i++)
        {
            int own = GetBits(table, low, i),
                next = high >= Qualities ? AddTilt(caps[i], i) : GetBits(table, high, i);
            if (low > 0)
                own += boosts[i];
            next += boosts[i];
            if (boosts[i] > 0)
                skipStart = i;
            _base[i] = own;
            _more[i] = Math.Max(0, next - own);
        }

        return Refine(choices, start, end, skipStart, channels, size, total, caps, forSkip, forJoint, forDual);

        int GetBits(ReadOnlySpan<byte> table, int quality, int band)
        {
            int width = CeltTables.Edges[band + 1] - CeltTables.Edges[band];
            return AddTilt(((channels * width * table[quality * Bands + band]) << size) >> 2, band);
        }

        int AddTilt(int bits, int band) => bits > 0 ? Math.Max(0, bits + _tilt[band]) : bits;

        int Count(int bits, int band, ref bool isUsed, ReadOnlySpan<int> caps)
        {
            if (bits < _least[band] && !isUsed)
                return bits >= channels * One ? channels * One : 0;
            isUsed = true;
            return Math.Min(bits, caps[band]);
        }
    }

    private int Refine(
        Choices choices,
        int start,
        int end,
        int skipStart,
        int channels,
        int size,
        int total,
        ReadOnlySpan<int> caps,
        int forSkip,
        int forJoint,
        int forDual
    )
    {
        const int Steps = 6;
        ReadOnlySpan<int> edges = CeltTables.Edges;
        int floor = channels * One,
            stereo = channels - 1,
            low = 0,
            high = 1 << Steps,
            sum;
        bool isUsed;
        for (int n = 0; n < Steps; n++)
        {
            int middle = (low + high) >> 1;
            sum = 0;
            isUsed = false;
            for (int i = end - 1; i >= start; i--)
            {
                int bits = _base[i] + (middle * _more[i] >> Steps);
                if (bits >= _least[i] || isUsed)
                {
                    isUsed = true;
                    sum += Math.Min(bits, caps[i]);
                }
                else if (bits >= floor)
                {
                    sum += floor;
                }
            }

            if (sum > total)
                high = middle;
            else
                low = middle;
        }

        sum = 0;
        isUsed = false;
        for (int i = end - 1; i >= start; i--)
        {
            int bits = _base[i] + (low * _more[i] >> Steps);
            if (bits < _least[i] && !isUsed)
                bits = bits >= floor ? floor : 0;
            else
                isUsed = true;
            Shapes[i] = Math.Min(bits, caps[i]);
            sum += Shapes[i];
        }

        int coded = end;
        for (; ; coded--)
        {
            int last = coded - 1;
            if (last <= skipStart)
            {
                total += forSkip;
                break;
            }

            int rest = total - sum,
                each = rest / (edges[coded] - edges[start]);
            rest -= (edges[coded] - edges[start]) * each;
            int own = Shapes[last] + each * (edges[coded] - edges[last]) + Math.Max(rest - (edges[last] - edges[start]), 0);
            if (own >= Math.Max(_least[last], floor + One))
            {
                if (choices.IsLast(coded, start, own, edges[coded] - edges[last], size))
                    break;
                sum += One;
                own -= One;
            }

            sum -= Shapes[last] + forJoint;
            if (forJoint > 0)
                forJoint = CeltTables.LogarithmCosts[last - start];
            sum += forJoint;
            Shapes[last] = own >= floor ? floor : 0;
            sum += Shapes[last];
        }

        Joint = forJoint > 0 ? choices.FindJoint(start, coded) : 0;
        if (Joint <= start)
        {
            total += forDual;
            forDual = 0;
        }

        IsDual = forDual > 0 && choices.IsDual();
        int left = total - sum,
            share = left / (edges[coded] - edges[start]);
        left -= (edges[coded] - edges[start]) * share;
        for (int i = start; i < coded; i++)
            Shapes[i] += share * (edges[i + 1] - edges[i]);
        for (int i = start; i < coded; i++)
        {
            int more = Math.Min(left, edges[i + 1] - edges[i]);
            Shapes[i] += more;
            left -= more;
        }

        Rest = 0;
        for (int i = start; i < coded; i++)
            SetFine(i, channels, size, caps[i]);
        for (int i = coded; i < end; i++)
        {
            Fine[i] = Shapes[i] >> stereo >> 3;
            Shapes[i] = 0;
            IsLater[i] = Fine[i] < 1;
        }

        return coded;
    }

    private void SetFine(int band, int channels, int size, int cap)
    {
        const int Offset = 21;
        int stereo = channels - 1,
            length = (CeltTables.Edges[band + 1] - CeltTables.Edges[band]) << size,
            bits = Shapes[band] + Rest,
            excess;
        if (length > 1)
        {
            excess = Math.Max(bits - cap, 0);
            bits -= excess;
            int numbers = channels * length + (channels == 2 && length > 2 && !IsDual && band < Joint ? 1 : 0),
                logarithm = numbers * (CeltTables.Widths[band] + (size << 3)),
                offset = (logarithm >> 1) - numbers * Offset;
            if (length == 2)
                offset += numbers << 3 >> 2;
            if (bits + offset < numbers * 2 << 3)
                offset += logarithm >> 2;
            else if (bits + offset < numbers * 3 << 3)
                offset += logarithm >> 3;
            int fine = Math.Max(0, bits + offset + (numbers << 2)) / numbers >> 3;
            if (channels * fine > bits >> 3)
                fine = bits >> stereo >> 3;
            fine = Math.Min(fine, MostFineBits);
            Fine[band] = fine;
            IsLater[band] = fine * (numbers << 3) >= bits + offset;
            bits -= channels * fine << 3;
        }
        else
        {
            excess = Math.Max(0, bits - (channels << 3));
            bits -= excess;
            Fine[band] = 0;
            IsLater[band] = true;
        }

        Shapes[band] = bits;
        if (excess > 0)
        {
            int more = Math.Min(excess >> (stereo + 3), MostFineBits - Fine[band]),
                used = more * channels << 3;
            Fine[band] += more;
            IsLater[band] = used >= excess - Rest;
            excess -= used;
        }

        Rest = excess;
    }

    /// <summary>The few things that the bits alone do not tell: read by a decoder, made and written by an encoder.</summary>
    private readonly struct Choices
    {
        private readonly OpusRangeDecoder? _reader;
        private readonly OpusRangeEncoder? _writer;
        private readonly int _joint;
        private readonly int _before;
        private readonly bool _isDual;

        internal Choices(OpusRangeDecoder reader) => _reader = reader;

        internal Choices(OpusRangeEncoder writer, int joint, bool isDual, int before) =>
            (_writer, _joint, _isDual, _before) = (writer, joint, isDual, before);

        // Whether the band in front of an end is the last to have a shape.
        internal bool IsLast(int coded, int start, int bits, int width, int size)
        {
            if (_reader is not null)
                return _reader.ReadBit(1);
            // A band has to have a little more to come in than to stay.
            int depth =
                coded <= 17 ? 0
                : coded - 1 < _before ? 7
                : 9;
            bool isLast = coded <= start + 2 || bits > (depth * width << size << 3) >> 4;
            _writer!.WriteBit(isLast, 1);
            return isLast;
        }

        internal int FindJoint(int start, int coded)
        {
            if (_reader is not null)
                return start + (int)_reader.ReadNumber((uint)(coded + 1 - start));
            int joint = Math.Min(_joint, coded);
            _writer!.WriteNumber((uint)(joint - start), (uint)(coded + 1 - start));
            return joint;
        }

        internal bool IsDual()
        {
            if (_reader is not null)
                return _reader.ReadBit(1);
            _writer!.WriteBit(_isDual, 1);
            return _isDual;
        }
    }
}
