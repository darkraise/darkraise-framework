using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class MoveToolControllerTests
{
    private static (
        MoveToolController Tool,
        FakeTransformPort Port,
        FakeSelectionPort Selection,
        List<string> Reported
    ) New(LayerId? target = null, bool hasSelection = false)
    {
        var port = new FakeTransformPort();
        var selection = new FakeSelectionPort { HasSelection = hasSelection };
        var reported = new List<string>();
        var tool = new MoveToolController(ToolId.Move, new MoveOptionsViewModel(), reported.Add);
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => target ?? new LayerId(1),
                () => selection,
                () => port
            )
        );
        return (tool, port, selection, reported);
    }

    /// <summary>
    /// A single-layer panel with a real <see cref="LayersPanelViewModel"/> behind it: GetTargetLayer
    /// reads its SelectedIds, and SelectLayer writes back through Select, the same wiring
    /// ShellWindowBuilder uses. The port's hit test always answers a layer distinct from the one already
    /// selected, so a test with auto-select OFF can prove the selection call was actually skipped rather
    /// than merely landing on the same value it started at.
    /// </summary>
    private static (
        MoveToolController Tool,
        MoveOptionsViewModel Options,
        LayersPanelViewModel Panel
    ) NewMove()
    {
        var tree = new FakeLayerTreeSource();
        tree.Publish([Row(1), Row(2)]);
        var panel = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        panel.Select(new LayerId(1), additive: false);

        var port = new FakeTransformPort { HitTest = _ => new LayerId(2) };
        return NewMove(panel, port);
    }

    /// <summary>
    /// The fake port's configured answer MODELS what LayerHitTest would resolve if two layers overlapped
    /// at (50, 50) with the upper (id 2) transparent there and the lower (id 1) not — there are no real
    /// pixels behind this fake, so it cannot exercise alpha itself; that discrimination is an engine
    /// concern, covered by Darkraise.Imaging.Tests.Transforms.MoveTests.LayerHitTest_ReturnsTopmostOpaqueLeaf.
    /// What this fixture proves at the controller level is that PointerDown forwards the port's answer
    /// into the panel's selection, replacing whatever (id 3) was selected before — and leaves it alone
    /// when the port answers nothing, as it does at (500, 500).
    /// </summary>
    private static (
        MoveToolController Tool,
        MoveOptionsViewModel Options,
        LayersPanelViewModel Panel
    ) NewMoveWithOverlap()
    {
        var tree = new FakeLayerTreeSource();
        tree.Publish([Row(1), Row(2), Row(3)]);
        var panel = new LayersPanelViewModel(tree, new FakeLayerEditPort(), null);
        panel.Select(new LayerId(3), additive: false);

        var port = new FakeTransformPort
        {
            HitTest = p => p == new PointD(50, 50) ? new LayerId(1) : (LayerId?)null,
        };
        return NewMove(panel, port);
    }

    private static (
        MoveToolController Tool,
        MoveOptionsViewModel Options,
        LayersPanelViewModel Panel
    ) NewMove(LayersPanelViewModel panel, FakeTransformPort port)
    {
        var options = new MoveOptionsViewModel();
        var tool = new MoveToolController(ToolId.Move, options, report: null);
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => panel.SelectedIds is [var only] ? only : (LayerId?)null,
                () => new FakeSelectionPort(),
                () => port,
                SelectLayer: id => panel.Select(id, additive: false)
            )
        );
        return (tool, options, panel);
    }

    private static LayerRowInfo Row(uint id) =>
        new(
            new LayerId(id),
            LayerId.Root,
            0,
            $"layer {id}",
            true,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            HasMask: false,
            ClipsToBelow: false,
            EffectCount: 0,
            false
        );

    private static CanvasPointerEvent At(
        double x,
        double y,
        KeyModifiers modifiers = KeyModifiers.None
    ) =>
        new(
            new PointD(x, y),
            // Deliberately not equal to Document: a controller that read Physical where Document
            // belongs (a hit test, a delta) must fail here rather than pass by coincidence, which an
            // identical pair would let it do.
            new PointD(x + 1000, y + 1000),
            PointerButton.Left,
            modifiers,
            1
        );

    [Fact]
    public async Task ARefusedCommitSaysWhy()
    {
        var (tool, port, _, reported) = New();
        port.NextCommitRefusal = "The layer was deleted while it was being moved.";

        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(20, 18));
        tool.PointerUp(At(20, 18));
        await tool.LastOperation;

        Assert.Equal(1, Assert.Single(port.Handles).Commits);
        Assert.Equal("The layer was deleted while it was being moved.", Assert.Single(reported));
    }

    [Fact]
    public async Task ADragMovesByTheTotalDocumentDeltaAndCommitsOnce()
    {
        var (tool, port, _, _) = New();

        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(20, 18));
        tool.PointerMove(At(30, 25));
        tool.PointerUp(At(30, 25));
        await tool.LastOperation;

        var handle = Assert.Single(port.Handles);
        // TOTAL from the anchor, not a per-move increment: MoveSession coalesces latest-wins and
        // rebuilds one command from the last delta it saw, so increments would compound wrongly.
        Assert.Equal(new PointI(20, 15), handle.LastDelta);
        Assert.Equal(1, handle.Commits);
    }

    [Fact]
    public void WithASelectionTheDragFloatsItsContents()
    {
        var (tool, port, _, _) = New(hasSelection: true);

        tool.PointerDown(At(0, 0));

        Assert.True(Assert.Single(port.Moves).FloatSelectionContents);
    }

    [Fact]
    public void WithNoSelectionTheWholeLayerMoves()
    {
        var (tool, port, _, _) = New(hasSelection: false);

        tool.PointerDown(At(0, 0));

        Assert.False(Assert.Single(port.Moves).FloatSelectionContents);
    }

    [Fact]
    public void AltAtPointerDownDuplicatesFirst()
    {
        var (tool, port, _, _) = New();

        tool.PointerDown(At(0, 0, KeyModifiers.Alt));

        Assert.True(Assert.Single(port.Moves).DuplicateFirst);
    }

    [Fact]
    public void AltReleasedMidDragDoesNotUndoTheDuplicate()
    {
        var (tool, port, _, _) = New();

        tool.PointerDown(At(0, 0, KeyModifiers.Alt));
        tool.PointerMove(At(10, 10)); // Alt no longer held

        // The engine lifts the copy once, at begin. Re-reading Alt per move could not un-lift it, and
        // pretending otherwise would make the history entry's name disagree with what happened.
        Assert.True(Assert.Single(port.Moves).DuplicateFirst);
    }

    [Fact]
    public void ARefusalIsReportedAndNoGestureStarts()
    {
        var (tool, port, _, reported) = New();
        port.NextRefusal = "This layer's position is locked.";

        tool.PointerDown(At(0, 0));
        tool.PointerMove(At(10, 10));

        Assert.Equal("This layer's position is locked.", Assert.Single(reported));
        Assert.Empty(port.Handles);
    }

    [Fact]
    public void WithNoLayerSelectedTheMoveSaysSoRatherThanDoingNothing()
    {
        var port = new FakeTransformPort();
        var reported = new List<string>();
        var tool = new MoveToolController(ToolId.Move, new MoveOptionsViewModel(), reported.Add);
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => null,
                () => new FakeSelectionPort(),
                () => port
            )
        );

        tool.PointerDown(At(0, 0));

        // v0.5's headline shipped conditional because the brush returned SILENTLY on this branch.
        Assert.Equal("Select a layer to move.", Assert.Single(reported));
    }

    [Fact]
    public void DeactivatingMidDragCancelsTheGestureAndCommitsNothing()
    {
        var (tool, port, _, _) = New();

        tool.PointerDown(At(0, 0));
        tool.PointerMove(At(10, 10));
        tool.Deactivate();

        var handle = Assert.Single(port.Handles);
        Assert.Equal(1, handle.Cancels);
        Assert.Equal(0, handle.Commits);
    }

    [Theory]
    [InlineData(0x25, false, -1, 0)] // Left
    [InlineData(0x27, false, 1, 0)] // Right
    [InlineData(0x26, false, 0, -1)] // Up
    [InlineData(0x28, false, 0, 1)] // Down
    [InlineData(0x25, true, -10, 0)] // Shift+Left
    [InlineData(0x28, true, 0, 10)] // Shift+Down
    public async Task ArrowKeysNudgeByOneAndShiftArrowsByTen(
        int keyCode,
        bool shift,
        int dx,
        int dy
    )
    {
        var (tool, port, _, _) = New();

        bool handled = tool.HandleKey(new KeyChord(keyCode, false, shift, false));
        await tool.LastOperation;

        Assert.True(handled);
        var handle = Assert.Single(port.Handles);
        Assert.Equal(new PointI(dx, dy), handle.LastDelta);
        // One nudge, one history entry — FR-HIST-01's "moves are single undo steps", per press.
        Assert.Equal(1, handle.Commits);
    }

    [Fact]
    public void ANonArrowKeyIsNotClaimed()
    {
        var (tool, port, _, _) = New();

        Assert.False(tool.HandleKey(new KeyChord(0x41, false, false, false)));
        Assert.Empty(port.Handles);
    }

    [Fact]
    public void ACtrlArrowIsNotANudge()
    {
        var (tool, port, _, _) = New();

        // Ctrl+arrow belongs to the shortcut layer; claiming it here would swallow a chord this tool
        // has no business with.
        Assert.False(tool.HandleKey(new KeyChord(0x25, true, false, false)));
        Assert.Empty(port.Handles);
    }

    [Fact]
    public async Task EachNudgeIsItsOwnGesture()
    {
        var (tool, port, _, _) = New();

        tool.HandleKey(new KeyChord(0x27, false, false, false));
        await tool.LastOperation;
        tool.HandleKey(new KeyChord(0x27, false, false, false));
        await tool.LastOperation;

        Assert.Equal(2, port.Handles.Count);
        Assert.All(port.Handles, h => Assert.Equal(1, h.Commits));
    }

    [Fact]
    public void TheMoveToolDrawsNoOverlayAndSoDoesNotRepaintOnMotion()
    {
        var (tool, _, _, _) = New();

        // IToolController.PaintsOverlay's own remarks name Move as a tool that must not trigger a
        // repaint per pointer move.
        Assert.False(((IToolController)tool).PaintsOverlay);
    }

    [Fact]
    public void WithAutoSelectOff_ClickingDoesNotChangeTheSelection()
    {
        var (tool, options, panel) = NewMove();
        options.AutoSelect = false;
        var originalSelection = panel.SelectedIds.ToArray();

        tool.PointerDown(At(50, 50));

        Assert.Equal(originalSelection, panel.SelectedIds);
    }

    [Fact]
    public void WithAutoSelectOn_ClickingSelectsTheTopmostOpaqueLayer()
    {
        var (tool, options, panel) = NewMoveWithOverlap();
        options.AutoSelect = true;

        tool.PointerDown(At(50, 50));

        // Pins the exact id the port answered (not merely "something got selected"), which is what
        // would catch a controller that forwarded the wrong layer or none at all.
        Assert.Equal(new LayerId(1), Assert.Single(panel.SelectedIds));
    }

    [Fact]
    public void WithAutoSelectOn_ClickingWhereEveryLayerIsTransparent_SelectsNothing()
    {
        var (tool, options, panel) = NewMoveWithOverlap();
        options.AutoSelect = true;
        var originalSelection = panel.SelectedIds.ToArray();

        tool.PointerDown(At(500, 500));

        Assert.Equal(originalSelection, panel.SelectedIds);
    }

    [Fact]
    public void AutoSelect_DefaultsToOff() => Assert.False(new MoveOptionsViewModel().AutoSelect);
}
