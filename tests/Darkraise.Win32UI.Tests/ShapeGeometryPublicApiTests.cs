namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class ShapeGeometryPublicApiTests
{
    private sealed class CountingPathBuilder : IPathBuilder
    {
        public int Ops;

        public void MoveTo(float x, float y) => Ops++;

        public void LineTo(float x, float y) => Ops++;

        public void ArcTo(float x, float y, float w, float h, float startAngle, float sweepAngle) => Ops++;

        public void BezierTo(float cx1, float cy1, float cx2, float cy2, float x, float y) => Ops++;

        public void AddLine(float x1, float y1, float x2, float y2) => Ops++;

        public void AddArc(float x, float y, float w, float h, float startAngle, float sweepAngle) => Ops++;

        public void AddEllipse(float x, float y, float w, float h) => Ops++;

        public void AddBezier(float x1, float y1, float cx1, float cy1, float cx2, float cy2, float x2, float y2) => Ops++;

        public void AddRoundedRect(float x, float y, float w, float h, float radius) => Ops++;

        public void CloseFigure() { }

        public void StartFigure() { }

        public void Dispose() { }
    }

    public static IEnumerable<object[]> Shapes()
    {
        foreach (var shape in System.Enum.GetValues<GraphShape>())
            yield return [shape];
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void EveryShapeOutlinesAndHasALabelRect(GraphShape shape)
    {
        IShapeGeometry geometry = ShapeGeometryRegistry.For(shape);
        var path = new CountingPathBuilder();
        geometry.Outline(path, 200f, 100f, 8f);
        Assert.True(path.Ops > 0, $"{shape} built an empty outline");

        // Events, gateways and the actor hang their label under the glyph even when asked for
        // Inside, so the box test would be wrong for them; a usable label rect is what every
        // consumer needs.
        var label = geometry.LabelRect(200f, 100f, LabelPlacement.Inside);
        Assert.True(label.Width > 0f && label.Height > 0f, $"{shape} label {label} is empty");
        Assert.True(geometry.DefaultSize.Width > 0f && geometry.DefaultSize.Height > 0f, $"{shape} has no default size");
    }
}
