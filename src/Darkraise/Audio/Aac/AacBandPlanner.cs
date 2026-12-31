using System.Runtime.InteropServices;
using Darkraise.Audio.Flac;

namespace Darkraise.Audio.Aac;

/// <summary>
/// One channel of a frame in the encoder. It chooses the scale factors that give the least noise for a price of the bits, and writes what
/// comes of them.
/// </summary>
internal sealed class AacBandPlanner
{
    private const int Length = AacChannel.Length,
        MostParts = 8 * 15,
        FactorCount = 256,
        // The scale factor at which a value is what it is.
        Even = 100,
        // How many scale factors are tried around the one that is likely.
        TriedBelow = 4,
        TriedAbove = 7,
        // How many of the best ways are followed.
        MostNodes = 16;

    private const float Rounding = .4054f,
        Never = float.PositiveInfinity;

    private static readonly float[] s_steps =
    [
        .. Enumerable.Range(0, FactorCount).Select(i => (float)Math.Pow(2, (i - Even) / 4.0)),
    ];
    private static readonly float[] s_scales =
    [
        .. Enumerable.Range(0, FactorCount).Select(i => (float)Math.Pow(2, (i - Even) * -3 / 16.0)),
    ];

    private static readonly float[] s_powers =
    [
        .. Enumerable.Range(0, AacCodes.Most + 1).Select(i => (float)Math.Pow(i, 4 / 3.0)),
    ];

    private readonly AacWindowPlan _plan;
    private readonly float[] _roots = new float[Length];
    private readonly int[] _values = new int[Length];
    private readonly Cell[] _cells = new Cell[MostParts * FactorCount];
    private readonly Part[] _parts = new Part[MostParts];
    private readonly int[] _factors = new int[MostParts];
    private readonly int[] _books = new int[MostParts];
    private readonly List<Node> _nodes = [];

    internal AacBandPlanner(AacWindowPlan plan) => _plan = plan;

    internal float[] Spectrum { get; } = new float[Length];

    /// <summary>By window and band: how much a noise counts.</summary>
    internal float[] Weights { get; } = new float[8 * 64];

    /// <summary>Takes a new spectrum with its weights and groups.</summary>
    internal void Begin()
    {
        Array.Clear(_cells, 0, _plan.PartCount * FactorCount);
        for (int i = 0; i < Length; i++)
        {
            float value = Math.Abs(Spectrum[i]);
            _roots[i] = MathF.Sqrt(value * MathF.Sqrt(value));
        }

        int part = 0,
            window = 0;
        for (int group = 0; group < _plan.GroupCount; group++)
        {
            for (int band = 0; band < _plan.BandCount; band++, part++)
            {
                float all = 0,
                    slope = 0,
                    greatest = 0;
                (int from, int to) = (_plan.Bands[band], _plan.Bands[band + 1]);
                for (int i = window; i < window + _plan.Groups[group]; i++)
                {
                    float energy = 0,
                        sum = 0;
                    foreach (float value in Spectrum.AsSpan(i * 128 + from, to - from))
                    {
                        energy += value * value;
                        sum += MathF.Sqrt(Math.Abs(value));
                    }

                    foreach (float root in _roots.AsSpan(i * 128 + from, to - from))
                        greatest = Math.Max(greatest, root);
                    all += energy * Weights[i * 64 + band];
                    slope += sum * Weights[i * 64 + band];
                }

                // The finest step at which no value is greater than a code can tell.
                int finest = (int)Math.Ceiling(Even + 16 / 3.0 * Math.Log2(Math.Max(greatest, 1e-9f) / AacCodes.Most));
                _parts[part] = new Part(
                    window,
                    _plan.Groups[group],
                    band,
                    all,
                    (to - from) * _plan.Groups[group] / slope,
                    Math.Clamp(finest, 0, FactorCount - 1)
                );
            }

            window += _plan.Groups[group];
        }
    }

