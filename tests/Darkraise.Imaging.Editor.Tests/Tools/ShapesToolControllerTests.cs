using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Vector;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

/// <summary>
/// The Shapes tool's gestures (FR-TXT-06). Asserted on the ORDERED log the fake port keeps, because
/// what matters is the sequence — begin, drag, commit — and a session opened but never closed is a leak
/// that counters alone would not show.
/// </summary>
public sealed class ShapesToolControllerTests
{
    private sealed record Harness(
        ShapesToolController Tool,
        FakeShapePort Port,
        List<string> Reports
    );

    private static Harness Build(LayerId? target = null)
    {
        var port = new FakeShapePort();
        var reports = new List<string>();
        var tool = new ShapesToolController(
            ToolId.Shapes,
            new ShapeOptionsViewModel(),
            reports.Add
        );
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => target,
                GetShapes: () => port
            )
        );
        return new Harness(tool, port, reports);
    }

    private static CanvasPointerEvent Press(double x, double y, int clicks = 1) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, KeyModifiers.None, clicks);

    private static CanvasPointerEvent Move(double x, double y, KeyModifiers mods) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, mods, 1);

    [Fact]
    public async Task PressDragRelease_CreatesOneShape()
    {
        var h = Build();

        h.Tool.PointerDown(Press(10, 10));
        h.Tool.PointerMove(Move(80, 60, KeyModifiers.None));
        h.Tool.PointerUp(Press(80, 60));
        await h.Tool.LastOperation;

        Assert.Equal(["begin:Rectangle@10,10", "drag:80,60", "commit", "dispose"], h.Port.Log);
        Assert.False(h.Tool.HasLiveGesture);
    }

    /// <summary>
    /// Modifiers are read from EACH move, not latched at the press, so pressing Shift partway through a
    /// drag squares the shape up from that moment — which is what a person expects and what Photoshop
    /// does.
    /// </summary>
    [Fact]
    public async Task ModifiersAreReadPerMove_NotLatchedAtThePress()
    {
        var h = Build();

        h.Tool.PointerDown(Press(10, 10));
        h.Tool.PointerMove(Move(80, 60, KeyModifiers.None));
        h.Tool.PointerMove(Move(90, 70, KeyModifiers.Shift));
        h.Tool.PointerMove(Move(95, 75, KeyModifiers.Shift | KeyModifiers.Alt));
        await h.Tool.LastOperation;

        Assert.Equal(
            ["begin:Rectangle@10,10", "drag:80,60", "drag:90,70:c", "drag:95,75:cf"],
            h.Port.Log
        );
    }

    /// <summary>
    /// A click with no movement. The tool has no drag-distance rule of its own: it commits, and the
    /// engine command's degenerate path makes that a no-op. Pinned so nobody adds a threshold here and
    /// silently changes where the decision lives.
    /// </summary>
    [Fact]
    public async Task AClickWithNoMovement_StillCommits_AndTheEngineDiscards()
    {
        var h = Build();

        h.Tool.PointerDown(Press(10, 10));
        h.Tool.PointerUp(Press(10, 10));
        await h.Tool.LastOperation;

        Assert.Equal(["begin:Rectangle@10,10", "commit", "dispose"], h.Port.Log);
    }

    [Fact]
    public async Task Escape_CancelsAndLeavesNothing()
    {
        var h = Build();

        h.Tool.PointerDown(Press(10, 10));
        h.Tool.PointerMove(Move(80, 60, KeyModifiers.None));
        Assert.True(h.Tool.HandleKey(KeyChord.Parse("Escape")));
        await h.Tool.LastOperation;

        Assert.Equal(["begin:Rectangle@10,10", "drag:80,60", "cancel", "dispose"], h.Port.Log);
        Assert.False(h.Tool.HasLiveGesture);
    }

    [Fact]
    public void EscapeWithNoGesture_IsNotHandled()
    {
        var h = Build();

        Assert.False(h.Tool.HandleKey(KeyChord.Parse("Escape")));
    }

    /// <summary>
    /// Switching away DISCARDS an unfinished drag, the opposite of the type tool and right for the
    /// opposite reason: a half-typed word is authored content, a half-dragged rectangle is a gesture
    /// nobody finished, and committing it would leave a shape of whatever size the pointer was at.
    /// </summary>
    [Fact]
    public async Task DeactivatingMidDrag_Discards()
    {
        var h = Build();

        h.Tool.PointerDown(Press(10, 10));
        h.Tool.PointerMove(Move(80, 60, KeyModifiers.None));
        h.Tool.Deactivate();
        await h.Tool.LastOperation;

        Assert.Contains("cancel", h.Port.Log);
        Assert.DoesNotContain("commit", h.Port.Log);
    }

    [Fact]
    public async Task ASecondPressMidDrag_DoesNotStartASecondShape()
    {
        var h = Build();

        h.Tool.PointerDown(Press(10, 10));
        h.Tool.PointerDown(Press(30, 30));
        await h.Tool.LastOperation;

        Assert.Single(h.Port.Log, l => l.StartsWith("begin:", StringComparison.Ordinal));
    }

    [Fact]
    public void DoubleClickingAShape_OpensAnEditAndShowsItsSettings()
    {
        var h = Build(target: new LayerId(7u));
        h.Port.EditContent = new ShapeContent(
            new EllipseGeometry(new RectD(0, 0, 40, 20)),
            new SolidPaint(new ColorRgba(10, 20, 30, 255)),
            null,
            Matrix3x2D.Identity
        );

        h.Tool.PointerDown(Press(20, 20, clicks: 2));

        Assert.Equal(["edit:7"], h.Port.Log);
        Assert.True(h.Tool.HasLiveGesture);
        var options = Assert.IsType<ShapeOptionsViewModel>(h.Tool.Options);
        Assert.Equal(ShapeKind.Ellipse, options.Kind);
        Assert.Equal(new ColorRgba(10, 20, 30, 255), options.Fill);
    }

    /// <summary>
    /// Double-clicking a photograph must SAY so. Silence reads as a broken tool, which is the rule the
    /// type tool established for the same gesture on the same kind of miss.
    /// </summary>
    [Fact]
    public void DoubleClickingSomethingThatIsNotAShape_SaysSo()
    {
        var h = Build(target: new LayerId(7u));
        h.Port.EditRefusal = ShapeEditRefusal.NotAShape;

        h.Tool.PointerDown(Press(20, 20, clicks: 2));

        Assert.Equal("That layer is not a shape.", Assert.Single(h.Reports));
        Assert.False(h.Tool.HasLiveGesture);
    }

    [Fact]
    public async Task EditingThroughTheStrip_WritesThroughAndCommitsOnce()
    {
        var h = Build(target: new LayerId(7u));
        h.Tool.PointerDown(Press(20, 20, clicks: 2));

        var options = (ShapeOptionsViewModel)h.Tool.Options!;
        options.Fill = new ColorRgba(200, 0, 0, 255);
        h.Tool.ApplyOptionsToLiveEdit();
        h.Tool.CommitEdit();
        await h.Tool.LastOperation;

        Assert.Equal(["edit:7", "set-content", "commit", "dispose"], h.Port.Log);
    }
}
