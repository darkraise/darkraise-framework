// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/mct.c, src/lib/openjp2/tcd.c, src/lib/openjp2/dwt.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// The multiple component transforms of ITU-T T.800 Annex G, level shifting and the encoder's quantiser steps. Spans of
// one call have one length; every method works in place. Every width gives the same bits: integers wrap, and floats are
// multiplied and added in two roundings, never fused. width: the vectors to use, the processor's best where none is
// given.
internal static class ComponentTransform
{
    private const float RedFromV = 1.402f;
    private const float GreenFromU = 0.34413f;
    private const float GreenFromV = 0.71414f;
    private const float BlueFromU = 1.772f;

    private const float YFromRed = 0.299f;
    private const float YFromGreen = 0.587f;
    private const float YFromBlue = 0.114f;
    private const float UFromRed = -0.16875f;
    private const float UFromGreen = -0.331260f;
    private const float UFromBlue = 0.5f;
    private const float VFromRed = 0.5f;
    private const float VFromGreen = -0.41869f;
    private const float VFromBlue = -0.08131f;

    // The largest float below 2^31, so that a value held to it converts to an int.
    private const float LargestInt = 2147483520f;

    private static ReadOnlySpan<double> ReversibleNorms => [1.732, .8292, .8292];

    private static ReadOnlySpan<double> IrreversibleNorms => [1.732, 1.805, 1.573];

    internal static void InverseReversible(Span<int> y, Span<int> u, Span<int> v) =>
        InverseReversible(y, u, v, SimdSupport.Detected);

    internal static void InverseReversible(Span<int> y, Span<int> u, Span<int> v, SimdWidth width)
    {
        int count = y.Length;
        ref int c0 = ref MemoryMarshal.GetReference(y);
        ref int c1 = ref MemoryMarshal.GetReference(u[..count]);
        ref int c2 = ref MemoryMarshal.GetReference(v[..count]);
        int i = 0;
        if (width == SimdWidth.V256)
        {
            for (; i <= count - Vector256<int>.Count; i += Vector256<int>.Count)
            {
                Vector256<int> blue = Vector256.LoadUnsafe(ref c1, (nuint)i);
                Vector256<int> red = Vector256.LoadUnsafe(ref c2, (nuint)i);
                Vector256<int> green = Vector256.LoadUnsafe(ref c0, (nuint)i) - ((blue + red) >> 2);
                (red + green).StoreUnsafe(ref c0, (nuint)i);
                green.StoreUnsafe(ref c1, (nuint)i);
                (blue + green).StoreUnsafe(ref c2, (nuint)i);
            }
        }

        if (width != SimdWidth.Scalar)
        {
            for (; i <= count - Vector128<int>.Count; i += Vector128<int>.Count)
            {
                Vector128<int> blue = Vector128.LoadUnsafe(ref c1, (nuint)i);
                Vector128<int> red = Vector128.LoadUnsafe(ref c2, (nuint)i);
                Vector128<int> green = Vector128.LoadUnsafe(ref c0, (nuint)i) - ((blue + red) >> 2);
                (red + green).StoreUnsafe(ref c0, (nuint)i);
                green.StoreUnsafe(ref c1, (nuint)i);
                (blue + green).StoreUnsafe(ref c2, (nuint)i);
            }
        }

        for (; i < count; i++)
        {
            int blue = Unsafe.Add(ref c1, i);
            int red = Unsafe.Add(ref c2, i);
            int green = Unsafe.Add(ref c0, i) - ((blue + red) >> 2);
            Unsafe.Add(ref c0, i) = red + green;
            Unsafe.Add(ref c1, i) = green;
            Unsafe.Add(ref c2, i) = blue + green;
        }
    }

    internal static void InverseIrreversible(Span<float> y, Span<float> u, Span<float> v) =>
        InverseIrreversible(y, u, v, SimdSupport.Detected);

