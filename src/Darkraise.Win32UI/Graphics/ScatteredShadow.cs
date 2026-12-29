namespace Darkraise.Win32UI.Graphics;

// A text's blurred shadow on a context without a blur: faint copies of the text, scattered as a Gaussian spreads it. The
// glyphs of a colour font keep their colours.
internal static class ScatteredShadow
{
    // Spread any further, not even the largest text leaves a trace.
    internal const float MostDeviation = 1_000_000;

    internal static void Draw(IShapedTextContext context, ShapedText text, float x, float baseline, Color color, float deviation)
    {
        if (color.A == 0 || deviation > MostDeviation)
            return;
        if (!(deviation > 0.1f))
        {
            context.DrawOutlined(text, x, baseline, color);
            return;
        }
        (int copies, Color faint) = Copies(color, deviation);
        for (int i = 0; i < copies; i++)
        {
            (float dx, float dy) = Scattered(i, copies, deviation);
            context.DrawOutlined(text, x + dx, baseline + dy, faint);
        }
    }

    // Each copy is as strong as leaves the shadow's own strength where two fifths of them lie on each other, about what small
    // text comes to.
    internal static (int Count, Color Color) Copies(Color color, float sigma)
    {
        const double share = 0.4;
        // Fainter copies would mostly be lost to the rounding of 8-bit colours.
        const int faintest = 3;
        double depth = -Math.Log(1 - share * color.A / 255) / share;
        double most = Math.Clamp(Math.Ceiling(12 * sigma), 4, 32);
        int alpha = Math.Min(color.A, Math.Max(faintest, (int)Math.Ceiling(255 * (1 - Math.Exp(-depth / most)))));
        int count = (int)Math.Clamp(Math.Round(depth / -Math.Log(1 - Math.Min(alpha, 254) / 255.0)), 1, most);
        return (count, new Color(color.R, color.G, color.B, (byte)alpha));
    }

    // Where a copy lies: at equal shares of a two-dimensional Gaussian, each turned by the golden angle from the last.
    internal static (float X, float Y) Scattered(int index, int count, float sigma)
    {
        float radius = sigma * MathF.Sqrt(-2 * MathF.Log(1 - (index + 0.5f) / count));
        (float sin, float cos) = MathF.SinCos(index * 2.3999632f);
        return (radius * cos, radius * sin);
    }
}
