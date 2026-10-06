using System.Collections.Immutable;
using System.Numerics;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>
/// The projection half of the marching-ants overlay, kept out of <see cref="CanvasControl"/>'s paint
/// body so the unit math can be asserted without a drawing context — the same split
/// <c>BrushToolController.OutlineFor</c> uses, and for the same reason: v0.5 shipped that outline drawn
/// in PHYSICAL pixels into a DIP context, which was correct at 100% display scaling and 25–50% wrong at
/// 125% and 150%.
/// </summary>
public sealed class AntsPaintingTests
{
    private static SelectionOutline Square(ulong version = 1) =>
        new(
            version,
            [
                new SelectionPolyline(
                    new Vector2[] { new(0, 0), new(10, 0), new(10, 10), new(0, 10) },
                    IsClosed: true
                ),
            ],
            isTruncated: false
        );

    [Fact]
    public void ProjectionDividesByTheDpiScale()
    {
        var model = new AntsModel();
        // Scale 2.0 with the origin at (0,0): document (10,10) is PHYSICAL (20,20).
        model.Sync(Square(), new CanvasViewState(2.0, new PointD(0, 0)));

        var dips = CanvasControl.AntsInDips(model, dpiScale: 1.5);

        // Physical 20 into a DIP context at 150% scaling is 20 / 1.5 = 13.333…, not 20.
        var line = Assert.Single(dips);
        Assert.Equal(0.0, line.Points[0].X, 4);
        Assert.Equal(20.0 / 1.5, line.Points[2].X, 4);
        Assert.Equal(20.0 / 1.5, line.Points[2].Y, 4);
        Assert.True(line.IsClosed);
    }

    [Fact]
    public void AtUnitDpiTheProjectionIsThePhysicalGeometry()
    {
        var model = new AntsModel();
        model.Sync(Square(), new CanvasViewState(2.0, new PointD(0, 0)));

        var dips = CanvasControl.AntsInDips(model, dpiScale: 1.0);

        // The case v0.5's bug was invisible in. Kept so the divide cannot be "fixed" back out by
        // someone reading only this half of the pair.
        Assert.Equal(20.0, Assert.Single(dips).Points[2].X, 4);
    }

    [Fact]
    public void NoGeometryProjectsToNothing()
    {
        var model = new AntsModel();

        Assert.Empty(CanvasControl.AntsInDips(model, dpiScale: 1.0));
    }

    [Fact]
    public void ANonPositiveDpiScaleIsTreatedAsUnitRatherThanDividingByZero()
    {
        var model = new AntsModel();
        model.Sync(Square(), new CanvasViewState(1.0, new PointD(0, 0)));

        // Window.DpiScale should never be zero, but a paint that divided by one would put the ants at
        // infinity and take the whole frame down rather than drawing them in the wrong place.
        Assert.Equal(10.0, CanvasControl.AntsInDips(model, dpiScale: 0).Single().Points[2].X, 4);
    }

    [Fact]
    public void TheDashPhaseAdvancesWithTheFrameTickAndWraps()
    {
        var model = new AntsModel();

        model.OnTick(100f);

        // 100 ms x 0.03 px/ms = 3 px along an 8 px pattern.
        Assert.Equal(3.0, model.DashOffset, 4);

        model.OnTick(1000f); // 30 px more: (3 + 30) % 8 = 1
        Assert.Equal(1.0, model.DashOffset, 4);
    }
}
