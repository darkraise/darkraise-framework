using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

public sealed class SelectionPortTests
{
    [Fact]
    public async Task RectangleSpecCarriesItsDocumentRect()
    {
        var spec = SelectionShapeSpec.Rectangle(new RectD(4, 5, 10, 20));
        var port = new FakeSelectionPort();

        var result = await port.SetShapeAsync(spec, SelectionCombineMode.Replace);

        Assert.True(result.Applied);
        Assert.Null(result.RefusalReason);
        var recorded = Assert.Single(port.Shapes);
        Assert.Equal(new RectD(4, 5, 10, 20), recorded.Shape.Rect);
        Assert.Equal(SelectionCombineMode.Replace, recorded.Mode);
    }

    [Fact]
    public void EllipseSpecCarriesItsBoundsAndNotARect()
    {
        var spec = SelectionShapeSpec.Ellipse(new RectD(0, 0, 30, 10));

        Assert.Null(spec.Rect);
        Assert.Equal(new RectD(0, 0, 30, 10), spec.EllipseBounds);
    }

    [Fact]
    public void RefusalCarriesAReasonAndNotAnApplication()
    {
        var result = SelectionResult.Refused("Nothing to reselect.");

        Assert.False(result.Applied);
        Assert.Equal("Nothing to reselect.", result.RefusalReason);
    }

    [Fact]
    public void PolygonSpecRejectsFewerThanThreePoints()
    {
        Assert.Throws<ArgumentException>(() =>
            SelectionShapeSpec.Polygon([new PointD(0, 0), new PointD(1, 1)])
        );
    }

    [Fact]
    public void PolygonSpecKeepsThreeOrMorePoints()
    {
        ImmutableArray<PointD> points = [new(0, 0), new(10, 0), new(10, 10)];

        var spec = SelectionShapeSpec.Polygon(points);

        Assert.Equal(3, spec.Points.Length);
    }

    [Fact]
    public async Task EachGlobalOperationIsDistinguishable()
    {
        var port = new FakeSelectionPort();

        await port.SelectAllAsync();
        await port.DeselectAsync();
        await port.ReselectAsync();
        await port.InvertAsync();

        Assert.Equal(["SelectAll", "Deselect", "Reselect", "Invert"], port.Globals);
    }

    [Fact]
    public async Task ARefusalIsOneShotSoATestSaysWhichCallFails()
    {
        var port = new FakeSelectionPort { NextRefusal = "Nothing to reselect." };

        var refused = await port.ReselectAsync();
        var next = await port.ReselectAsync();

        Assert.Equal("Nothing to reselect.", refused.RefusalReason);
        Assert.True(next.Applied);
    }
}
