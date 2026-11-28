using System.Security.Cryptography;
using Darkraise.Imaging.Codecs.Dct;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Dct;

public sealed class JpegIdctTests
{
    private const int B = 1173;

    private const string Golden8 = "7173c5a2950be4987100251e06ca2058daca600624a5e5677b0e9394cefb759a";
    private const string Golden12 = "de650484e9477cfe2196254ef981e0fad5bd881eb34cd8520e6ab4b15ef36aed";

    [Theory]
    [InlineData(8)]
    [InlineData(12)]
    public void Islow_is_within_one_of_the_double_reference(int bits)
    {
        int levels = 1 << bits;
        int scale = bits == 8 ? 1 : 16;
        var random = new Random(7);
        var coefficients = new short[64];
        var multipliers8 = new short[64];
        var multipliers12 = new int[64];
        var dequantized = new double[64];
        var output8 = new byte[64];
        var output12 = new short[64];

        int accepted = 0;
        while (accepted < 20_000)
        {
            for (int i = 0; i < 64; i++)
            {
                int u = i % 8,
                    v = i / 8;
                int q = random.Next(1, 5);
                int limit = (i == 0 ? 1000 : 300 / (1 + u + v)) * scale / q;
                int c = random.Next(3) == 0 ? 0 : random.Next(-limit, limit + 1);
                coefficients[i] = (short)c;
                multipliers8[i] = (short)q;
                multipliers12[i] = q;
                dequantized[i] = c * q;
            }
            double[] reference = DctReference.Idct8x8(dequantized);
            if (reference.Any(s => Math.Round(s) + (levels / 2) < 0 || Math.Round(s) + (levels / 2) > levels - 1))
                continue;
            accepted++;

            if (bits == 8)
                JpegIdct.Islow8x8Scalar(coefficients, multipliers8, output8, 8);
            else
                JpegIdct.Islow8x8Bits12(coefficients, multipliers12, output12, 8);
            for (int i = 0; i < 64; i++)
            {
                int actual = bits == 8 ? output8[i] : output12[i];
                double expected = Math.Round(reference[i]) + (levels / 2);
                Assert.True(
                    Math.Abs(actual - expected) <= 1,
                    $"sample {i}: {actual} against {expected} (block {string.Join(',', coefficients)})"
                );
            }
        }
    }

    [Fact]
    public void Shipped_8bit_equals_the_wide_reference_within_B()
    {
        var random = new Random(9);
        var coefficients = new short[64];
        var multipliers = new short[64];
        var output = new byte[64];
        for (int block = 0; block < 50_000; block++)
        {
            int kind = block % 5;
            for (int i = 0; i < 64; i++)
            {
                if (kind == 0)
                {
                    // Full range: every dequantized value is +B or -B.
                    multipliers[i] = 1;
                    coefficients[i] = (short)(random.Next(2) == 0 ? B : -B);
                    continue;
                }
                int q = random.Next(1, 256);
                multipliers[i] = (short)q;
                int limit = B / q;
                bool zero = kind == 1 ? i != 0 : kind == 2 && random.Next(4) != 0;
                coefficients[i] = zero ? (short)0 : (short)random.Next(-limit, limit + 1);
            }

            JpegIdct.Islow8x8Scalar(coefficients, multipliers, output, 8);
            int[] expected = DctReference.Islow8x8Wide(coefficients, multipliers);
            Assert.Equal(expected, output.Select(b => (int)b).ToArray());
        }
    }

    [Fact]
    public void Golden_vectors_pin_the_port()
    {
        var all8 = new List<byte>();
        var all12 = new List<byte>();
        var output8 = new byte[8 * 11];
        var output12 = new short[8 * 11];
        foreach ((short[] coefficients, int[] multipliers) in GoldenBlocks())
        {
            short[] multipliers8 = [.. multipliers.Select(m => (short)m)];
            JpegIdct.Islow8x8Scalar(coefficients, multipliers8, output8, 11);
            JpegIdct.Islow8x8Bits12(coefficients, multipliers, output12, 11);
            for (int row = 0; row < 8; row++)
            {
                all8.AddRange(output8.AsSpan(row * 11, 8).ToArray());
                foreach (short sample in output12.AsSpan(row * 11, 8))
                {
                    all12.Add((byte)sample);
                    all12.Add((byte)(sample >> 8));
                }
            }
        }

        string hash8 = Convert.ToHexString(SHA256.HashData(all8.ToArray())).ToLowerInvariant();
        string hash12 = Convert.ToHexString(SHA256.HashData(all12.ToArray())).ToLowerInvariant();
        if (Golden8.Length == 0 || Golden12.Length == 0)
            Assert.Fail($"capture bits8 {hash8}\ncapture bits12 {hash12}");
        Assert.Equal(Golden8, hash8);
        Assert.Equal(Golden12, hash12);
    }

    private static readonly Dictionary<string, string> ReducedGoldens = new()
    {
        ["4x4-8"] = "564377ca73d1086ee3ecafcb80e6d8b178b57ba64087ebc76c6f7b0f4b937981",
        ["2x2-8"] = "dc29b25a58c01639e2cf31bf6b384fbf7ed0676281dfc7df8662a4df3528fc14",
        ["1x1-8"] = "c0f70b75aa09dbfa7a5593fd5cae8deb3a114a4ebed8dc2f24511c733a832c5b",
        ["4x4-12"] = "56c6bb2ca6132b11d46aa766eb2b70482b7b40a3170dcc7b072b872f6a98c230",
        ["2x2-12"] = "ee8d3d3a3b4bb4a2de0cdf71e258c515b832a5620eb6f7e4c691382bf8912baa",
        ["1x1-12"] = "a6837741a68691179d364df9f827eb63d70b3c954f9e7e5ebf2ca54b6a3f8b3e",
    };

