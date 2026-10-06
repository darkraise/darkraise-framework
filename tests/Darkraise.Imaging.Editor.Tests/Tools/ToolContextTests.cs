using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public class ToolContextTests
{
    [Fact]
    public void AContextWithNoDocumentOffersNoPaintPort()
    {
        var context = new ToolContext(
            () => new CanvasViewState(1.0, new PointD(0, 0)),
            _ => { },
            new ToolColorState(),
            () => null,
            () => null
        );

        Assert.Null(context.GetPaint());
        Assert.Null(context.GetTargetLayer());
    }

    [Fact]
    public void AContextWithADocumentOffersBoth()
    {
        var paint = new FakePaintPort();
        var layer = new LayerId(7);
        var context = new ToolContext(
            () => new CanvasViewState(1.0, new PointD(0, 0)),
            _ => { },
            new ToolColorState(),
            () => paint,
            () => layer
        );

        Assert.Same(paint, context.GetPaint());
        Assert.Equal(layer, context.GetTargetLayer());
    }

    [Fact]
    public void AContextWithNoEditSeamOffersNoEditPort()
    {
        var context = EmptyContext();

        Assert.Null(context.GetEdit?.Invoke());
    }

    [Fact]
    public void AContextWithAnEditSeamOffersThePort()
    {
        var port = new FakeLayerEditPort();
        var context = EmptyContext() with { GetEdit = () => port };

        Assert.Same(port, context.GetEdit!.Invoke());
    }

    [Fact]
    public void AContextWithNoCanvasSizeSeamOffersNoSize()
    {
        var context = EmptyContext();

        Assert.Null(context.GetCanvasSize?.Invoke());
    }

    [Fact]
    public void AContextWithACanvasSizeSeamOffersIt()
    {
        var size = new SizeI(400, 300);
        var context = EmptyContext() with { GetCanvasSize = () => size };

        Assert.Equal(size, context.GetCanvasSize!.Invoke());
    }

    public static ToolContext EmptyContext() =>
        new(
            () => new CanvasViewState(1.0, new PointD(0, 0)),
            _ => { },
            new ToolColorState(),
            () => null,
            () => null
        );
}
