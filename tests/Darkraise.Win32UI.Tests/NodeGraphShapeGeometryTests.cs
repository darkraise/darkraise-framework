namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;

public class NodeGraphShapeGeometryTests
{
    private static readonly GraphShape[] Polygonal =
    [
        GraphShape.Rectangle,
        GraphShape.RoundedRectangle,
        GraphShape.Diamond,
        GraphShape.Parallelogram,
        GraphShape.Hexagon,
        GraphShape.Triangle,
    ];

    private static IEnumerable<GraphPoint> EightDirections(float w, float h)
    {
        var c = new GraphPoint(w / 2f, h / 2f);
        for (int i = 0; i < 8; i++)
        {
            float a = i * MathF.PI / 4f;
            yield return new GraphPoint(c.X + MathF.Cos(a) * 1000f, c.Y + MathF.Sin(a) * 1000f);
        }
    }

    [Fact]
    public void EveryPolygonalPerimeterPointLiesInsideTheBoundsAndOffCentre()
    {
        foreach (var shape in Polygonal)
        {
            var g = ShapeGeometryRegistry.For(shape);
            foreach (var target in EightDirections(120f, 60f))
            {
                var p = g.PerimeterToward(120f, 60f, target);
                Assert.InRange(p.X, -0.5f, 120.5f);
                Assert.InRange(p.Y, -0.5f, 60.5f);
                float dx = p.X - 60f,
                    dy = p.Y - 30f;
                Assert.True(dx * dx + dy * dy > 100f, $"{shape} returned the centre");
            }
        }
    }

    [Fact]
    public void RectanglePerimeterHitsTheFacingSide()
    {
        var g = ShapeGeometryRegistry.For(GraphShape.Rectangle);
        Assert.Equal(new GraphPoint(120f, 30f), g.PerimeterToward(120f, 60f, new GraphPoint(500f, 30f)));
        Assert.Equal(new GraphPoint(60f, 0f), g.PerimeterToward(120f, 60f, new GraphPoint(60f, -500f)));
    }

    [Fact]
    public void DiamondPerimeterLiesOnItsEdgeNotTheBoundingBox()
    {
        var g = ShapeGeometryRegistry.For(GraphShape.Diamond);
        // Toward the top-right corner: the diamond edge from (60,0) to (120,30) crosses the diagonal at (90,15).
        var p = g.PerimeterToward(120f, 60f, new GraphPoint(120f, 0f));
        Assert.Equal(90f, p.X, 1);
        Assert.Equal(15f, p.Y, 1);
    }

    [Fact]
    public void EllipsePerimeterIsOnTheEllipse()
    {
        var g = ShapeGeometryRegistry.For(GraphShape.Ellipse);
        foreach (var target in EightDirections(120f, 60f))
        {
            var p = g.PerimeterToward(120f, 60f, target);
            float nx = (p.X - 60f) / 60f,
                ny = (p.Y - 30f) / 30f;
            Assert.Equal(1f, nx * nx + ny * ny, 2);
        }
    }

    [Fact]
    public void ATargetAtTheCentreReturnsTheRightSide()
    {
        var g = ShapeGeometryRegistry.For(GraphShape.Rectangle);
        Assert.Equal(new GraphPoint(120f, 30f), g.PerimeterToward(120f, 60f, new GraphPoint(60f, 30f)));
    }

    [Fact]
    public void LabelRectsFollowPlacement()
    {
        var g = ShapeGeometryRegistry.For(GraphShape.Rectangle);
        var inside = g.LabelRect(120f, 60f, LabelPlacement.Inside);
        var below = g.LabelRect(120f, 60f, LabelPlacement.Below);
        var above = g.LabelRect(120f, 60f, LabelPlacement.Above);

        Assert.True(inside.X > 0f && inside.Y > 0f && inside.X + inside.Width < 120f && inside.Y + inside.Height < 60f);
        Assert.True(below.Y >= 60f);
        Assert.True(above.Y + above.Height <= 0f);
    }

    [Fact]
    public void OutlinesEmitAClosedFigure()
    {
        foreach (var shape in Polygonal)
        {
            var path = new CountingPath();
            ShapeGeometryRegistry.For(shape).Outline(path, 120f, 60f, 6f);
            Assert.True(path.Points >= 3, $"{shape} emitted {path.Points} points");
            Assert.True(path.Closed, $"{shape} did not close");
        }
    }

    private static readonly GraphShape[] Curved =
    [
        GraphShape.Cylinder,
        GraphShape.Document,
        GraphShape.Cloud,
        GraphShape.Text,
        GraphShape.StickyNote,
    ];

    [Fact]
    public void EveryCurvedPerimeterPointLiesInsideTheBoundsAndOffCentre()
    {
        foreach (var shape in Curved)
        {
            var g = ShapeGeometryRegistry.For(shape);
            foreach (var target in EightDirections(120f, 80f))
            {
                var p = g.PerimeterToward(120f, 80f, target);
                Assert.InRange(p.X, -0.5f, 120.5f);
                Assert.InRange(p.Y, -0.5f, 80.5f);
                float dx = p.X - 60f,
                    dy = p.Y - 40f;
                Assert.True(dx * dx + dy * dy > 100f, $"{shape} returned the centre");
            }
        }
    }

    [Fact]
    public void ACloudIsNarrowerThanItsBoxBetweenLobes()
    {
        var g = ShapeGeometryRegistry.For(GraphShape.Cloud);
        var lobe = g.PerimeterToward(120f, 80f, new GraphPoint(1000f, 40f));
        var between = g.PerimeterToward(120f, 80f, new GraphPoint(60f + 1000f * MathF.Cos(0.5f), 40f + 1000f * MathF.Sin(0.5f)));
        float lobeR = MathF.Sqrt((lobe.X - 60f) * (lobe.X - 60f) + (lobe.Y - 40f) * (lobe.Y - 40f));
        float betweenR = MathF.Sqrt((between.X - 60f) * (between.X - 60f) + (between.Y - 40f) * (between.Y - 40f));
        Assert.True(betweenR < lobeR, "the cloud outline should dip between lobes");
    }

    [Fact]
    public void CylinderTopIsCurvedButSidesAreStraight()
    {
        var g = ShapeGeometryRegistry.For(GraphShape.Cylinder);
        Assert.Equal(120f, g.PerimeterToward(120f, 80f, new GraphPoint(1000f, 40f)).X, 1);
        Assert.True(g.PerimeterToward(120f, 80f, new GraphPoint(60f, -1000f)).Y < 1f);
    }

    internal sealed class CountingPath : Darkraise.Win32UI.Graphics.IPathBuilder
    {
        public int Points;
        public bool Closed;

        public void MoveTo(float x, float y) => Points++;

        public void LineTo(float x, float y) => Points++;

        public void ArcTo(float x, float y, float w, float h, float startAngle, float sweepAngle) => Points++;

        public void BezierTo(float cx1, float cy1, float cx2, float cy2, float x, float y) => Points++;

        public void AddLine(float x1, float y1, float x2, float y2) => Points += 2;

        public void AddArc(float x, float y, float w, float h, float startAngle, float sweepAngle) => Points++;

        public void AddEllipse(float x, float y, float w, float h)
        {
            Points += 4;
            Closed = true;
        }

        public void AddBezier(float x1, float y1, float cx1, float cy1, float cx2, float cy2, float x2, float y2) => Points += 2;

        public void AddRoundedRect(float x, float y, float w, float h, float radius)
        {
            Points += 4;
            Closed = true;
        }

        public void CloseFigure() => Closed = true;

        public void StartFigure() { }

        public void Dispose() { }
    }
}
