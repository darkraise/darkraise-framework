using System.Collections.Immutable;
using System.Numerics;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class AntsModelTests
{
    private static SelectionOutline Square(ulong version, bool truncated = false) =>
        new(
            version,
            [
                new SelectionPolyline(
                    new Vector2[] { new(0, 0), new(10, 0), new(10, 10), new(0, 10) },
                    IsClosed: true
                ),
            ],
            truncated
        );

    [Fact]
    public void Sync_TransformsDocumentPointsIntoScreenSpace()
    {
        var model = new AntsModel();
        var view = new CanvasViewState(2.0, new PointD(1, 1));

        Assert.True(model.Sync(Square(7), view));

        var line = Assert.Single(model.Screen);
        Assert.True(line.IsClosed);
        Assert.Equal(4, line.Points.Length);
        Assert.Equal(-2.0, line.Points[0].X, 4); // (0 - 1) * 2
        Assert.Equal(-2.0, line.Points[0].Y, 4);
        Assert.Equal(18.0, line.Points[2].X, 4); // (10 - 1) * 2
        Assert.Equal(18.0, line.Points[2].Y, 4);
        Assert.Equal(4, model.VertexCount);
        Assert.True(model.HasGeometry);
    }

    [Fact]
    public void Sync_RebuildsOnVersionChange_AndOnViewChange_ButNotOtherwise()
    {
        var model = new AntsModel();
        var view = new CanvasViewState(1.0, new PointD(0, 0));

        Assert.True(model.Sync(Square(7), view));
        Assert.Equal(1, model.BuildCount);

        Assert.False(model.Sync(Square(7), view)); // same version, same view
        Assert.Equal(1, model.BuildCount);

        Assert.True(model.Sync(Square(8), view)); // new selection version
        Assert.Equal(2, model.BuildCount);

        Assert.True(model.Sync(Square(8), new CanvasViewState(4.0, new PointD(0, 0)))); // zoom
        Assert.Equal(3, model.BuildCount);

        Assert.True(model.Sync(Square(8), new CanvasViewState(4.0, new PointD(3, 0)))); // pan
        Assert.Equal(4, model.BuildCount);
        Assert.Equal(-12.0, model.Screen[0].Points[0].X, 4); // the rebuild really re-transformed
    }

    [Fact]
    public void Sync_WithNoSelection_ClearsGeometryAndResetsThePhase()
    {
        var model = new AntsModel();
        var view = new CanvasViewState(1.0, new PointD(0, 0));
        model.Sync(Square(7), view);
        model.OnTick(100f);
        Assert.NotEqual(0f, model.DashOffset);

        Assert.True(model.Sync(null, view));

        Assert.False(model.HasGeometry);
        Assert.Empty(model.Screen);
        Assert.Equal(0, model.VertexCount);
        Assert.Equal(0f, model.DashOffset);

        Assert.False(model.Sync(null, view)); // already cleared: no second rebuild
        Assert.True(model.Sync(Square(7), view)); // and the cleared cache does not hide a re-sync
    }

    [Fact]
    public void OnTick_AdvancesAtTheDeclaredRate_AndWrapsAtThePatternLength()
    {
        var model = new AntsModel();
        model.Sync(Square(1), new CanvasViewState(1.0, new PointD(0, 0)));

        model.OnTick(100f);
        Assert.Equal(3.0, model.DashOffset, 4); // 100 ms * 0.03 px/ms

        for (var i = 0; i < 10; i++)
            model.OnTick(30f); // +9 px, total 12, one full 8 px pattern plus 4

        Assert.Equal(4.0, model.DashOffset, 3); // wrapped, not 12
        Assert.Equal(8f, model.PatternLength);
    }

    [Fact]
    public void IsSimplified_MirrorsTheEnginesTruncationFlag()
    {
        var model = new AntsModel();
        var view = new CanvasViewState(1.0, new PointD(0, 0));

        model.Sync(Square(1), view);
        Assert.False(model.IsSimplified);

        model.Sync(Square(2, truncated: true), view);
        Assert.True(model.IsSimplified); // engine substituted a coarser pyramid level
    }
}
