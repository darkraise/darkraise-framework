namespace Darkraise.Audio.Mpeg;

/// <summary>Decodes the frames of layer III up to the bands, as minimp3 does.</summary>
internal sealed class MpegLayer3
{
    internal const int GranuleLength = 576;

    private const int Channel = GranuleLength;
    private const int MostKept = 511;
    private const int MostFrame = 2304;

    // Halves an exponent of 2 as often as the format lets loudness fall.
    private const int GainOffset = 255 - 4 - 210;
    private const int GainRound = GainOffset + 3 & ~3;

    private static ReadOnlySpan<byte> Partitions =>
        [
            6,
            5,
            5,
            5,
            6,
            5,
            5,
            5,
            6,
            5,
            7,
            3,
            11,
            10,
            0,
            0,
            7,
            7,
            7,
            0,
            6,
            6,
            6,
            3,
            8,
            8,
            5,
            0,
            8,
            9,
            6,
            12,
            6,
            9,
            9,
            9,
            6,
            9,
            12,
            6,
            15,
            18,
            0,
            0,
            6,
            15,
            12,
            0,
            6,
            12,
            9,
            6,
            6,
            18,
            9,
            0,
            9,
            9,
            6,
            12,
            9,
            9,
            9,
            9,
            9,
            9,
            12,
            6,
            18,
            18,
            0,
            0,
            12,
            12,
            12,
            0,
            12,
            9,
            9,
            6,
            15,
            12,
            9,
            0,
        ];

    private static ReadOnlySpan<byte> FirstSizes => [0, 1, 2, 3, 12, 5, 6, 7, 9, 10, 11, 13, 14, 15, 18, 19];

    private static ReadOnlySpan<byte> SecondSizes => [5, 5, 4, 4, 5, 5, 4, 1, 4, 3, 1, 1, 5, 6, 6, 1, 4, 4, 4, 1, 4, 3, 1, 1];

    private static ReadOnlySpan<byte> Lift => [1, 1, 1, 1, 2, 2, 3, 3, 3, 2];

    private static ReadOnlySpan<float> Fractions => [9.31322575e-10f, 7.83145814e-10f, 6.58544508e-10f, 5.53767716e-10f];

    private static ReadOnlySpan<float> Pans =>
        [
            0,
            1,
            0.21132487f,
            0.78867513f,
            0.36602540f,
            0.63397460f,
            0.5f,
            0.5f,
            0.63397460f,
            0.36602540f,
            0.78867513f,
            0.21132487f,
            1,
            0,
        ];

    private readonly byte[] _kept = new byte[MostKept];
    private readonly byte[] _data = new byte[MostKept + MostFrame];
    private readonly MpegGranule[] _granules = new MpegGranule[4];
    private readonly float[] _scales = new float[40];
    private readonly float[] _scratch = new float[GranuleLength];
    private readonly byte[][] _places = [new byte[39], new byte[39]];
    private readonly MpegTransform[] _transforms = [new(), new()];
    private int _keptCount;

    /// <summary>Forgets the frames before.</summary>
    internal void Reset()
    {
        _keptCount = 0;
        foreach (MpegTransform transform in _transforms)
            transform.Reset();
    }

    /// <summary>Takes the data of the next frame, which may have begun in those before.</summary>
    /// <param name="header">The header.</param>
    /// <param name="frame">The frame behind it.</param>
    /// <param name="data">Gets the reader of its data.</param>
    /// <returns>False when the frame is damaged or what is before it is missing.</returns>
    internal bool TryBegin(in MpegHeader header, ref MpegBits frame, out MpegBits data)
    {
        int back = MpegGranule.Read(ref frame, header, _granules);
        data = default;
        if (back < 0 || frame.IsOver)
        {
            Reset();
            return false;
        }

        foreach (byte[] places in _places)
            Array.Clear(places);
        ReadOnlySpan<byte> own = frame.Data[(frame.Position / 8)..];
        int before = Math.Min(_keptCount, back);
        _kept.AsSpan(_keptCount - before, before).CopyTo(_data);
        own.CopyTo(_data.AsSpan(before));
        data = new MpegBits(_data.AsSpan(0, before + own.Length));
        return _keptCount >= back;
    }

    /// <summary>Keeps what the frame left for the next.</summary>
    internal void Keep(in MpegBits data)
    {
        int at = (data.Position + 7) / 8,
            left = Math.Max(data.Data.Length - at, 0);
        if (left > MostKept)
            (at, left) = (at + left - MostKept, MostKept);
        if (left > 0)
            data.Data.Slice(at, left).CopyTo(_kept);
        _keptCount = left;
    }

