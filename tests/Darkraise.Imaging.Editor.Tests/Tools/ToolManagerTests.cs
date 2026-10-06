using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class ToolManagerTests
{
    private static (
        ToolManager Manager,
        CommandDispatcher Dispatcher,
        Box<CanvasViewState> View
    ) New(double scale = 1.0)
    {
        var view = new Box<CanvasViewState>(new CanvasViewState(scale, new PointD(0, 0)));
        var dispatcher = new CommandDispatcher();
        var context = new ToolContext(
            () => view.Value,
            v => view.Value = v,
            new ToolColorState(),
            () => null,
            () => null
        );
        return (new ToolManager(dispatcher, context), dispatcher, view);
    }

    private static ToolManager Over(CommandDispatcher dispatcher)
    {
        var view = new Box<CanvasViewState>(new CanvasViewState(1.0, new PointD(0, 0)));
        var context = new ToolContext(
            () => view.Value,
            v => view.Value = v,
            new ToolColorState(),
            () => null,
            () => null
        );
        return new ToolManager(dispatcher, context);
    }

    private sealed class Box<T>(T value)
    {
        public T Value { get; set; } = value;
    }

    [Fact]
    public void Select_RaisesOncePerRealChange_AndIsIdempotent()
    {
        var (mgr, _, _) = New();
        var seen = 0;
        mgr.ActiveChanged += (_, _) => seen++;

        mgr.Select(ToolId.Hand);
        mgr.Select(ToolId.Hand); // same tool: the early-out must swallow this
        mgr.Select(ToolId.Zoom);

        Assert.Equal(ToolId.Zoom, mgr.Active.Id);
        Assert.Equal(2, seen);
    }

    [Fact]
    public void Select_DeactivatesThePrevious_AndActivatesTheNext_WithARealContext()
    {
        var (mgr, _, _) = New();
        mgr.Select(ToolId.Hand);
        var hand = (HandToolController)mgr.Active;

        mgr.Select(ToolId.Zoom);

        Assert.Equal(1, hand.DeactivateCount);
        var zoom = (ZoomToolController)mgr.Active;
        Assert.Equal(1, zoom.ActivateCount);
        Assert.NotNull(zoom.Context); // the 2026-07-04 CurrentContext() returned default! == null
    }

    [Fact]
    public void Rail_IsFullyPopulated_AndCoversEveryToolExactlyOnce()
    {
        var (mgr, _, _) = New();

        var all = mgr.Rail.SelectMany(g => g.Variants).ToArray();
        Assert.Equal(Enum.GetValues<ToolId>().Length, all.Length);
        Assert.Equal(all.Length, all.Distinct().Count());
        Assert.All(mgr.Rail, g => Assert.Contains(g.Primary, g.Variants));
        Assert.All(mgr.Rail, g => Assert.NotEmpty(g.Variants));
    }

    [Fact]
    public void SelectGroup_CyclesWithinTheGroup_AndRemembersTheLastVariant()
    {
        var (mgr, _, _) = New();
        var group = mgr.Rail.Single(g => g.Key == "M");
        Assert.True(group.Variants.Length > 1); // the M1 rail must have at least one multi-variant group

        mgr.SelectGroup("M");
        Assert.Equal(group.Variants[0], mgr.Active.Id);
        mgr.SelectGroup("M");
        Assert.Equal(group.Variants[1], mgr.Active.Id); // re-pressing the group key advances
        mgr.SelectGroup("M");
        Assert.Equal(group.Variants[0], mgr.Active.Id); // and wraps

        mgr.SelectGroup("M"); // now on Variants[1]
        mgr.SelectGroup("L"); // leave the group
        mgr.SelectGroup("M"); // coming back restores the remembered variant, not the primary
        Assert.Equal(group.Variants[1], mgr.Active.Id);
    }

    [Fact]
    public void J_CyclesSpotHealingAndTheHealingBrush()
    {
        var (mgr, _, _) = New();

        mgr.SelectGroup("J");
        Assert.Equal(ToolId.SpotHeal, mgr.Active.Id);
        mgr.SelectGroup("J");
        Assert.Equal(ToolId.HealingBrush, mgr.Active.Id);
        mgr.SelectGroup("J");
        Assert.Equal(ToolId.SpotHeal, mgr.Active.Id);
    }

    [Fact]
    public void TheHealingBrush_IsASourceToolDrivingTheHealingBrush_WithItsOwnOptions()
    {
        var (mgr, _, _) = New();

        mgr.Select(ToolId.HealingBrush);

        var tool = Assert.IsType<CloneToolController>(mgr.Active);
        Assert.Equal(BrushToolKind.HealingBrush, tool.Kind);
        var options = Assert.IsType<CloneOptionsViewModel>(tool.Options);
        Assert.False(options.SupportsOpacityAndFlow);
        Assert.NotSame(options, mgr.OptionsFor(ToolId.Clone));
    }

    [Fact]
    public async Task EveryGroupCommand_IsRegistered_AndFiresTheGroup()
    {
        var (mgr, dispatcher, _) = New();
        mgr.Attach();

        foreach (var g in mgr.Rail)
            Assert.True(dispatcher.CanExecute(g.Command), $"{g.Command} not registered");

        await dispatcher.InvokeAsync(CommandId.ToolZoom);
        Assert.Equal(ToolId.Zoom, mgr.Active.Id);
    }

    [Fact]
    public void Construction_BindsNothing_UntilAttach()
    {
        var (mgr, dispatcher, _) = New();

        Assert.All(mgr.Rail, g => Assert.False(dispatcher.IsRegistered(g.Command)));

        mgr.Attach();

        Assert.All(mgr.Rail, g => Assert.True(dispatcher.IsRegistered(g.Command)));
    }

    [Fact]
    public void Detach_UnbindsEveryRailCommand()
    {
        var (mgr, dispatcher, _) = New();
        mgr.Attach();

        mgr.Detach();

        Assert.All(mgr.Rail, g => Assert.False(dispatcher.IsRegistered(g.Command)));
    }

    [Fact]
    public void Attach_IsAllOrNothing_WhenOneRailCommandIsAlreadyTaken()
    {
        var (mgr, dispatcher, _) = New();
        // A command from late in the rail specifically: colliding on the first one aborts before
        // anything is bound either way, so it cannot tell an all-or-nothing Attach from a part-way one.
        dispatcher.Register(CommandId.ToolZoom, () => Task.CompletedTask);

        Assert.Throws<InvalidOperationException>(mgr.Attach);

        // A part-way Attach leaves every group ahead of the collision bound to a manager the caller
        // has just been told did not attach.
        Assert.False(dispatcher.IsRegistered(CommandId.ToolMove));
        Assert.False(dispatcher.IsRegistered(CommandId.ToolBrush));
    }

    [Fact]
    public void AttachingASecondManagerOverTheSameDispatcher_Throws()
    {
        var (first, dispatcher, _) = New();
        first.Attach();
        var second = Over(dispatcher);

        Assert.Throws<InvalidOperationException>(second.Attach);
    }

    [Fact]
    public async Task DetachThenAttach_MovesTheRailToTheReplacementManager()
    {
        var (first, dispatcher, _) = New();
        first.Attach();
        var second = Over(dispatcher);

        first.Detach();
        second.Attach();
        await dispatcher.InvokeAsync(CommandId.ToolZoom);

        Assert.Equal(ToolId.Zoom, second.Active.Id);
        Assert.Equal(ToolId.Move, first.Active.Id); // the retired manager must be fully unwired
    }

    [Fact]
    public void RailGroups_AgreeWithTheShortcutTable_InBothDirections()
    {
        var (mgr, _, _) = New();

        foreach (var g in mgr.Rail)
        {
            var row = Assert.Single(ShortcutTable.Defaults.Where(b => b.Command == g.Command));
            Assert.Equal(KeyChord.Parse(g.Key), row.Chord); // the rail key IS the chord
        }

        var railCommands = mgr.Rail.Select(g => g.Command).ToHashSet();
        foreach (var id in Enum.GetValues<CommandId>())
            // ToolQuickMask keeps its name for the Q chord, but toggles a mode of the document the shell owns
            // rather than selecting a tool (v0.34 D95), so it is the one Tool* command with no rail group.
            if (
                id.ToString().StartsWith("Tool", StringComparison.Ordinal)
                && id != CommandId.ToolQuickMask
            )
                Assert.Contains(id, railCommands); // no orphan Tool* command
        Assert.DoesNotContain(CommandId.ToolQuickMask, railCommands);
    }

    [Fact]
    public void HandTool_PansTheView_ByThePhysicalDragDelta()
    {
        var (mgr, _, view) = New(scale: 2.0);
        mgr.Select(ToolId.Hand);

        mgr.Active.PointerDown(Pointer(new PointD(100, 100), PointerButton.Left));
        mgr.Active.PointerMove(Pointer(new PointD(120, 100), PointerButton.Left));

        Assert.Equal(-10.0, view.Value.DocumentOrigin.X, 6); // 20 physical / scale 2
        Assert.Equal(0.0, view.Value.DocumentOrigin.Y, 6);

        mgr.Active.PointerMove(Pointer(new PointD(140, 100), PointerButton.Left));
        Assert.Equal(-20.0, view.Value.DocumentOrigin.X, 6); // incremental +20 more, not +40 from the original anchor

        mgr.Active.PointerUp(Pointer(new PointD(200, 100), PointerButton.Left));
        mgr.Active.PointerMove(Pointer(new PointD(400, 100), PointerButton.None));
        Assert.Equal(-20.0, view.Value.DocumentOrigin.X, 6); // no drag in flight, no pan
    }

    [Fact]
    public void ZoomTool_ZoomsInOnClick_AndOutWithAlt()
    {
        var (mgr, _, view) = New();
        mgr.Select(ToolId.Zoom);
        var start = view.Value.Scale;

        mgr.Active.PointerDown(Pointer(new PointD(50, 50), PointerButton.Left));
        var zoomedIn = view.Value.Scale;
        Assert.True(zoomedIn > start);

        mgr.Active.PointerDown(Pointer(new PointD(50, 50), PointerButton.Left, KeyModifiers.Alt));
        Assert.Equal(start, view.Value.Scale, 6); // one step back down the ladder
    }

    [Fact]
    public void ZoomTool_DoesNotZoom_OnNonLeftButtonPress()
    {
        var (mgr, _, view) = New();
        mgr.Select(ToolId.Zoom);
        var start = view.Value.Scale;

        mgr.Active.PointerDown(Pointer(new PointD(50, 50), PointerButton.Right));

        Assert.Equal(start, view.Value.Scale, 6);
    }

    [Fact]
    public void HandTool_DoesNotPan_OnNonLeftButtonDrag()
    {
        var (mgr, _, view) = New(scale: 2.0);
        mgr.Select(ToolId.Hand);

        mgr.Active.PointerDown(Pointer(new PointD(100, 100), PointerButton.Right));
        mgr.Active.PointerMove(Pointer(new PointD(140, 100), PointerButton.Right));

        Assert.Equal(0.0, view.Value.DocumentOrigin.X, 6);
        Assert.Equal(0.0, view.Value.DocumentOrigin.Y, 6);
    }

    // The two tests below isolate PointerDown's and PointerMove's own button guards. The one above
    // (right-down, right-move) cannot discriminate between them: PointerMove's guard alone already
    // blocks it even if PointerDown's guard is removed, and PointerDown's guard alone already blocks
    // it even if PointerMove's guard is removed. Each test below pins one specific guard's removal to
    // a distinct, named failure.
    [Fact]
    public void HandTool_PointerDown_DoesNotArmADrag_OnANonLeftButton()
    {
        var (mgr, _, view) = New(scale: 2.0);
        mgr.Select(ToolId.Hand);

        mgr.Active.PointerDown(Pointer(new PointD(100, 100), PointerButton.Right));
        // A later Left move passes PointerMove's own guard; only PointerDown's guard can still
        // prevent a pan here, since the drag was never armed.
        mgr.Active.PointerMove(Pointer(new PointD(140, 100), PointerButton.Left));

        Assert.Equal(0.0, view.Value.DocumentOrigin.X, 6);
    }

    [Fact]
    public void HandTool_PointerMove_DoesNotContinueADrag_WhenTheHeldButtonIsNotLeft()
    {
        var (mgr, _, view) = New(scale: 2.0);
        mgr.Select(ToolId.Hand);

        // A Left down legitimately arms the drag; only PointerMove's own guard can still prevent a
        // pan here.
        mgr.Active.PointerDown(Pointer(new PointD(100, 100), PointerButton.Left));
        mgr.Active.PointerMove(Pointer(new PointD(140, 100), PointerButton.Right));

        Assert.Equal(0.0, view.Value.DocumentOrigin.X, 6);
    }

    [Fact]
    public void HandTool_PointerUp_DoesNotEndTheDrag_OnAnUnrelatedButtonRelease()
    {
        var (mgr, _, view) = New(scale: 2.0);
        mgr.Select(ToolId.Hand);

        mgr.Active.PointerDown(Pointer(new PointD(100, 100), PointerButton.Left));
        // An unrelated right-button release mid-drag must not clear the anchor: PointerUp's own
        // Button carries the CHANGED button (Right here), not the still-held Left.
        mgr.Active.PointerUp(Pointer(new PointD(100, 100), PointerButton.Right));
        mgr.Active.PointerMove(Pointer(new PointD(120, 100), PointerButton.Left));

        Assert.Equal(-10.0, view.Value.DocumentOrigin.X, 6); // the drag must still be live
    }

    private static CanvasPointerEvent Pointer(
        PointD physical,
        PointerButton button,
        KeyModifiers modifiers = KeyModifiers.None
    ) => new(new PointD(physical.X, physical.Y), physical, button, modifiers, 1);

    [Fact]
    public void CancellingTheActiveGestureAbandonsAHalfDrawnMarquee()
    {
        var port = new FakeSelectionPort();
        var manager = new ToolManager(
            new CommandDispatcher(),
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => null,
                () => port
            )
        );
        manager.Select(ToolId.MarqueeRect);
        manager.Active.PointerDown(
            new CanvasPointerEvent(
                new PointD(0, 0),
                new PointD(0, 0),
                PointerButton.Left,
                KeyModifiers.None,
                1
            )
        );

        manager.CancelActiveGesture();
        manager.Active.PointerUp(
            new CanvasPointerEvent(
                new PointD(50, 50),
                new PointD(50, 50),
                PointerButton.Left,
                KeyModifiers.None,
                1
            )
        );

        // A document switch mid-drag must leave nothing behind on either document.
        Assert.Empty(port.Shapes);
    }

    [Fact]
    public void CancellingTheActiveGestureLeavesTheToolSelectedAndUsable()
    {
        var port = new FakeSelectionPort();
        var manager = new ToolManager(
            new CommandDispatcher(),
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => null,
                () => port
            )
        );
        manager.Select(ToolId.MarqueeRect);

        manager.CancelActiveGesture();

        // Re-activated, not just deactivated: the incoming document has to be drawable on immediately,
        // and a controller left without its ToolContext would silently do nothing.
        Assert.Equal(ToolId.MarqueeRect, manager.Active.Id);
        manager.Active.PointerDown(
            new CanvasPointerEvent(
                new PointD(0, 0),
                new PointD(0, 0),
                PointerButton.Left,
                KeyModifiers.None,
                1
            )
        );
        manager.Active.PointerUp(
            new CanvasPointerEvent(
                new PointD(50, 50),
                new PointD(50, 50),
                PointerButton.Left,
                KeyModifiers.None,
                1
            )
        );
        Assert.Single(port.Shapes);
    }
}
