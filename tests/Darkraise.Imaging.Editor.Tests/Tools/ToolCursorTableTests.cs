using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class ToolCursorTableTests
{
    private static readonly CanvasViewState View = new(1.0, new PointD(0, 0));

    private static readonly KeyModifiers[] EveryChord =
    [
        KeyModifiers.None,
        KeyModifiers.Shift,
        KeyModifiers.Alt,
        KeyModifiers.Shift | KeyModifiers.Alt,
    ];

    private static CanvasPointerEvent At(double x, double y, KeyModifiers modifiers = KeyModifiers.None) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, modifiers, 1);

    private static ToolCursor? Described(ToolId id, KeyModifiers held)
    {
        using var manager = new ToolManager(
            new CommandDispatcher(),
            new ToolContext(() => View, _ => { }, new ToolColorState(), () => null, () => null)
        );
        manager.Select(id);
        return manager.Active.CursorFor(held, View, 1.0);
    }

    [Theory]
    [InlineData(ToolId.Crop)]
    [InlineData(ToolId.Eyedropper)]
    [InlineData(ToolId.PaintBucket)]
    [InlineData(ToolId.Gradient)]
    [InlineData(ToolId.Shapes)]
    public void AFixedGlyphTool_ShowsItsCursorWhateverIsHeld(ToolId id)
    {
        var expected = id switch
        {
            ToolId.Crop => ToolCursors.Crop,
            ToolId.Eyedropper => ToolCursors.Eyedropper,
            ToolId.PaintBucket => ToolCursors.PaintBucket,
            _ => ToolCursors.Cross,
        };

        foreach (var held in EveryChord)
            Assert.Equal(expected, Described(id, held));
    }

    [Fact]
    public void Zoom_ShowsZoomOutWhileAltIsHeld()
    {
        Assert.Equal(ToolCursors.ZoomIn, Described(ToolId.Zoom, KeyModifiers.None));
        Assert.Equal(ToolCursors.ZoomIn, Described(ToolId.Zoom, KeyModifiers.Shift));
        Assert.Equal(ToolCursors.ZoomOut, Described(ToolId.Zoom, KeyModifiers.Alt));
        Assert.Equal(ToolCursors.ZoomOut, Described(ToolId.Zoom, KeyModifiers.Shift | KeyModifiers.Alt));
    }

    [Fact]
    public void Hand_GrabsWhileDragging()
    {
        var tool = new HandToolController();

        Assert.Equal(ToolCursors.Hand, tool.CursorFor(KeyModifiers.None, View, 1.0));
        tool.PointerDown(At(10, 10));
        Assert.True(tool.IsDragging);
        Assert.Equal(ToolCursors.HandGrab, tool.CursorFor(KeyModifiers.None, View, 1.0));
        tool.PointerUp(At(10, 10));
        Assert.Equal(ToolCursors.Hand, tool.CursorFor(KeyModifiers.None, View, 1.0));
    }

    private static MoveToolController ActiveMove()
    {
        var tool = new MoveToolController(ToolId.Move, new MoveOptionsViewModel());
        tool.Activate(
            new ToolContext(
                () => View,
                _ => { },
                new ToolColorState(),
                () => null,
                () => new LayerId(1),
                () => new FakeSelectionPort(),
                () => new FakeTransformPort()
            )
        );
        return tool;
    }

    [Fact]
    public void Move_ShowsTheDuplicateBadgeWhileAltIsHeldAtRest()
    {
        var tool = ActiveMove();

        Assert.Equal(ToolCursors.Move, tool.CursorFor(KeyModifiers.None, View, 1.0));
        Assert.Equal(ToolCursors.MoveDuplicate, tool.CursorFor(KeyModifiers.Alt, View, 1.0));
    }

    [Fact]
    public void Move_KeepsTheDuplicateBadgeAfterAltIsReleasedMidDrag()
    {
        var tool = ActiveMove();
        tool.PointerDown(At(10, 10, KeyModifiers.Alt));

        Assert.Equal(ToolCursors.MoveDuplicate, tool.CursorFor(KeyModifiers.None, View, 1.0));
    }

    [Fact]
    public void Move_DoesNotBadgeAPlainDragWhenAltIsPressedMidDrag()
    {
        var tool = ActiveMove();
        tool.PointerDown(At(10, 10));

        Assert.Equal(ToolCursors.Move, tool.CursorFor(KeyModifiers.Alt, View, 1.0));
    }

    [Fact]
    public void HandAndMove_AtRest_AnswerEveryChord()
    {
        var hand = new HandToolController();
        var move = ActiveMove();

        foreach (var held in EveryChord)
        {
            Assert.Equal(ToolCursors.Hand, hand.CursorFor(held, View, 1.0));
            Assert.Equal(
                (held & KeyModifiers.Alt) != 0 ? ToolCursors.MoveDuplicate : ToolCursors.Move,
                move.CursorFor(held, View, 1.0)
            );
        }
    }
}
