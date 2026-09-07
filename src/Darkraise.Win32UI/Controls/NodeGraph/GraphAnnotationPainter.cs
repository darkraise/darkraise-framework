namespace Darkraise.Win32UI.Controls;

using System;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Paints one <see cref="GraphAnnotation"/>: the body, its border and its caption.
/// <para>
/// Public, and lifted out of <c>NodeGraph</c>, so a preview frame outside the graph paints a note
/// through the SAME code the canvas does. A preview that duplicated the painter would agree with the
/// canvas only until one of them changed, and the whole point of a preview is that it does not lie.
/// </para>
/// <para>
/// The caller supplies the tokens rather than the painter reading <c>ThemeManager.Current</c>, so a
/// preview can paint under whatever theme it is showing and a test can paint under a fixed one.
/// </para>
/// </summary>
public static class GraphAnnotationPainter
{
    /// <summary>The gap between the annotation's edge and its caption, in graph units.</summary>
    public const float TextInset = 6f;

    /// <summary>
    /// Paint <paramref name="annotation"/> into <paramref name="ctx"/> in graph units.
    /// </summary>
    /// <param name="ctx">The surface to paint on, already under the caller's transform.</param>
    /// <param name="annotation">The annotation to paint.</param>
    /// <param name="tokens">The theme to resolve every unset property against.</param>
    /// <param name="selected">Draws the selection ring instead of the annotation's own border.</param>
    /// <param name="selectedBorderWidth">The ring's weight, so the canvas and a preview can differ.</param>
    public static void Paint(
        IDrawingContext ctx,
        GraphAnnotation annotation,
        ThemeTokens tokens,
        bool selected,
        float selectedBorderWidth
    )
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(annotation);
        ArgumentNullException.ThrowIfNull(tokens);

        // A borderless note still draws one while selected: the ring is how it stays grabbable when
        // it has no edge of its own.
        bool drawsBorder = annotation.Bordered || selected;

        // FillRoundedRectWithBorder paints the ring by drawing the outer shape in the border colour
        // and the inner in the background, so "no border" is width 0 rather than a second overload,
        // and "no fill" is the body painted in the border's colour — which is what a zero-width ring
        // over a transparent body would look like anyway.
        var background = annotation.Filled ? annotation.Fill ?? tokens.SurfaceRaised : Color.Transparent;

        // Tokens.Primary is a ColorSet, not a Color — .Base is the swatch, exactly as the edge
        // painter and the minimap already do it.
        var border = selected ? tokens.Primary.Base : annotation.Stroke ?? tokens.Border;

        ctx.FillRoundedRectWithBorder(
            annotation.X,
            annotation.Y,
            annotation.Width,
            annotation.Height,
            annotation.CornerRadius ?? tokens.RadiusMd,
            background,
            border,
            drawsBorder ? (selected ? selectedBorderWidth : annotation.BorderWidth) : 0f
        );

        if (string.IsNullOrEmpty(annotation.Text))
            return;

        // fontStyle is a bitfield: bit 0 bold, bit 1 italic (Direct2DDrawingContext.DrawText).
        int fontStyle = (annotation.Bold ? 1 : 0) | (annotation.Italic ? 2 : 0);

        ctx.DrawText(
            annotation.Text,
            annotation.FontFamily ?? tokens.FontFamily,
            annotation.FontSize ?? tokens.FontSizeCaption,
            fontStyle,
            annotation.TextColor ?? tokens.ForegroundMuted,
            annotation.X + TextInset,
            annotation.Y + TextInset,
            MathF.Max(0f, annotation.Width - TextInset * 2f),
            MathF.Max(0f, annotation.Height - TextInset * 2f),
            annotation.TextHAlign,
            annotation.TextVAlign,
            wordWrap: true
        );
    }
}
