namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// SVG arc (A/a) flag parsing (§M #43). Per the SVG grammar, large-arc-flag and sweep-flag are
/// single characters '0'/'1' that may be immediately followed by the next number with no separator
/// ("a25 25 -30 0150 -25" means flags 0,1 then x=50) — a general float scanner misreads them.
/// </summary>
public class SvgPathParserArcFlagTests
{
    private sealed class RecordingPathBuilder : IPathBuilder
    {
        public readonly List<(float X, float Y)> Points = [];

        public void MoveTo(float x, float y) => Points.Add((x, y));

        public void LineTo(float x, float y) => Points.Add((x, y));

        public void ArcTo(float x, float y, float w, float h, float startAngle, float sweepAngle) { }

        public void BezierTo(float cx1, float cy1, float cx2, float cy2, float x, float y) => Points.Add((x, y));

        public void AddLine(float x1, float y1, float x2, float y2) => Points.Add((x2, y2));

        public void AddArc(float x, float y, float w, float h, float startAngle, float sweepAngle) { }

        public void AddEllipse(float x, float y, float w, float h) { }

        public void AddRoundedRect(float x, float y, float w, float h, float radius) { }

        public void AddBezier(float x1, float y1, float cx1, float cy1, float cx2, float cy2, float x2, float y2) =>
            Points.Add((x2, y2));

        public void CloseFigure() { }

        public void StartFigure() { }

        public void Dispose() { }
    }

    [Fact]
    public void CompactFlags_NoSeparatorBeforeX_ParsesFlagsAsSingleDigits()
    {
        var builder = new RecordingPathBuilder();

        // Flags written as "01" with x=50 fused on: large-arc=0, sweep=1, endpoint (50, -25).
        SvgPathParser.ParseToPath(builder, "M 0 0 a25 25 -30 0150 -25");

        Assert.Equal(50f, builder.Points[^1].X, 3);
        Assert.Equal(-25f, builder.Points[^1].Y, 3);
    }

    [Fact]
    public void CompactFlags_BothFused_ParsesFlagsAsSingleDigits()
    {
        var builder = new RecordingPathBuilder();

        // "118 8": large-arc=1, sweep=1, endpoint (8, 8).
        SvgPathParser.ParseToPath(builder, "M0 0A5 5 0 118 8");

        Assert.Equal(8f, builder.Points[^1].X, 3);
        Assert.Equal(8f, builder.Points[^1].Y, 3);
    }

    [Fact]
    public void SeparatedFlags_StillParse()
    {
        var builder = new RecordingPathBuilder();

        SvgPathParser.ParseToPath(builder, "M0 0 A 5 5 0 1 1 8 8");

        Assert.Equal(8f, builder.Points[^1].X, 3);
        Assert.Equal(8f, builder.Points[^1].Y, 3);
    }
}