    internal static void InverseIrreversible(Span<float> y, Span<float> u, Span<float> v, SimdWidth width)
    {
        int count = y.Length;
        ref float c0 = ref MemoryMarshal.GetReference(y);
        ref float c1 = ref MemoryMarshal.GetReference(u[..count]);
        ref float c2 = ref MemoryMarshal.GetReference(v[..count]);
        int i = 0;
        if (width == SimdWidth.V256)
        {
            for (; i <= count - Vector256<float>.Count; i += Vector256<float>.Count)
            {
                Vector256<float> luma = Vector256.LoadUnsafe(ref c0, (nuint)i);
                Vector256<float> blue = Vector256.LoadUnsafe(ref c1, (nuint)i);
                Vector256<float> red = Vector256.LoadUnsafe(ref c2, (nuint)i);
                (luma + (red * RedFromV)).StoreUnsafe(ref c0, (nuint)i);
                (luma - (blue * GreenFromU) - (red * GreenFromV)).StoreUnsafe(ref c1, (nuint)i);
                (luma + (blue * BlueFromU)).StoreUnsafe(ref c2, (nuint)i);
            }
        }

        if (width != SimdWidth.Scalar)
        {
            for (; i <= count - Vector128<float>.Count; i += Vector128<float>.Count)
            {
                Vector128<float> luma = Vector128.LoadUnsafe(ref c0, (nuint)i);
                Vector128<float> blue = Vector128.LoadUnsafe(ref c1, (nuint)i);
                Vector128<float> red = Vector128.LoadUnsafe(ref c2, (nuint)i);
                (luma + (red * RedFromV)).StoreUnsafe(ref c0, (nuint)i);
                (luma - (blue * GreenFromU) - (red * GreenFromV)).StoreUnsafe(ref c1, (nuint)i);
                (luma + (blue * BlueFromU)).StoreUnsafe(ref c2, (nuint)i);
            }
        }

        for (; i < count; i++)
        {
            float luma = Unsafe.Add(ref c0, i);
            float blue = Unsafe.Add(ref c1, i);
            float red = Unsafe.Add(ref c2, i);
            Unsafe.Add(ref c0, i) = luma + (red * RedFromV);
            Unsafe.Add(ref c1, i) = luma - (blue * GreenFromU) - (red * GreenFromV);
            Unsafe.Add(ref c2, i) = luma + (blue * BlueFromU);
        }
    }

    internal static void ForwardReversible(Span<int> r, Span<int> g, Span<int> b) =>
        ForwardReversible(r, g, b, SimdSupport.Detected);

    internal static void ForwardReversible(Span<int> r, Span<int> g, Span<int> b, SimdWidth width)
    {
        int count = r.Length;
        ref int c0 = ref MemoryMarshal.GetReference(r);
        ref int c1 = ref MemoryMarshal.GetReference(g[..count]);
        ref int c2 = ref MemoryMarshal.GetReference(b[..count]);
        int i = 0;
        if (width == SimdWidth.V256)
        {
            for (; i <= count - Vector256<int>.Count; i += Vector256<int>.Count)
            {
                Vector256<int> red = Vector256.LoadUnsafe(ref c0, (nuint)i);
                Vector256<int> green = Vector256.LoadUnsafe(ref c1, (nuint)i);
                Vector256<int> blue = Vector256.LoadUnsafe(ref c2, (nuint)i);
                ((red + green + green + blue) >> 2).StoreUnsafe(ref c0, (nuint)i);
                (blue - green).StoreUnsafe(ref c1, (nuint)i);
                (red - green).StoreUnsafe(ref c2, (nuint)i);
            }
        }

        if (width != SimdWidth.Scalar)
        {
            for (; i <= count - Vector128<int>.Count; i += Vector128<int>.Count)
            {
                Vector128<int> red = Vector128.LoadUnsafe(ref c0, (nuint)i);
                Vector128<int> green = Vector128.LoadUnsafe(ref c1, (nuint)i);
                Vector128<int> blue = Vector128.LoadUnsafe(ref c2, (nuint)i);
                ((red + green + green + blue) >> 2).StoreUnsafe(ref c0, (nuint)i);
                (blue - green).StoreUnsafe(ref c1, (nuint)i);
                (red - green).StoreUnsafe(ref c2, (nuint)i);
            }
        }

        for (; i < count; i++)
        {
            int red = Unsafe.Add(ref c0, i);
            int green = Unsafe.Add(ref c1, i);
            int blue = Unsafe.Add(ref c2, i);
            Unsafe.Add(ref c0, i) = (red + green + green + blue) >> 2;
            Unsafe.Add(ref c1, i) = blue - green;
            Unsafe.Add(ref c2, i) = red - green;
        }
    }

