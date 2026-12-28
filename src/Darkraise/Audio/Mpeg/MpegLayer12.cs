namespace Darkraise.Audio.Mpeg;

/// <summary>Reads the frames of layers I and II, as minimp3 does.</summary>
internal sealed class MpegLayer12
{
    private readonly record struct Bands(int CodeOffset, int CodeBits, int Count);

    private static ReadOnlySpan<byte> Codes =>
        [
            0,
            17,
            3,
            4,
            5,
            6,
            7,
            8,
            9,
            10,
            11,
            12,
            13,
            14,
            15,
            16,
            0,
            17,
            18,
            3,
            19,
            4,
            5,
            6,
            7,
            8,
            9,
            10,
            11,
            12,
            13,
            16,
            0,
            17,
            18,
            3,
            19,
            4,
            5,
            16,
            0,
            17,
            18,
            16,
            0,
            17,
            18,
            19,
            4,
            5,
            6,
            7,
            8,
            9,
            10,
            11,
            12,
            13,
            14,
            15,
            0,
            17,
            18,
            3,
            19,
            4,
            5,
            6,
            7,
            8,
            9,
            10,
            11,
            12,
            13,
            14,
            0,
            2,
            3,
            4,
            5,
            6,
            7,
            8,
            9,
            10,
            11,
            12,
            13,
            14,
            15,
            16,
        ];

    private static readonly Bands[] First = [new(76, 4, 32)];
    private static readonly Bands[] SecondLow = [new(60, 4, 4), new(44, 3, 7), new(44, 2, 19)];
    private static readonly Bands[] Second = [new(0, 4, 3), new(16, 4, 8), new(32, 3, 12), new(40, 2, 7)];
    private static readonly Bands[] SecondNarrow = [new(44, 4, 2), new(44, 3, 10)];

    private static readonly float[] Steps = CreateSteps();

    private readonly float[] _scales = new float[3 * 64];
    private readonly byte[] _bits = new byte[64];
    private readonly byte[] _scaleCodes = new byte[64];
    private int _bandCount;
    private int _stereoBands;

    /// <summary>Reads what is told of the bands before the samples.</summary>
    internal void ReadBands(in MpegHeader header, ref MpegBits bits)
    {
        Bands[] all = Choose(header);
        int next = 0,
            own = -1;
        for (int i = 0; i < _bandCount; i++)
        {
            if (i == next)
                next += all[++own].Count;
            Bands bands = all[own];
            byte count = Codes[bands.CodeOffset + bits.Read(bands.CodeBits)];
            _bits[2 * i] = count;
            if (i < _stereoBands)
                count = Codes[bands.CodeOffset + bits.Read(bands.CodeBits)];
            _bits[2 * i + 1] = _stereoBands > 0 ? count : (byte)0;
        }

        for (int i = 0; i < 2 * _bandCount; i++)
            _scaleCodes[i] = (byte)(
                _bits[i] == 0 ? 6
                : header.Layer == 1 ? 2
                : bits.Read(2)
            );
        ReadScales(ref bits);
        for (int i = _stereoBands; i < _bandCount; i++)
            _bits[2 * i + 1] = 0;
    }

    /// <summary>Reads twelve samples of each band, or four of layer I.</summary>
    /// <param name="samples">Gets them, 18 places for each band and 576 for each channel.</param>
    /// <param name="bits">The frame.</param>
    /// <param name="group">How many follow each other: 1 or 3.</param>
    internal void ReadSamples(Span<float> samples, ref MpegBits bits, int group)
    {
        for (int j = 0; j < 4; j++)
        {
            for (int i = 0; i < 2 * _bandCount; i++)
            {
                int count = _bits[i];
                if (count == 0)
                    continue;
                Span<float> own = samples.Slice((i & 1) * 576 + (i >> 1) * 18 + group * j, group);
                if (count < 17)
                {
                    int half = (1 << (count - 1)) - 1;
                    foreach (ref float sample in own)
                        sample = bits.Read(count) - half;
                    continue;
                }

                // Three samples of 3, 5 or 9 steps are one number.
                int steps = (2 << (count - 17)) + 1,
                    code = bits.Read(steps + 2 - (steps >> 3));
                foreach (ref float sample in own)
                {
                    sample = code % steps - steps / 2;
                    code /= steps;
                }
            }
        }
    }

    /// <summary>Gives a third of the frame its loudness.</summary>
    internal void Scale(Span<float> samples, int part)
    {
        const int Channel = 576,
            Band = 18;
        int joined = _stereoBands * Band,
            length = _bandCount * Band;
        samples[joined..length].CopyTo(samples[(Channel + joined)..]);
        for (int i = 0; i < _bandCount; i++)
        {
            float first = _scales[6 * i + part],
                second = _scales[6 * i + 3 + part];
            for (int k = 0; k < 12; k++)
            {
                samples[i * Band + k] *= first;
                samples[Channel + i * Band + k] *= second;
            }
        }
    }

    private Bands[] Choose(in MpegHeader header)
    {
        int stereo = header.Mode switch
        {
            3 => 0,
            1 => (header.ModeExtension << 2) + 4,
            _ => 32,
        };
        Bands[] bands;
        if (header.Layer == 1)
        {
            (bands, _bandCount) = (First, 32);
        }
        else if (!header.IsFirstVersion)
        {
            (bands, _bandCount) = (SecondLow, 30);
        }
        else
        {
            int rate = header.BitRate / 1000 / header.Channels;
            if (rate == 0)
                rate = 192;
            (bands, _bandCount) = (Second, 27);
            if (rate < 56)
                (bands, _bandCount) = (SecondNarrow, header.RateIndex == 2 ? 12 : 8);
            else if (rate >= 96 && header.RateIndex != 1)
                _bandCount = 30;
        }

        _stereoBands = Math.Min(stereo, _bandCount);
        return bands;
    }

    private void ReadScales(ref MpegBits bits)
    {
        for (int i = 0; i < 2 * _bandCount; i++)
        {
            float scale = 0;
            int count = _bits[i],
                mask = count != 0 ? 4 + (19 >> _scaleCodes[i] & 3) : 0;
            for (int part = 0; part < 3; part++)
            {
                if ((mask & 4 >> part) != 0)
                {
                    int code = bits.Read(6);
                    scale = Steps[count * 3 - 6 + code % 3] * (1 << 21 >> code / 3);
                }

                _scales[3 * i + part] = scale;
            }
        }
    }

    private static float[] CreateSteps()
    {
        ReadOnlySpan<int> counts = [3, 7, 15, 31, 63, 127, 255, 511, 1023, 2047, 4095, 8191, 16383, 32767, 65535, 3, 5, 9];
        var steps = new float[counts.Length * 3];
        for (int i = 0; i < counts.Length; i++)
        {
            steps[3 * i] = 9.53674316e-07f / counts[i];
            steps[3 * i + 1] = 7.56931807e-07f / counts[i];
            steps[3 * i + 2] = 6.00777173e-07f / counts[i];
        }

        return steps;
    }
}
