using Darkraise.Audio.Mpeg;

namespace Darkraise.Audio.Aac;

/// <summary>One channel of a packet: its values as they are written, and what they become.</summary>
internal sealed class AacChannel
{
    internal const int Length = 1024;

    // The codes of a band that are no set of codes for its values.
    internal const int Silent = 0,
        Escaped = 11,
        Noise = 13,
        Opposite = 14,
        Same = 15;

    private const int MostBands = 64,
        ShortLength = 128;

    // The gain at which a value is what it is.
    private const int EvenFactor = 100;

    private static readonly float[] s_powers = [.. Enumerable.Range(0, 8192 + 64).Select(i => (float)Math.Pow(i, 4 / 3.0))];
    private static readonly float[] s_gains = [.. Enumerable.Range(0, 256).Select(i => Gain(i - EvenFactor))];

    private readonly byte[] _books = new byte[8 * MostBands];
    private readonly int[] _factors = new int[8 * MostBands];
    private readonly int[] _values = new int[Length];
    private readonly AacShaping _shaping = new();
    private readonly AacWindows _own;

    internal AacChannel(AacWindows own) => Windows = _own = own;

    /// <summary>The frequencies; short windows are behind each other.</summary>
    internal float[] Spectrum { get; } = new float[Length];

    /// <summary>The windows of the packet, which may be those of the other channel too.</summary>
    internal AacWindows Windows { get; private set; }

    internal int Book(int group, int band) => _books[group * MostBands + band];

    internal int Factor(int group, int band) => _factors[group * MostBands + band];

    /// <summary>A quarter of a step of 6 dB for each.</summary>
    internal static float Gain(int quarters) => (float)Math.Pow(2, quarters / 4.0);

    internal bool TryRead(ref MpegBits bits, AacWindows? shared)
    {
        int gain = bits.Read(8);
        Windows = shared ?? _own;
        if (shared is null && !_own.TryRead(ref bits))
            return false;
        if (!TryReadBooks(ref bits) || !TryReadFactors(ref bits, gain))
            return false;
        Array.Clear(_values);
        Span<(int Place, int Value)> pulses = stackalloc (int, int)[4];
        int pulseCount = 0;
        if (bits.Read(1) != 0 && !TryReadPulses(ref bits, pulses, out pulseCount))
            return false;
        if (!_shaping.TryRead(ref bits, Windows))
            return false;
        // A gain that changes within a frame, which only another object type has.
        if (bits.Read(1) != 0 || !TryReadValues(ref bits) || bits.IsOver)
            return false;
        foreach ((int place, int value) in pulses[..pulseCount])
            _values[place] += _values[place] > 0 ? value : -value;
        Scale();
        return true;
    }

    /// <summary>Shapes the noise in time (TNS), once the channels are apart.</summary>
    internal void Shape() => _shaping.Apply(Spectrum, Windows);

    /// <summary>Puts noise into the bands that are only told to have it.</summary>
    /// <param name="random">Where the noise comes from.</param>
    /// <param name="left">The other channel, whose noise is taken where <paramref name="isShared"/> says so; null for none.</param>
    /// <param name="isShared">By group and band.</param>
    internal void AddNoise(ref uint random, AacChannel? left, ReadOnlySpan<bool> isShared)
    {
        int start = 0;
        for (int group = 0; group < Windows.GroupCount; group++)
        {
            int windows = Windows.Groups[group];
            for (int band = 0; band < Windows.BandCount; band++)
            {
                if (Book(group, band) != Noise)
                    continue;
                float gain = Gain(Factor(group, band));
                bool isSame = left is not null && isShared[group * MostBands + band] && left.Book(group, band) == Noise;
                for (int window = 0; window < windows; window++)
                {
                    (int from, int to) = (Windows.Bands[band], Windows.Bands[band + 1]);
                    Span<float> values = Spectrum.AsSpan(start + window * ShortLength + from, to - from);
                    if (isSame)
                    {
                        float ratio = Gain(Factor(group, band) - left!.Factor(group, band));
                        ReadOnlySpan<float> others = left.Spectrum.AsSpan(start + window * ShortLength + from, to - from);
                        for (int i = 0; i < values.Length; i++)
                            values[i] = others[i] * ratio;
                        continue;
                    }

                    double energy = 0;
                    foreach (ref float value in values)
                    {
                        random = random * 1664525 + 1013904223;
                        value = (int)random;
                        energy += value * (double)value;
                    }

                    float scale = (float)(gain / Math.Sqrt(energy));
                    foreach (ref float value in values)
                        value *= scale;
                }
            }

            start += windows * ShortLength;
        }
    }

    internal static int Place(int group, int band) => group * MostBands + band;

    private bool TryReadBooks(ref MpegBits bits)
    {
        int size = Windows.IsShort ? 3 : 5,
            most = (1 << size) - 1;
        for (int group = 0; group < Windows.GroupCount; group++)
        {
            for (int band = 0; band < Windows.BandCount; )
            {
                int book = bits.Read(4),
                    length = 0,
                    more;
                do
                {
                    more = bits.Read(size);
                    length += more;
                } while (more == most && !bits.IsOver);

                if (book == 12 || bits.IsOver || length > Windows.BandCount - band)
                    return false;
                _books.AsSpan(Place(group, band), length).Fill((byte)book);
                band += length;
                // Nothing forbids sections without a band, but each of them takes bits.
            }
        }

        return true;
    }

