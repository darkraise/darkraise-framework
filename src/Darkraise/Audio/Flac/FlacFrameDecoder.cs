namespace Darkraise.Audio.Flac;

/// <summary>Decodes frames, each of which stands for itself, to whole numbers.</summary>
internal sealed class FlacFrameDecoder
{
    private const int MostOrder = 32;

    private static readonly ushort[] CrcTable = CreateCrcTable();

    private readonly int[] _coefficients = new int[MostOrder];
    private int[][] _channels = [];
    private long[] _wide = [];

    /// <summary>The samples of the last frame, by channel; longer than the frame when another was.</summary>
    internal ReadOnlySpan<int[]> Channels => _channels;

    /// <summary>Decodes a frame.</summary>
    /// <param name="data">The frame, and what may follow it.</param>
    /// <param name="header">Its header.</param>
    /// <param name="bits">How many bits a sample has.</param>
    /// <param name="length">How many bytes the frame has.</param>
    /// <param name="isCut">Whether it failed because the frame goes on behind <paramref name="data"/>.</param>
    /// <returns>Whether it is whole and right.</returns>
    internal bool TryDecode(ReadOnlySpan<byte> data, in FlacFrameHeader header, int bits, out int length, out bool isCut)
    {
        length = 0;
        if (_channels.Length < header.Channels)
            Array.Resize(ref _channels, header.Channels);
        var reader = new FlacBits(data[header.Length..]);
        for (int i = 0; i < header.Channels; i++)
        {
            if ((_channels[i]?.Length ?? 0) < header.Samples)
                _channels[i] = new int[header.Samples];
            bool isSide = header.Stereo switch
            {
                FlacStereo.SideRight => i == 0,
                FlacStereo.None => false,
                _ => i == 1,
            };
            Span<int> samples = _channels[i].AsSpan(0, header.Samples);
            bool isRight =
                isSide && bits == 32
                    ? ReadWide(ref reader, samples, _channels[0], header.Stereo)
                    : ReadSubframe(ref reader, samples, bits + (isSide ? 1 : 0));
            isCut = reader.IsOver;
            if (!isRight || isCut)
                return false;
        }

        bool isAligned = reader.Align();
        length = header.Length + reader.BytesRead + 2;
        isCut = length > data.Length;
        if (!isAligned || isCut || Crc16(data[..length]) != 0)
            return false;
        // Of samples of 32 bits the second channel is whole already, and with it only the first may be left.
        if (header.Stereo == FlacStereo.SideRight || header.Stereo != FlacStereo.None && bits < 32)
            Join(_channels[0].AsSpan(0, header.Samples), _channels[1].AsSpan(0, header.Samples), header.Stereo);
        return true;
    }

    private bool ReadSubframe(ref FlacBits reader, Span<int> samples, int bits)
    {
        if (!TryReadKind(ref reader, ref bits, out int kind, out int wasted))
            return false;
        switch (kind)
        {
            case 0:
                samples.Fill((int)reader.ReadSigned(bits));
                break;
            case 1:
                for (int i = 0; i < samples.Length; i++)
                    samples[i] = (int)reader.ReadSigned(bits);
                break;
            case >= 8 and <= 12:
                if (!ReadStart(ref reader, samples, kind - 8, bits) || !ReadRest(ref reader, samples, kind - 8))
                    return false;
                AddFixed(samples, kind - 8);
                break;
            case >= 32:
                int order = kind - 31;
                if (
                    !ReadStart(ref reader, samples, order, bits)
                    || !ReadCoefficients(ref reader, order, out int precision, out int shift)
                    || !ReadRest(ref reader, samples, order)
                )
                    return false;
                ReadOnlySpan<int> coefficients = _coefficients.AsSpan(0, order);
                if (bits + precision + System.Numerics.BitOperations.Log2((uint)order) < 32)
                    AddPredicted(samples, coefficients, shift);
                else
                    AddPredictedWide(samples, coefficients, shift);
                break;
            default:
                return false;
        }

        if (wasted > 0)
        {
            foreach (ref int sample in samples)
                sample <<= wasted;
        }

        return true;
    }

