using System.Buffers;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// The coarse pass's whole-level filters (spec §3.3, §3.5). Unlike the tile stencils these use running
/// sums and block minima, so their cost does not depend on the radius; they run once over one level,
/// never per tile.
/// </summary>
internal static class CoarseKernels
{
    /// <summary>Mean over a (2r+1)² window, each divided by the count of pixels the window covers.</summary>
    internal static void BoxMean(float[] src, float[] dst, float[] scratch, int w, int h, int r, CoarseTeam? team = null)
    {
        CoarseTeam.For(
            team,
            h,
            (from, to) =>
            {
                var prefix = ArrayPool<double>.Shared.Rent(w + 1);
                try
                {
                    for (int y = from; y < to; y++)
                    {
                        int row = y * w;
                        prefix[0] = 0;
                        for (int x = 0; x < w; x++)
                            prefix[x + 1] = prefix[x] + src[row + x];
                        for (int x = 0; x < w; x++)
                        {
                            int lo = Math.Max(0, x - r),
                                hi = Math.Min(w, x + r + 1);
                            scratch[row + x] = (float)((prefix[hi] - prefix[lo]) / (hi - lo));
                        }
                    }
                }
                finally
                {
                    ArrayPool<double>.Shared.Return(prefix);
                }
            }
        );
        CoarseTeam.For(
            team,
            w,
            (from, to) =>
            {
                var prefix = ArrayPool<double>.Shared.Rent(h + 1);
                try
                {
                    for (int x = from; x < to; x++)
                    {
                        prefix[0] = 0;
                        for (int y = 0; y < h; y++)
                            prefix[y + 1] = prefix[y] + scratch[y * w + x];
                        for (int y = 0; y < h; y++)
                        {
                            int lo = Math.Max(0, y - r),
                                hi = Math.Min(h, y + r + 1);
                            dst[y * w + x] = (float)((prefix[hi] - prefix[lo]) / (hi - lo));
                        }
                    }
                }
                finally
                {
                    ArrayPool<double>.Shared.Return(prefix);
                }
            }
        );
    }

    /// <summary>Minimum over a (2r+1)² window truncated at the borders, separable, by van Herk /
    /// Gil-Werman block minima.</summary>
    internal static void MinFilter(float[] src, float[] dst, float[] scratch, int w, int h, int r, CoarseTeam? team = null)
    {
        int k = 2 * r + 1;
        int longest = Math.Max(w, h);
        int padded = ((longest + 2 * r + k - 1) / k) * k;
        CoarseTeam.For(
            team,
            h,
            (from, to) =>
            {
                var forward = ArrayPool<float>.Shared.Rent(padded);
                var backward = ArrayPool<float>.Shared.Rent(padded);
                try
                {
                    for (int y = from; y < to; y++)
                        MinLine(src.AsSpan(y * w, w), scratch.AsSpan(y * w, w), r, forward, backward);
                }
                finally
                {
                    ArrayPool<float>.Shared.Return(forward);
                    ArrayPool<float>.Shared.Return(backward);
                }
            }
        );
        CoarseTeam.For(
            team,
            w,
            (from, to) =>
            {
                var line = ArrayPool<float>.Shared.Rent(longest);
                var result = ArrayPool<float>.Shared.Rent(longest);
                var forward = ArrayPool<float>.Shared.Rent(padded);
                var backward = ArrayPool<float>.Shared.Rent(padded);
                try
                {
                    for (int x = from; x < to; x++)
                    {
                        for (int y = 0; y < h; y++)
                            line[y] = scratch[y * w + x];
                        MinLine(line.AsSpan(0, h), result.AsSpan(0, h), r, forward, backward);
                        for (int y = 0; y < h; y++)
                            dst[y * w + x] = result[y];
                    }
                }
                finally
                {
                    ArrayPool<float>.Shared.Return(line);
                    ArrayPool<float>.Shared.Return(result);
                    ArrayPool<float>.Shared.Return(forward);
                    ArrayPool<float>.Shared.Return(backward);
                }
            }
        );
    }

    private static float Padded(ReadOnlySpan<float> x, int r, int i) =>
        i >= r && i < r + x.Length ? x[i - r] : float.PositiveInfinity;

    private static void MinLine(ReadOnlySpan<float> x, Span<float> y, int r, float[] forward, float[] backward)
    {
        int n = x.Length,
            k = 2 * r + 1;
        int m = ((n + 2 * r + k - 1) / k) * k;
        for (int i = 0; i < m; i++)
            forward[i] = i % k == 0 ? Padded(x, r, i) : Math.Min(forward[i - 1], Padded(x, r, i));
        for (int i = m - 1; i >= 0; i--)
            backward[i] = i % k == k - 1 ? Padded(x, r, i) : Math.Min(backward[i + 1], Padded(x, r, i));
        for (int j = 0; j < n; j++)
            y[j] = Math.Min(backward[j], forward[j + 2 * r]);
    }

