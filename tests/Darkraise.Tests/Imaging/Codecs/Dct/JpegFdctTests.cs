using System.Security.Cryptography;
using Darkraise.Imaging.Codecs.Dct;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Dct;

public sealed class JpegFdctTests
{
    private const string GoldenFdct = "3c83c7910e08e4487b7722ebc196ca79d5d50e56371d6cc63c61d960f83c1493";
    private const string GoldenQuantize = "44eb88e080d48eedafa7829c19b2bb98bcd0a2e134b6039c5554e4e8e51b0433";

    // jcparam.c's std_luminance_quant_tbl, natural order.
    // csharpier-ignore
    private static readonly ushort[] Luminance =
    [
        16, 11, 10, 16, 24, 40, 51, 61,
        12, 12, 14, 19, 26, 58, 60, 55,
        14, 13, 16, 24, 40, 57, 69, 56,
        14, 17, 22, 29, 51, 87, 80, 62,
        18, 22, 37, 56, 68, 109, 103, 77,
        24, 35, 55, 64, 81, 104, 113, 92,
        49, 64, 78, 87, 103, 121, 120, 101,
        72, 92, 95, 98, 112, 100, 103, 99,
    ];

    [Fact]
    public void Fdct_and_quantize_scalar()
    {
        ushort[][] tables = [Scaled(50), Scaled(90), Scaled(100)];
        int[][] divisors = [.. tables.Select(Divisors)];
        var random = new Random(9);
        var block = new int[64];
        var samples = new double[64];
        var quantized = new short[64];
        for (int n = 0; n < 20_000; n++)
        {
            for (int i = 0; i < 64; i++)
            {
                block[i] = random.Next(-128, 128);
                samples[i] = block[i];
            }
            double[] reference = DctReference.Fdct8x8(samples);
            JpegFdct.Islow8x8Scalar(block);
            for (int i = 0; i < 64; i++)
            {
                double expected = Math.Round(reference[i] * 8);
                Assert.True(
                    Math.Abs(block[i] - expected) <= 1,
                    $"coefficient {i}: {block[i]} against {reference[i] * 8} (samples {string.Join(',', samples)})"
                );
            }

            for (int t = 0; t < tables.Length; t++)
            {
                JpegFdct.QuantizeScalar(block, divisors[t], quantized);
                for (int i = 0; i < 64; i++)
                {
                    // libjpeg-turbo rounds a half-way quotient away from zero.
                    double expected = Math.Round(block[i] / (8.0 * tables[t][i]), MidpointRounding.AwayFromZero);
                    Assert.True(
                        quantized[i] == expected,
                        $"coefficient {i} = {block[i]} at q {tables[t][i]}: {quantized[i]} against {expected}"
                    );
                }
            }
        }

        var fdct = new List<byte>();
        var quantize = new List<byte>();
        int[][] goldenDivisors = [.. divisors, Divisors(EdgeTable())];
        foreach (int[] table in goldenDivisors)
        foreach (int value in table)
            quantize.AddRange(BitConverter.GetBytes(value));
        foreach (int[] golden in GoldenBlocks())
        {
            JpegFdct.Islow8x8Scalar(golden);
            foreach (int value in golden)
                fdct.AddRange(BitConverter.GetBytes(value));
            foreach (int[] table in goldenDivisors)
            {
                JpegFdct.QuantizeScalar(golden, table, quantized);
                foreach (short value in quantized)
                    quantize.AddRange(BitConverter.GetBytes(value));
            }
        }

        string fdctHash = Convert.ToHexString(SHA256.HashData(fdct.ToArray())).ToLowerInvariant();
        string quantizeHash = Convert.ToHexString(SHA256.HashData(quantize.ToArray())).ToLowerInvariant();
        if (GoldenFdct.Length == 0 || GoldenQuantize.Length == 0)
            Assert.Fail($"capture fdct {fdctHash}\ncapture quantize {quantizeHash}");
        Assert.Equal(GoldenFdct, fdctHash);
        Assert.Equal(GoldenQuantize, quantizeHash);
    }

    private static ushort[] Scaled(int quality)
    {
        int scale = quality < 50 ? 5000 / quality : 200 - (quality * 2);
        return [.. Luminance.Select(basic => (ushort)Math.Clamp(((basic * scale) + 50) / 100, 1, 32767))];
    }

    // Quantizers whose divisor q << 3 is 0 or 1 once truncated to 16 bits, a power of two, or at the 16-bit extremes.
    private static ushort[] EdgeTable()
    {
        ushort[] values = [0, 1, 8192, 65535, 32768, 255, 8191, 4097];
        return [.. Enumerable.Range(0, 64).Select(i => values[(i + (i / 8)) % 8])];
    }

    private static int[] Divisors(ushort[] table)
    {
        var divisors = new int[256];
        JpegFdct.ComputeDivisors(table, divisors);
        return divisors;
    }

    // 32 blocks, four of each kind: flat; random extremes; checkerboards; random samples; gradients; one impulse; any
    // 32-bit value, where the transform wraps; values up to 2^20.
    private static IEnumerable<int[]> GoldenBlocks()
    {
        for (int k = 0; k < 32; k++)
        {
            var random = new Random(200 + k);
            var block = new int[64];
            int kind = k / 4,
                variant = k % 4;
            for (int i = 0; i < 64; i++)
            {
                int row = i / 8,
                    column = i % 8;
                block[i] = kind switch
                {
                    0 => (variant * 85) - 128,
                    1 => random.Next(2) == 0 ? -128 : 127,
                    2 => ((row >> (variant >> 1)) + (column >> (variant & 1))) % 2 == 0 ? -128 : 127,
                    3 => random.Next(-128, 128),
                    4 => ((i * (variant + 1)) % 256) - 128,
                    5 => i == variant * 21 ? (variant % 2 == 0 ? 127 : -128) : 0,
                    6 => random.Next(int.MinValue, int.MaxValue),
                    _ => random.Next(-(1 << 20), 1 << 20),
                };
            }
            yield return block;
        }
    }
}
