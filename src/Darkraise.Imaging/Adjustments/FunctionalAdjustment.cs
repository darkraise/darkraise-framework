using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Adjustments;

public sealed class FunctionalAdjustment : CompiledAdjustment
{
    private readonly bool _is16;

    private FunctionalAdjustment(AdjustmentParameters p, PixelDepth depth)
        : base(p, depth) => _is16 = depth == PixelDepth.Unorm16;

    internal static FunctionalAdjustment Build(AdjustmentParameters p, PixelDepth depth) =>
        new(p, depth);

    public override void ProcessRow(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        if (!_is16)
            for (int i = 0; i < source.Length; i += 4)
            {
                float b = source[i] / 255f,
                    g = source[i + 1] / 255f,
                    r = source[i + 2] / 255f;
                Transform(ref r, ref g, ref b);
                destination[i] = Depth8.FromUnit(b);
                destination[i + 1] = Depth8.FromUnit(g);
                destination[i + 2] = Depth8.FromUnit(r);
                destination[i + 3] = source[i + 3];
            }
        else
        {
            var s = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(source);
            var d = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(destination);
            for (int i = 0; i < s.Length; i += 4)
            {
                float b = s[i] / 65535f,
                    g = s[i + 1] / 65535f,
                    r = s[i + 2] / 65535f;
                Transform(ref r, ref g, ref b);
                d[i] = Depth16.FromUnit(b);
                d[i + 1] = Depth16.FromUnit(g);
                d[i + 2] = Depth16.FromUnit(r);
                d[i + 3] = s[i + 3];
            }
        }
    }

    private void Transform(ref float r, ref float g, ref float b)
    {
        switch (Parameters)
        {
            case HueSaturationParameters hs:
                HueSat(hs, ref r, ref g, ref b);
                break;
            case VibranceParameters vp:
                Vibrance(vp, ref r, ref g, ref b);
                break;
            case ColorBalanceParameters cb:
                ColorBalance(cb, ref r, ref g, ref b);
                break;
            case BlackAndWhiteParameters bw:
                BlackAndWhite(bw, ref r, ref g, ref b);
                break;
        }
    }

    private static void HueSat(HueSaturationParameters p, ref float r, ref float g, ref float b)
    {
        if (p.Colorize)
        {
            float luma = HslMath.Luma601(r, g, b);
            HslMath.HslToRgb(
                (float)p.ColorizeHue,
                (float)(p.ColorizeSaturation / 100.0),
                System.Math.Clamp(luma + (float)(p.ColorizeLightness / 100.0), 0f, 1f),
                out r,
                out g,
                out b
            );
            return;
        }
        HslMath.RgbToHsl(r, g, b, out float h, out float s, out float l);
        h = (h + (float)p.Hue) % 360f;
        if (h < 0f)
            h += 360f;
        s = System.Math.Clamp(s * (1f + (float)p.Saturation / 100f), 0f, 1f);
        if (p.Lightness > 0)
            l += (1f - l) * (float)(p.Lightness / 100.0);
        else if (p.Lightness < 0)
            l += l * (float)(p.Lightness / 100.0);
        HslMath.HslToRgb(h, s, System.Math.Clamp(l, 0f, 1f), out r, out g, out b);
    }

    private static void Vibrance(VibranceParameters p, ref float r, ref float g, ref float b)
    {
        float mx = System.Math.Max(r, System.Math.Max(g, b)),
            mn = System.Math.Min(r, System.Math.Min(g, b));
        float sat = mx <= 0f ? 0f : (mx - mn) / mx;
        float vib = (float)p.Vibrance / 100f,
            plain = (float)p.Saturation / 100f;
        float boost = plain + vib * (1f - sat); // protect already-saturated pixels
        boost = System.Math.Max(-1f, boost); // floor at full desaturation; prevents channel-order inversion
        float luma = HslMath.Luma601(r, g, b);
        r = System.Math.Clamp(luma + (r - luma) * (1f + boost), 0f, 1f);
        g = System.Math.Clamp(luma + (g - luma) * (1f + boost), 0f, 1f);
        b = System.Math.Clamp(luma + (b - luma) * (1f + boost), 0f, 1f);
    }

    private static void ColorBalance(
        ColorBalanceParameters p,
        ref float r,
        ref float g,
        ref float b
    )
    {
        float lumaBefore = HslMath.Luma601(r, g, b);
        r = System.Math.Clamp(
            r
                + Shift(
                    r,
                    (float)p.Shadows.CyanRed,
                    (float)p.Midtones.CyanRed,
                    (float)p.Highlights.CyanRed
                ),
            0f,
            1f
        );
        g = System.Math.Clamp(
            g
                + Shift(
                    g,
                    (float)p.Shadows.MagentaGreen,
                    (float)p.Midtones.MagentaGreen,
                    (float)p.Highlights.MagentaGreen
                ),
            0f,
            1f
        );
        b = System.Math.Clamp(
            b
                + Shift(
                    b,
                    (float)p.Shadows.YellowBlue,
                    (float)p.Midtones.YellowBlue,
                    (float)p.Highlights.YellowBlue
                ),
            0f,
            1f
        );
        if (p.PreserveLuminosity) // restore original luma
        {
            float d = lumaBefore - HslMath.Luma601(r, g, b);
            r = System.Math.Clamp(r + d, 0f, 1f);
            g = System.Math.Clamp(g + d, 0f, 1f);
            b = System.Math.Clamp(b + d, 0f, 1f);
        }
    }

    // Smooth tonal lobes over the channel value (shadows/mid/highlights sum to 1); sliders in −100..100.
    private static float Shift(float v, float sh, float mid, float hi)
    {
        float wS = (1f - v) * (1f - v),
            wH = v * v,
            wM = System.Math.Max(0f, 1f - wS - wH);
        return (sh * wS + mid * wM + hi * wH) / 100f * 0.5f;
    }

    private static void BlackAndWhite(
        BlackAndWhiteParameters p,
        ref float r,
        ref float g,
        ref float b
    )
    {
        // max/mid/min decomposition weighted by the hue sliders (doc 06 §Black & White).
        float mx = System.Math.Max(r, System.Math.Max(g, b)),
            mn = System.Math.Min(r, System.Math.Min(g, b));
        float mid = r + g + b - mx - mn;
        float wPrimary = HueWeight(p, mx, r, g, b),
            wSecondary = HueWeight(p, mid, r, g, b);
        float gray = System.Math.Clamp(
            mn + wSecondary * (mid - mn) + wPrimary * (mx - mid),
            0f,
            1f
        );
        if (p.Tint)
        {
            HslMath.RgbToHsl(
                p.TintColor.R / 255f,
                p.TintColor.G / 255f,
                p.TintColor.B / 255f,
                out float th,
                out float ts,
                out _
            );
            HslMath.HslToRgb(th, ts, gray, out r, out g, out b);
        }
        else
        {
            r = g = b = gray;
        }
    }

    // Selects the slider (as a -2..3 multiplier, from the validated -200..300 range) of the channel that currently equals `component`.
    private static float HueWeight(
        BlackAndWhiteParameters p,
        float component,
        float r,
        float g,
        float b
    )
    {
        double pick =
            component == r ? p.Reds
            : component == g ? p.Greens
            : p.Blues; // simplified 3-primary pick
        return (float)(pick / 100.0);
    }
}
