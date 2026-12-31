// Origin: https://github.com/gopro/gpr (source/lib/vc5_decoder/inverse.c)
// Version: commit 446c736a38fb14f51343605c0780d347dc602f89, ported to C#.
// Licence: MIT, Copyright 2018 GoPro, Inc. (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Formats.Raw.GoPro;

/// <summary>
/// The inverse filters of the wavelet over one row. Two outputs come from three neighbouring lowpass coefficients and one
/// highpass coefficient; at a border the three nearest ones have other weights.
/// </summary>
internal static class Vc5Filter
{
    private const int Rounding = 4;

    // The most a component's sample may have after a wavelet that is not prescaled.
    private const int Most = (1 << 14) - 1;

    /// <summary>The first two rows: <paramref name="a"/> is the first row of the lowpass band, then the next two.</summary>
    public static void First(
        ReadOnlySpan<short> a,
        ReadOnlySpan<short> b,
        ReadOnlySpan<short> c,
        ReadOnlySpan<short> high,
        Span<short> even,
        Span<short> odd
    )
    {
        for (int x = 0; x < a.Length; x++)
        {
            even[x] = Clamp(Near(a[x], b[x], c[x]) + high[x] >> 1);
            odd[x] = Clamp(Far(a[x], b[x], c[x]) - high[x] >> 1);
        }
    }

    /// <summary>Two rows inside the picture.</summary>
    public static void Middle(
        ReadOnlySpan<short> above,
        ReadOnlySpan<short> center,
        ReadOnlySpan<short> below,
        ReadOnlySpan<short> high,
        Span<short> even,
        Span<short> odd
    )
    {
        above = above[..center.Length];
        below = below[..center.Length];
        high = high[..center.Length];
        even = even[..center.Length];
        odd = odd[..center.Length];
        for (int x = 0; x < center.Length; x++)
        {
            even[x] = Clamp(Inside(above[x], center[x], below[x]) + high[x] >> 1);
            odd[x] = Clamp(Inside(below[x], center[x], above[x]) - high[x] >> 1);
        }
    }

    /// <summary>The last two rows: <paramref name="c"/> is the last row of the lowpass band, after the two before it.</summary>
    public static void Last(
        ReadOnlySpan<short> a,
        ReadOnlySpan<short> b,
        ReadOnlySpan<short> c,
        ReadOnlySpan<short> high,
        Span<short> even,
        Span<short> odd
    )
    {
        for (int x = 0; x < a.Length; x++)
        {
            even[x] = Clamp(Far(c[x], b[x], a[x]) + high[x] >> 1);
            odd[x] = Clamp(Near(c[x], b[x], a[x]) - high[x] >> 1);
        }
    }

    /// <summary>A row of twice the width of <paramref name="low"/>, or of one column less, cut to 14 bits.</summary>
    public static void Widen(ReadOnlySpan<short> low, ReadOnlySpan<short> high, Span<short> output)
    {
        int last = low.Length - 1;
        high = high[..low.Length];
        Span<short> inside = output.Slice(2, 2 * last - 2);
        output[0] = Cut(Near(low[0], low[1], low[2]) + high[0] >> 1);
        output[1] = Cut(Far(low[0], low[1], low[2]) - high[0] >> 1);
        for (int x = 1; x < low.Length - 1; x++)
        {
            int before = low[x - 1];
            int center = low[x];
            int after = low[x + 1];
            inside[2 * x - 2] = Cut(Inside(before, center, after) + high[x] >> 1);
            inside[2 * x - 1] = Cut(Inside(after, center, before) - high[x] >> 1);
        }

        output[2 * last] = Cut(Far(low[last], low[last - 1], low[last - 2]) + high[last] >> 1);
        if (2 * last + 1 < output.Length)
            output[2 * last + 1] = Cut(Near(low[last], low[last - 1], low[last - 2]) - high[last] >> 1);
    }

    /// <summary>
    /// <see cref="Widen"/> for a wavelet whose input the encoder divided by four: its output is not halved but doubled, and cut
    /// to 16 bits.
    /// </summary>
    public static void WidenPrescaled(ReadOnlySpan<short> low, ReadOnlySpan<short> high, Span<short> output)
    {
        int last = low.Length - 1;
        high = high[..low.Length];
        Span<short> inside = output.Slice(2, 2 * last - 2);
        output[0] = Clamp(Near(low[0], low[1], low[2]) + high[0] << 1);
        output[1] = Clamp(Far(low[0], low[1], low[2]) - high[0] << 1);
        for (int x = 1; x < low.Length - 1; x++)
        {
            int before = low[x - 1];
            int center = low[x];
            int after = low[x + 1];
            inside[2 * x - 2] = Clamp(Inside(before, center, after) + high[x] << 1);
            inside[2 * x - 1] = Clamp(Inside(after, center, before) - high[x] << 1);
        }

        output[2 * last] = Clamp(Far(low[last], low[last - 1], low[last - 2]) + high[last] << 1);
        if (2 * last + 1 < output.Length)
            output[2 * last + 1] = Clamp(Near(low[last], low[last - 1], low[last - 2]) - high[last] << 1);
    }

    private static int Inside(int before, int center, int after) => (before - after + Rounding >> 3) + center;

    // The output next to the border, and the one after it.
    private static int Near(int first, int second, int third) => 11 * first - 4 * second + third + Rounding >> 3;

    private static int Far(int first, int second, int third) => 5 * first + 4 * second - third + Rounding >> 3;

    private static short Clamp(int value) => (short)Math.Clamp(value, short.MinValue, short.MaxValue);

    private static short Cut(int value) => (short)Math.Clamp(value, 0, Most);
}