    /// <summary>Chooses the scale factors.</summary>
    /// <param name="price">How much noise a bit has to take away.</param>
    /// <returns>About how many bits they and the values take.</returns>
    internal int Plan(float price)
    {
        _nodes.Clear();
        _nodes.Add(new Node(-1, 0, -1, false, 0));
        int from = 0;
        for (int part = 0; part < _plan.PartCount; part++)
        {
            int to = _nodes.Count;
            ref Part own = ref _parts[part];
            // Without values the scale factor stays.
            for (int i = from; i < to; i++)
                _nodes.Add(new Node(_nodes[i].Factor, _nodes[i].Cost + own.Energy, i, false, _nodes[i].Bits));
            if (own.Energy > price)
            {
                int middle = float.IsFinite(own.Slope) ? Even + (int)(8 / 3f * MathF.Log2(4.86f * price * own.Slope)) : 0;
                int first = Math.Max(own.Finest, Math.Min(middle - TriedBelow, FactorCount - 1)),
                    last = Math.Min(FactorCount - 1, Math.Max(first, middle + TriedAbove));
                bool isReached = false;
                for (int factor = first; factor <= last; factor++)
                    isReached |= Try(part, factor, price, from, to);
                // Scale factors far from those before cannot be told. The nearest that can is better than silence.
                if (!isReached)
                {
                    (int low, int high) = (FactorCount, 0);
                    for (int i = from; i < to; i++)
                    {
                        if (_nodes[i].Factor >= 0)
                            (low, high) = (Math.Min(low, _nodes[i].Factor), Math.Max(high, _nodes[i].Factor));
                    }

                    if (high + AacCodes.FarthestFactor is var above && above < first && above >= own.Finest)
                        Try(part, above, price, from, to);
                    else if (low - AacCodes.FarthestFactor is var below && below > last && below < FactorCount)
                        Try(part, below, price, from, to);
                }
            }

            Prune(to);
            from = to;
        }

        int best = from;
        for (int i = from; i < _nodes.Count; i++)
        {
            if (_nodes[i].Cost < _nodes[best].Cost)
                best = i;
        }

        int bits = _nodes[best].Bits;
        for (int part = _plan.PartCount - 1; part >= 0; part--)
        {
            Node node = _nodes[best];
            _factors[part] = node.IsCoded ? node.Factor : -1;
            best = node.Before;
        }

        return bits;
    }

    private bool Try(int part, int factor, float price, int from, int to)
    {
        ref Cell cell = ref _cells[part * FactorCount + factor];
        if (cell.Bits == 0)
            cell = Measure(_parts[part], factor);
        if (cell.Noise == Never)
            return false;
        float least = Never;
        int before = 0,
            bits = 0;
        for (int i = from; i < to; i++)
        {
            Node node = _nodes[i];
            int step = node.Factor < 0 ? 0 : factor - node.Factor;
            if (Math.Abs(step) > AacCodes.FarthestFactor)
                continue;
            int own = AacCodes.CountFactor(step);
            float cost = node.Cost + price * own;
            if (cost < least)
                (least, before, bits) = (cost, i, node.Bits + own);
        }

        if (least == Never)
            return false;
        _nodes.Add(new Node(factor, least + cell.Noise + price * cell.Bits, before, true, bits + cell.Bits));
        return true;
    }

    // Keeps the best way to each scale factor, and of these the best.
    private void Prune(int start)
    {
        Span<Node> own = CollectionsMarshal.AsSpan(_nodes)[start..];
        own.Sort(static (a, b) => a.Cost.CompareTo(b.Cost));
        int kept = 0;
        for (int i = 0; i < own.Length && kept < MostNodes; i++)
        {
            bool isNew = true;
            for (int j = 0; j < kept && isNew; j++)
                isNew = own[j].Factor != own[i].Factor;
            if (isNew)
                own[kept++] = own[i];
        }

        _nodes.RemoveRange(start + kept, own.Length - kept);
    }

    private Cell Measure(in Part part, int factor)
    {
        Span<int> values = stackalloc int[Length];
        int count = 0,
            greatest = 0;
        float noise = 0,
            scale = s_scales[factor],
            step = s_steps[factor];
        (int from, int to) = (_plan.Bands[part.Band], _plan.Bands[part.Band + 1]);
        for (int window = part.Window; window < part.Window + part.Windows; window++)
        {
            ReadOnlySpan<float> own = Spectrum.AsSpan(window * 128 + from, to - from),
                roots = _roots.AsSpan(window * 128 + from, to - from);
            float sum = 0;
            for (int i = 0; i < own.Length; i++)
            {
                float root = roots[i] * scale + Rounding;
                if (root >= AacCodes.Most + 1)
                    return new Cell(Never, 1);
                int value = (int)root;
                float missing = Math.Abs(own[i]) - s_powers[value] * step;
                sum += missing * missing;
                greatest = Math.Max(greatest, value);
                values[count++] = own[i] < 0 ? -value : value;
            }

            noise += sum * Weights[window * 64 + part.Band];
        }

        if (greatest == 0)
            return new Cell(Never, 1);
        int book = AacCodes.FirstBook(greatest),
            bits = AacCodes.Count(book, values[..count]);
        if (book < AacChannel.Escaped)
            bits = Math.Min(bits, AacCodes.Count(book + 1, values[..count]));
        return new Cell(noise, bits);
    }

    /// <summary>The first scale factor, which the others are told from.</summary>
    internal int Gain { get; private set; }

    /// <summary>Makes the values of what was chosen last.</summary>
    /// <returns>How many bands have any.</returns>
    internal int Settle()
    {
        int bands = 0;
        Gain = Math.Max(0, Array.Find(_factors[.._plan.PartCount], factor => factor >= 0));
        for (int i = 0; i < _plan.PartCount; i++)
        {
            Part part = _parts[i];
            (int from, int to) = (_plan.Bands[part.Band], _plan.Bands[part.Band + 1]);
            int factor = _factors[i];
            for (int window = part.Window; window < part.Window + part.Windows; window++)
            {
                for (int at = window * 128 + from; at < window * 128 + to; at++)
                {
                    int value = factor < 0 ? 0 : (int)(_roots[at] * s_scales[factor] + Rounding);
                    _values[at] = Spectrum[at] < 0 ? -value : value;
                }
            }

            if (factor >= 0)
                bands = Math.Max(bands, part.Band + 1);
        }

        return bands;
    }

