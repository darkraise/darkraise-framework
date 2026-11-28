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

    [Fact]
    public void Vector_paths_equal_scalar()
    {
        var random = new Random(10);
        var table = new ushort[64];
        var divisors = new int[256];
        var scalar = new int[64];
        var v128 = new int[64];
        var v256 = new int[64];
        var dispatched = new int[64];
        var quantizedScalar = new short[64];
        var quantized128 = new short[64];
        var quantized256 = new short[64];
        var quantizedDispatched = new short[64];
        for (int block = 0; block < 100_000 + 64; block++)
        {
            FillBlock(block, random, scalar);
            FillTable(block, random, table);
            JpegFdct.ComputeDivisors(table, divisors);
            scalar.CopyTo(v128, 0);
            scalar.CopyTo(v256, 0);
            scalar.CopyTo(dispatched, 0);

            JpegFdct.Islow8x8Scalar(scalar);
            JpegFdct.Islow8x8V128(v128);
            JpegFdct.Islow8x8V256(v256);
            JpegFdct.Islow8x8(dispatched);
            Assert.Equal(scalar, v128);
            Assert.Equal(scalar, v256);
            Assert.Equal(scalar, dispatched);

            JpegFdct.QuantizeScalar(scalar, divisors, quantizedScalar);
            JpegFdct.QuantizeV128(scalar, divisors, quantized128);
            JpegFdct.QuantizeV256(scalar, divisors, quantized256);
            JpegFdct.Quantize(scalar, divisors, quantizedDispatched);
            Assert.Equal(quantizedScalar, quantized128);
            Assert.Equal(quantizedScalar, quantized256);
            Assert.Equal(quantizedScalar, quantizedDispatched);
        }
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

    // The first 64 blocks are the edge set; the rest are level-shifted samples, every eighth any 32-bit value.
    private static void FillBlock(int block, Random random, int[] samples)
    {
        int kind = block < 64 ? block / 8 : (block % 8 == 0 ? 4 : -1);
        int position = random.Next(64);
        for (int i = 0; i < 64; i++)
        {
            int sign = random.Next(2) == 0 ? 1 : -1;
            samples[i] = kind switch
            {
                0 => -128,
                1 => 127,
                2 => sign > 0 ? 127 : -128,
                3 => ((i / 8) + (i % 8) + block) % 2 == 0 ? 127 : -128,
                4 => random.Next(int.MinValue, int.MaxValue),
                5 => random.Next(-(1 << 20), 1 << 20),
                6 => i == position ? sign * 127 : 0,
                7 => sign > 0 ? int.MaxValue : int.MinValue,
                _ => random.Next(-128, 128),
            };
        }
    }

    private static void FillTable(int block, Random random, ushort[] table)
    {
        ushort[] edges = [0, 1, 2, 255, 1024, 4097, 8191, 8192, 8193, 32768, 65535];
        for (int i = 0; i < 64; i++)
        {
            table[i] = (block % 4) switch
            {
                0 => (ushort)random.Next(1, 256),
                1 => (ushort)random.Next(0, 65536),
                2 => (ushort)random.Next(1, 32768),
                _ => edges[random.Next(edges.Length)],
            };
        }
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