    /// <summary>Decodes 576 samples of every channel.</summary>
    /// <param name="header">The header.</param>
    /// <param name="data">The data.</param>
    /// <param name="part">Whether they are the first or the second of the frame.</param>
    /// <param name="samples">Gets 18 samples for each of 32 bands of a channel, then of the other; it is all 0 before.</param>
    internal void Decode(in MpegHeader header, ref MpegBits data, int part, Span<float> samples)
    {
        int channels = header.Channels;
        Span<MpegGranule> granules = _granules.AsSpan(part * channels, channels);
        for (int i = 0; i < channels; i++)
        {
            int end = data.Position + granules[i].Bits;
            ReadScales(header, granules[i], ref data, i);
            ReadValues(samples.Slice(i * Channel, Channel), ref data, granules[i], end);
        }

        if (header.HasPlaces)
            Place(samples, _places[1], granules, header);
        else if (header.HasMiddle)
            JoinMiddle(samples, 0, Channel);

        for (int i = 0; i < channels; i++)
        {
            ref readonly MpegGranule granule = ref granules[i];
            Span<float> own = samples.Slice(i * Channel, Channel);
            int aliased = 31,
                longBands = granule.IsMixed ? 2 << (header is { RateIndex: 2, Version: 0 } ? 1 : 0) : 0;
            if (granule.ShortBands > 0)
            {
                aliased = longBands - 1;
                Reorder(own[(longBands * 18)..], granule.Widths[granule.LongBands..]);
            }

            MpegTransform.RemoveAliases(own, aliased);
            _transforms[i].ToBands(own, granule.BlockType, longBands);
        }
    }

    private void ReadScales(in MpegHeader header, in MpegGranule granule, ref MpegBits data, int channel)
    {
        ReadOnlySpan<byte> partition = Partitions[(((granule.ShortBands > 0 ? 1 : 0) + (granule.LongBands == 0 ? 1 : 0)) * 28)..];
        Span<byte> scales = stackalloc byte[40];
        Span<byte> sizes = stackalloc byte[4];
        scales.Clear();
        int kept = granule.Kept;
        if (header.IsFirstVersion)
        {
            int code = FirstSizes[granule.ScaleSizes];
            sizes[0] = sizes[1] = (byte)(code >> 2);
            sizes[2] = sizes[3] = (byte)(code & 3);
        }
        else
        {
            int isPlaced = header.HasPlaces && channel == 1 ? 1 : 0,
                row = isPlaced * 12;
            for (int left = granule.ScaleSizes >> isPlaced; left >= 0; row += 4)
            {
                int product = 1;
                for (int i = 3; i >= 0; i--)
                {
                    sizes[i] = (byte)(left / product % SecondSizes[row + i]);
                    product *= SecondSizes[row + i];
                }

                left -= product;
            }

            partition = partition[row..];
            kept = -16;
        }

        ReadScales(scales, _places[channel], sizes, partition, ref data, kept);
        if (granule.ShortBands > 0)
        {
            int shift = 3 - granule.ScaleShift;
            for (int i = granule.LongBands; i < granule.LongBands + granule.ShortBands; i += 3)
            {
                scales[i] += (byte)(granule.BlockGains.First << shift);
                scales[i + 1] += (byte)(granule.BlockGains.Second << shift);
                scales[i + 2] += (byte)(granule.BlockGains.Third << shift);
            }
        }
        else if (granule.IsLifted)
        {
            for (int i = 0; i < Lift.Length; i++)
                scales[11 + i] += Lift[i];
        }

        int gain = granule.Gain - 4 - 210 - (header.HasMiddle ? 2 : 0);
        float loudness = Lower(1 << GainRound / 4, GainRound - gain);
        for (int i = 0; i < granule.LongBands + granule.ShortBands; i++)
            _scales[i] = Lower(loudness, scales[i] << granule.ScaleShift);
    }

