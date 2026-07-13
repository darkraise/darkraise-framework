namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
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
}