    internal static void ForwardIrreversible(Span<float> r, Span<float> g, Span<float> b) =>
        ForwardIrreversible(r, g, b, SimdSupport.Detected);

    internal static void ForwardIrreversible(Span<float> r, Span<float> g, Span<float> b, SimdWidth width)
    {
        int count = r.Length;
        ref float c0 = ref MemoryMarshal.GetReference(r);
        ref float c1 = ref MemoryMarshal.GetReference(g[..count]);
        ref float c2 = ref MemoryMarshal.GetReference(b[..count]);
        int i = 0;
        if (width == SimdWidth.V256)
        {
            for (; i <= count - Vector256<float>.Count; i += Vector256<float>.Count)
            {
                Vector256<float> red = Vector256.LoadUnsafe(ref c0, (nuint)i);
                Vector256<float> green = Vector256.LoadUnsafe(ref c1, (nuint)i);
                Vector256<float> blue = Vector256.LoadUnsafe(ref c2, (nuint)i);
                ((red * YFromRed) + (green * YFromGreen) + (blue * YFromBlue)).StoreUnsafe(ref c0, (nuint)i);
                ((red * UFromRed) + (green * UFromGreen) + (blue * UFromBlue)).StoreUnsafe(ref c1, (nuint)i);
                ((red * VFromRed) + (green * VFromGreen) + (blue * VFromBlue)).StoreUnsafe(ref c2, (nuint)i);
            }
        }

        if (width != SimdWidth.Scalar)
        {
            for (; i <= count - Vector128<float>.Count; i += Vector128<float>.Count)
            {
                Vector128<float> red = Vector128.LoadUnsafe(ref c0, (nuint)i);
                Vector128<float> green = Vector128.LoadUnsafe(ref c1, (nuint)i);
                Vector128<float> blue = Vector128.LoadUnsafe(ref c2, (nuint)i);
                ((red * YFromRed) + (green * YFromGreen) + (blue * YFromBlue)).StoreUnsafe(ref c0, (nuint)i);
                ((red * UFromRed) + (green * UFromGreen) + (blue * UFromBlue)).StoreUnsafe(ref c1, (nuint)i);
                ((red * VFromRed) + (green * VFromGreen) + (blue * VFromBlue)).StoreUnsafe(ref c2, (nuint)i);
            }
        }

        for (; i < count; i++)
        {
            float red = Unsafe.Add(ref c0, i);
            float green = Unsafe.Add(ref c1, i);
            float blue = Unsafe.Add(ref c2, i);
            Unsafe.Add(ref c0, i) = (red * YFromRed) + (green * YFromGreen) + (blue * YFromBlue);
            Unsafe.Add(ref c1, i) = (red * UFromRed) + (green * UFromGreen) + (blue * UFromBlue);
            Unsafe.Add(ref c2, i) = (red * VFromRed) + (green * VFromGreen) + (blue * VFromBlue);
        }
    }

    // The norm of component 0, 1 or 2 of the transform (opj_mct_getnorm, opj_mct_getnorm_real).
    internal static double Norm(bool reversible, int component) => (reversible ? ReversibleNorms : IrreversibleNorms)[component];

