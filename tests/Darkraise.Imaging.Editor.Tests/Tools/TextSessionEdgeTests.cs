using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

/// <summary>A text edit starting and ending is a hold edge (spec §3.1), so both are announced.</summary>
public sealed class TextSessionEdgeTests
{
    private const int VkEscape = 0x1B;

    private static CanvasPointerEvent At(double x, double y) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, KeyModifiers.None, 1);

    private static ToolContext Context(FakeDocumentTextPort port) =>
        new(
            () => new CanvasViewState(1.0, new PointD(0, 0)),
            _ => { },
            new ToolColorState(),
            () => null,
            () => null,
            GetTransform: () => new FakeTransformPort(),
            GetText: () => port
        );

    private static void Click(IToolController tool, double x, double y)
    {
        tool.PointerDown(At(x, y));
        tool.PointerUp(At(x, y));
    }

    [Fact]
    public void TheTypeTool_RaisesSessionChanged_WhenAnEditStartsAndWhenItEnds()
    {
        var tool = new TypeToolController(ToolId.Type, new TextOptionsViewModel(), _ => { });
        tool.Activate(Context(new FakeDocumentTextPort()));
        int raised = 0;
        tool.SessionChanged += () => raised++;

        Click(tool, 40, 60);
        Assert.Equal(1, raised);

        Assert.True(tool.HandleKey(new KeyChord(VkEscape, false, false, false)));
        Assert.Equal(2, raised);
        Assert.Null(tool.LiveSession);
    }

    [Fact]
    public void TheToolManager_IsTypingFollowsTheTypeTool_AndRaisesTextSessionChangedAtBothEdges()
    {
        using var manager = new ToolManager(new CommandDispatcher(), Context(new FakeDocumentTextPort()));
        int raised = 0;
        manager.TextSessionChanged += (_, _) => raised++;
        manager.Select(ToolId.Type);
        var type = Assert.IsType<TypeToolController>(manager.Active);
        Assert.False(manager.IsTyping);

        Click(type, 40, 60);
        Assert.True(manager.IsTyping);
        Assert.Equal(1, raised);

        Assert.True(type.HandleKey(new KeyChord(VkEscape, false, false, false)));
        Assert.False(manager.IsTyping);
        Assert.Equal(2, raised);
    }
}
