namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>The rail, disc thumb and value bubble shared by <see cref="Slider"/> and <see cref="RangeSlider"/>.</summary>
internal static class SliderPainter
{
    /// <summary>
    /// Fills a pill-shaped rail whose corner radius is half its shorter side. Painted immediately, during the caller's
    /// paint pass.
    /// </summary>
    /// <param name="ctx">The drawing context to paint into.</param>
    /// <param name="x">Left edge of the rail.</param>
    /// <param name="y">Top edge of the rail.</param>
    /// <param name="w">Width of the rail.</param>
    /// <param name="h">Height of the rail.</param>
    /// <param name="color">Fill colour.</param>
    internal static void FillRail(IDrawingContext ctx, float x, float y, float w, float h, Color color) =>
        ctx.FillRoundedRect(x, y, w, h, Math.Min(w, h) / 2f, color);

    /// <summary>
    /// Paints a round thumb as a border-coloured disc with a smaller fill-coloured disc inside it. Painted immediately,
    /// during the caller's paint pass.
    /// </summary>
    /// <param name="ctx">The drawing context to paint into.</param>
    /// <param name="cx">Centre X of the disc.</param>
    /// <param name="cy">Centre Y of the disc.</param>
    /// <param name="diameter">Outer diameter, including the stroke.</param>
    /// <param name="stroke">Border thickness.</param>
    /// <param name="fill">Inner fill colour.</param>
    /// <param name="border">Outer border colour.</param>
    internal static void PaintDisc(
        IDrawingContext ctx,
        float cx,
        float cy,
        float diameter,
        float stroke,
        Color fill,
        Color border
    )
    {
        float x = cx - diameter / 2f;
        float y = cy - diameter / 2f;
        ctx.FillEllipse(x, y, diameter, diameter, border);
        ctx.FillEllipse(x + stroke, y + stroke, diameter - 2 * stroke, diameter - 2 * stroke, fill);
    }

    /// <summary>
    /// Paints a value bubble anchored at a thumb centre: above the thumb when horizontal, beside it when vertical.
    /// Painted immediately, during the caller's paint pass, using the current theme tokens.
    /// </summary>
    /// <param name="ctx">The drawing context to paint into.</param>
    /// <param name="text">The text shown in the bubble.</param>
    /// <param name="anchorX">Thumb centre X.</param>
    /// <param name="anchorY">Thumb centre Y.</param>
    /// <param name="vertical">True to place the bubble to the right of the thumb, false to place it above.</param>
    /// <param name="thumbRadius">Thumb radius, the distance from the anchor to the bubble's gap.</param>
    /// <param name="textColor">Text colour before alpha is applied.</param>
    /// <param name="alpha">Opacity from 0 to 1; 1 or more paints fully opaque.</param>
    internal static void PaintBubble(
        IDrawingContext ctx,
        string text,
        float anchorX,
        float anchorY,
        bool vertical,
        float thumbRadius,
        Color textColor,
        float alpha
    )
    {
        var tokens = ThemeManager.Current;
        float fontSize = tokens.FontSizeSm;
        float bubbleW = ThemeRenderer.MeasureText(ctx, text, fontSize).Width + 2 * tokens.SpacingSm;
        float bubbleH = fontSize + 2 * tokens.SpacingXs;
        float gap = tokens.SpacingXs;
        float bx = vertical ? anchorX + thumbRadius + gap : anchorX - bubbleW / 2f;
        float by = vertical ? anchorY - bubbleH / 2f : anchorY - thumbRadius - gap - bubbleH;
        var fill = alpha >= 1f ? tokens.SurfaceOverlay : tokens.SurfaceOverlay.WithAlpha((byte)(255 * alpha));
        var ink = alpha >= 1f ? textColor : textColor.WithAlpha((byte)(255 * alpha));
        ctx.FillRoundedRect(bx, by, bubbleW, bubbleH, tokens.RadiusSm, fill);
        ThemeRenderer.DrawText(ctx, text, ink, bx, by, bubbleW, bubbleH, fontSize, hAlign: 1, vAlign: 1);
    }
}
