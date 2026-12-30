namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Numerics;

// The picture a text's shadow is painted into: its corner from the start of the baseline, in the drawing's units, its size in
// pixels, and how many of those a unit has.
internal readonly record struct TextShadowArea(float Left, float Top, int Width, int Height, float Scale)
{
    internal const int MostPixels = 4 * 1024 * 1024;

    // The deviation, in pixels, from which a smaller picture loses nothing: Skia shrinks what it blurs further, too.
    private const float SmoothDeviation = 4;

    // The picture for a target of a width and a height in pixels, whose bitmaps have at most `largest` pixels on a side, or
    // null when nothing of the shadow shows there. `toPixels` leads from the start of the baseline to the target's pixels.
    internal static TextShadowArea? Of(
        (float Left, float Top, float Right, float Bottom) ink,
        float deviation,
        Matrix3x2 toPixels,
        int width,
        int height,
        int largest
    )
    {
        float reach = 3 * deviation;
        // Rounded, so that a text that turns keeps its picture.
        float scale = MathF.Round(
            MathF.Max(new Vector2(toPixels.M11, toPixels.M12).Length(), new Vector2(toPixels.M21, toPixels.M22).Length()),
            4
        );
        if (!(scale > 0) || !float.IsFinite(scale) || !Matrix3x2.Invert(toPixels, out Matrix3x2 toDrawing))
            return null;
        Vector2 a = Vector2.Transform(Vector2.Zero, toDrawing);
        Vector2 b = Vector2.Transform(new Vector2(width, 0), toDrawing);
        Vector2 c = Vector2.Transform(new Vector2(0, height), toDrawing);
        Vector2 d = Vector2.Transform(new Vector2(width, height), toDrawing);
        Vector2 seenFrom = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
        Vector2 seenTo = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
        (float left, float right) = (ink.Left - reach, ink.Right + reach);
        (float top, float bottom) = (ink.Top - reach, ink.Bottom + reach);
        bool shows = left < seenTo.X && right > seenFrom.X && top < seenTo.Y && bottom > seenFrom.Y;
        if (!shows || deviation > ScatteredShadow.MostDeviation)
            return null;
        if (deviation * scale > SmoothDeviation)
            scale = SmoothDeviation / deviation;
        if (Fit(right - left, bottom - top, scale, largest) < 1)
        {
            (left, right) = Cut(left, right, seenFrom.X, seenTo.X, reach);
            (top, bottom) = Cut(top, bottom, seenFrom.Y, seenTo.Y, reach);
            scale *= Fit(right - left, bottom - top, scale, largest);
        }
        float x = MathF.Floor(left * scale);
        float y = MathF.Floor(top * scale);
        return new TextShadowArea(
            x / scale,
            y / scale,
            (int)Math.Clamp(MathF.Ceiling(right * scale) - x, 1, largest),
            (int)Math.Clamp(MathF.Ceiling(bottom * scale) - y, 1, largest),
            scale
        );
    }

    // How much smaller a picture has to be to keep within the limits; 1 when it does.
    private static float Fit(float width, float height, float scale, int largest)
    {
        (float wide, float high) = (width * scale, height * scale);
        return MathF.Min(MathF.Min(1, MathF.Sqrt(MostPixels / wide / high)), MathF.Min(largest / wide, largest / high));
    }

    // What of a range matters where only a part of it is seen. It moves in steps of about an eighth of that part, so that a
    // page that scrolls keeps its pictures for a while.
    private static (float From, float To) Cut(float from, float to, float seenFrom, float seenTo, float reach)
    {
        float step = MathF.ScaleB(1, (int)MathF.Ceiling(MathF.Log2(MathF.Max(seenTo - seenFrom, 0.001f) / 8)));
        return (
            MathF.Max(from, MathF.Floor(seenFrom / step) * step - reach),
            MathF.Min(to, MathF.Ceiling(seenTo / step) * step + reach)
        );
    }
}