    [Theory]
    [InlineData(4, 8)]
    [InlineData(2, 8)]
    [InlineData(1, 8)]
    [InlineData(4, 12)]
    [InlineData(2, 12)]
    [InlineData(1, 12)]
    public void Reduced_idcts_match_jidctred_in_doubles(int size, int bits)
    {
        int levels = 1 << bits;
        int scale = bits == 8 ? 1 : 16;
        var random = new Random(11);
        var coefficients = new short[64];
        var multipliers = new int[64];
        var dequantized = new double[64];
        int accepted = 0;
        while (accepted < 20_000)
        {
            for (int i = 0; i < 64; i++)
            {
                int u = i % 8,
                    v = i / 8;
                int q = random.Next(1, 5);
                int limit = (i == 0 ? 1000 : 300 / (1 + u + v)) * scale / q;
                int c = random.Next(3) == 0 ? 0 : random.Next(-limit, limit + 1);
                coefficients[i] = (short)c;
                multipliers[i] = q;
                dequantized[i] = c * q;
            }
            double[] reference = DctReference.Reduced(size, dequantized);
            if (reference.Any(s => Math.Round(s) + (levels / 2) < 0 || Math.Round(s) + (levels / 2) > levels - 1))
                continue;
            accepted++;

            int[] actual = Reduced(size, bits, coefficients, multipliers, size);
            for (int i = 0; i < size * size; i++)
            {
                double expected = Math.Round(reference[i]) + (levels / 2);
                Assert.True(
                    Math.Abs(actual[i] - expected) <= 1,
                    $"sample {i}: {actual[i]} against {expected} (block {string.Join(',', coefficients)})"
                );
            }
        }

        var all = new List<byte>();
        int k = 0;
        foreach ((short[] goldenCoefficients, int[] goldenMultipliers) in GoldenBlocks())
        {
            if (k++ % 2 != 0)
                continue;
            foreach (int sample in Reduced(size, bits, goldenCoefficients, goldenMultipliers, size + 3))
            {
                all.Add((byte)sample);
                if (bits == 12)
                    all.Add((byte)(sample >> 8));
            }
        }
        string name = $"{size}x{size}-{bits}";
        string hash = Convert.ToHexString(SHA256.HashData(all.ToArray())).ToLowerInvariant();
        if (ReducedGoldens[name].Length == 0)
            Assert.Fail($"capture {name} {hash}");
        Assert.Equal(ReducedGoldens[name], hash);
    }

    // The size x size samples, row-major, written through the kernel at the given stride.
    private static int[] Reduced(int size, int bits, short[] coefficients, int[] multipliers, int stride)
    {
        int length = ((size - 1) * stride) + size;
        var samples = new int[size * size];
        if (bits == 8)
        {
            short[] multipliers8 = [.. multipliers.Select(m => (short)m)];
            var output = new byte[length];
            if (size == 4)
                JpegIdct.Islow4x4(coefficients, multipliers8, output, stride);
            else if (size == 2)
                JpegIdct.Islow2x2(coefficients, multipliers8, output, stride);
            else
                JpegIdct.Islow1x1(coefficients, multipliers8, output, stride);
            for (int i = 0; i < samples.Length; i++)
                samples[i] = output[((i / size) * stride) + (i % size)];
        }
        else
        {
            var output = new short[length];
            if (size == 4)
                JpegIdct.Islow4x4Bits12(coefficients, multipliers, output, stride);
            else if (size == 2)
                JpegIdct.Islow2x2Bits12(coefficients, multipliers, output, stride);
            else
                JpegIdct.Islow1x1Bits12(coefficients, multipliers, output, stride);
            for (int i = 0; i < samples.Length; i++)
                samples[i] = output[((i / size) * stride) + (i % size)];
        }
        return samples;
    }

    // 32 blocks, four of each kind: DC only; every coefficient +-1023 at small multipliers; +-2047 likewise; products
    // that overflow 16 bits; DC far enough out to wrap the RANGE_MASK table; sparse random; one AC coefficient;
    // +-32767 at multiplier 255, where every 32-bit intermediate wraps.
    private static IEnumerable<(short[], int[])> GoldenBlocks()
    {
        for (int k = 0; k < 32; k++)
        {
            var random = new Random(100 + k);
            var coefficients = new short[64];
            var multipliers = new int[64];
            int kind = k / 4,
                variant = k % 4;
            for (int i = 0; i < 64; i++)
            {
                int sign = random.Next(2) == 0 ? 1 : -1;
                (int c, int q) = kind switch
                {
                    0 => (i == 0 ? (variant * 300) - 450 : 0, 1 + (variant * 5)),
                    1 => (sign * 1023, 1 + variant),
                    2 => (sign * 2047, 1 + variant),
                    3 => (sign * random.Next(200, 401), random.Next(100, 256)),
                    4 => (i == 0 ? sign * (5000 + (variant * 3000)) : 0, 1 + variant),
                    5 => (random.Next(5) == 0 ? random.Next(-300, 301) : 0, random.Next(1, 100)),
                    6 => (i == 1 + (variant * 9) ? sign * 400 : 0, 3),
                    _ => (sign * 32767, 255),
                };
                coefficients[i] = (short)c;
                multipliers[i] = q;
            }
            yield return (coefficients, multipliers);
        }
    }
}
