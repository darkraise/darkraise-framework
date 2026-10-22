using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class SelectionToolCursorTests
{
    private static readonly CanvasViewState View = new(1.0, new PointD(0, 0));

    private static CanvasPointerEvent At(double x, double y, KeyModifiers modifiers = KeyModifiers.None) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, modifiers, 1);

    private static MarqueeToolController ActiveMarquee(SelectionModeState modes)
    {
        var tool = new MarqueeToolController(ToolId.MarqueeRect, false, modes);
        tool.Activate(
            new ToolContext(() => View, _ => { }, new ToolColorState(), () => null, () => null, () => new FakeSelectionPort())
        );
        return tool;
    }

    public static TheoryData<KeyModifiers, SelectionCombineMode, SelectionCombineMode> Rows =>
        new()
        {
            { KeyModifiers.None, SelectionCombineMode.Replace, SelectionCombineMode.Replace },
            { KeyModifiers.Shift, SelectionCombineMode.Replace, SelectionCombineMode.Add },
            { KeyModifiers.Alt, SelectionCombineMode.Replace, SelectionCombineMode.Subtract },
            { KeyModifiers.Shift | KeyModifiers.Alt, SelectionCombineMode.Replace, SelectionCombineMode.Intersect },
            { KeyModifiers.None, SelectionCombineMode.Add, SelectionCombineMode.Add },
            { KeyModifiers.None, SelectionCombineMode.Subtract, SelectionCombineMode.Subtract },
        };

    [Theory]
    [MemberData(nameof(Rows))]
    public void AtRest_EachSelectionToolBadgesTheModeAPressWouldLatch(
        KeyModifiers held,
        SelectionCombineMode strip,
        SelectionCombineMode expected
    )
    {
        var modes = new SelectionModeState { Mode = strip };
        (IToolController Tool, ToolCursor Base)[] tools =
        [
            (new MarqueeToolController(ToolId.MarqueeRect, false, modes), ToolCursors.Cross),
            (new LassoToolController(ToolId.Lasso, false, modes), ToolCursors.Lasso),
            (new LassoToolController(ToolId.PolygonLasso, true, modes), ToolCursors.PolygonLasso),
            (new WandToolController(ToolId.Wand, new WandOptionsViewModel(), modes), ToolCursors.Wand),
        ];

        foreach (var (tool, cursor) in tools)
            Assert.Equal(ToolCursors.ForSelection(cursor, expected), tool.CursorFor(held, View, 1.0));
    }

    [Fact]
    public void ShiftPressedMidMarqueeDrag_KeepsTheLatchedReplace()
    {
        var tool = ActiveMarquee(new SelectionModeState());
        tool.PointerDown(At(10, 10));

        Assert.Equal(ToolCursors.Cross, tool.CursorFor(KeyModifiers.Shift, View, 1.0));
    }

    [Theory]
    [InlineData(ToolId.Lasso, false)]
    [InlineData(ToolId.PolygonLasso, true)]
    public void ALassoGesture_KeepsTheModeLatchedAtItsFirstPress(ToolId id, bool polygonal)
    {
        var tool = new LassoToolController(id, polygonal, new SelectionModeState());
        tool.Activate(
            new ToolContext(() => View, _ => { }, new ToolColorState(), () => null, () => null, () => new FakeSelectionPort())
        );
        var baseCursor = polygonal ? ToolCursors.PolygonLasso : ToolCursors.Lasso;
        tool.PointerDown(At(10, 10, KeyModifiers.Alt));

        Assert.Equal(
            ToolCursors.ForSelection(baseCursor, SelectionCombineMode.Subtract),
            tool.CursorFor(KeyModifiers.None, View, 1.0)
        );
        Assert.Equal(
            ToolCursors.ForSelection(baseCursor, SelectionCombineMode.Subtract),
            tool.CursorFor(KeyModifiers.Shift, View, 1.0)
        );
    }

    [Fact]
    public void AltHeldAtPress_KeepsTheSubtractBadgeAfterItIsReleased()
    {
        var tool = ActiveMarquee(new SelectionModeState());
        tool.PointerDown(At(10, 10, KeyModifiers.Alt));

        Assert.Equal(
            ToolCursors.ForSelection(ToolCursors.Cross, SelectionCombineMode.Subtract),
            tool.CursorFor(KeyModifiers.None, View, 1.0)
        );
    }

    [Fact]
    public void TheHintAndTheBadge_ReadTheStripMode()
    {
        var modes = new SelectionModeState { Mode = SelectionCombineMode.Add };
        var tool = new MarqueeToolController(ToolId.MarqueeRect, false, modes);

        Assert.Equal("Drag to add to the selection.", tool.HintFor(KeyModifiers.None));
        Assert.Equal(CursorGlyph.Icon(IconKind.Plus), tool.CursorFor(KeyModifiers.None, View, 1.0)?.Badge);
    }
}
