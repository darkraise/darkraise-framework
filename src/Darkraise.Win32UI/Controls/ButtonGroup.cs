namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Joined horizontal row of buttons — mirrors the web template's
/// <c>&lt;ButtonGroup&gt;</c>. Children share the same baseline height,
/// no inter-button gap, and visually "merge" because the layout collapses
/// the spacing between them. Each button keeps its own variant and click
/// handler.
/// </summary>
/// <remarks>
/// The web template's ButtonGroup squashes adjacent button border-radii
/// (rounded only at the outer ends of the row). Win32UI's Button uses a
/// uniform CornerRadius so corners don't square automatically — accepted
/// as a Phase 1 limitation since the visual still reads as a connected
/// group due to the zero gap; full radius squashing would need per-corner
/// Button radius support.
/// </remarks>
public class ButtonGroup : Panel
{
    private const int VkLeft = 0x25;
    private const int VkRight = 0x27;

    public ButtonGroup()
    {
        Padding = new Padding(0);
        Layout = new StackLayout(Orientation.Horizontal, spacing: 0) { Align = StackAlign.Stretch };
    }

    /// <summary>
    /// actions.md: "Each segment is its own tab stop in visual order (they are independent
    /// actions, not one composite widget). Left/Right arrows additionally move focus between
    /// segments as a convenience." Segments stay individually focusable (Tab is unchanged) —
    /// arrows only move focus, never selection (no such state exists on an action group). Reached
    /// via the Task 4.1 bubble: a focused child <see cref="Button"/> doesn't consume arrow keys, so
    /// they bubble up to this group. Unlike RadioGroup/SegmentedControl (whose specs say
    /// "Wrapping is on"), actions.md is silent on wrap for ButtonGroup — no-wrap is the Windows
    /// toolbar convention this follows: arrowing past the end of a peer-command row stops rather
    /// than cycling back.
    /// </summary>
    protected internal override bool OnKeyDown(int keyCode)
    {
        int delta = keyCode switch
        {
            VkRight => 1,
            VkLeft => -1,
            _ => 0,
        };
        if (delta == 0)
            return base.OnKeyDown(keyCode);

        var router = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
        var focused = router?.FocusedControl;

        int current = -1;
        for (int i = 0; i < Children.Count; i++)
        {
            if (ReferenceEquals(Children[i], focused))
            {
                current = i;
                break;
            }
        }

        if (current < 0)
            return base.OnKeyDown(keyCode);

        int next = RovingIndex.Move(Children.Count, current, delta, wrap: false, i => Children[i].Enabled);
        if (next >= 0)
            router!.SetFocus(Children[next], focusVisible: true);
        return true;
    }
}
