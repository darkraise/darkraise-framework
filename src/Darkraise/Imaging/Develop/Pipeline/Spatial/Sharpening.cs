using Darkraise.Imaging.Color;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// An unsharp mask on sRGB-encoded luma (spec §3.7). The change in luma is added to all three encoded
/// channels, which keeps the opponent chroma and so adds no colour fringes. Detail limits halos by
/// clamping toward the 3×3 range; Masking spares areas whose gradient, measured per full-resolution
/// pixel, is below its threshold.
/// </summary>
internal static class Sharpening
{
    internal const float MinSigma = 0.25f;

    /// <summary>With a preview set the analysis never skips: it runs at the floored σ, so the preview is
    /// exact at 100% and approximate zoomed out (spec §3.4).</summary>
    internal static float SigmaAt(SpatialSettings s, int level)
    {
        float sigma = s.SharpenRadius / (1 << level);
        return s.HasPreview ? MathF.Max(MinSigma, sigma) : sigma;
    }

    internal static bool RunsAt(SpatialSettings s, int level) =>
        s.HasPreview || (s.HasSharpening && SigmaAt(s, level) >= MinSigma);

    /// <summary>The Gaussian's reach, plus one for the 3×3 range and the gradient.</summary>
    internal static int MarginAt(SpatialSettings s, int level) =>
        RunsAt(s, level) ? (int)MathF.Ceiling(3f * SigmaAt(s, level)) + 1 : 0;

    internal static void Apply(FloatPlane r, FloatPlane g, FloatPlane b, SpatialSettings s, int level, PlanePool pool)
    {
        if (!RunsAt(s, level))
            return;
        int w = r.Width,
            h = r.Height,
            n = w * h;
        using var lumaPlane = pool.Rent(w, h);
        using var blurPlane = pool.Rent(w, h);
        using var scratch = pool.Rent(w, h);
        using var loPlane = pool.Rent(w, h);
        using var hiPlane = pool.Rent(w, h);
        float[] rd = r.Data,
            gd = g.Data,
            bd = b.Data,
            luma = lumaPlane.Data,
            blur = blurPlane.Data,
            lo = loPlane.Data,
            hi = hiPlane.Data;

        for (int i = 0; i < n; i++)
        {
            float er = SrgbTransfer.Encode(rd[i]),
                eg = SrgbTransfer.Encode(gd[i]),
                eb = SrgbTransfer.Encode(bd[i]);
            rd[i] = er;
            gd[i] = eg;
            bd[i] = eb;
            luma[i] = WorkingLuma.Of(er, eg, eb);
        }

        SpatialKernels.Gaussian(luma, blur, scratch.Data, w, h, SpatialKernels.GaussianWeights(SigmaAt(s, level)));
        SpatialKernels.Range3x3(luma, w, h, lo, hi);

        float amount = s.SharpenAmount / 100f;
        float detail = s.SharpenDetail / 100f;
        float masking = s.SharpenMasking / 100f;
        float threshold = 0.15f * masking * masking;
        float perPixel = 1f / (1 << level);
        int mx = w - 1,
            my = h - 1;

        for (int y = 0; y < h; y++)
        {
            int row = y * w,
                up = (y == 0 ? 0 : y - 1) * w,
                down = (y == my ? my : y + 1) * w;
            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                float v = luma[i];
                float sharpened = v + amount * (v - blur[i]);
                float limited = Math.Clamp(sharpened, lo[i], hi[i]);
                float shaped = limited + (sharpened - limited) * detail;
                float mask = 1f;
                if (masking > 0f)
                {
                    float gx = (blur[row + (x == mx ? mx : x + 1)] - blur[row + (x == 0 ? 0 : x - 1)]) * 0.5f;
                    float gy = (blur[down + x] - blur[up + x]) * 0.5f;
                    float gradient = MathF.Sqrt(gx * gx + gy * gy) * perPixel;
                    mask = 1f - SmoothStep(0f, 0.05f, threshold - gradient);
                }
                float delta = mask * (shaped - v);
                rd[i] = SrgbTransfer.Decode(rd[i] + delta);
                gd[i] = SrgbTransfer.Decode(gd[i] + delta);
                bd[i] = SrgbTransfer.Decode(bd[i] + delta);
            }
        }
    }

    /// <summary>
    /// The preview's grey (spec §3.4): Sharpening's own analysis, written as one encoded value into all
    /// three planes instead of being applied. It runs whatever Amount holds, so Masking can be set first.
    /// </summary>
    internal static void Analyse(FloatPlane r, FloatPlane g, FloatPlane b, SpatialSettings s, int level, PlanePool pool)
    {
        int w = r.Width,
            h = r.Height,
            n = w * h;
        using var lumaPlane = pool.Rent(w, h);
        using var blurPlane = pool.Rent(w, h);
        using var scratch = pool.Rent(w, h);
        using var loPlane = pool.Rent(w, h);
        using var hiPlane = pool.Rent(w, h);
        float[] rd = r.Data,
            gd = g.Data,
            bd = b.Data,
            luma = lumaPlane.Data,
            blur = blurPlane.Data,
            lo = loPlane.Data,
            hi = hiPlane.Data;

        for (int i = 0; i < n; i++)
            luma[i] = WorkingLuma.Of(SrgbTransfer.Encode(rd[i]), SrgbTransfer.Encode(gd[i]), SrgbTransfer.Encode(bd[i]));

        SpatialKernels.Gaussian(luma, blur, scratch.Data, w, h, SpatialKernels.GaussianWeights(SigmaAt(s, level)));
        SpatialKernels.Range3x3(luma, w, h, lo, hi);

        float amount = s.SharpenAmount / 100f;
        float detail = s.SharpenDetail / 100f;
        float masking = s.SharpenMasking / 100f;
        float threshold = 0.15f * masking * masking;
        float perPixel = 1f / (1 << level);
        int mx = w - 1,
            my = h - 1;

        for (int y = 0; y < h; y++)
        {
            int row = y * w,
                up = (y == 0 ? 0 : y - 1) * w,
                down = (y == my ? my : y + 1) * w;
            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                float v = luma[i];
                float sharpened = v + amount * (v - blur[i]);
                float limited = Math.Clamp(sharpened, lo[i], hi[i]);
                float shaped = limited + (sharpened - limited) * detail;
                float mask = 1f;
                if (masking > 0f)
                {
                    float gx = (blur[row + (x == mx ? mx : x + 1)] - blur[row + (x == 0 ? 0 : x - 1)]) * 0.5f;
                    float gy = (blur[down + x] - blur[up + x]) * 0.5f;
                    float gradient = MathF.Sqrt(gx * gx + gy * gy) * perPixel;
                    mask = 1f - SmoothStep(0f, 0.05f, threshold - gradient);
                }
                float grey = s.Preview switch
                {
                    SharpeningPreview.Amount => sharpened,
                    SharpeningPreview.Radius => 0.5f + 4f * (v - blur[i]),
                    SharpeningPreview.Detail => 0.5f + 4f * (shaped - v),
                    _ => mask,
                };
                rd[i] = grey;
                gd[i] = grey;
                bd[i] = grey;
            }
        }
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
