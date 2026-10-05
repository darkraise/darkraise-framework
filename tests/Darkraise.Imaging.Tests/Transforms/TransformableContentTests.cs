using System.Collections.Immutable;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Vector;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Xunit;

namespace Darkraise.Imaging.Tests.Transforms;

// T6 ITransformableContent adapters (doc 07 §Transform adapter, FR-DOC-11). Text composes an affine into its
// editable transform and stays parametric; shapes bake an affine into geometry — axis-aligned scale+translate
// folds into the parameters, residual rotation/shear composes into the shape's Transform. The brief's
// command-returning shape is superseded by X8's landed seam (bool TryApplyTransform(model, out content)), so
// these assert the returned content's composed Transform / folded parameters.
public sealed class TransformableContentTests
{
    private static readonly ColorRgba Blue = new(40, 80, 220, 255);
    private static readonly ColorRgba Black = new(0, 0, 0, 255);

    private static TextContent PointText(string text) =>
        new()
        {
            Kind = TextKind.Point,
            Text = text,
            Style = new TextStyle
            {
                FontFamily = "Segoe UI",
                Weight = new FontWeight(400),
                SizePt = 24,
                Color = Black,
            },
            Anchor = new PointD(10, 20),
        };

    private static ShapeContent Rect(double x, double y, double w, double h, double radius = 0) =>
        new(
            new RectangleGeometry(new RectD(x, y, w, h), radius),
            new SolidPaint(Blue),
            Stroke: null,
            Matrix3x2D.Identity
        );

    [Fact]
    public void Affine_OnText_ComposesContentTransform_StaysEditable()
    {
        var text = PointText("edit me");
        var m = Matrix3x2D.Rotation(0.2);

        bool ok = text.TryApplyTransform(TransformModel.Affine(m), out var transformed);

        Assert.True(ok);
        var t = Assert.IsType<TextContent>(transformed);
        Assert.Equal(m * Matrix3x2D.Identity, t.Transform); // composed onto the editable transform
        Assert.Equal("edit me", t.Text); // still the same parametric text — not rasterized
    }

    [Fact]
    public void Affine_OnText_ComposesOverExistingTransform()
    {
        var text = PointText("x") with { Transform = Matrix3x2D.Translation(5, 7) };
        var m = Matrix3x2D.Scale(2, 2);

        text.TryApplyTransform(TransformModel.Affine(m), out var transformed);

        var t = (TextContent)transformed!;
        Assert.Equal(m * Matrix3x2D.Translation(5, 7), t.Transform); // M · existing
    }

    [Fact]
    public void Affine_ScaleOnRectangle_FoldsIntoRectParams_NotResidualTransform()
    {
        var rect = Rect(10, 20, 100, 60);
        var m = Matrix3x2D.Scale(2, 3); // axis-aligned, non-uniform, no stroke/radius: folds losslessly

        rect.TryApplyTransform(TransformModel.Affine(m), out var transformed);

        var shape = (ShapeContent)transformed!;
        var geom = Assert.IsType<RectangleGeometry>(shape.Geometry);
        Assert.Equal(new RectD(20, 60, 200, 180), geom.Rect); // params scaled: x*2, y*3, w*2, h*3
        Assert.Equal(Matrix3x2D.Identity, shape.Transform); // no residual transform
    }

    [Fact]
    public void Affine_RotateOnShape_Composes_ParamsUnchanged_TransformIsMatrix()
    {
        var rect = Rect(10, 20, 100, 60);
        var m = Matrix3x2D.Rotation(0.4);

        rect.TryApplyTransform(TransformModel.Affine(m), out var transformed);

        var shape = (ShapeContent)transformed!;
        var geom = Assert.IsType<RectangleGeometry>(shape.Geometry);
        Assert.Equal(new RectD(10, 20, 100, 60), geom.Rect); // parameters untouched
        Assert.Equal(m, shape.Transform); // full matrix composed as the residual
    }

