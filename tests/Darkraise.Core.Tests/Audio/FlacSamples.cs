namespace Darkraise.Tests.Audio;

/// <summary>Writes FLAC files bit by bit.</summary>
internal static class FlacSamples
{
    internal const int SampleRate = 8000;

    /// <summary>Bits put behind each other, the highest first.</summary>
    internal sealed class Bits
    {
        private readonly List<byte> _bytes = [];
        private int _free;

        internal int Count => _bytes.Count;

        internal Bits Add(long value, int count)
        {
            for (int i = count - 1; i >= 0; i--)
            {
                if (_free == 0)
                {
                    _bytes.Add(0);
                    _free = 8;
                }

                _bytes[^1] |= (byte)((value >> i & 1) << --_free);
            }

            return this;
        }

        internal Bits Unary(int zeros) => Add(0, zeros).Add(1, 1);

        internal Bits Fill()
        {
            _free = 0;
            return this;
        }

        internal byte[] ToArray() => [.. _bytes];
    }

    /// <summary>A file whose head tells a number of samples, of 16 bits.</summary>
    internal static byte[] File(int channels, long samples, params byte[][] frames)
    {
        byte[] info = new Bits()
            .Add(16, 16)
            .Add(4096, 16)
            .Add(0, 48)
            .Add(SampleRate, 20)
            .Add(channels - 1, 3)
            .Add(15, 5)
            .Add(samples, 36)
            .ToArray();
        return [.. "fLaC"u8, 0x80, 0, 0, 34, .. info, .. new byte[16], .. frames.SelectMany(frame => frame)];
    }

    /// <summary>A frame of 16 samples a channel.</summary>
    /// <param name="number">Its place among the frames.</param>
    /// <param name="channelCode">One less than the channels, or 8 to 10 for the ways of two.</param>
    /// <param name="write">Writes the channels.</param>
    internal static byte[] Frame(int number, int channelCode, Action<Bits> write)
    {
        const int Samples = 16;
        Bits bits = new Bits()
            .Add(0xFFF8, 16)
            .Add(6, 4)
            .Add(4, 4)
            .Add(channelCode, 4)
            .Add(4, 3)
            .Add(0, 1)
            .Add(number, 8)
            .Add(Samples - 1, 8);
        bits.Add(Check(bits.ToArray(), 0x07, 8), 8);
        write(bits);
        bits.Fill();
        return [.. bits.ToArray(), .. new Bits().Add(Check(bits.ToArray(), 0x8005, 16), 16).ToArray()];
    }

    /// <summary>One value for all samples.</summary>
    internal static void Constant(Bits bits, int value, int size = 16) => bits.Add(0, 8).Add(value, size);

    /// <summary>The samples as they are.</summary>
    internal static void Verbatim(Bits bits, ReadOnlySpan<int> samples, int size = 16)
    {
        bits.Add(2, 8);
        foreach (int sample in samples)
            bits.Add(sample, size);
    }

    /// <summary>Predicts each sample from two before it, and tells the rest in Rice codes.</summary>
    internal static void Predicted(Bits bits, ReadOnlySpan<int> samples, int riceBits)
    {
        const int Order = 2;
        bits.Add(16 + 2 * Order, 8).Add(samples[0], 16).Add(samples[1], 16).Add(0, 6).Add(riceBits, 4);
        for (int i = Order; i < samples.Length; i++)
        {
            int rest = samples[i] - 2 * samples[i - 1] + samples[i - 2],
                folded = rest << 1 ^ rest >> 31;
            bits.Unary(folded >> riceBits).Add(folded, riceBits);
        }
    }

    private static int Check(byte[] bytes, int polynomial, int size)
    {
        int check = 0;
        foreach (byte part in bytes)
        {
            check ^= part << (size - 8);
            for (int i = 0; i < 8; i++)
                check = (check << 1 ^ ((check >> (size - 1) & 1) != 0 ? polynomial : 0)) & ((1 << size) - 1);
        }

        return check;
    }
}
