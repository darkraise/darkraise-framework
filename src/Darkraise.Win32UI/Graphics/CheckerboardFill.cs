namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// The checkerboard one square at a time: <see cref="IDrawingContext.FillCheckerboard"/>'s default, for a context that
/// cannot tile a pattern, and for one that overrides the member but still needs the squares it stands for.
/// </summary>
public static class CheckerboardFill
{
    /// <summary>
    /// Fills the rectangle with <paramref name="baseTone"/>, then, clipped to it, every square of the grid anchored at
    /// (<paramref name="originX"/>, <paramref name="originY"/>) whose row and column agree in parity with
    /// <paramref name="alternate"/>.
    /// </summary>
    public static void FillSquares(
        IDrawingContext ctx,
        float x,
        float y,
        float w,
        float h,
        float originX,
        float originY,
        float square,
        Color baseTone,
        Color alternate
    )
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (w <= 0 || h <= 0 || square <= 0)
            return;
        ctx.FillRectangle(x, y, w, h, baseTone);
        float right = x + w;
        float bottom = y + h;
        int firstRow = (int)MathF.Floor((y - originY) / square);
        int lastRow = (int)MathF.Ceiling((bottom - originY) / square);
        int firstColumn = (int)MathF.Floor((x - originX) / square);
        int lastColumn = (int)MathF.Ceiling((right - originX) / square);
        for (int row = firstRow; row < lastRow; row++)
        {
            float squareTop = originY + (row * square);
            float top = MathF.Max(squareTop, y);
            float height = MathF.Min(squareTop + square, bottom) - top;
            if (height <= 0)
                continue;
            for (int column = firstColumn; column < lastColumn; column++)
            {
                if (((row + column) & 1) != 0)
                    continue;
                float squareLeft = originX + (column * square);
                float left = MathF.Max(squareLeft, x);
                float width = MathF.Min(squareLeft + square, right) - left;
                if (width > 0)
                    ctx.FillRectangle(left, top, width, height, alternate);
            }
        }
    }
}
