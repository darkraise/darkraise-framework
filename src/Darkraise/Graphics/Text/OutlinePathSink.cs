using Darkraise.Text.Fonts;

namespace Darkraise.Graphics.Text;

// Keeps an outline as a path.
internal sealed class OutlinePathSink : IGlyphOutlineSink
{
    private readonly PathBuilder _builder = new();

    internal GraphicsPath ToPath() => _builder.ToPath();

    public void MoveTo(float x, float y) => _builder.MoveTo(x, y);

    public void LineTo(float x, float y) => _builder.LineTo(x, y);

    public void QuadraticTo(float controlX, float controlY, float x, float y) => _builder.QuadraticTo(controlX, controlY, x, y);

    public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
        _builder.CubicTo(control1X, control1Y, control2X, control2Y, x, y);

    public void Close() => _builder.Close();
}
