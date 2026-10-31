namespace Darkraise.Games.DontStarve.Formats;

/// <summary>
/// Finds room for one more image in an existing atlas page without touching any stored 4 x 4 block another region
/// touches. Block rows are anchored at the stored bottom row, so top-down row y lies in block row (H - 1 - y) / 4.
/// </summary>
public static class AtlasFreeSpace
{
    /// <summary>
    /// The first free position, scanning rows top-down and columns left to right. Candidate columns are multiples of
    /// 4; candidate rows are 0 and every row on which a stored block starts. Null when nothing fits.
    /// </summary>
    public static (int X, int Y)? Find(
        int canvasWidth,
        int canvasHeight,
        IReadOnlyList<AtlasRect> occupied,
        int width,
        int height
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(canvasWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(canvasHeight);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (width > canvasWidth || height > canvasHeight)
            return null;

        int columns = (canvasWidth + 3) / 4,
            rows = (canvasHeight + 3) / 4;
        var owner = new int[columns * rows];
        Array.Fill(owner, -1);
        var clipped = new List<AtlasRect>();
        foreach (var r in occupied)
        {
            int left = Math.Max(0, r.X),
                top = Math.Max(0, r.Y),
                right = Math.Min(canvasWidth, r.X + r.Width),
                bottom = Math.Min(canvasHeight, r.Y + r.Height);
            if (right <= left || bottom <= top)
                continue;
            var c = new AtlasRect(left, top, right - left, bottom - top);
            int index = clipped.Count;
            clipped.Add(c);
            for (int row = (canvasHeight - (c.Y + c.Height)) / 4; row <= (canvasHeight - 1 - c.Y) / 4; row++)
            for (int col = c.X / 4; col <= (c.X + c.Width - 1) / 4; col++)
                owner[row * columns + col] = index;
        }

        int y = 0;
        while (y + height <= canvasHeight)
        {
            int x = 0;
            int? minBottom = null;
            while (x + width <= canvasWidth)
            {
                int hit = FirstOwner(owner, columns, canvasHeight, x, y, width, height);
                if (hit < 0)
                    return (x, y);
                var b = clipped[hit];
                x = (b.X + b.Width + 3) & ~3;
                minBottom = Math.Min(minBottom ?? int.MaxValue, b.Y + b.Height);
            }
            int t = Math.Max(minBottom ?? y + 1, y + 1);
            y = t + (((canvasHeight - t) % 4) + 4) % 4;
        }
        return null;
    }

    private static int FirstOwner(int[] owner, int columns, int canvasHeight, int x, int y, int width, int height)
    {
        for (int row = (canvasHeight - (y + height)) / 4; row <= (canvasHeight - 1 - y) / 4; row++)
        for (int col = x / 4; col <= (x + width - 1) / 4; col++)
            if (owner[row * columns + col] is var o and >= 0)
                return o;
        return -1;
    }
}
