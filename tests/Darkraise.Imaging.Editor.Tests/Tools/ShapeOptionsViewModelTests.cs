using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Vector;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

/// <summary>
/// The Shapes tool's options strip (FR-TXT-07).
///
/// <para>Most of these are about the two places the strip's settings turn into engine values:
/// <c>ToDescriptor</c> for a new gesture and <c>ToContent</c> for editing a shape that already exists.
/// The rules those two share have to agree, which is why they are tested side by side rather than
/// separately.</para>
/// </summary>
public sealed class ShapeOptionsViewModelTests
{
    private static readonly ColorRgba Blue = new(40, 80, 220, 255);
    private static readonly ColorRgba Red = new(220, 40, 40, 255);

    private static RectangleGeometry Rect() => new(new RectD(0, 0, 10, 10), 0);

    [Fact]
    public void ADescriptorCarriesTheStripsKindFillAndStroke()
    {
        var vm = new ShapeOptionsViewModel
        {
            Kind = ShapeKind.Ellipse,
            Fill = Blue,
            HasFill = true,
            Stroke = Red,
            HasStroke = true,
            StrokeWidth = 6,
        };

        var d = vm.ToDescriptor();

        Assert.Equal(ShapeKind.Ellipse, d.Kind);
        Assert.Equal(Blue, Assert.IsType<SolidPaint>(d.Fill).Color);
        Assert.NotNull(d.Stroke);
        var stroke = d.Stroke;
        Assert.Equal(6, stroke.Width);
        Assert.Equal(Red, Assert.IsType<SolidPaint>(stroke.Paint).Color);
    }

    /// <summary>
    /// "No fill" is a real answer, and <see cref="ShapeContent"/> models it as a NULL paint rather than
    /// a transparent one. The two composite identically and read differently in a saved file and in the
    /// layers panel, so the strip must produce the null.
    /// </summary>
    [Fact]
    public void ClearingFill_ProducesNoPaintRatherThanATransparentOne()
    {
        var vm = new ShapeOptionsViewModel { HasFill = false, HasStroke = true };

        Assert.Null(vm.ToDescriptor().Fill);
        Assert.Null(vm.ToContent(Rect()).Fill);
    }

    /// <summary>
    /// A bare <c>LineGeometry</c> has no region to fill — its own header says so — so a line gets a
    /// stroke even where the strip has none. Without this a person could pick Line, drag, and produce
    /// nothing at all while every control looked set.
    /// </summary>
    [Fact]
    public void ALine_AlwaysGetsAStrokeAndNeverAFill()
    {
        var vm = new ShapeOptionsViewModel
        {
            Kind = ShapeKind.Line,
            HasFill = true,
            HasStroke = false,
        };

        var d = vm.ToDescriptor();

        Assert.Null(d.Fill);
        Assert.NotNull(d.Stroke);

        var content = vm.ToContent(new LineGeometry(default, new PointD(10, 10), default, default));
        Assert.Null(content.Fill);
        Assert.NotNull(content.Stroke);
    }

    [Fact]
    public void CornerRadius_AppliesToARectangleAndIsIgnoredElsewhere()
    {
        var vm = new ShapeOptionsViewModel { CornerRadius = 12 };

        var rect = Assert.IsType<RectangleGeometry>(vm.ToContent(Rect()).Geometry);
        Assert.Equal(12, rect.CornerRadius);

        // Offered for every kind and simply ignored where it means nothing, so a strip rebuild is never
        // needed just because the kind changed.
        var ellipse = new EllipseGeometry(new RectD(0, 0, 10, 10));
        Assert.Same(ellipse, vm.ToContent(ellipse).Geometry);
        Assert.False(new ShapeOptionsViewModel { Kind = ShapeKind.Ellipse }.SupportsCornerRadius);
        Assert.True(vm.SupportsCornerRadius);
    }

    [Fact]
    public void StrokeWidthIsClamped()
    {
        var vm = new ShapeOptionsViewModel { StrokeWidth = 100_000 };
        Assert.Equal(ShapeOptionsViewModel.MaxStrokeWidth, vm.StrokeWidth);

        vm.StrokeWidth = -5;
        Assert.Equal(ShapeOptionsViewModel.MinStrokeWidth, vm.StrokeWidth);
    }

    /// <summary>
    /// Re-entering a shape the app never authored: the strip has to show what is on the picture, or the
    /// first control a person touches would silently rewrite the rest of the shape from stale defaults.
    /// </summary>
    [Fact]
    public void LoadFrom_ShowsWhatIsActuallyOnThePicture()
    {
        var vm = new ShapeOptionsViewModel();
        var content = new ShapeContent(
            new RectangleGeometry(new RectD(0, 0, 40, 20), 7),
            new SolidPaint(Blue),
            new ShapeStroke(new SolidPaint(Red), 4, StrokeAlignment.Center, [], 0),
            Matrix3x2D.Identity
        );

        vm.LoadFrom(content);

        Assert.Equal(ShapeKind.Rectangle, vm.Kind);
        Assert.Equal(7, vm.CornerRadius);
        Assert.True(vm.HasFill);
        Assert.Equal(Blue, vm.Fill);
        Assert.True(vm.HasStroke);
        Assert.Equal(Red, vm.Stroke);
        Assert.Equal(4, vm.StrokeWidth);
    }

    [Fact]
    public void LoadFrom_AFillLessShape_ClearsTheFillFlag()
    {
        var vm = new ShapeOptionsViewModel { HasFill = true };

        vm.LoadFrom(
            new ShapeContent(
                new EllipseGeometry(new RectD(0, 0, 10, 10)),
                null,
                new ShapeStroke(new SolidPaint(Red), 2, StrokeAlignment.Center, [], 0),
                Matrix3x2D.Identity
            )
        );

        Assert.False(vm.HasFill);
        Assert.Equal(ShapeKind.Ellipse, vm.Kind);
    }

    [Fact]
    public void SettingsRoundTrip()
    {
        var vm = new ShapeOptionsViewModel
        {
            Kind = ShapeKind.Line,
            Fill = Blue,
            HasFill = false,
            Stroke = Red,
            HasStroke = true,
            StrokeWidth = 9,
            CornerRadius = 3,
        };

        var loaded = new ShapeOptionsViewModel();
        loaded.Load(
            new ToolOptionsSettings
            {
                Shape = new ShapeOptions(
                    vm.Kind,
                    vm.Fill.R,
                    vm.Fill.G,
                    vm.Fill.B,
                    vm.Fill.A,
                    vm.HasFill,
                    vm.Stroke.R,
                    vm.Stroke.G,
                    vm.Stroke.B,
                    vm.Stroke.A,
                    vm.HasStroke,
                    vm.StrokeWidth,
                    vm.CornerRadius
                ),
            }
        );

        Assert.Equal(vm.Kind, loaded.Kind);
        Assert.Equal(vm.Fill, loaded.Fill);
        Assert.Equal(vm.HasFill, loaded.HasFill);
        Assert.Equal(vm.Stroke, loaded.Stroke);
        Assert.Equal(vm.HasStroke, loaded.HasStroke);
        Assert.Equal(vm.StrokeWidth, loaded.StrokeWidth);
        Assert.Equal(vm.CornerRadius, loaded.CornerRadius);
    }
}
