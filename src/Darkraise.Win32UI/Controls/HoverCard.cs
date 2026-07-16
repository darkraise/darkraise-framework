namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Theming;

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
    [ThemeExempt(
        "spec-fixed open dwell — overlays.md:116 'Open dwell 700ms' (reaffirmed :124 for keyboard): an "
            + "interaction-intent delay, not a §7 motion duration; no delay token exists"
    )]
    public HoverCard()
    {
        // HoverCards typically use more substantial content than tooltips —
        // bigger padding (overlays.md:88: "Padding SpacingMd on all sides"), slightly
        // longer delay so quick scans don't pop them up unintentionally.
        ContentPadding = Tokens.SpacingMd;
        OpenDelay = System.TimeSpan.FromMilliseconds(700);
        // A hover card anchors to the trigger ELEMENT (web HoverCard parity), not the cursor — its
        // directional slide and Avatar+bio layout read against the element, not a moving pointer.
        AnchorToCursor = false;
    }

    // Richer motion than a plain tooltip: on top of the shared fade + zoom the card
    // slides in from the resolved trigger side (web HoverCard parity — overlays.md:115:
    // "8px translate from the anchor side"). Reversed on leave. Duration/curve are
    // inherited from Popover — every Pop-family overlay reads as one family.
    protected override float EnterSlideDistance => Tokens.SpacingSm;

    /// <summary>
    /// Leaving the trigger keeps the card open for 300ms, crossable by moving the pointer onto the
    /// card itself (overlays.md: "the <c>SpacingSm</c> gap is crossable") — a plain Tooltip is inert
    /// text with nothing worth reaching across the gap for, but a HoverCard's footer actions/links
    /// need it.
    /// </summary>
    [ThemeExempt(
        "spec-fixed close grace — overlays.md:108: 'leaving the trigger starts a 300ms close grace' making the "
            + "SpacingSm gap crossable; interaction timing, not a §7 duration; no token exists"
    )]
    protected override int CloseGraceMs => 300;

    /// <summary>
    /// A HoverCard's longer dwell always applies "so scans don't detonate cards" — it never
    /// warm-opens from an adjacent tooltip's close, and closing one never stamps the chain either
    /// (a fast toolbar scrub must not warm-open a hover card).
    /// </summary>
    protected override bool ParticipatesInWarmChain => false;
}
