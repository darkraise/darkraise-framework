namespace Darkraise.Imaging.Adjustments;

/// <summary>The fraction of a frame's pixels clipped at each end of each channel, from its 256-bin histograms.</summary>
public readonly record struct ClippingStats(
    double ShadowR,
    double ShadowG,
    double ShadowB,
    double HighlightR,
    double HighlightG,
    double HighlightB
)
{
    private const int BinCount = 256;

    public static ClippingStats From(
        ReadOnlySpan<int> r,
        ReadOnlySpan<int> g,
        ReadOnlySpan<int> b,
        long pixelCount,
        ClippingLimits limits
    )
    {
        RequireBins(r, nameof(r));
        RequireBins(g, nameof(g));
        RequireBins(b, nameof(b));
        ArgumentOutOfRangeException.ThrowIfNegative(pixelCount);
        if (pixelCount == 0)
            return default;

        return new ClippingStats(
            Fraction(r, 0, limits.Shadow, pixelCount),
            Fraction(g, 0, limits.Shadow, pixelCount),
            Fraction(b, 0, limits.Shadow, pixelCount),
            Fraction(r, limits.Highlight, BinCount - 1, pixelCount),
            Fraction(g, limits.Highlight, BinCount - 1, pixelCount),
            Fraction(b, limits.Highlight, BinCount - 1, pixelCount)
        );
    }

    private static void RequireBins(ReadOnlySpan<int> bins, string name)
    {
        if (bins.Length != BinCount)
            throw new ArgumentException($"A channel histogram has {BinCount} bins; this one has {bins.Length}.", name);
    }

    private static double Fraction(ReadOnlySpan<int> bins, int first, int last, long pixelCount)
    {
        long sum = 0;
        for (int i = first; i <= last; i++)
            sum += bins[i];
        return (double)sum / pixelCount;
    }
}
