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
    /// <summary>
    /// Stroke <paramref name="kind"/> into <paramref name="ctx"/> at
    /// (<paramref name="x"/>, <paramref name="y"/>) sized to
    /// <paramref name="size"/>, optionally rotated <paramref name="rotationDeg"/>
    /// degrees clockwise about its own centre (for indicators that spin between
    /// states, e.g. an accordion disclosure chevron).
    /// </summary>
    public static void Stroke(
        IDrawingContext ctx,
        IconKind kind,
        float x,
        float y,
        float size,
        Color color,
        float strokeWidth = 2f,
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
        ctx.StrokePath(path, color, strokeWidth, lineCap: NativeConstants.LineCapRound, lineJoin: NativeConstants.LineJoinRound);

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
