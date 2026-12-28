using Darkraise.Text.Fonts;

namespace Darkraise.Win32UI.Controls.Web;

// Hands outlines on from another place.
internal sealed class MovedOutline(IGlyphOutlineSink sink, float left, float top = 0) : IGlyphOutlineSink
{
    public void MoveTo(float x, float y) => sink.MoveTo(left + x, top + y);

    public void LineTo(float x, float y) => sink.LineTo(left + x, top + y);

    public void QuadraticTo(float controlX, float controlY, float x, float y) =>
        sink.QuadraticTo(left + controlX, top + controlY, left + x, top + y);

    public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
        sink.CubicTo(left + control1X, top + control1Y, left + control2X, top + control2Y, left + x, top + y);

    public void Close() => sink.Close();
}
