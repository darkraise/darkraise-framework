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
        // it has no edge of its own. The note's OWN style is not erased by that — a selected dashed
        // note is ringed solid and goes back to dashed when it is deselected.
        bool drawsBorder = annotation.Bordered || selected;

        // FillRoundedRectWithBorder fills the body and then strokes the ring over it, so "no border"
        // is width 0 rather than a second overload, and "no fill" is a transparent body.
        var background = annotation.Filled ? annotation.Fill ?? tokens.SurfaceRaised : Color.Transparent;

        // Tokens.Primary is a ColorSet, not a Color — .Base is the swatch, exactly as the edge
        // painter and the minimap already do it.
        var border = selected ? tokens.Primary.Base : annotation.Stroke ?? tokens.Border;
        float radius = annotation.CornerRadius ?? tokens.RadiusMd;
        float borderWidth = drawsBorder ? (selected ? selectedBorderWidth : annotation.BorderWidth) : 0f;

        // The selection ring is always solid: it says "this one is selected", and a dashed ring would
        // be read as the note's own style rather than as the selection.
        var dash = selected ? DashStyle.Solid : annotation.BorderDash;

        if (dash.Equals(DashStyle.Solid) || borderWidth <= 0f)
        {
            ctx.FillRoundedRectWithBorder(annotation.X, annotation.Y, annotation.Width, annotation.Height, radius, background, border, borderWidth);
        }
        else
        {
            // A dashed edge has to be a stroked PATH: FillRoundedRectWithBorder takes no dash, so
            // fill and stroke separate here and only here.
            ctx.FillRoundedRect(annotation.X, annotation.Y, annotation.Width, annotation.Height, radius, background);

            // Backends centre a stroke on its geometry. The uniform primitives get this inset applied
            // for them inside the backend (Direct2DDrawingContext.DrawRoundedRect); a path arrives
            // there already baked, so the same half-thickness inset of bounds AND radius has to
            // happen here — otherwise the dashed edge hangs half a stroke outside the note and jumps
            // inward the moment the solid selection ring replaces it.
            float half = borderWidth / 2f;
            using var path = ctx.CreatePath();
            path.AddRoundedRect(
                annotation.X + half,
                annotation.Y + half,
                MathF.Max(annotation.Width - borderWidth, 0f),
                MathF.Max(annotation.Height - borderWidth, 0f),
                MathF.Max(radius - half, 0f)
            );
            ctx.StrokePath(path, border, borderWidth, dash);
        }

        if (string.IsNullOrEmpty(annotation.Text))
            return;

        // fontStyle is a bitfield: bit 0 bold, bit 1 italic, bit 2 underline
        // (Direct2DDrawingContext.DrawText).
        int fontStyle = (annotation.Bold ? 1 : 0) | (annotation.Italic ? 2 : 0) | (annotation.Underline ? 4 : 0);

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
