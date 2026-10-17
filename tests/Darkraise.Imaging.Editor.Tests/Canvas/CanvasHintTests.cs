using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>The canvas's half of the status hint (redesign spec §5.5): held keys and the driving tool, reported on change.</summary>
public sealed class CanvasHintTests
{
    private const int VkMenu = 0x12;
    private const int VkA = 0x41;

    private static CanvasControl NewCanvas(Func<KeyModifiers> probe) =>
        new(post: _ => { })
        {
            Width = 800,
            Height = 600,
            SpaceKeyProbe = () => false,
            ModifierProbe = probe,
        };

    [Fact]
    public void AModifierChangeIsReportedOnce_AndTheHintFollowsIt()
    {
        var held = KeyModifiers.None;
        using var canvas = NewCanvas(() => held);
        canvas.ActiveTool = new ZoomToolController();
        int raised = 0;
        canvas.HintInputsChanged += (_, _) => raised++;

        held = KeyModifiers.Alt;
        canvas.HandleKeyDown(VkMenu);

        Assert.Equal(1, raised);
        Assert.Equal(KeyModifiers.Alt, canvas.HeldModifiers);

        canvas.HandleKeyUp(VkA);

        Assert.Equal(1, raised);
        Assert.Equal(KeyModifiers.Alt, canvas.HeldModifiers);
        Assert.Equal("Click to zoom out.", canvas.CurrentHint);

        held = KeyModifiers.None;
        canvas.HandleKeyUp(VkMenu);

        Assert.Equal(2, raised);
        Assert.Equal("Click to zoom in. Alt zooms out.", canvas.CurrentHint);
    }

    [Fact]
    public void LosingFocus_DropsTheHeldKeys_WhoseKeyUpGoesElsewhere()
    {
        const int vkControl = 0x11;
        var held = KeyModifiers.Ctrl;
        using var canvas = NewCanvas(() => held);
        canvas.ActiveTool = new ZoomToolController();
        canvas.HandleKeyDown(vkControl);
        int raised = 0;
        canvas.HintInputsChanged += (_, _) => raised++;

        canvas.HandleLostFocus();

        Assert.Equal(KeyModifiers.None, canvas.HeldModifiers);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void WhileFocusIsElsewhere_AHoverReadsNoHeldKeys_UntilFocusReturns()
    {
        const int vkControl = 0x11;
        var held = KeyModifiers.Ctrl;
        using var canvas = NewCanvas(() => held);
        canvas.ActiveTool = new ZoomToolController();
        canvas.HandleKeyDown(vkControl);
        canvas.HandleLostFocus();

        // The hover the framework replays under a still pointer once focus has moved, Ctrl still down.
        canvas.HandleMouseMove(120, 100);
        Assert.Equal(KeyModifiers.None, canvas.HeldModifiers);

        canvas.HandleGotFocus();
        canvas.HandleMouseMove(121, 100);
        Assert.Equal(KeyModifiers.Ctrl, canvas.HeldModifiers);
    }

    [Fact]
    public void APointerMoveReadsTheHeldKeysToo()
    {
        var held = KeyModifiers.None;
        using var canvas = NewCanvas(() => held);
        canvas.ActiveTool = new ZoomToolController();
        int raised = 0;
        canvas.HintInputsChanged += (_, _) => raised++;

        held = KeyModifiers.Alt;
        canvas.HandleMouseMove(120, 100);

        Assert.Equal(1, raised);
        Assert.Equal(KeyModifiers.Alt, canvas.HeldModifiers);
        Assert.Equal("Click to zoom out.", canvas.CurrentHint);
    }

    [Fact]
    public void AGestureDrivesTheHintAheadOfTheTool_AndEitherAssignmentIsReported()
    {
        using var canvas = NewCanvas(() => KeyModifiers.None);
        int raised = 0;
        canvas.HintInputsChanged += (_, _) => raised++;

        canvas.ActiveTool = new ZoomToolController();
        canvas.ActiveGesture = new FreeTransformController(
            () => new FakeTransformPort(),
            () => new LayerId(1),
            () => new FakeSelectionPort { HasSelection = false }
        );

        Assert.Equal(2, raised);
        Assert.Equal(ToolHints.Transform(KeyModifiers.None), canvas.CurrentHint);

        canvas.ActiveGesture = null;

        Assert.Equal("Click to zoom in. Alt zooms out.", canvas.CurrentHint);
    }

    [Fact]
    public void WithNothingDrivingTheHintIsEmpty()
    {
        using var canvas = NewCanvas(() => KeyModifiers.Shift);

        Assert.Equal("", canvas.CurrentHint);
    }
}
