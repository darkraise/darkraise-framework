using System.Numerics;

namespace Darkraise.Graphics;

// The formulas of PDF 1.7, 11.3, for colours multiplied by their alpha.
internal static class Blending
{
    private static readonly Vector4 Weights = new(0.3f, 0.59f, 0.11f, 0);

    internal static float Luminosity(Vector4 color) => Vector4.Dot(color, Weights);

    // The upper colour over the lower one.
    internal static Vector4 Over(Vector4 lower, Vector4 upper, PaintBlend blend)
    {
        if (blend == PaintBlend.Normal || lower.W <= 0 || upper.W <= 0)
            return upper + (lower * (1 - upper.W));
        Vector4 mixed = Mix(lower / lower.W, upper / upper.W, blend);
        Vector4 color = (upper * (1 - lower.W)) + (lower * (1 - upper.W)) + (mixed * (upper.W * lower.W));
        return color with { W = upper.W + (lower.W * (1 - upper.W)) };
    }

    // How much of each picture stays, by the other one's alpha (Porter and Duff, 1984).
    internal static Vector4 Combine(Vector4 lower, Vector4 upper, PorterDuff operation)
    {
        (float keepUpper, float keepLower) = operation switch
        {
            PorterDuff.Clear => (0f, 0f),
            PorterDuff.Source => (1, 0),
            PorterDuff.Destination => (0, 1),
            PorterDuff.DestinationOver => (1 - lower.W, 1),
            PorterDuff.SourceIn => (lower.W, 0),
            PorterDuff.DestinationIn => (0, upper.W),
            PorterDuff.SourceOut => (1 - lower.W, 0),
            PorterDuff.DestinationOut => (0, 1 - upper.W),
            PorterDuff.SourceAtop => (lower.W, 1 - upper.W),
            PorterDuff.DestinationAtop => (1 - lower.W, upper.W),
            PorterDuff.Xor => (1 - lower.W, 1 - upper.W),
            _ => (1, 1),
        };
        Vector4 sum = (upper * keepUpper) + (lower * keepLower);
        return operation == PorterDuff.Plus ? Vector4.Min(sum, Vector4.One) : sum;
    }

    private static Vector4 Mix(Vector4 b, Vector4 s, PaintBlend blend) =>
        blend switch
        {
            PaintBlend.Multiply => b * s,
            PaintBlend.Screen => b + s - (b * s),
            PaintBlend.Overlay => HardLight(s, b),
            PaintBlend.Darken => Vector4.Min(b, s),
            PaintBlend.Lighten => Vector4.Max(b, s),
            PaintBlend.ColorDodge => new Vector4(Dodge(b.X, s.X), Dodge(b.Y, s.Y), Dodge(b.Z, s.Z), 0),
            PaintBlend.ColorBurn => new Vector4(Burn(b.X, s.X), Burn(b.Y, s.Y), Burn(b.Z, s.Z), 0),
            PaintBlend.HardLight => HardLight(b, s),
            PaintBlend.SoftLight => new Vector4(SoftLight(b.X, s.X), SoftLight(b.Y, s.Y), SoftLight(b.Z, s.Z), 0),
            PaintBlend.Difference => Vector4.Abs(b - s),
            PaintBlend.Exclusion => b + s - (2 * b * s),
            PaintBlend.Hue => WithLuminosity(WithSaturation(s, Saturation(b)), Luminosity(b)),
            PaintBlend.Saturation => WithLuminosity(WithSaturation(b, Saturation(s)), Luminosity(b)),
            PaintBlend.Color => WithLuminosity(s, Luminosity(b)),
            PaintBlend.Luminosity => WithLuminosity(b, Luminosity(s)),
            _ => s,
        };

    private static Vector4 HardLight(Vector4 b, Vector4 s)
    {
        Vector4 twice = 2 * s,
            over = twice - Vector4.One;
        return Vector4.ConditionalSelect(Vector4.LessThanOrEqual(s, new Vector4(0.5f)), b * twice, b + over - (b * over));
    }

    private static float Dodge(float b, float s) =>
        b <= 0 ? 0
        : b >= 1 - s ? 1
        : b / (1 - s);

    private static float Burn(float b, float s) =>
        b >= 1 ? 1
        : 1 - b >= s ? 0
        : 1 - ((1 - b) / s);

    private static float SoftLight(float b, float s)
    {
        if (s <= 0.5f)
            return b - ((1 - (2 * s)) * b * (1 - b));
        float d = b <= 0.25f ? ((((16 * b) - 12) * b) + 4) * b : MathF.Sqrt(b);
        return b + (((2 * s) - 1) * (d - b));
    }

    private static float Lowest(Vector4 c) => Math.Min(c.X, Math.Min(c.Y, c.Z));

    private static float Highest(Vector4 c) => Math.Max(c.X, Math.Max(c.Y, c.Z));

    private static float Saturation(Vector4 c) => Highest(c) - Lowest(c);

    private static Vector4 WithSaturation(Vector4 c, float saturation)
    {
        float low = Lowest(c),
            range = Highest(c) - low;
        return range > 0 ? (c - new Vector4(low)) * (saturation / range) : Vector4.Zero;
    }

    private static Vector4 WithLuminosity(Vector4 c, float luminosity)
    {
        c += new Vector4(luminosity - Luminosity(c));
        var gray = new Vector4(luminosity);
        float low = Lowest(c),
            high = Highest(c);
        if (low < 0)
            c = gray + ((c - gray) * (luminosity / (luminosity - low)));
        if (high > 1)
            c = gray + ((c - gray) * ((1 - luminosity) / (high - luminosity)));
        return c;
    }
}