    /// <summary>The mean colour of the pixels whose <paramref name="dark"/> value falls in the top
    /// <paramref name="fraction"/>, found through a 4096-bin histogram (at least one pixel). Pixels are
    /// selected by bin, never by re-deriving a threshold value, so float rounding cannot exclude the
    /// pixel that set the maximum.</summary>
    internal static (float R, float G, float B) BrightestMean(
        float[] dark,
        float[] r,
        float[] g,
        float[] b,
        int count,
        float fraction
    )
    {
        const int Bins = 4096;
        float max = 0f;
        for (int i = 0; i < count; i++)
            if (dark[i] > max)
                max = dark[i];
        int threshold = 0;
        if (max > 0f)
        {
            var histogram = new int[Bins];
            for (int i = 0; i < count; i++)
                histogram[BinOf(dark[i], max)]++;
            int target = Math.Max(1, (int)(count * fraction));
            int seen = 0;
            for (threshold = Bins - 1; threshold > 0; threshold--)
            {
                seen += histogram[threshold];
                if (seen >= target)
                    break;
            }
        }
        double sr = 0,
            sg = 0,
            sb = 0;
        int taken = 0;
        for (int i = 0; i < count; i++)
        {
            if (max > 0f && BinOf(dark[i], max) < threshold)
                continue;
            sr += r[i];
            sg += g[i];
            sb += b[i];
            taken++;
        }
        return ((float)(sr / taken), (float)(sg / taken), (float)(sb / taken));

        static int BinOf(float v, float max) => Math.Clamp((int)(v / max * (Bins - 1)), 0, Bins - 1);
    }

    /// <summary>
    /// The guided filter's coefficients (He, Sun and Tang 2013): box means over radius
    /// <paramref name="r"/> give <c>a = cov(I, p) / (var(I) + ε)</c> and <c>b = mean(p) − a·mean(I)</c>,
    /// and <paramref name="aBar"/>, <paramref name="bBar"/> receive their box means. The fast guided
    /// filter (He and Sun 2015) evaluates <c>ā·I + b̄</c> with a finer guide.
    /// </summary>
    internal static void GuidedCoefficients(
        float[] guide,
        float[] input,
        int w,
        int h,
        int r,
        float eps,
        float[] aBar,
        float[] bBar,
        PlanePool pool,
        CoarseTeam? team = null
    )
    {
        int n = w * h;
        using var meanIPlane = pool.Rent(w, h);
        using var meanPPlane = pool.Rent(w, h);
        using var corrIPPlane = pool.Rent(w, h);
        using var corrIIPlane = pool.Rent(w, h);
        using var tmpPlane = pool.Rent(w, h);
        using var scratchPlane = pool.Rent(w, h);
        float[] meanI = meanIPlane.Data,
            meanP = meanPPlane.Data,
            corrIP = corrIPPlane.Data,
            corrII = corrIIPlane.Data,
            tmp = tmpPlane.Data,
            scratch = scratchPlane.Data;

        BoxMean(guide, meanI, scratch, w, h, r, team);
        BoxMean(input, meanP, scratch, w, h, r, team);
        CoarseTeam.For(
            team,
            n,
            (from, to) =>
            {
                for (int i = from; i < to; i++)
                    tmp[i] = guide[i] * input[i];
            }
        );
        BoxMean(tmp, corrIP, scratch, w, h, r, team);
        CoarseTeam.For(
            team,
            n,
            (from, to) =>
            {
                for (int i = from; i < to; i++)
                    tmp[i] = guide[i] * guide[i];
            }
        );
        BoxMean(tmp, corrII, scratch, w, h, r, team);

        // corrIP and corrII are reused for a and b once their own values are consumed.
        CoarseTeam.For(
            team,
            n,
            (from, to) =>
            {
                for (int i = from; i < to; i++)
                {
                    float variance = corrII[i] - meanI[i] * meanI[i];
                    float covariance = corrIP[i] - meanI[i] * meanP[i];
                    float a = covariance / (variance + eps);
                    corrIP[i] = a;
                    corrII[i] = meanP[i] - a * meanI[i];
                }
            }
        );
        BoxMean(corrIP, aBar, scratch, w, h, r, team);
        BoxMean(corrII, bBar, scratch, w, h, r, team);
    }
}