    private bool TryReadFactors(ref MpegBits bits, int gain)
    {
        const int NoChange = 60,
            NoiseOffset = 90,
            NoiseStart = 256;
        int factor = gain,
            place = 0,
            noise = gain - NoiseOffset;
        bool isFirstNoise = true;
        for (int group = 0; group < Windows.GroupCount; group++)
        {
            for (int band = 0; band < Windows.BandCount; band++)
            {
                int at = Place(group, band);
                switch (_books[at])
                {
                    case Silent:
                        _factors[at] = 0;
                        break;
                    case Opposite or Same:
                        place += AacTables.Factors.Read(ref bits) - NoChange;
                        // Farther apart than any sound, and near enough for the gain to be a number.
                        _factors[at] = place = Math.Clamp(place, -155, 100);
                        break;
                    case Noise:
                        noise += isFirstNoise ? bits.Read(9) - NoiseStart : AacTables.Factors.Read(ref bits) - NoChange;
                        isFirstNoise = false;
                        _factors[at] = noise = Math.Clamp(noise, -100, 155);
                        break;
                    default:
                        factor += AacTables.Factors.Read(ref bits) - NoChange;
                        if (factor is < 0 or > 255)
                            return false;
                        _factors[at] = factor;
                        break;
                }
            }
        }

        return !bits.IsOver;
    }

    private bool TryReadPulses(ref MpegBits bits, scoped Span<(int Place, int Value)> pulses, out int count)
    {
        count = bits.Read(2) + 1;
        int band = bits.Read(6);
        if (Windows.IsShort || band >= Windows.Bands.Length - 1)
            return false;
        int place = Windows.Bands[band];
        for (int i = 0; i < count; i++)
        {
            place += bits.Read(5);
            if (place >= Length)
                return false;
            pulses[i] = (place, bits.Read(4));
        }

        return true;
    }

    private bool TryReadValues(ref MpegBits bits)
    {
        int start = 0;
        for (int group = 0; group < Windows.GroupCount; group++)
        {
            int windows = Windows.Groups[group];
            for (int band = 0; band < Windows.BandCount; band++)
            {
                int book = Book(group, band);
                if (book is Silent or > Escaped)
                    continue;
                (int from, int to) = (Windows.Bands[band], Windows.Bands[band + 1]);
                for (int window = 0; window < windows; window++)
                {
                    if (!TryReadBand(ref bits, book, _values.AsSpan(start + window * ShortLength + from, to - from)))
                        return false;
                }

                if (bits.IsOver)
                    return false;
            }

            start += windows * ShortLength;
        }

        return true;
    }

    private static bool TryReadBand(ref MpegBits bits, int book, Span<int> values)
    {
        AacHuffman codes = AacTables.Spectrum[book - 1];
        // How many values a code has, how many different ones there are, and whether the signs come behind it.
        int count = book < 5 ? 4 : 2;
        (int range, bool isSigned) = book switch
        {
            1 or 2 => (3, true),
            3 or 4 => (3, false),
            5 or 6 => (9, true),
            7 or 8 => (8, false),
            9 or 10 => (13, false),
            _ => (17, false),
        };
        Span<bool> isNegative = stackalloc bool[4];
        for (int at = 0; at < values.Length; at += count)
        {
            int code = codes.Read(ref bits);
            Span<int> part = values.Slice(at, count);
            for (int i = count - 1; i >= 0; i--)
            {
                part[i] = isSigned ? code % range - range / 2 : code % range;
                code /= range;
            }

            if (isSigned)
                continue;
            // All signs are before the first long value.
            for (int i = 0; i < count; i++)
                isNegative[i] = part[i] != 0 && bits.Read(1) != 0;
            for (int i = 0; i < count; i++)
            {
                if (book == Escaped && part[i] == 16)
                {
                    int size = 4;
                    while (bits.Read(1) != 0)
                    {
                        if (++size > 12)
                            return false;
                    }

                    part[i] = (1 << size) + bits.Read(size);
                }

                if (isNegative[i])
                    part[i] = -part[i];
            }
        }

        return true;
    }

    /// <summary>
    /// Keeps the frequencies within what can be reckoned with, which only damaged packets leave: their filters can grow without end.
    /// </summary>
    internal void Bound()
    {
        const float Most = 1L << 40;
        if (!Spectrum.AsSpan().ContainsAnyExceptInRange(-Most, Most))
            return;
        foreach (ref float value in Spectrum.AsSpan())
            value = float.IsNaN(value) ? 0 : Math.Clamp(value, -Most, Most);
    }

    private void Scale()
    {
        Array.Clear(Spectrum);
        int start = 0;
        for (int group = 0; group < Windows.GroupCount; group++)
        {
            int windows = Windows.Groups[group];
            for (int band = 0; band < Windows.BandCount; band++)
            {
                int book = Book(group, band);
                // Pulses reach bands without values too, where nothing says how loud they are.
                if (book is Silent or > Escaped)
                    continue;
                float gain = s_gains[Factor(group, band)];
                (int from, int to) = (Windows.Bands[band], Windows.Bands[band + 1]);
                for (int window = 0; window < windows; window++)
                {
                    int at = start + window * ShortLength;
                    for (int i = at + from; i < at + to; i++)
                    {
                        int value = _values[i];
                        if (value != 0)
                            Spectrum[i] = (value > 0 ? s_powers[value] : -s_powers[-value]) * gain;
                    }
                }
            }

            start += windows * ShortLength;
        }
    }
}
