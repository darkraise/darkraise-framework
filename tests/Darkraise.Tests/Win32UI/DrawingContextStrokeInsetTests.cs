namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// T-3.2: <see cref="IDrawingContext.DrawRoundedRect(float, float, float, float, CornerRadius, Color, float)"/>
/// must place a NON-uniform rounded-rect stroke on the same device pixels the uniform overload does.
///
/// Both backends centre a stroke on its geometry, so a hairline traced on the exact bounds straddles two
/// device pixel columns at 50% coverage each — a soft double-width band instead of one crisp line. The
/// uniform primitives dodge this inside the Direct2D backend, which insets the rect it hands to
/// <c>DrawRectangle</c>/<c>DrawRoundedRectangle</c> by half the stroke width. The per-corner overload does
/// not reach that code: it builds a path and calls <c>StrokePath</c>, and a geometry is already baked by
/// the time the backend sees it. The inset therefore has to happen where the path is built.
///
/// Coordinates below are absolute and derived only from this file's own constants, never read back from
/// the value under test.
/// </summary>
[Collection("ThemeManager")]
public class DrawingContextStrokeInsetTests
{
    public DrawingContextStrokeInsetTests() => ThemeManager.Initialize();

    // A radius with two rounded and two square corners — the shape a ButtonGroup end cap uses, and the
    // only shape that reaches the path branch (IsUniform diverts everything else to the float overload).
    private static readonly CornerRadius EndCap = new(8f, 0f, 0f, 8f);
    private static readonly Color Ink = new(20, 184, 165, 153);

    // ── The default interface method, exercised directly ──

    [Fact]
    public void NonUniformStroke_TracesTheGeometryInsetByHalfTheThickness()
    {
        var recorder = new RecordingDrawingContext();
        IDrawingContext ctx = recorder;

        ctx.DrawRoundedRect(10f, 20f, 100f, 50f, EndCap, Ink, 1f);

        var op = Assert.Single(recorder.Rects);
        Assert.Equal("StrokePath", op.Op);
        // 1px stroke centred on x=10.5 covers device column 10 exactly; on x=10 it would smear 9 and 10.
        Assert.Equal(10.5f, op.X);
        Assert.Equal(20.5f, op.Y);
        Assert.Equal(99f, op.W); // 100 − 1
        Assert.Equal(49f, op.H); // 50 − 1
    }

    [Fact]
    public void NonUniformStroke_InsetScalesWithThickness()
    {
        var recorder = new RecordingDrawingContext();
        IDrawingContext ctx = recorder;

        ctx.DrawRoundedRect(10f, 20f, 100f, 50f, EndCap, Ink, 3f);

        var op = Assert.Single(recorder.Rects);
        Assert.Equal("StrokePath", op.Op);
        Assert.Equal(11.5f, op.X); // 10 + 3/2
        Assert.Equal(21.5f, op.Y);
        Assert.Equal(97f, op.W); // 100 − 3
        Assert.Equal(47f, op.H); // 50 − 3
    }

    [Fact]
    public void NonUniformStroke_ShrinksEachRoundedCornerByHalfTheThickness_SquareCornersStaySquare()
    {
        const float Thickness = 2f;
        const float ExpectedCorner = 7f; // authored 8 − 2/2, matching the uniform backend's radius − half
        var recorder = new RecordingDrawingContext();
        IDrawingContext ctx = recorder;

        ctx.DrawRoundedRect(0f, 0f, 100f, 50f, EndCap, Ink, Thickness);

        // The path builder emits each rounded corner as an arc over a (2r x 2r) box anchored at the
        // corner, so the far corner of the top-left arc box pins the radius the stroke was given.
        var points = Assert.Single(recorder.PathPoints);
        var inset = Thickness / 2f;
        Assert.Contains((inset + 2f * ExpectedCorner, inset + 2f * ExpectedCorner), points);
        // Two square corners means exactly two arcs (top-left and bottom-left); a shrunk-to-zero corner
        // would still be square, and an un-shrunk one would put the arc box corner at 16 instead of 14.
        Assert.DoesNotContain((inset + 2f * EndCap.TopLeft, inset + 2f * EndCap.TopLeft), points);
    }

    [Fact]
    public void UniformStroke_IsNotInsetHere_TheBackendOwnsThatInset()
    {
        var recorder = new RecordingDrawingContext();
        IDrawingContext ctx = recorder;

        ctx.DrawRoundedRect(10f, 20f, 100f, 50f, new CornerRadius(8f), Ink, 1f);

        // Guards against a double inset: the uniform overload must still receive the raw bounds, because
        // Direct2DDrawingContext.DrawRoundedRect applies thickness/2 itself.
        var op = Assert.Single(recorder.Rects);
        Assert.Equal("DrawRoundedRect", op.Op);
        Assert.Equal(10f, op.X);
        Assert.Equal(20f, op.Y);
        Assert.Equal(100f, op.W);
        Assert.Equal(50f, op.H);
    }

    [Fact]
    public void NonUniformFill_IsNeverInset()
    {
        var recorder = new RecordingDrawingContext();
        IDrawingContext ctx = recorder;

        ctx.FillRoundedRect(10f, 20f, 100f, 50f, EndCap, Ink);

        // A fill has no stroke to centre, so its geometry is the shape itself. Insetting one would leave
        // a half-pixel gap between a segment's fill and its neighbour.
        var op = Assert.Single(recorder.Rects);
        Assert.Equal("FillPath", op.Op);
        Assert.Equal(10f, op.X);
        Assert.Equal(20f, op.Y);
        Assert.Equal(100f, op.W);
        Assert.Equal(50f, op.H);
    }

