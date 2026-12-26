namespace Darkraise.Text.Fonts;

internal static class ExtentBox
{
    // HarfBuzz's CFF extents: an axis whose control points span nothing has neither bearing nor size.
    public static FontBounds FromControlPoints(FontBounds? points)
    {
        if (points is not { } b)
        {
            return default;
        }

        (float xMin, float xMax) = b.XMin < b.XMax ? (b.XMin, b.XMax) : (0f, 0f);
        (float yMin, float yMax) = b.YMin < b.YMax ? (b.YMin, b.YMax) : (0f, 0f);
        return new FontBounds(xMin, yMin, xMax, yMax);
    }
}
