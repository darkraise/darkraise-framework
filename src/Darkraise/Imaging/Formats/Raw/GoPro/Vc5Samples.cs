// Origin: https://github.com/gopro/gpr (source/lib/vc5_decoder/raw.c; vc5_common/logcurve.c)
// Version: commit 446c736a38fb14f51343605c0780d347dc602f89, ported to C#.
// Licence: MIT, Copyright 2018 GoPro, Inc. (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Formats.Raw.GoPro;

/// <summary>Turns components into the samples of a mosaic: the sums, then the encoder's logarithmic curve undone.</summary>
/// <param name="isRedFirst">Whether the mosaic is red, green, green, blue, and not green, blue, red, green.</param>
/// <param name="bits">The bits of a sample.</param>
internal sealed class Vc5Samples(bool isRedFirst, int bits)
{
    /// <summary>The bits of a component.</summary>
    public const int ComponentBits = 12;

    private const int Middle = 1 << (ComponentBits - 1);
    private const int Most = (1 << ComponentBits) - 1;

    private static readonly ushort[] s_curve = CreateCurve();

    private readonly ushort[] _curve = [.. s_curve.Select(value => (ushort)(value >> (16 - bits)))];

    /// <summary>Two rows of the mosaic from one row of each component, of half their width.</summary>
    public void Convert(
        ReadOnlySpan<ushort> green,
        ReadOnlySpan<ushort> red,
        ReadOnlySpan<ushort> blue,
        ReadOnlySpan<ushort> difference,
        Span<ushort> upper,
        Span<ushort> lower
    )
    {
        ReadOnlySpan<ushort> curve = _curve;
        red = red[..green.Length];
        blue = blue[..green.Length];
        difference = difference[..green.Length];
        for (int x = 0; x < green.Length; x++)
        {
            int mean = green[x];
            int half = difference[x] - Middle;
            ushort redSample = curve[Cut(2 * (red[x] - Middle) + mean)];
            ushort blueSample = curve[Cut(2 * (blue[x] - Middle) + mean)];
            ushort firstGreen = curve[Cut(mean + half)];
            ushort secondGreen = curve[Cut(mean - half)];
            Span<ushort> top = upper.Slice(2 * x, 2);
            Span<ushort> bottom = lower.Slice(2 * x, 2);
            (top[0], top[1]) = isRedFirst ? (redSample, firstGreen) : (firstGreen, blueSample);
            (bottom[0], bottom[1]) = isRedFirst ? (secondGreen, blueSample) : (redSample, secondGreen);
        }
    }

    private static int Cut(int value) => Math.Clamp(value, 0, Most);

    // The origin goes through a float before it drops the fraction. No value is so near a whole number that the last bits of
    // Pow, which differ between systems, could change it.
    private static ushort[] CreateCurve()
    {
        ushort[] curve = new ushort[Most + 1];
        for (int i = 0; i < curve.Length; i++)
            curve[i] = (ushort)(float)(ushort.MaxValue * (Math.Pow(113, (double)i / Most) - 1) / 112);
        return curve;
    }
}