    // Of samples of 32 bits the difference has 33, and the channel is made of it at once.
    private bool ReadWide(ref FlacBits reader, Span<int> samples, int[] first, FlacStereo stereo)
    {
        int bits = 33;
        if (!TryReadKind(ref reader, ref bits, out int kind, out int wasted))
            return false;
        if (_wide.Length < samples.Length)
            _wide = new long[samples.Length];
        Span<long> wide = _wide.AsSpan(0, samples.Length);
        int order = kind switch
        {
            >= 32 => kind - 31,
            >= 8 and <= 12 => kind - 8,
            _ => 0,
        };
        switch (kind)
        {
            case 0:
                wide.Fill(reader.ReadSigned(bits));
                break;
            case 1:
                for (int i = 0; i < wide.Length; i++)
                    wide[i] = reader.ReadSigned(bits);
                break;
            case >= 8 and <= 12 or >= 32:
                if (order > wide.Length)
                    return false;
                for (int i = 0; i < order; i++)
                    wide[i] = reader.ReadSigned(bits);
                int shift = 0;
                ReadOnlySpan<int> coefficients = kind switch
                {
                    8 => [],
                    9 => [1],
                    10 => [2, -1],
                    11 => [3, -3, 1],
                    12 => [4, -6, 4, -1],
                    _ => _coefficients.AsSpan(0, order),
                };
                if (kind >= 32 && !ReadCoefficients(ref reader, order, out _, out shift) || !ReadRest(ref reader, samples, order))
                    return false;
                for (int i = order; i < wide.Length; i++)
                {
                    long sum = 0;
                    for (int j = 0; j < order; j++)
                        sum += coefficients[j] * wide[i - 1 - j];
                    wide[i] = samples[i] + (sum >> shift);
                }

                break;
            default:
                return false;
        }

        for (int i = 0; i < wide.Length; i++)
        {
            long side = wide[i] << wasted;
            switch (stereo)
            {
                case FlacStereo.LeftSide:
                    samples[i] = (int)(first[i] - side);
                    break;
                case FlacStereo.SideRight:
                    // The right channel, which follows, makes the left one of it.
                    samples[i] = (int)side;
                    break;
                default:
                    long left = first[i] + (side >> 1) + (side & 1);
                    first[i] = (int)left;
                    samples[i] = (int)(left - side);
                    break;
            }
        }

        return true;
    }

    private static bool TryReadKind(ref FlacBits reader, ref int bits, out int kind, out int wasted)
    {
        uint head = reader.Read(8);
        (kind, wasted) = ((int)(head >> 1), 0);
        if (head > 127)
            return false;
        if ((head & 1) == 0)
            return true;
        uint zeros = reader.ReadZeros();
        if (zeros + 1 >= bits)
            return false;
        wasted = (int)zeros + 1;
        bits -= wasted;
        return true;
    }

    private static bool ReadStart(ref FlacBits reader, Span<int> samples, int order, int bits)
    {
        if (order > samples.Length)
            return false;
        for (int i = 0; i < order; i++)
            samples[i] = (int)reader.ReadSigned(bits);
        return true;
    }

    private bool ReadCoefficients(ref FlacBits reader, int order, out int precision, out int shift)
    {
        precision = (int)reader.Read(4) + 1;
        shift = (int)reader.ReadSigned(5);
        if (precision == 16 || shift < 0)
            return false;
        for (int i = 0; i < order; i++)
            _coefficients[i] = (int)reader.ReadSigned(precision);
        return true;
    }

