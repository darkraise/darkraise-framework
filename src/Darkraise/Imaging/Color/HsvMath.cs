namespace Darkraise.Imaging.Color;

/// <summary>
/// HSV over LINEAR values, which is the space the DNG camera-profile hue/saturation/value tables are
/// indexed and applied in (DNG 1.6 chapter 6).
///
/// <para>NOT interchangeable with <see cref="HslMath"/>, and deliberately a separate type rather than
/// two more methods on it: HSL's lightness is a midpoint between the extreme channels while HSV's
/// value is the maximum channel outright, so the same pixel has two different third coordinates and
/// two different saturations. Reaching for the wrong one produces plausible colour that is quietly
/// wrong, which is the whole failure mode the camera-profile work exists to remove.</para>
///
/// <para>V is NOT clamped. The develop pipeline applies the HueSatMap ahead of exposure, where linear
/// values routinely exceed 1.0 — green is normalised to 1 and the red and blue camera gains sit above
/// it — and the release's D53 ruling is that the table is INDEXED at a clamped coordinate while its
/// value scale is APPLIED without a ceiling, so highlight headroom survives into the exposure the
/// person is about to move.</para>
/// </summary>
public static class HsvMath
{
    /// <summary>
    /// Linear RGB to HSV. Hue is degrees in [0, 360); saturation is in [0, 1] for a non-negative
    /// input; value is the maximum channel, unclamped.
    ///
    /// <para>A maximum at or below zero yields hue 0 and saturation 0 rather than a NaN: the
    /// saturation quotient divides by that maximum, and a NaN escaping here would survive every
    /// <c>Math.Clamp</c> downstream — <c>DcpReader</c>'s own tone-curve guard records that Clamp
    /// propagates NaN rather than catching it — and reach the depth conversion as a wrecked pixel.</para>
    /// </summary>
    public static void RgbToHsv(float r, float g, float b, out float h, out float s, out float v)
    {
        float max = MathF.Max(r, MathF.Max(g, b));
        float min = MathF.Min(r, MathF.Min(g, b));
        v = max;
        if (!(max > 0f))
        {
            h = 0f;
            s = 0f;
            return;
        }

        float chroma = max - min;
        s = chroma / max;
        if (!(chroma > 0f))
        {
            h = 0f;
            return;
        }

        float hue;
        if (max == r)
            hue = (g - b) / chroma;
        else if (max == g)
            hue = 2f + ((b - r) / chroma);
        else
            hue = 4f + ((r - g) / chroma);

        hue *= 60f;
        if (hue < 0f)
            hue += 360f;
        h = hue;
    }

    /// <summary>
    /// HSV to linear RGB, the inverse of <see cref="RgbToHsv"/>. Well defined for
    /// <paramref name="v"/> above 1: every output channel is a fraction of the value, so headroom is
    /// carried rather than clipped. Hue outside [0, 360) is wrapped rather than clamped, because the
    /// table's hue shift is added before this call and can legitimately carry hue past either end.
    /// </summary>
    public static void HsvToRgb(float h, float s, float v, out float r, out float g, out float b)
    {
        if (!(s > 0f))
        {
            r = v;
            g = v;
            b = v;
            return;
        }

        float sector = h / 60f;
        float floor = MathF.Floor(sector);
        float fraction = sector - floor;
        int index = ((int)floor % 6 + 6) % 6;

        float p = v * (1f - s);
        float q = v * (1f - (s * fraction));
        float t = v * (1f - (s * (1f - fraction)));

        switch (index)
        {
            case 0:
                r = v;
                g = t;
                b = p;
                break;
            case 1:
                r = q;
                g = v;
                b = p;
                break;
            case 2:
                r = p;
                g = v;
                b = t;
                break;
            case 3:
                r = p;
                g = q;
                b = v;
                break;
            case 4:
                r = t;
                g = p;
                b = v;
                break;
            default:
                r = v;
                g = p;
                b = q;
                break;
        }
    }
}
