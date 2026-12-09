namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Where an inspected image sits in its box: <paramref name="Scale"/> device pixels cover one image pixel, and the image
/// point (<paramref name="CenterX"/>, <paramref name="CenterY"/>) is drawn in the middle of the box. Boxes and pointer
/// positions are in logical units, <c>uiScale</c> device pixels each.
/// </summary>
internal readonly record struct InspectorViewport(float Scale, float CenterX, float CenterY)
{
    public const float LargestScale = 64f;

    /// <summary>The scale from which the lines between pixels are drawn.</summary>
    public const float GridScale = 8f;

    private const float Tolerance = 0.0001f;

    private static readonly float[] Ladder =
    [
        0.0625f,
        0.125f,
        0.25f,
        0.5f,
        0.75f,
        1f,
        1.5f,
        2f,
        3f,
        4f,
        6f,
        8f,
        12f,
        16f,
        24f,
        32f,
        48f,
        64f,
    ];

    public static float SmallestStep => Ladder[0];

    /// <summary>The largest scale that shows the whole image, never above actual size.</summary>
    public static float FitScale(int imageWidth, int imageHeight, int boxWidth, int boxHeight, float uiScale)
    {
        if (imageWidth <= 0 || imageHeight <= 0 || boxWidth <= 0 || boxHeight <= 0)
            return 1f;
        return Math.Min(1f, Math.Min(boxWidth * uiScale / imageWidth, boxHeight * uiScale / imageHeight));
    }

    /// <summary>The ladder's next step above or below <paramref name="current"/>, never below <paramref name="smallest"/>.</summary>
    public static float NextScale(float current, bool larger, float smallest)
    {
        if (larger)
        {
            foreach (float step in Ladder)
            {
                if (step > current + Tolerance)
                    return step;
            }

            return LargestScale;
        }

        for (int i = Ladder.Length - 1; i >= 0; i--)
        {
            if (Ladder[i] < current - Tolerance)
                return Math.Max(Ladder[i], smallest);
        }

        return smallest;
    }

    public (float X, float Y, float Width, float Height) DrawRect(int imageWidth, int imageHeight, Rectangle box, float uiScale)
    {
        float unit = Scale / uiScale;
        float x = box.X + box.Width / 2f - CenterX * unit;
        float y = box.Y + box.Height / 2f - CenterY * unit;
        if (Scale >= 1f)
        {
            // Whole image pixels land on whole device pixels, so an enlarged pixel has one colour edge to edge.
            x = MathF.Round(x * uiScale) / uiScale;
            y = MathF.Round(y * uiScale) / uiScale;
        }

        // A side thinner than a device pixel at this scale would not be drawn at all.
        float thinnest = 1f / uiScale;
        return (x, y, Math.Max(imageWidth * unit, thinnest), Math.Max(imageHeight * unit, thinnest));
    }

    /// <summary>Centres an image smaller than the box, and keeps a larger one over the whole box.</summary>
    public InspectorViewport Clamp(int imageWidth, int imageHeight, Rectangle box, float uiScale)
    {
        float unit = Scale / uiScale;
        return this with
        {
            CenterX = ClampAxis(CenterX, imageWidth, box.Width / unit),
            CenterY = ClampAxis(CenterY, imageHeight, box.Height / unit),
        };
    }

    private static float ClampAxis(float center, int size, float visible) =>
        visible >= size ? size / 2f : Math.Clamp(center, visible / 2f, size - visible / 2f);

    /// <summary>Another scale with the image point under (<paramref name="x"/>, <paramref name="y"/>) kept there.</summary>
    public InspectorViewport ZoomAt(float scale, float x, float y, int imageWidth, int imageHeight, Rectangle box, float uiScale)
    {
        var (pointX, pointY) = ViewToImage(x, y, box, uiScale);
        float unit = scale / uiScale;
        float centerX = pointX - (x - (box.X + box.Width / 2f)) / unit;
        float centerY = pointY - (y - (box.Y + box.Height / 2f)) / unit;
        return new InspectorViewport(scale, centerX, centerY).Clamp(imageWidth, imageHeight, box, uiScale);
    }

    public (float X, float Y) ViewToImage(float x, float y, Rectangle box, float uiScale)
    {
        float unit = Scale / uiScale;
        return (CenterX + (x - (box.X + box.Width / 2f)) / unit, CenterY + (y - (box.Y + box.Height / 2f)) / unit);
    }
}
