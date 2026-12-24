using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

public sealed class ComponentTransformTests
{
    // Three 256-bit vectors, one of 128 bits and one sample alone.
    private const int Count = 29;

    private static readonly SimdWidth[] Widths = [SimdWidth.Scalar, SimdWidth.V128, SimdWidth.V256];

    // Red, green and blue beside Y = floor((R + 2G + B) / 4), U = B - G and V = R - G.
    [Fact]
    public void The_reversible_transform_works_both_ways()
    {
        int[] red = [16, 9, 2, -1, 255];
        int[] green = [10, 13, 0, -1, 0];
        int[] blue = [7, 8, 1, -2, 255];
        int[] y = [10, 10, 0, -2, 127];
        int[] u = [-3, -5, 1, -1, 255];
        int[] v = [6, -4, 2, 0, 255];

        foreach (SimdWidth width in Widths)
        {
            (int[] a, int[] b, int[] c) = (Repeat(red), Repeat(green), Repeat(blue));
            ComponentTransform.ForwardReversible(a, b, c, width);
            Assert.Equal(Repeat(y), a);
            Assert.Equal(Repeat(u), b);
            Assert.Equal(Repeat(v), c);

            ComponentTransform.InverseReversible(a, b, c, width);
            Assert.Equal(Repeat(red), a);
            Assert.Equal(Repeat(green), b);
            Assert.Equal(Repeat(blue), c);
        }
    }

    [Fact]
    public void The_reversible_transform_wraps_on_overflow()
    {
        foreach (SimdWidth width in Widths)
        {
            (int[] a, int[] b, int[] c) = (Repeat(int.MaxValue), Repeat(int.MaxValue), Repeat(int.MaxValue));
            ComponentTransform.InverseReversible(a, b, c, width);

            Assert.Equal(Repeat(-1), a);
            Assert.Equal(Repeat(int.MinValue), b);
            Assert.Equal(Repeat(-1), c);
        }
    }

    // What opj_mct_decode_real and opj_mct_encode_real give; a fused multiply-add would change every value.
    [Fact]
    public void The_irreversible_transform_rounds_after_each_operation()
    {
        float[] first = [-91.6499939f, -192.399994f, -135.589996f];
        float[] second = [-104.440002f, 90.7200012f, 74.2699966f];
        float[] third = [62.3699989f, 129.360001f, -137.619995f];

        foreach (SimdWidth width in Widths)
        {
            (float[] a, float[] b, float[] c) = (Repeat(first), Repeat(second), Repeat(third));
            ComponentTransform.InverseIrreversible(a, b, c, width);
            Assert.Equal(Repeat(-4.20726013f, -11.0372772f, -328.533203f), a);
            Assert.Equal(Repeat(-100.249969f, -316.00061f, -62.8685837f), b);
            Assert.Equal(Repeat(-276.717651f, -31.6441498f, -3.98356628f), c);

            (a, b, c) = (Repeat(first), Repeat(second), Repeat(third));
            ComponentTransform.ForwardIrreversible(a, b, c, width);
            Assert.Equal(Repeat(-81.5994415f, 10.4720879f, -12.6335993f), a);
            Assert.Equal(Repeat(81.2477264f, 67.0955963f, -70.5318604f), b);
            Assert.Equal(Repeat(-7.16831589f, -144.701828f, -87.7012177f), c);
        }
    }

    [Theory]
    [InlineData(1, false, new[] { -1, 0, 1 }, new[] { 0, 1, 1 })]
    [InlineData(8, false, new[] { -200, -128, 0, 127, 128 }, new[] { 0, 0, 128, 255, 255 })]
    [InlineData(8, true, new[] { -200, -128, 5, 127, 200 }, new[] { -128, -128, 5, 127, 127 })]
    [InlineData(16, false, new[] { -32768, 32767, 70000 }, new[] { 0, 65535, 65535 })]
    [InlineData(31, false, new[] { -1073741824, 0, 1073741823 }, new[] { 0, 1073741824, 2147483647 })]
    public void Samples_are_shifted_and_held_to_their_range(int precision, bool isSigned, int[] coefficients, int[] samples)
    {
        foreach (SimdWidth width in Widths)
        {
            int[] values = Repeat(coefficients);
            ComponentTransform.ShiftToSamples(values, Component(precision, isSigned), width);

            Assert.Equal(Repeat(samples), values);
        }
    }