    private static void ReadScales(
        scoped Span<byte> scales,
        Span<byte> places,
        scoped ReadOnlySpan<byte> sizes,
        ReadOnlySpan<byte> counts,
        ref MpegBits data,
        int kept
    )
    {
        int at = 0;
        for (int i = 0; i < 4 && counts[i] != 0; i++, kept *= 2)
        {
            int count = counts[i],
                bits = sizes[i];
            Span<byte> own = scales.Slice(at, count),
                place = places.Slice(at, count);
            if ((kept & 8) != 0)
            {
                place.CopyTo(own);
            }
            else if (bits == 0)
            {
                own.Clear();
                place.Clear();
            }
            else
            {
                int none = kept < 0 ? (1 << bits) - 1 : -1;
                for (int k = 0; k < count; k++)
                {
                    int value = data.Read(bits);
                    place[k] = (byte)(value == none ? 255 : value);
                    own[k] = (byte)value;
                }
            }

            at += count;
        }

        scales.Slice(at, Math.Min(3, scales.Length - at)).Clear();
    }

    // Multiplies by a fourth root of a half as often as told.
    private static float Lower(float value, int count)
    {
        do
        {
            int now = Math.Min(30 * 4, count);
            value *= Fractions[now & 3] * (1 << 30 >> (now >> 2));
            count -= now;
        } while (count > 0);
        return value;
    }

    private static float Power(int value)
    {
        const int Zero = 16;
        if (value < 129)
            return MpegTables.Powers[Zero + value];
        int factor = 256;
        if (value < 1024)
        {
            factor = 16;
            value <<= 3;
        }

        int sign = 2 * value & 64;
        float rest = (float)((value & 63) - sign) / ((value & ~63) + sign);
        return MpegTables.Powers[Zero + ((value + sign) >> 6)] * (1f + rest * (4f / 3 + rest * (2f / 9))) * factor;
    }

    private void ReadValues(Span<float> samples, ref MpegBits data, in MpegGranule granule, int end)
    {
        ReadOnlySpan<byte> widths = granule.Widths;
        ReadOnlySpan<float> powers = MpegTables.Powers;
        var bits = new Codes(data.Data, data.Position);
        int left = granule.BigValues,
            band = 0,
            at = 0,
            pairs = 0;
        float scale = 0;
        for (int region = 0; left > 0 && bits.Position <= end; region++)
        {
            (int table, int bands) = region switch
            {
                0 => (granule.Tables.First, granule.Regions.First),
                1 => (granule.Tables.Second, granule.Regions.Second),
                _ => (granule.Tables.Third, granule.Regions.Third),
            };
            ReadOnlySpan<short> tree = MpegTables.Pairs[MpegTables.PairsAt[table]..];
            int extra = MpegTables.ExtraBits[table];
            do
            {
                pairs = widths[band] / 2;
                scale = _scales[band++];
                for (int i = Math.Min(left, pairs); i > 0; i--)
                {
                    int width = 5,
                        leaf = tree[bits.Peek(width)];
                    if (bits.Position > end)
                        break;
                    while (leaf < 0)
                    {
                        bits.Skip(width);
                        width = leaf & 7;
                        leaf = tree[bits.Peek(width) - (leaf >> 3)];
                    }

                    bits.Skip(leaf >> 8);
                    for (int j = 0; j < 2; j++, leaf >>= 4)
                    {
                        int value = leaf & 15;
                        if (value == 15 && extra > 0)
                        {
                            value += bits.Peek(extra);
                            bits.Skip(extra);
                            bits.Fill();
                            samples[at++] = scale * Power(value) * (bits.IsSet ? -1 : 1);
                        }
                        else
                        {
                            samples[at++] = powers[16 + value - (bits.IsSet ? 16 : 0)] * scale;
                        }

                        bits.Skip(value != 0 ? 1 : 0);
                    }

                    bits.Fill();
                }

                left -= pairs;
            } while (left > 0 && --bands >= 0);
        }

        // Then come fours of values that are at most 1.
        ReadOnlySpan<byte> quads = granule.HasSecondQuads ? MpegTables.SecondQuads : MpegTables.FirstQuads;
        for (int next = 1 - left; ; at += 4)
        {
            int leaf = quads[bits.Peek(4)];
            if ((leaf & 8) == 0)
                leaf = quads[(leaf >> 3) + bits.PeekBehind(4, leaf & 3)];
            bits.Skip(leaf & 7);
            if (bits.Position > end)
                break;
            for (int i = 0; i < 4; i++)
            {
                if ((i & 1) == 0 && --next == 0)
                {
                    next = widths[band] / 2;
                    if (next == 0)
                        break;
                    scale = _scales[band++];
                }

                if ((leaf & 128 >> i) != 0)
                {
                    samples[at + i] = bits.IsSet ? -scale : scale;
                    bits.Skip(1);
                }
            }

            if (next == 0)
                break;
            bits.Fill();
        }

        data.Position = end;
    }