    [Fact]
    public void Affine_UniformScale_FoldsCornerRadiusAndStrokeWidth()
    {
        var content = new ShapeContent(
            new RectangleGeometry(new RectD(0, 0, 100, 100), 10),
            new SolidPaint(Blue),
            new ShapeStroke(
                new SolidPaint(Black),
                4,
                StrokeAlignment.Center,
                ImmutableArray.Create(6.0, 3.0),
                2
            ),
            Matrix3x2D.Identity
        );

        content.TryApplyTransform(TransformModel.Affine(Matrix3x2D.Scale(2, 2)), out var t);

        var shape = (ShapeContent)t!;
        var geom = (RectangleGeometry)shape.Geometry;
        Assert.Equal(new RectD(0, 0, 200, 200), geom.Rect);
        Assert.Equal(20, geom.CornerRadius); // radius scales with the uniform factor
        Assert.Equal(8, shape.Stroke!.Width); // stroke width scales too
        Assert.Equal([12.0, 6.0], shape.Stroke!.DashPattern.ToArray()); // dash arc lengths scale
        Assert.Equal(4, shape.Stroke!.DashOffset);
        Assert.Equal(Matrix3x2D.Identity, shape.Transform);
    }

    [Fact]
    public void Affine_NonUniformScale_OnRoundedRect_Composes_RatherThanDistortCorners()
    {
        var rounded = new ShapeContent(
            new RectangleGeometry(new RectD(0, 0, 100, 100), 10),
            new SolidPaint(Blue),
            Stroke: null,
            Matrix3x2D.Identity
        );
        var m = Matrix3x2D.Scale(2, 3); // non-uniform: rounded corners can't fold losslessly

        rounded.TryApplyTransform(TransformModel.Affine(m), out var t);

        var shape = (ShapeContent)t!;
        var geom = (RectangleGeometry)shape.Geometry;
        Assert.Equal(new RectD(0, 0, 100, 100), geom.Rect); // parameters untouched
        Assert.Equal(10, geom.CornerRadius);
        Assert.Equal(m, shape.Transform); // composed instead
    }

    [Fact]
    public void Affine_UniformScale_OnLine_TransformsEndpoints()
    {
        var line = new ShapeContent(
            new LineGeometry(
                new PointD(10, 10),
                new PointD(20, 30),
                ArrowheadSpec.None,
                new ArrowheadSpec(ArrowheadKind.Triangle, 4, 3)
            ),
            Fill: null,
            new ShapeStroke(new SolidPaint(Black), 4, StrokeAlignment.Center, [], 0),
            Matrix3x2D.Identity
        );

        line.TryApplyTransform(
            TransformModel.Affine(Matrix3x2D.Translation(5, 5) * Matrix3x2D.Scale(2, 2)),
            out var t
        );

        var shape = (ShapeContent)t!;
        var geom = (LineGeometry)shape.Geometry;
        Assert.Equal(new PointD(25, 25), geom.Start); // (10,10)*2 + (5,5)
        Assert.Equal(new PointD(45, 65), geom.End); // (20,30)*2 + (5,5)
        Assert.Equal(8, shape.Stroke!.Width); // uniform scale folds stroke width
        Assert.Equal(ArrowheadKind.Triangle, geom.EndCap.Kind); // caps ride the stroke width, unchanged
        Assert.Equal(Matrix3x2D.Identity, shape.Transform);
    }

    // Returned content must be the SAME concrete record type so PerTypeTransform's rebuild cast succeeds.
    [Fact]
    public void ReturnedContent_KeepsConcreteType_ForRebuildCast()
    {
        PointText("x")
            .TryApplyTransform(TransformModel.Affine(Matrix3x2D.Scale(2, 2)), out var text);
        Rect(0, 0, 10, 10)
            .TryApplyTransform(TransformModel.Affine(Matrix3x2D.Scale(2, 2)), out var shape);
        Assert.IsType<TextContent>(text);
        Assert.IsType<ShapeContent>(shape);
    }

    // Implementing the interface must not change record value equality (structural, not identity based).
    [Fact]
    public void ImplementingInterface_PreservesRecordValueEquality()
    {
        Assert.Equal(PointText("same"), PointText("same"));
        Assert.NotEqual(PointText("a"), PointText("b"));
        Assert.Equal(Rect(0, 0, 10, 10), Rect(0, 0, 10, 10));

        PointText("a").TryApplyTransform(TransformModel.Affine(Matrix3x2D.Scale(2, 2)), out var t);
        Assert.NotEqual(PointText("a"), (TextContent)t!); // transformed differs by its Transform
    }
}
