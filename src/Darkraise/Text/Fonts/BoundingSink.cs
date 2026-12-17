namespace Darkraise.Text.Fonts;

// Keeps the box of every point sent, control points included, and passes the outline on when there is a sink for it.
internal sealed class BoundingSink(IGlyphOutlineSink? inner = null) : IGlyphOutlineSink
{
    // Null until a point was sent.
    public FontBounds? Bounds { get; private set; }

    public void MoveTo(float x, float y)
    {
        Include(x, y);
        inner?.MoveTo(x, y);
    }

    public void LineTo(float x, float y)
    {
        Include(x, y);
        inner?.LineTo(x, y);
    }

    public void QuadraticTo(float controlX, float controlY, float x, float y)
    {
        Include(controlX, controlY);
        Include(x, y);
        inner?.QuadraticTo(controlX, controlY, x, y);
    }

    public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y)
    {
        Include(control1X, control1Y);
        Include(control2X, control2Y);
        Include(x, y);
        inner?.CubicTo(control1X, control1Y, control2X, control2Y, x, y);
    }

    public void Close() => inner?.Close();

    private void Include(float x, float y) =>
        Bounds = Bounds is { } box
            ? new FontBounds(Math.Min(box.XMin, x), Math.Min(box.YMin, y), Math.Max(box.XMax, x), Math.Max(box.YMax, y))
            : new FontBounds(x, y, x, y);
}
