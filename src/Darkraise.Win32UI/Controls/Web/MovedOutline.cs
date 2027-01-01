using Darkraise.Text.Fonts;

namespace Darkraise.Win32UI.Controls.Web;

// Hands outlines on from another place, and in another size.
internal sealed class MovedOutline(IGlyphOutlineSink sink, float left, float top = 0, float scale = 1) : IGlyphOutlineSink
{
    public void MoveTo(float x, float y) => sink.MoveTo(X(x), Y(y));

    public void LineTo(float x, float y) => sink.LineTo(X(x), Y(y));

    public void QuadraticTo(float controlX, float controlY, float x, float y) =>
        sink.QuadraticTo(X(controlX), Y(controlY), X(x), Y(y));

    public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
        sink.CubicTo(X(control1X), Y(control1Y), X(control2X), Y(control2Y), X(x), Y(y));

    public void Close() => sink.Close();

    private float X(float x) => left + x * scale;

    private float Y(float y) => top + y * scale;
}
