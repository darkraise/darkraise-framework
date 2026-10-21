using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class MarqueeToolControllerTests
{
    private static (MarqueeToolController Tool, FakeSelectionPort Port, List<string> Reported) New(bool ellipse = false)
    {
        var port = new FakeSelectionPort();
        var reported = new List<string>();
        var tool = new MarqueeToolController(
            ellipse ? ToolId.MarqueeEllipse : ToolId.MarqueeRect,
            ellipse,
            new SelectionModeState(),
            reported.Add
        );
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => null,
                () => port
            )
        );
        return (tool, port, reported);
    }

    private static CanvasPointerEvent At(
        double x,
        double y,
        PointerButton button = PointerButton.Left,
        KeyModifiers modifiers = KeyModifiers.None
    ) => new(new PointD(x, y), new PointD(x, y), button, modifiers, 1);

    [Fact]
    public async Task ADragCommitsOneRectangleOnPointerUp()
    {
        var (tool, port, _) = New();

        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(50, 40));
        tool.PointerUp(At(50, 40));
        await tool.LastOperation;

        var (shape, mode) = Assert.Single(port.Shapes);
        Assert.Equal(new RectD(10, 10, 40, 30), shape.Rect);
        Assert.Equal(SelectionCombineMode.Replace, mode);
    }

    [Fact]
    public void ADragInProgressTouchesTheDocumentNotAtAll()
    {
        var (tool, port, _) = New();

        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(50, 40));

        // The rubber band is overlay chrome. A command per pointer move would put a history entry per
        // move behind it, and make a drag across a 4K canvas thousands of engine round-trips.
        Assert.Empty(port.Shapes);
    }

    [Fact]
    public void AClickWithNoDragCommitsNothing()
    {
        var (tool, port, _) = New();

        tool.PointerDown(At(10, 10));
        tool.PointerUp(At(10, 10));

        // A zero-area marquee is a mis-click, not an edit — deliberately unlike the brush, where a click
        // with no drag stamps one dab. Committing here would silently clear the existing selection.
        Assert.Empty(port.Shapes);
    }

    [Fact]
    public void ADragBackwardsAndUpwardsStillProducesAPositiveRectangle()
    {
        var (tool, port, _) = New();

        tool.PointerDown(At(50, 40));
        tool.PointerMove(At(10, 10));
        tool.PointerUp(At(10, 10));

        Assert.Equal(new RectD(10, 10, 40, 30), Assert.Single(port.Shapes).Shape.Rect);
    }

    [Fact]
    public void TheRightButtonIsNotAMarqueeGesture()
    {
        var (tool, port, _) = New();

        tool.PointerDown(At(10, 10, PointerButton.Right));
        tool.PointerMove(At(50, 40, PointerButton.Right));
        tool.PointerUp(At(50, 40, PointerButton.Right));

        Assert.Empty(port.Shapes);
    }

    [Fact]
    public void ShiftConstrainsToASquare()
    {
        var r = MarqueeToolController.RectFor(new PointD(0, 0), new PointD(40, 10), KeyModifiers.Shift);

        // The larger extent wins, so the square always contains the pointer's own axis of travel.
        Assert.Equal(new RectD(0, 0, 40, 40), r);
    }

    [Fact]
    public void ShiftKeepsTheSquareOnTheDraggedSideOfTheAnchor()
    {
        var r = MarqueeToolController.RectFor(new PointD(100, 100), new PointD(60, 90), KeyModifiers.Shift);

        // Dragging up and left from (100,100): the square's far corner is (60,60), not (140,140).
        Assert.Equal(new RectD(60, 60, 40, 40), r);
    }

    [Fact]
    public void AltDrawsFromTheCentre()
    {
        var r = MarqueeToolController.RectFor(new PointD(50, 50), new PointD(60, 70), KeyModifiers.Alt);

        // The anchor is the CENTRE, so the rectangle grows by the drag in both directions.
        Assert.Equal(new RectD(40, 30, 20, 40), r);
    }

    [Fact]
    public void ShiftAndAltCombineIntoASquareAboutTheCentre()
    {
        var r = MarqueeToolController.RectFor(new PointD(50, 50), new PointD(60, 70), KeyModifiers.Shift | KeyModifiers.Alt);

        Assert.Equal(new RectD(30, 30, 40, 40), r);
    }

    [Fact]
    public async Task TheEllipseVariantCommitsAnEllipseOverTheSameRectangle()
    {
        var (tool, port, _) = New(ellipse: true);

        tool.PointerDown(At(0, 0));
        tool.PointerMove(At(20, 10));
        tool.PointerUp(At(20, 10));
        await tool.LastOperation;

        var shape = Assert.Single(port.Shapes).Shape;
        Assert.Null(shape.Rect);
        Assert.Equal(new RectD(0, 0, 20, 10), shape.EllipseBounds);
    }

    [Fact]
    public async Task TheRoundedVariantCommitsARoundedRectangleWithItsRadius()
    {
        var port = new FakeSelectionPort();
        var options = new RoundedMarqueeOptionsViewModel { Radius = 12 };
        var tool = new MarqueeToolController(
            ToolId.MarqueeRoundedRect,
            ellipse: false,
            new SelectionModeState(),
            rounded: options
        );
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => null,
                () => port
            )
        );

        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(50, 40));
        tool.PointerUp(At(50, 40));
        await tool.LastOperation;

        var (shape, _) = Assert.Single(port.Shapes);
        Assert.Equal(new RectD(10, 10, 40, 30), shape.Rect);
        Assert.Equal(12, shape.CornerRadius);
        Assert.Same(options, tool.Options);
    }

    [Fact]
    public async Task TheBooleanModeIsLatchedAtPointerDown()
    {
        var (tool, port, _) = New();

        tool.PointerDown(At(10, 10, modifiers: KeyModifiers.Shift)); // Add, latched here
        tool.PointerMove(At(50, 40, modifiers: KeyModifiers.Alt)); // Alt now means from-centre
        tool.PointerUp(At(50, 40, modifiers: KeyModifiers.Alt));
        await tool.LastOperation;

        Assert.Equal(SelectionCombineMode.Add, Assert.Single(port.Shapes).Mode);
    }

    [Fact]
    public async Task ARefusalIsReported()
    {
        var (tool, port, reported) = New();
        port.NextRefusal = "Open a picture first.";

        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(50, 40));
        tool.PointerUp(At(50, 40));
        await tool.LastOperation;

        Assert.Equal("Open a picture first.", Assert.Single(reported));
    }

    [Fact]
    public void EscapeAbandonsTheDragAndCommitsNothing()
    {
        var (tool, port, _) = New();

        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(50, 40));
        bool handled = tool.HandleKey(new KeyChord(0x1B, false, false, false));
        tool.PointerUp(At(50, 40));

        Assert.True(handled);
        Assert.Empty(port.Shapes);
    }

    [Fact]
    public void EscapeWithNoDragInProgressIsNotClaimed()
    {
        var (tool, _, _) = New();

        // Swallowing Escape when there is nothing to cancel would stop it reaching anything else that
        // wants it — a dialog, or a live free transform.
        Assert.False(tool.HandleKey(new KeyChord(0x1B, false, false, false)));
    }

    [Fact]
    public void DeactivatingMidDragCommitsNothing()
    {
        var (tool, port, _) = New();

        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(50, 40));
        tool.Deactivate();
        tool.PointerUp(At(50, 40));

        Assert.Empty(port.Shapes);
    }

    [Fact]
    public void TheOverlayOnlyPaintsWhileADragIsLive()
    {
        var (tool, _, _) = New();

        Assert.False(tool.PaintsOverlay);

        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(50, 40));
        Assert.True(tool.PaintsOverlay);

        tool.PointerUp(At(50, 40));
        Assert.False(tool.PaintsOverlay);
    }

    [Fact]
    public void TheRubberBandIsProjectedInDipsNotPhysicalPixels()
    {
        var (tool, _, _) = New();
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(2.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => null,
                () => new FakeSelectionPort()
            )
        );

        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(50, 40));

        // Document (10,10)-(50,40) at scale 2 is PHYSICAL (20,20)-(100,80); into a DIP context at 150%
        // that is (13.33,13.33)-(66.67,53.33). v0.5's brush outline shipped without this divide.
        var band = tool.BandFor(new CanvasViewState(2.0, new PointD(0, 0)), dpiScale: 1.5);
        Assert.NotNull(band);
        Assert.Equal(20.0 / 1.5, band!.Value.X, 4);
        Assert.Equal(80.0 / 1.5, band.Value.Width, 4);
    }
}
