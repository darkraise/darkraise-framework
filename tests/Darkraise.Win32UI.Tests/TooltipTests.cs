namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class TooltipTests
{
    [Fact]
    public void Anchors_to_the_cursor_by_default() => Assert.True(new Tooltip().AnchorToCursor);

    [Fact]
    public void AnchorToCursor_can_be_turned_off_for_edge_anchoring()
    {
        var tip = new Tooltip { AnchorToCursor = false };
        Assert.False(tip.AnchorToCursor);
    }

    [Fact]
    public void Placement_and_offset_remain_configurable_for_the_cursor_anchor()
    {
        // Position is configured the same way as a Popover — now relative to the cursor point.
        var tip = new Tooltip { Placement = PopoverPlacement.Bottom, Offset = 12 };
        Assert.Equal(PopoverPlacement.Bottom, tip.Placement);
        Assert.Equal(12, tip.Offset);
    }

    [Fact]
    public void FollowCursor_is_off_by_default() => Assert.False(new Tooltip().FollowCursor);

    [Fact]
    public void FollowCursor_can_be_enabled()
    {
        var tip = new Tooltip { FollowCursor = true };
        Assert.True(tip.FollowCursor);
    }

    // Reduced motion (Task 5.3, M-27): §7 policy — OpenDelay is hover-intent debounce, not motion, so the
    // reduced-motion seam must NOT zero it (zeroing would flash the tooltip on every pointer-cross).
    [Fact]
    public void OpenDelay_is_not_zeroed_by_reduced_motion()
    {
        using var scope = new MotionSettingsScope(false);
        Assert.Equal(500, new Tooltip().OpenDelay.TotalMilliseconds);
        Assert.Equal(700, new HoverCard().OpenDelay.TotalMilliseconds);
    }

    // A popover's content is never parented into a window: it only borrows the trigger's, as its OwnerWindow.
    [Fact]
    public void ATargetInAPopover_DwellsInTheWindowItBorrows()
    {
        ThemeManager.Initialize();
        Tooltip.ResetWarmChainForTest();
        var window = new Window { Width = 200, Height = 200 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        var target = new Button { OwnerWindow = window };
        var tip = new Tooltip { Target = target };

        target.OnMouseEnter();

        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(tip.HoverTickShimForTest));
        tip.Target = null;
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(tip.HoverTickShimForTest));
    }

    /// <summary>
    /// The shim must come out of the scheduler even when the teardown runs DETACHED.
    /// <see cref="ContainerControl.DisposeTree"/> nulls a control's Parent before disposing it, and
    /// <c>FindOwnerWindow</c> walks Parent only — so a teardown that re-resolves the window through
    /// the target resolves nothing, silently skips the unregister, and strands the shim in the
    /// frame scheduler for the window's whole life. The shim carries the window it registered with;
    /// that stamp is what the unregister has to use.
    /// </summary>
    [Fact]
    public void ADetachedTarget_StillUnregistersTheShim()
    {
        ThemeManager.Initialize();
        Tooltip.ResetWarmChainForTest();

        var window = new Window { Width = 200, Height = 200 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        var trigger = new Button();
        window.Add(trigger);

        var tip = new Tooltip { Target = trigger };
        trigger.OnMouseEnter();
        Assert.True(
            window.FrameScheduler!.IsRegisteredContinuousForTest(tip.HoverTickShimForTest),
            "the dwell has to register the shim, or the rest of this test proves nothing"
        );

        // Remove routes through DisposeTree, which is the real order: detach first, dispose second.
        window.Remove(trigger);
        tip.Target = null;

        Assert.False(
            window.FrameScheduler!.IsRegisteredContinuousForTest(tip.HoverTickShimForTest),
            "a target detached before teardown must not strand the shim"
        );
    }
}