    [Fact]
    public void NonUniformStroke_ThickerThanTheRect_DoesNotInvertTheGeometry()
    {
        var recorder = new RecordingDrawingContext();
        IDrawingContext ctx = recorder;

        ctx.DrawRoundedRect(0f, 0f, 4f, 4f, new CornerRadius(2f, 0f, 0f, 2f), Ink, 10f);

        // A negative extent would trace a figure running backwards past the origin, which still strokes
        // something visible; the uniform backend's inverted D2D1_RECT_F degenerates to nothing instead.
        // Asserted on the raw vertices, not the recorded bounding box: the box is built from min/max, so
        // it reports a positive size even for reversed geometry and can never catch this.
        var points = Assert.Single(recorder.PathPoints);
        Assert.NotEmpty(points);
        Assert.All(
            points,
            p =>
            {
                Assert.True(p.X >= 0f, $"vertex ran left of the rect origin: {p.X}");
                Assert.True(p.Y >= 0f, $"vertex ran above the rect origin: {p.Y}");
            }
        );
    }

    // ── The reported defect: a grouped Outline border reading as ~2px and blurry ──

    private const int SegW = 80;
    private const int SegH = 32;

    private static ButtonGroup OutlineGroup(int count)
    {
        var group = new ButtonGroup { IsVisualNode = true };
        for (int i = 0; i < count; i++)
            group.Add(
                new Button
                {
                    Text = "S",
                    Variant = ButtonVariant.Outline,
                    Width = SegW,
                    Height = SegH,
                }
            );
        var size = group.Measure(new Size(2000, 2000));
        group.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
        return group;
    }

    [Fact]
    public void OutlineGroupEndSegments_StrokeOnWholePixelColumns_LikeTheSquareMiddleSegment()
    {
        var group = OutlineGroup(3);
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(group, ctx, group.Width, group.Height);

        // Segments overlap by 1px, so with SegW = 80 they sit at x = 0, 79, 158.
        var border = ThemeManager.Current.Primary.Base.WithAlpha(153);
        var strokes = ctx.Rects.Where(r => r.Op == "StrokePath" && r.Color == border).OrderBy(r => r.X).ToList();
        Assert.Equal(2, strokes.Count); // First and Last take the path branch; Middle is square

        // First: bounds (0,0,80,32) inset by half of a 1px stroke.
        Assert.Equal(0.5f, strokes[0].X);
        Assert.Equal(0.5f, strokes[0].Y);
        Assert.Equal(SegW - 1f, strokes[0].W);
        Assert.Equal(SegH - 1f, strokes[0].H);

        // Last: bounds (158,0,80,32) inset the same way.
        Assert.Equal(158.5f, strokes[1].X);
        Assert.Equal(0.5f, strokes[1].Y);
        Assert.Equal(SegW - 1f, strokes[1].W);
        Assert.Equal(SegH - 1f, strokes[1].H);

        // The square Middle segment keeps taking the axis-aligned primitive with RAW bounds — the
        // Direct2D backend insets those by thickness/2 on its own, landing its left edge on the same
        // stroke centre (79 + 0.5) that First's right edge now reaches (0.5 + 79). One shared column.
        var middle = Assert.Single(ctx.Rects, r => r.Op == "DrawRectangle" && r.Color == border);
        Assert.Equal(SegW - 1f, middle.X);
        Assert.Equal(0f, middle.Y);
        Assert.Equal((float)SegW, middle.W);
        Assert.Equal((float)SegH, middle.H);
        Assert.Equal(strokes[0].X + strokes[0].W, middle.X + middle.Thickness / 2f);
    }

    [Fact]
    public void TwoSegmentOutlineGroup_BothEndCaps_ShareOneSeamColumn()
    {
        // The shipped demo group is two segments, so BOTH are end caps and the whole border took the
        // un-inset path — the case the user reported as "2px and blur".
        var group = OutlineGroup(2);
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(group, ctx, group.Width, group.Height);

        var border = ThemeManager.Current.Primary.Base.WithAlpha(153);
        var strokes = ctx.Rects.Where(r => r.Op == "StrokePath" && r.Color == border).OrderBy(r => r.X).ToList();
        Assert.Equal(2, strokes.Count);

        // Left segment spans device columns 0..79, right segment 79..158: the seam is column 79 alone,
        // reached from both sides. Un-inset, the two strokes covered columns 78, 79 and 80 at partial
        // coverage instead.
        Assert.Equal(0.5f, strokes[0].X);
        Assert.Equal(SegW - 0.5f, strokes[0].X + strokes[0].W);
        Assert.Equal(SegW - 0.5f, strokes[1].X);
        Assert.Equal(2f * SegW - 1.5f, strokes[1].X + strokes[1].W);

        // Every edge sits on a half-integer, which is what puts a 1px stroke inside one whole column.
        foreach (var s in strokes)
        {
            Assert.Equal(0.5f, s.X % 1f);
            Assert.Equal(0.5f, s.Y % 1f);
            Assert.Equal(0.5f, (s.X + s.W) % 1f);
            Assert.Equal(0.5f, (s.Y + s.H) % 1f);
        }
    }
}
