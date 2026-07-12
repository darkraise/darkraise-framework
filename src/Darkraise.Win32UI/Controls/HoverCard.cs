namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Hover-triggered rich popover — mirrors the web template's
/// <c>&lt;HoverCard&gt;</c>. Same trigger semantics as <see cref="Tooltip"/>
/// (hover-with-delay open, leave-to-close, no mouse capture) but allows
/// arbitrary <see cref="Popover.Content"/> instead of plain text, so
/// callers can drop in an Avatar + bio composition the way the web
/// template's user-profile hover cards do.
/// </summary>
public class HoverCard : Tooltip
{
    public HoverCard()
    {
        // HoverCards typically use more substantial content than tooltips —
        // bigger padding, slightly longer delay so quick scans don't pop
        // them up unintentionally.
        ContentPadding = 12;
        OpenDelay = System.TimeSpan.FromMilliseconds(700);
        // A hover card anchors to the trigger ELEMENT (web HoverCard parity), not the cursor — its
        // directional slide and Avatar+bio layout read against the element, not a moving pointer.
        AnchorToCursor = false;
    }

    // Richer motion than a plain tooltip: on top of the shared fade + zoom the card
    // slides in from the resolved trigger side (web HoverCard parity). Reversed on leave.
    // Duration/curve are inherited from Popover — every Pop-family overlay reads as one family.
    protected override float EnterSlideDistance => 10f;
}
