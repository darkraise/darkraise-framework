namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;

/// <summary>
/// Renders a Lucide <see cref="IconKind"/> inline inside a control's paint pass
/// (stroked outline, round caps/joins, 24px base grid), without allocating an
/// <see cref="Icon"/> child control. Centralises the
/// <c>IconData.GetPathData → SvgPathParser → StrokePath</c> sequence that
/// individual controls used to hand-roll.
/// </summary>
internal static class IconPainter
{
    /// <summary>The authored weight of a glyph's outline, in grid units — see
    /// <see cref="Stroke"/> on why that unit, and not a pixel, is what a caller passes.</summary>
    public const float DefaultStrokeWidth = 1.5f;

    /// <summary>
    /// The device-pixel thickness for an authored <paramref name="strokeWidth"/> on a glyph drawn at
    /// <paramref name="scale"/> (the requested size over the 24-unit grid).
    /// <para>
    /// Every painter of a Lucide path goes through here rather than multiplying for itself. Several
    /// controls carry their own copy of the parse-and-stroke sequence, and when the rule lived inline
    /// in each of them most of the copies simply never got it — the glyph shrank with its slot while
    /// the outline stayed at a flat device width, so the smaller the icon the bolder it read.
    /// </para>
    /// </summary>
    public static float DeviceStroke(float strokeWidth, float scale) => strokeWidth * scale;

    /// <summary>
    /// Stroke <paramref name="kind"/> into <paramref name="ctx"/> at
    /// (<paramref name="x"/>, <paramref name="y"/>) sized to
    /// <paramref name="size"/>, optionally rotated <paramref name="rotationDeg"/>
    /// degrees clockwise about its own centre (for indicators that spin between
    /// states, e.g. an accordion disclosure chevron).
    /// <para>
    /// <paramref name="strokeWidth"/> is in GRID UNITS, like the path data itself, and is scaled
    /// down with the glyph — a weight of 1.5 draws 1px in a 16px slot and 1.5px at the grid's own
    /// 24px. Handing it to the renderer unscaled would put it in device pixels while the geometry
    /// shrank around it, which is what made every icon below 24px read as bold.
    /// </para>
    /// </summary>
    public static void Stroke(
        IDrawingContext ctx,
        IconKind kind,
        float x,
        float y,
        float size,
        Color color,
        float strokeWidth = DefaultStrokeWidth,
        float rotationDeg = 0f
    )
    {
        var pathData = IconData.GetPathData(kind);
        if (pathData is null)
            return;

        float scale = size / 24f;
        if (scale <= 0f)
            return;

        var state = ctx.SaveState();
        // Position first, THEN rotate. Transforms post-multiply in world space
        // (_currentTransform = old * new), so the pivot must be the icon centre
        // mapped to world via TransformPoint, computed after the position
        // translate. Rotating before positioning (or about the raw local centre)
        // flings the glyph off-slot at non-180° angles.
        ctx.TranslateLocal(x, y);
        if (rotationDeg != 0f)
        {
            var (cx, cy) = ctx.TransformPoint(size / 2f, size / 2f);
            ctx.Translate(-cx, -cy);
            ctx.Rotate(rotationDeg);
            ctx.Translate(cx, cy);
        }

        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData, scale);
        ctx.StrokePath(
            path,
            color,
            DeviceStroke(strokeWidth, scale),
            lineCap: NativeConstants.LineCapRound,
            lineJoin: NativeConstants.LineJoinRound
        );

        ctx.RestoreState(state);
    }

    /// <summary>
    /// Fill <paramref name="kind"/>'s path solid (rather than stroking its outline) — for glyphs
    /// meant to read as solid shapes, e.g. an active rating star.
    /// </summary>
    public static void Fill(IDrawingContext ctx, IconKind kind, float x, float y, float size, Color color)
    {
        var pathData = IconData.GetPathData(kind);
        if (pathData is null)
            return;

        float scale = size / 24f;
        if (scale <= 0f)
            return;

        var state = ctx.SaveState();
        ctx.TranslateLocal(x, y);
        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData, scale);
        ctx.FillPath(path, color);
        ctx.RestoreState(state);
    }
}