    // Coefficients to samples: adds 2^(precision-1) to an unsigned component's and clamps to the component's range.
    internal static void ShiftToSamples(Span<int> samples, in CodestreamComponent component) =>
        ShiftToSamples(samples, component, SimdSupport.Detected);

    internal static void ShiftToSamples(Span<int> samples, in CodestreamComponent component, SimdWidth width)
    {
        (int shift, int lowest, int highest) = Range(component);
        int count = samples.Length;
        ref int values = ref MemoryMarshal.GetReference(samples);
        int i = 0;
        if (width == SimdWidth.V256)
        {
            Vector256<int> shifts = Vector256.Create(shift);
            Vector256<int> floor = Vector256.Create(lowest);
            Vector256<int> ceiling = Vector256.Create(highest);
            for (; i <= count - Vector256<int>.Count; i += Vector256<int>.Count)
                Vector256
                    .Clamp(Vector256.LoadUnsafe(ref values, (nuint)i) + shifts, floor, ceiling)
                    .StoreUnsafe(ref values, (nuint)i);
        }

        if (width != SimdWidth.Scalar)
        {
            Vector128<int> shifts = Vector128.Create(shift);
            Vector128<int> floor = Vector128.Create(lowest);
            Vector128<int> ceiling = Vector128.Create(highest);
            for (; i <= count - Vector128<int>.Count; i += Vector128<int>.Count)
                Vector128
                    .Clamp(Vector128.LoadUnsafe(ref values, (nuint)i) + shifts, floor, ceiling)
                    .StoreUnsafe(ref values, (nuint)i);
        }

        for (; i < count; i++)
            Unsafe.Add(ref values, i) = Math.Clamp(Unsafe.Add(ref values, i) + shift, lowest, highest);
    }

    // The same from floats, rounded half to even before the shift; a value past the range of int is clamped, and a NaN
    // becomes the range's lowest value. coefficients may be samples' own memory.
    internal static void RoundToSamples(ReadOnlySpan<float> coefficients, Span<int> samples, in CodestreamComponent component) =>
        RoundToSamples(coefficients, samples, component, SimdSupport.Detected);

    // The clamp stands before the shift, so that the sum always fits an int.
    internal static void RoundToSamples(
        ReadOnlySpan<float> coefficients,
        Span<int> samples,
        in CodestreamComponent component,
        SimdWidth width
    )
    {
        (int shift, int lowest, int highest) = Range(component);
        lowest -= shift;
        highest -= shift;
        int count = samples.Length;
        ref float from = ref MemoryMarshal.GetReference(coefficients[..count]);
        ref int to = ref MemoryMarshal.GetReference(samples);
        int i = 0;
        if (width == SimdWidth.V256)
        {
            Vector256<int> shifts = Vector256.Create(shift);
            Vector256<int> floor = Vector256.Create(lowest);
            Vector256<int> ceiling = Vector256.Create(highest);
            Vector256<float> smallest = Vector256.Create((float)int.MinValue);
            Vector256<float> largest = Vector256.Create(LargestInt);
            for (; i <= count - Vector256<float>.Count; i += Vector256<float>.Count)
            {
                Vector256<float> value = Vector256.LoadUnsafe(ref from, (nuint)i);
                // False for a NaN, which so becomes the smallest value.
                value = Vector256.ConditionalSelect(Vector256.GreaterThan(value, smallest), value, smallest);
                value = Vector256.Round(Vector256.MinNative(value, largest));
                (Vector256.Clamp(Vector256.ConvertToInt32Native(value), floor, ceiling) + shifts).StoreUnsafe(ref to, (nuint)i);
            }
        }

        if (width != SimdWidth.Scalar)
        {
            Vector128<int> shifts = Vector128.Create(shift);
            Vector128<int> floor = Vector128.Create(lowest);
            Vector128<int> ceiling = Vector128.Create(highest);
            Vector128<float> smallest = Vector128.Create((float)int.MinValue);
            Vector128<float> largest = Vector128.Create(LargestInt);
            for (; i <= count - Vector128<float>.Count; i += Vector128<float>.Count)
            {
                Vector128<float> value = Vector128.LoadUnsafe(ref from, (nuint)i);
                value = Vector128.ConditionalSelect(Vector128.GreaterThan(value, smallest), value, smallest);
                value = Vector128.Round(Vector128.MinNative(value, largest));
                (Vector128.Clamp(Vector128.ConvertToInt32Native(value), floor, ceiling) + shifts).StoreUnsafe(ref to, (nuint)i);
            }
        }

        for (; i < count; i++)
        {
            float value = Unsafe.Add(ref from, i);
            value = value > int.MinValue ? value : int.MinValue;
            int rounded = (int)MathF.Round(value < LargestInt ? value : LargestInt);
            Unsafe.Add(ref to, i) = Math.Clamp(rounded, lowest, highest) + shift;
        }
    }