    private static void JoinMiddle(Span<float> samples, int start, int length)
    {
        Span<float> left = samples.Slice(start, length),
            right = samples.Slice(start + Channel, length);
        for (int i = 0; i < left.Length; i++)
        {
            float middle = left[i],
                side = right[i];
            left[i] = middle + side;
            right[i] = middle - side;
        }
    }

    // Above the last band that the right channel has, only one is written, and where it is heard from.
    private static void Place(Span<float> samples, Span<byte> places, ReadOnlySpan<MpegGranule> granules, in MpegHeader header)
    {
        ref readonly MpegGranule granule = ref granules[0];
        ReadOnlySpan<byte> widths = granule.Widths;
        int count = granule.LongBands + granule.ShortBands,
            blocks = granule.ShortBands > 0 ? 3 : 1;
        Span<int> last = [-1, -1, -1];
        for (int i = 0, at = Channel; i < count; at += widths[i++])
        {
            if (samples.Slice(at, widths[i]).ContainsAnyExcept(0f))
                last[i % 3] = i;
        }

        if (granule.LongBands > 0)
            last.Fill(Math.Max(Math.Max(last[0], last[1]), last[2]));
        for (int i = 0; i < blocks; i++)
        {
            int top = count - blocks + i,
                before = top - blocks;
            places[top] = last[i] >= before ? (byte)(header.IsFirstVersion ? 3 : 0) : places[before];
        }

        bool isMiddle = header.HasMiddle;
        int shift = granules[1].ScaleSizes & 1,
            most = header.IsFirstVersion ? 7 : 64;
        for (int i = 0, at = 0; widths[i] != 0; at += widths[i++])
        {
            int place = places[i];
            if (i <= last[i % 3] || place >= most)
            {
                if (isMiddle)
                    JoinMiddle(samples, at, widths[i]);
                continue;
            }

            float left = 1,
                right,
                scale = isMiddle ? 1.41421356f : 1;
            if (header.IsFirstVersion)
            {
                (left, right) = (Pans[2 * place], Pans[2 * place + 1]);
            }
            else
            {
                right = Lower(1, (place + 1) >> 1 << shift);
                if ((place & 1) != 0)
                    (left, right) = (right, 1);
            }

            (left, right) = (left * scale, right * scale);
            for (int k = at; k < at + widths[i]; k++)
            {
                samples[k + Channel] = samples[k] * right;
                samples[k] *= left;
            }
        }
    }

    // The three short blocks stand behind each other in each band, and are needed by turns.
    private void Reorder(Span<float> samples, ReadOnlySpan<byte> widths)
    {
        int at = 0;
        for (int band = 0; widths[band] != 0; band += 3)
        {
            int width = widths[band];
            ReadOnlySpan<float> own = samples.Slice(at, 3 * width);
            for (int i = 0; i < width; i++)
            {
                _scratch[at++] = own[i];
                _scratch[at++] = own[width + i];
                _scratch[at++] = own[2 * width + i];
            }
        }

        _scratch.AsSpan(0, at).CopyTo(samples);
    }

    /// <summary>Reads codes of up to 25 bits ahead.</summary>
    private ref struct Codes
    {
        private readonly ReadOnlySpan<byte> _data;
        private uint _cache;
        private int _shift;
        private int _next;

        internal Codes(ReadOnlySpan<byte> data, int position)
        {
            _data = data;
            _next = position / 8;
            for (int i = 0; i < 4; i++, _next++)
                _cache = _cache << 8 | (_next < data.Length ? data[_next] : 0u);
            _cache <<= position & 7;
            _shift = (position & 7) - 8;
        }

        internal readonly int Position => _next * 8 - 24 + _shift;

        /// <summary>The next bit.</summary>
        internal readonly bool IsSet => (int)_cache < 0;

        internal readonly int Peek(int count) => (int)(_cache >> (32 - count));

        internal readonly int PeekBehind(int skipped, int count) => (int)(_cache << skipped >> (32 - count));

        internal void Skip(int count)
        {
            _cache <<= count;
            _shift += count;
        }

        internal void Fill()
        {
            for (; _shift >= 0 && _next < _data.Length; _shift -= 8)
                _cache |= (uint)_data[_next++] << _shift;
        }
    }
}
