namespace Darkraise.Win32UI.Graphics;

public static class DrawingContextExtensions
{
    /// <summary>
    /// Move the origin by (<paramref name="dx"/>, <paramref name="dy"/>) in the CALLER's coordinate
    /// space. <see cref="IDrawingContext.Translate"/> post-multiplies, so it moves in world units:
    /// under an ancestor scale — a graph node at zoom, a Viewbox — a raw local offset escapes the
    /// scale and whatever is painted after it drifts away from its slot as the zoom moves off 1.
    /// Mapping the offset through the transform's linear part keeps it rigid with the layout, the
    /// same way the renderer positions each control in effect space.
    /// </summary>
    public static void TranslateLocal(this IDrawingContext ctx, float dx, float dy)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var (ox, oy) = ctx.TransformPoint(0f, 0f);
        var (tx, ty) = ctx.TransformPoint(dx, dy);
        ctx.Translate(tx - ox, ty - oy);
    }
}
