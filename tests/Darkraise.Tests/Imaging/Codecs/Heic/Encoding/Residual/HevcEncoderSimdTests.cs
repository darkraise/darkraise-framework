using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Residual;

// The limits of the kernels that the traced blocks do not reach.
public class HevcEncoderSimdTests
{
    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    public void Sums_are_clipped_to_the_samples_range(int size) =>
        HevcKernelTraces.AtEveryWidth(() =>
        {
            int stride = size + 2;
            ushort[] samples = new ushort[(stride * (size - 1)) + size];
            int[] residual = new int[size * size];
            ushort[] expected = new ushort[samples.Length];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    (ushort sample, int difference, ushort sum) = ((x + y) % 5) switch
                    {
                        0 => ((ushort)1023, 32767, (ushort)1023),
                        1 => ((ushort)1023, -32768, (ushort)0),
                        2 => ((ushort)3, -4, (ushort)0),
                        3 => ((ushort)1020, 4, (ushort)1023),
                        _ => ((ushort)500, -100, (ushort)400),
                    };
                    samples[(y * stride) + x] = sample;
                    residual[(y * size) + x] = difference;
                    expected[(y * stride) + x] = sum;
                }

                if (y < size - 1)
                    expected[(y * stride) + size] = samples[(y * stride) + size] = 77;
            }

            HevcEncoderSimd.Add(samples, stride, residual, samples, stride, size, 1023);
            Assert.Equal(expected, samples);
        });

    // (level * 58368 + 32) >> 6: the scale of QP 63, 57 << 10, and the shift of a 32x32 block at 10 bits. Each level stands
    // at every index, because the halves of a vector are clipped apart.
    [Theory]
    [InlineData(35, 31920)]
    [InlineData(36, 32767)]
    [InlineData(32767, 32767)]
    [InlineData(-35, -31920)]
    [InlineData(-36, -32768)]
    [InlineData(-32768, -32768)]
    public void Coefficients_are_clipped_to_16_bits(short level, int coefficient) =>
        HevcKernelTraces.AtEveryWidth(() =>
        {
            for (int at = 0; at < 16; at++)
            {
                short[] levels = new short[16];
                int[] expected = new int[16];
                levels.AsSpan().Fill(1);
                expected.AsSpan().Fill(912);
                (levels[at], expected[at]) = (level, coefficient);
                int[] coefficients = new int[16];
                HevcEncoderSimd.Dequantize(levels, coefficients, 58368, 6);
                Assert.Equal(expected, coefficients);
            }
        });

    [Theory]
    [InlineData(8, 0, 1UL)]
    [InlineData(8, 63, 0x200UL)]
    [InlineData(16, 0, 1UL)]
    [InlineData(16, 100, 0x200UL)]
    [InlineData(32, 1023, 0x8000000000000000UL)]
    [InlineData(32, 28, 0x80UL)]
    public void A_group_counts_when_a_magnitude_exceeds_the_limit(int size, int at, ulong groups) =>
        HevcKernelTraces.AtEveryWidth(() =>
        {
            foreach (short value in (short[])[-32768, 32767, 21, -21])
            {
                short[] coefficients = new short[size * size];
                coefficients.AsSpan().Fill(20);
                coefficients[at] = value;
                Assert.Equal(groups, HevcEncoderSimd.GroupsAbove(coefficients, size, 20));
                coefficients[at] = -20;
                Assert.Equal(0UL, HevcEncoderSimd.GroupsAbove(coefficients, size, 20));
            }
        });

    // 32768 * 26214 is the largest product of a quantiser; its square needs all the precision of a double.
    [Fact]
    public void A_group_is_scaled_to_its_levels_and_distortions() =>
        HevcKernelTraces.AtEveryWidth(() =>
        {
            const int Stride = 8;
            short[] coefficients = new short[(3 * Stride) + 4];
            coefficients.AsSpan().Fill(9999);
            for (int i = 0; i < 16; i++)
                coefficients[((i >> 2) * Stride) + (i & 3)] = 0;
            coefficients[0] = -32768;
            coefficients[3] = 32767;
            coefficients[(2 * Stride) + 1] = 1;
            coefficients[(3 * Stride) + 3] = -2;
            int[] scaled = new int[16];
            int[] rounded = new int[16];
            double[] distortions = new double[16];
            HevcEncoderSimd.ScaleGroup(coefficients, Stride, 26214, 16, 0.5, scaled, rounded, distortions);
            Assert.Equal([858980352, 0, 0, 858954138, 0, 0, 0, 0, 0, 26214, 0, 0, 0, 0, 0, 52428], scaled);
            Assert.Equal([13107, 0, 0, 13107, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1], rounded);
            Assert.Equal(3.6892362256102195E17, distortions[0]);
            Assert.Equal(3.689011055936615E17, distortions[3]);
            Assert.Equal(343586898.0, distortions[9]);
            Assert.Equal(1374347592.0, distortions[15]);
        });

    // One pass of a block whose only input is 40000 or -40000 in the first row: 64 times it, rounded to 7 bits.
    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    public void An_inverse_pass_takes_inputs_wider_than_16_bits(int size) =>
        HevcKernelTraces.AtEveryWidth(() =>
        {
            int[] source = new int[size * size];
            source[1] = 40000;
            source[2] = -40000;
            int[] target = new int[size * size];
            HevcTransformSimd.Pass(source, target, size, 7, short.MinValue, short.MaxValue);
            for (int y = 0; y < size; y++)
            {
                int expected =
                    y == 1 ? 20000
                    : y == 2 ? -20000
                    : 0;
                Assert.False(target.AsSpan(y * size, size).ContainsAnyExcept(expected), $"row {y}");
            }
        });

    // The butterflies of the scalar pass hold for any input; the vector passes must find the wide one wherever it stands.
    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    public void An_inverse_pass_finds_a_wide_input_at_any_position(int size) =>
        HevcKernelTraces.AtEveryWidth(() =>
        {
            int[] source = new int[size * size];
            int[] expected = new int[size * size];
            int[] target = new int[size * size];
            for (int at = 0; at < source.Length; at++)
            {
                Array.Clear(source);
                source[at] = 40000;
                HevcTransformSimd.PassScalar(source, expected, size, 7, short.MinValue, short.MaxValue);
                HevcTransformSimd.Pass(source, target, size, 7, short.MinValue, short.MaxValue);
                Assert.True(target.AsSpan().SequenceEqual(expected), $"position {at}");
            }
        });
}
