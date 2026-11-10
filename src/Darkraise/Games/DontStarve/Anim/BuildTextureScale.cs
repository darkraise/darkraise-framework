namespace Darkraise.Games.DontStarve.Anim;

public sealed record BuildScaleResult(float Scale, string? Reason);

/// <summary>The ratio of page pixels to on-screen units a build's frames were compiled at.</summary>
public static class BuildTextureScale
{
    private const string SpreadReason =
        "This build's frames use different texture scales, so frames cannot be replaced or added.";

    private const double MinPositionWidth = 8;
    private const double Spread = 0.03;

    public static BuildScaleResult Measure(BuildFile build, IReadOnlyList<(int Width, int Height)?> pageSizes)
    {
        var measured = new List<(double PositionWidth, int PixelWidth, double Ratio)>();
        foreach (var symbol in build.Symbols)
        foreach (var frame in symbol.Frames)
        foreach (var q in BuildQuadReader.Read(build, frame, pageSizes, skipUnknownPages: true))
        {
            double width = q.Right - q.Left;
            if (width >= MinPositionWidth && q.PixelWidth >= 1)
                measured.Add((width, q.PixelWidth, q.PixelWidth / width));
        }
        if (measured.Count == 0)
            return new(1f, null);

        var ratios = measured.Select(m => m.Ratio).Order().ToList();
        int mid = ratios.Count / 2;
        double median = ratios.Count % 2 == 1 ? ratios[mid] : (ratios[mid - 1] + ratios[mid]) / 2;

        double lo = double.MinValue,
            hi = double.MaxValue;
        foreach (var (width, pixels, ratio) in measured)
        {
            // The second term allows for the page rectangle having been rounded to whole pixels.
            if (Math.Abs(ratio - median) > Spread + 0.5 / width)
                return new(1f, SpreadReason);
            lo = Math.Max(lo, (pixels - 0.5) / width);
            hi = Math.Min(hi, (pixels + 0.5) / width);
        }
        if (lo >= hi)
        {
            // Quad edges are whole position units, so widths can be a unit off and no scale fits every quad
            // exactly; the lowest scale that clips none pads a column instead of dropping one. The margin keeps
            // the float cast from rounding a quad sitting exactly at lo down a pixel.
            double loSafe = lo + 1e-7;
            return new((float)(Math.Ceiling(loSafe * 10000) / 10000), null);
        }

        double candidate = median >= lo && median < hi ? median : (lo + hi) / 2;
        foreach (int digits in (int[])[2, 4])
        {
            double rounded = Math.Round(candidate, digits, MidpointRounding.AwayFromZero);
            if (rounded >= lo && rounded < hi)
                return new((float)rounded, null);
        }
        return new((float)candidate, null);
    }
}
