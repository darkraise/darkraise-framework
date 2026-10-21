using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Selections;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class ToolHintsTests
{
    public static TheoryData<ToolId> EveryTool => new(Enum.GetValues<ToolId>());

    private static ToolManager NewManager()
    {
        var manager = new ToolManager(new CommandDispatcher(), ToolContextTests.EmptyContext());
        manager.Attach();
        return manager;
    }

    [Theory]
    [MemberData(nameof(EveryTool))]
    public void EveryRailToolSaysWhatItsNextGestureDoes(ToolId id)
    {
        var manager = NewManager();

        manager.Select(id);

        Assert.Equal(id, manager.Active.Id);
        Assert.NotEqual("", manager.Active.HintFor(KeyModifiers.None));
        Assert.NotEqual("", ToolHints.For(id, KeyModifiers.None));
    }

    [Theory]
    [InlineData(KeyModifiers.None, "Drag to make a selection. Shift adds, Alt subtracts.")]
    [InlineData(KeyModifiers.Shift, "Drag to add to the selection.")]
    [InlineData(KeyModifiers.Alt, "Drag to subtract from the selection.")]
    [InlineData(KeyModifiers.Shift | KeyModifiers.Alt, "Drag to intersect with the selection.")]
    [InlineData(KeyModifiers.Ctrl, "Drag to make a selection. Shift adds, Alt subtracts.")]
    public void TheMarqueeNamesTheCombineModeTheHeldKeysPick(KeyModifiers held, string expected)
    {
        var manager = NewManager();

        manager.Select(ToolId.MarqueeRect);

        Assert.Equal(expected, manager.Active.HintFor(held));
    }

    [Fact]
    public void ASelectionHintFollowsTheStripsMode()
    {
        var manager = NewManager();
        manager.SelectionModes.Mode = SelectionCombineMode.Subtract;

        manager.Select(ToolId.MarqueeEllipse);
        Assert.Equal("Drag to subtract from the selection.", manager.Active.HintFor(KeyModifiers.None));

        manager.Select(ToolId.Lasso);
        Assert.Equal("Drag to subtract from the selection.", manager.Active.HintFor(KeyModifiers.None));

        manager.Select(ToolId.PolygonLasso);
        Assert.Equal("Click points to subtract from the selection.", manager.Active.HintFor(KeyModifiers.None));

        manager.Select(ToolId.Wand);
        Assert.Equal("Click to subtract from the selection.", manager.Active.HintFor(KeyModifiers.None));
    }

    [Theory]
    [InlineData(ToolId.Zoom, "Click to zoom in. Alt zooms out.", "Click to zoom out.")]
    [InlineData(
        ToolId.Eyedropper,
        "Click to pick the foreground color. Alt picks the background.",
        "Click to pick the background color."
    )]
    [InlineData(ToolId.Move, "Drag to move. Alt duplicates first.", "Drag to duplicate the layer and move the copy.")]
    [InlineData(ToolId.Clone, "Drag to paint from the source. Alt-click sets the source.", "Click to set the source point.")]
    [InlineData(
        ToolId.HealingBrush,
        "Drag to heal from the source. Alt-click sets the source.",
        "Click to set the source point."
    )]
    public void AltChangesWhatTheseToolsDo(ToolId id, string plain, string withAlt)
    {
        var manager = NewManager();

        manager.Select(id);

        Assert.Equal(plain, manager.Active.HintFor(KeyModifiers.None));
        Assert.Equal(withAlt, manager.Active.HintFor(KeyModifiers.Alt));
    }

    [Theory]
    [InlineData(KeyModifiers.None, "Drag to draw a shape. Shift constrains, Alt draws from the center.")]
    [InlineData(KeyModifiers.Shift, "Drag to draw a constrained shape.")]
    [InlineData(KeyModifiers.Alt, "Drag to draw a shape from the center.")]
    [InlineData(KeyModifiers.Shift | KeyModifiers.Alt, "Drag to draw a constrained shape from the center.")]
    public void ShapesNameTheConstraintAndTheCenter(KeyModifiers held, string expected)
    {
        var manager = NewManager();

        manager.Select(ToolId.Shapes);

        Assert.Equal(expected, manager.Active.HintFor(held));
    }

    [Theory]
    [InlineData(KeyModifiers.None, "Drag a handle to scale, or inside to move. Ctrl distorts, Alt scales from the center.")]
    [InlineData(KeyModifiers.Ctrl, "Drag a corner to distort, or an edge to skew.")]
    [InlineData(KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Shift, "Drag a corner to set the perspective.")]
    [InlineData(KeyModifiers.Alt, "Drag a handle to scale from the center.")]
    [InlineData(KeyModifiers.Shift, "Drag a corner to scale in proportion.")]
    [InlineData(KeyModifiers.Ctrl | KeyModifiers.Alt, "Drag a corner to scale from the center, or an edge to skew.")]
    [InlineData(KeyModifiers.Ctrl | KeyModifiers.Shift, "Drag a corner to scale in proportion, or an edge to skew.")]
    public void FreeTransformNamesTheChordItWillRead(KeyModifiers held, string expected)
    {
        IToolController transform = new FreeTransformController(
            () => new FakeTransformPort(),
            () => new LayerId(1),
            () => new FakeSelectionPort { HasSelection = false }
        );

        Assert.Equal(expected, transform.HintFor(held));
    }
}