    /// <summary>Writes what follows the gain and the windows.</summary>
    internal void Write(FlacBitWriter bits, int bandCount)
    {
        for (int group = 0; group < _plan.GroupCount; group++)
            ChooseBooks(group * _plan.BandCount, bandCount);
        for (int group = 0; group < _plan.GroupCount; group++)
            WriteBooks(bits, group * _plan.BandCount, bandCount);
        // Bands without values that share the codes of their neighbours have the scale factor before.
        int gain = Gain;
        for (int group = 0; group < _plan.GroupCount; group++)
        {
            for (int i = group * _plan.BandCount; i < group * _plan.BandCount + bandCount; i++)
            {
                if (_books[i] == 0)
                    continue;
                int factor = _factors[i] >= 0 ? _factors[i] : gain;
                AacCodes.WriteFactor(bits, factor - gain);
                gain = factor;
            }
        }

        // No pulses, no shaped noise and no change of the gain.
        bits.Write(0, 3);
        for (int group = 0; group < _plan.GroupCount; group++)
        {
            for (int i = group * _plan.BandCount; i < group * _plan.BandCount + bandCount; i++)
            {
                for (int window = 0; window < _parts[i].Windows && _books[i] != 0; window++)
                    AacCodes.Write(bits, _books[i], ValuesOf(_parts[i], window));
            }
        }
    }

    private ReadOnlySpan<int> ValuesOf(in Part part, int window)
    {
        (int from, int to) = (_plan.Bands[part.Band], _plan.Bands[part.Band + 1]);
        return _values.AsSpan((part.Window + window) * 128 + from, to - from);
    }

    // The sets of codes that take the fewest bits, with those that tell where another one begins.
    private void ChooseBooks(int start, int count)
    {
        const int Books = AacChannel.Escaped + 1;
        const int Impossible = 1 << 28;
        if (count == 0)
            return;
        int change = 4 + (_plan.IsShort ? 3 : 5);
        Span<int> costs = stackalloc int[Books],
            before = stackalloc int[count * Books];
        costs.Clear();
        int best = 0;
        for (int band = 0; band < count; band++)
        {
            Part part = _parts[start + band];
            int greatest = 0;
            for (int window = 0; window < part.Windows; window++)
            {
                foreach (int value in ValuesOf(part, window))
                    greatest = Math.Max(greatest, Math.Abs(value));
            }

            int least = costs[best] + change,
                next = 0;
            for (int book = 0; book < Books; book++)
            {
                int stay = band == 0 ? Impossible : costs[book],
                    own = Impossible;
                before[band * Books + book] = stay <= least ? book : best;
                if (book == 0 ? greatest == 0 : AacCodes.CanHold(book, greatest))
                {
                    own = 0;
                    if (book > 0)
                    {
                        // The scale factor that then has to be told too.
                        own = _factors[start + band] < 0 ? 1 : 0;
                        for (int window = 0; window < part.Windows; window++)
                            own += AacCodes.Count(book, ValuesOf(part, window));
                    }
                }

                costs[book] = Math.Min(Impossible, Math.Min(stay, least) + own);
                if (costs[book] < costs[next])
                    next = book;
            }

            best = next;
        }

        for (int band = count - 1, book = best; band >= 0; band--)
        {
            _books[start + band] = book;
            book = before[band * Books + book];
        }
    }

    private void WriteBooks(FlacBitWriter bits, int start, int count)
    {
        int size = _plan.IsShort ? 3 : 5,
            most = (1 << size) - 1;
        for (int band = 0; band < count; )
        {
            int book = _books[start + band],
                length = 1;
            while (band + length < count && _books[start + band + length] == book)
                length++;
            band += length;
            bits.Write((uint)book, 4);
            for (; length >= most; length -= most)
                bits.Write((uint)most, size);
            bits.Write((uint)length, size);
        }
    }

    /// <summary>What a scale factor makes of a part; no bits for one that was not looked at.</summary>
    private readonly record struct Cell(float Noise, int Bits);

    /// <summary>A band of a group.</summary>
    /// <param name="Window">Its first window.</param>
    /// <param name="Windows">How many it has.</param>
    /// <param name="Band">The band.</param>
    /// <param name="Energy">How much it counts to leave it out.</param>
    /// <param name="Slope">How many values it has, over how much their noise grows with the steps.</param>
    /// <param name="Finest">The least scale factor that it can have.</param>
    private readonly record struct Part(int Window, int Windows, int Band, float Energy, float Slope, int Finest);

    /// <summary>A way to choose the scale factors up to a part.</summary>
    private readonly record struct Node(int Factor, float Cost, int Before, bool IsCoded, int Bits);
}
