using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Compositing;

public readonly record struct RgbF(float R, float G, float B);

public static class BlendMath
{
    public static void OverPixel(
        BlendMode mode,
        float bR,
        float bG,
        float bB,
        float bA,
        float sR,
        float sG,
        float sB,
        float sA,
        float coverage,
        out float oR,
        out float oG,
        out float oB,
        out float oA
    )
    {
        float aS = sA * coverage;
        oA = aS + bA * (1f - aS);
        if (oA <= 0f)
        {
            oR = oG = oB = 0f;
            return;
        }
        RgbF blended;
        if (
            mode is BlendMode.Hue or BlendMode.Saturation or BlendMode.Color or BlendMode.Luminosity
        )
            NonSeparable(mode, new RgbF(bR, bG, bB), new RgbF(sR, sG, sB), out blended);
        else
            blended = new RgbF(
                Separable(mode, bR, sR),
                Separable(mode, bG, sG),
                Separable(mode, bB, sB)
            );
        oR = Composite(bR, sR, blended.R, aS, bA, oA);
        oG = Composite(bG, sG, blended.G, aS, bA, oA);
        oB = Composite(bB, sB, blended.B, aS, bA, oA);
    }

    private static float Composite(float cb, float cs, float b, float aS, float aB, float aO) =>
        (aS * (1f - aB) * cs + aS * aB * b + (1f - aS) * aB * cb) / aO;

    private static float Separable(BlendMode m, float cb, float cs) =>
        m switch
        {
            BlendMode.Normal => cs,
            BlendMode.Multiply => cb * cs,
            BlendMode.Screen => cb + cs - cb * cs,
            BlendMode.Overlay => HardLight(cs, cb), // Overlay = HardLight with args swapped
            BlendMode.Darken => System.Math.Min(cb, cs),
            BlendMode.Lighten => System.Math.Max(cb, cs),
            BlendMode.ColorDodge => cb <= 0f ? 0f
            : cs >= 1f ? 1f
            : System.Math.Min(1f, cb / (1f - cs)),
            BlendMode.ColorBurn => cb >= 1f ? 1f
            : cs <= 0f ? 0f
            : 1f - System.Math.Min(1f, (1f - cb) / cs),
            BlendMode.HardLight => HardLight(cb, cs),
            BlendMode.SoftLight => SoftLight(cb, cs),
            BlendMode.LinearDodge => System.Math.Min(1f, cb + cs), // Linear Dodge (Add)
            BlendMode.Difference => System.Math.Abs(cb - cs),
            _ => cs, // extended modes: Stage 9 (FR-DOC-05)
        };

    private static float HardLight(float cb, float cs) =>
        cs <= 0.5f ? cb * (2f * cs) : cb + (2f * cs - 1f) - cb * (2f * cs - 1f);

    private static float SoftLight(float cb, float cs) // W3C / Photoshop soft light
    {
        float d = cb <= 0.25f ? ((16f * cb - 12f) * cb + 4f) * cb : System.MathF.Sqrt(cb);
        return cs <= 0.5f ? cb - (1f - 2f * cs) * cb * (1f - cb) : cb + (2f * cs - 1f) * (d - cb);
    }

    private static float Lum(in RgbF c) => 0.3f * c.R + 0.59f * c.G + 0.11f * c.B;

    private static RgbF ClipColor(RgbF c)
    {
        float l = Lum(c),
            n = System.Math.Min(c.R, System.Math.Min(c.G, c.B)),
            x = System.Math.Max(c.R, System.Math.Max(c.G, c.B));
        if (n < 0f)
            c = new RgbF(
                l + (c.R - l) * l / (l - n),
                l + (c.G - l) * l / (l - n),
                l + (c.B - l) * l / (l - n)
            );
        if (x > 1f)
            c = new RgbF(
                l + (c.R - l) * (1f - l) / (x - l),
                l + (c.G - l) * (1f - l) / (x - l),
                l + (c.B - l) * (1f - l) / (x - l)
            );
        return c;
    }

    private static RgbF SetLum(RgbF c, float l)
    {
        float d = l - Lum(c);
        return ClipColor(new RgbF(c.R + d, c.G + d, c.B + d));
    }

    private static float Sat(in RgbF c) =>
        System.Math.Max(c.R, System.Math.Max(c.G, c.B))
        - System.Math.Min(c.R, System.Math.Min(c.G, c.B));

    private static RgbF SetSat(RgbF c, float s)
    {
        // scale mid/max relative to min; components handled by ordering (W3C algorithm)
        float mn = System.Math.Min(c.R, System.Math.Min(c.G, c.B));
        float mx = System.Math.Max(c.R, System.Math.Max(c.G, c.B));
        float Map(float v) => mx > mn ? (v - mn) / (mx - mn) * s : 0f;
        return new RgbF(Map(c.R), Map(c.G), Map(c.B));
    }

    private static void NonSeparable(BlendMode m, in RgbF cb, in RgbF cs, out RgbF r) =>
        r = m switch
        {
            BlendMode.Hue => SetLum(SetSat(cs, Sat(cb)), Lum(cb)),
            BlendMode.Saturation => SetLum(SetSat(cb, Sat(cs)), Lum(cb)),
            BlendMode.Color => SetLum(cs, Lum(cb)),
            BlendMode.Luminosity => SetLum(cb, Lum(cs)),
            _ => cs,
        };
}
