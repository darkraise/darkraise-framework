namespace Darkraise.Imaging.Develop;

/// <summary>
/// The large-radius half of the spatial stage (spec §3.3, D103), run once per <see cref="CoarseKey"/> over
/// the whole pixels of the coarse level: <c>Front</c>, then dehaze's haze colour and transmission
/// coefficients and dehaze applied, then clarity's self-guided coefficients over the dehazed image.
/// </summary>
internal static class CoarsePass
{
    internal const float HazeFraction = 0.001f;
    internal const float TransmissionEpsilon = 1e-3f;
    internal const float ClarityEpsilon = 0.10f;

    internal static CoarseResult Build(
        CompiledDevelopPlan plan,
        IDevelopLevelSource source,
        PlanePool pool,
        CancellationToken ct
    )
    {
        var s = plan.Spatial;
        int level = CoarseLevel.For(source.Size);
        int w = Math.Max(1, source.Size.Width >> level),
            h = Math.Max(1, source.Size.Height >> level),
            n = w * h;
        // ρ for the dark channel and the clarity radius alike: 1/100 of the long edge (spec §3.5, §3.6).
        int scale = Math.Max(2, (int)MathF.Round(Math.Max(w, h) / 100f));

        using var rPlane = pool.Rent(w, h);
        using var gPlane = pool.Rent(w, h);
        using var bPlane = pool.Rent(w, h);
        using (var pixels = new LevelPixels(source, level, ct))
            pixels.ReadFront(plan, 0, 0, rPlane, gPlane, bPlane);
        float[] r = rPlane.Data,
            g = gPlane.Data,
            b = bPlane.Data;

        CoefficientMap? dehaze = null;
        (float R, float G, float B) haze = (0f, 0f, 0f);
        if (s.Dehaze != 0)
        {
            ct.ThrowIfCancellationRequested();
            using var minPlane = pool.Rent(w, h);
            using var darkPlane = pool.Rent(w, h);
            using var scratch = pool.Rent(w, h);
            using var guidePlane = pool.Rent(w, h);
            float[] min = minPlane.Data,
                dark = darkPlane.Data,
                guide = guidePlane.Data;

            for (int i = 0; i < n; i++)
                min[i] = Math.Min(r[i], Math.Min(g[i], b[i]));
            CoarseKernels.MinFilter(min, dark, scratch.Data, w, h, scale);
            haze = CoarseKernels.BrightestMean(dark, r, g, b, n, HazeFraction);

            float ar = Math.Max(haze.R, 1e-4f),
                ag = Math.Max(haze.G, 1e-4f),
                ab = Math.Max(haze.B, 1e-4f);
            for (int i = 0; i < n; i++)
                min[i] = Math.Min(r[i] / ar, Math.Min(g[i] / ag, b[i] / ab));
            CoarseKernels.MinFilter(min, dark, scratch.Data, w, h, scale);
            float omega = DehazeOp.Omega(s.Dehaze);
            for (int i = 0; i < n; i++)
            {
                dark[i] = 1f - omega * dark[i];
                guide[i] = DehazeOp.Guide(r[i], g[i], b[i]);
            }

            var a = new float[n];
            var b0 = new float[n];
            CoarseKernels.GuidedCoefficients(
                guide,
                dark,
                w,
                h,
                4 * scale,
                TransmissionEpsilon,
                a,
                b0,
                pool
            );
            dehaze = new CoefficientMap(level, w, h, a, b0);

            bool positive = s.Dehaze > 0;
            for (int i = 0; i < n; i++)
                DehazeOp.Apply(ref r[i], ref g[i], ref b[i], a[i], b0[i], haze, positive);
        }

        CoefficientMap? clarity = null;
        if (s.Clarity != 0)
        {
            ct.ThrowIfCancellationRequested();
            using var logPlane = pool.Rent(w, h);
            float[] log = logPlane.Data;
            for (int i = 0; i < n; i++)
                log[i] = ClarityOp.Log(r[i], g[i], b[i]);
            var a = new float[n];
            var b0 = new float[n];
            CoarseKernels.GuidedCoefficients(log, log, w, h, scale, ClarityEpsilon, a, b0, pool);
            clarity = new CoefficientMap(level, w, h, a, b0);
        }

        return new CoarseResult(level, haze, dehaze, clarity);
    }
}