    // Halves go to the even neighbour before the shift.
    [Theory]
    [InlineData(
        8,
        false,
        new[] { -127.5f, -126.5f, -1.5f, -0.5f, 0.5f, 1.5f, 2.5f, 126.5f, 127.5f },
        new[] { 0, 2, 126, 128, 128, 130, 130, 254, 255 }
    )]
    [InlineData(8, true, new[] { -128.6f, -2.5f, 0.49999997f, 3.5f, 127.6f }, new[] { -128, -2, 0, 4, 127 })]
    [InlineData(
        8,
        false,
        new[] { float.NaN, float.NegativeInfinity, -1e30f, -2147483648f, 2147483648f, 1e30f, float.PositiveInfinity },
        new[] { 0, 0, 0, 0, 255, 255, 255 }
    )]
    [InlineData(8, true, new[] { float.NaN, -3e9f, 3e9f }, new[] { -128, -128, 127 })]
    [InlineData(
        31,
        false,
        new[] { float.NaN, -1073741824f, 1073741760f, 1073741824f, 2147483520f },
        new[] { 0, 0, 2147483584, 2147483647, 2147483647 }
    )]
    public void Floats_are_rounded_half_to_even_and_held_to_their_range(
        int precision,
        bool isSigned,
        float[] coefficients,
        int[] samples
    )
    {
        foreach (SimdWidth width in Widths)
        {
            int[] apart = new int[Count];
            ComponentTransform.RoundToSamples(Repeat(coefficients), apart, Component(precision, isSigned), width);
            Assert.Equal(Repeat(samples), apart);

            float[] shared = Repeat(coefficients);
            Span<int> inPlace = MemoryMarshal.Cast<float, int>(shared.AsSpan());
            ComponentTransform.RoundToSamples(shared, inPlace, Component(precision, isSigned), width);
            Assert.Equal(Repeat(samples), inPlace);
        }
    }

    [Fact]
    public void An_encode_shifts_unsigned_samples_only()
    {
        foreach (SimdWidth width in Widths)
        {
            int[] shifted = Repeat(0, 128, 255);
            int[] centred = Repeat(-128, 0, 127);
            ComponentTransform.ShiftFromSamples(shifted, Component(8, isSigned: false), width);
            ComponentTransform.ShiftFromSamples(centred, Component(8, isSigned: true), width);

            Assert.Equal(Repeat(-128, 0, 127), shifted);
            Assert.Equal(Repeat(-128, 0, 127), centred);
        }
    }

    [Fact]
    public void The_norms_are_those_of_the_reference()
    {
        Assert.Equal([1.732, .8292, .8292], Enumerable.Range(0, 3).Select(i => ComponentTransform.Norm(reversible: true, i)));
        Assert.Equal([1.732, 1.805, 1.573], Enumerable.Range(0, 3).Select(i => ComponentTransform.Norm(reversible: false, i)));
    }

    // The QCD segments of opj_compress -I -n 6, -I -n 2 and -n 3 on an 8-bit and a 12-bit gray picture.
    [Fact]
    public void The_steps_are_those_the_reference_writes()
    {
        int[] mantissas = [1824, 1776, 1776, 1728, 1792, 1792, 1760, 1872, 1872, 1896, 5, 5, 71, 2003, 2003, 1890];
        int[] exponents = [14, 14, 14, 14, 13, 13, 13, 12, 12, 12, 10, 10, 10, 10, 10, 10];

        Assert.Equal(
            exponents.Zip(mantissas, (exponent, mantissa) => new QuantizationStep(exponent, mantissa)),
            ComponentTransform.Steps(5, 8, reversible: false)
        );
        Assert.Equal(
            exponents.Zip(mantissas, (exponent, mantissa) => new QuantizationStep(exponent + 4, mantissa)),
            ComponentTransform.Steps(5, 12, reversible: false)
        );
        Assert.Equal(
            [new(9, 36), new(10, 2003), new(10, 2003), new(10, 1890)],
            ComponentTransform.Steps(1, 8, reversible: false)
        );
        Assert.Equal(
            new[] { 8, 9, 9, 10, 9, 9, 10 }.Select(exponent => new QuantizationStep(exponent, 0)),
            ComponentTransform.Steps(2, 8, reversible: true)
        );
    }

    private static CodestreamComponent Component(int precision, bool isSigned) => new(1, 1, precision, isSigned);

    private static T[] Repeat<T>(params T[] values) => [.. Enumerable.Range(0, Count).Select(i => values[i % values.Length])];
}
