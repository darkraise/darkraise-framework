using System.Globalization;
using Darkraise.Text.Fonts;

namespace Darkraise.Tests.Fonts;

// Keeps an outline as the corpus writes it: an operator followed by its coordinates.
internal sealed class OutlineRecorder : IGlyphOutlineSink
{
    public List<(char Operator, float[] Values)> Steps { get; } = [];

    public void MoveTo(float x, float y) => Steps.Add(('M', [x, y]));

    public void LineTo(float x, float y) => Steps.Add(('L', [x, y]));

    public void QuadraticTo(float controlX, float controlY, float x, float y) => Steps.Add(('Q', [controlX, controlY, x, y]));

    public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
        Steps.Add(('C', [control1X, control1Y, control2X, control2Y, x, y]));

    public void Close() => Steps.Add(('Z', []));

    public override string ToString() =>
        string.Join(
            ' ',
            Steps.SelectMany(step =>
                (string[])[step.Operator.ToString(), .. step.Values.Select(value => value.ToString(CultureInfo.InvariantCulture))]
            )
        );
}