    // Reads by how much the samples behind the first ones differ from what is expected.
    private static bool ReadRest(ref FlacBits reader, Span<int> samples, int order)
    {
        uint method = reader.Read(2);
        int partitions = 1 << (int)reader.Read(4),
            length = samples.Length / partitions,
            parameterBits = method == 0 ? 4 : 5,
            escape = (1 << parameterBits) - 1;
        if (method > 1 || length * partitions != samples.Length || length < order)
            return false;
        for (int i = 0; i < partitions && !reader.IsOver; i++)
        {
            int start = i == 0 ? order : i * length;
            Span<int> own = samples[start..((i + 1) * length)];
            int parameter = (int)reader.Read(parameterBits);
            if (parameter < escape)
            {
                reader.ReadRice(own, parameter);
                continue;
            }

            int bits = (int)reader.Read(5);
            foreach (ref int value in own)
                value = (int)reader.ReadSigned(bits);
        }

        return true;
    }

    // Numbers may run over in between: what comes out is right, because all is added and multiplied.
    private static void AddFixed(Span<int> samples, int order)
    {
        switch (order)
        {
            case 1:
                for (int i = 1; i < samples.Length; i++)
                    samples[i] += samples[i - 1];
                break;
            case 2:
                for (int i = 2; i < samples.Length; i++)
                    samples[i] += 2 * samples[i - 1] - samples[i - 2];
                break;
            case 3:
                for (int i = 3; i < samples.Length; i++)
                    samples[i] += 3 * (samples[i - 1] - samples[i - 2]) + samples[i - 3];
                break;
            case 4:
                for (int i = 4; i < samples.Length; i++)
                    samples[i] += 4 * (samples[i - 1] + samples[i - 3]) - 6 * samples[i - 2] - samples[i - 4];
                break;
        }
    }

    private static void AddPredicted(Span<int> samples, ReadOnlySpan<int> coefficients, int shift)
    {
        int order = coefficients.Length;
        for (int i = order; i < samples.Length; i++)
        {
            ReadOnlySpan<int> before = samples.Slice(i - order, order);
            int sum = 0;
            for (int j = 0; j < coefficients.Length; j++)
                sum += coefficients[j] * before[before.Length - 1 - j];
            samples[i] += sum >> shift;
        }
    }

    private static void AddPredictedWide(Span<int> samples, ReadOnlySpan<int> coefficients, int shift)
    {
        int order = coefficients.Length;
        for (int i = order; i < samples.Length; i++)
        {
            ReadOnlySpan<int> before = samples.Slice(i - order, order);
            long sum = 0;
            for (int j = 0; j < coefficients.Length; j++)
                sum += (long)coefficients[j] * before[before.Length - 1 - j];
            samples[i] += (int)(sum >> shift);
        }
    }

    private static void Join(Span<int> first, Span<int> second, FlacStereo stereo)
    {
        second = second[..first.Length];
        switch (stereo)
        {
            case FlacStereo.LeftSide:
                for (int i = 0; i < first.Length; i++)
                    second[i] = first[i] - second[i];
                break;
            case FlacStereo.SideRight:
                for (int i = 0; i < first.Length; i++)
                    first[i] += second[i];
                break;
            default:
                for (int i = 0; i < first.Length; i++)
                {
                    int side = second[i];
                    first[i] += (side >> 1) + (side & 1);
                    second[i] = first[i] - side;
                }

                break;
        }
    }

    internal static ushort Crc16(ReadOnlySpan<byte> data)
    {
        uint crc = 0;
        foreach (byte one in data)
            crc = crc << 8 & 0xFFFF ^ CrcTable[(crc >> 8 ^ one) & 0xFF];
        return (ushort)crc;
    }

    private static ushort[] CreateCrcTable()
    {
        const int Polynomial = 0x8005;
        var table = new ushort[256];
        for (int i = 0; i < table.Length; i++)
        {
            int crc = i << 8;
            for (int bit = 0; bit < 8; bit++)
                crc = crc << 1 ^ ((crc & 0x8000) != 0 ? Polynomial : 0);
            table[i] = (ushort)crc;
        }

        return table;
    }
}