    // Samples to coefficients for an encode: subtracts the unsigned component's 2^(precision-1).
    internal static void ShiftFromSamples(Span<int> samples, in CodestreamComponent component) =>
        ShiftFromSamples(samples, component, SimdSupport.Detected);

    internal static void ShiftFromSamples(Span<int> samples, in CodestreamComponent component, SimdWidth width)
    {
        int shift = Range(component).Shift;
        int count = samples.Length;
        ref int values = ref MemoryMarshal.GetReference(samples);
        int i = 0;
        if (width == SimdWidth.V256)
        {
            Vector256<int> shifts = Vector256.Create(shift);
            for (; i <= count - Vector256<int>.Count; i += Vector256<int>.Count)
                (Vector256.LoadUnsafe(ref values, (nuint)i) - shifts).StoreUnsafe(ref values, (nuint)i);
        }

        if (width != SimdWidth.Scalar)
        {
            Vector128<int> shifts = Vector128.Create(shift);
            for (; i <= count - Vector128<int>.Count; i += Vector128<int>.Count)
                (Vector128.LoadUnsafe(ref values, (nuint)i) - shifts).StoreUnsafe(ref values, (nuint)i);
        }

        for (; i < count; i++)
            Unsafe.Add(ref values, i) -= shift;
    }

    // The steps OpenJPEG gives each band (opj_dwt_calc_explicit_stepsizes), 3 * levels + 1 of them. reversible: a step
    // of exponent precision + the band's gain and mantissa 0.
    internal static QuantizationStep[] Steps(int levels, int precision, bool reversible)
    {
        var steps = new QuantizationStep[(3 * levels) + 1];
        for (int band = 0; band < steps.Length; band++)
        {
            int resolution = (band + 2) / 3;
            var orientation = band == 0 ? BandOrientation.LowLow : (BandOrientation)(((band - 1) % 3) + 1);
            int gain = 0;
            double step = 1.0;
            if (reversible)
                gain = BitOperations.PopCount((uint)orientation);
            else
                step = 1.0 / Wavelet.Norm(reversible: false, levels - resolution, orientation);

            // The step in units of 2^-13, as a power of two and the 11 bits after its leading one.
            int units = (int)Math.Floor(step * 8192.0);
            int power = BitOperations.Log2((uint)units);
            int mantissa = (power > 11 ? units >> (power - 11) : units << (11 - power)) & 0x7ff;
            steps[band] = new QuantizationStep(precision + gain - (power - 13), mantissa);
        }

        return steps;
    }

    private static (int Shift, int Lowest, int Highest) Range(in CodestreamComponent component)
    {
        int half = 1 << (component.Precision - 1);
        return component.Signed ? (0, -half, half - 1) : (half, 0, half - 1 + half);
    }
}
