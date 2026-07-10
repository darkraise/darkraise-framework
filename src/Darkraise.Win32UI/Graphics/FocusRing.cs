namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Theming;

/// <summary>
/// CSS focus-visible ring — rendered as outer box-shadow, no layout impact.
/// shadcn v4: focus-visible:ring-[3px] ring-ring/50
///
/// A recipe is either a single stroke (<see cref="Color"/>/<see cref="Width"/>/<see cref="Offset"/>
/// only — <see cref="Input"/>, per-field error rings) or the design-system.md §6 two-part treatment
/// (<see cref="Default"/>): the same stroke becomes the outer accent halo, and
/// <see cref="InnerColor"/>/<see cref="InnerWidth"/> paint a second, flush ring at the control bounds
/// when <see cref="InnerColor"/> is set.
/// </summary>
public readonly record struct FocusRing(
    Color Color,
    float Width = 3f,
    float Offset = 2f,
    Color? InnerColor = null,
    float InnerWidth = 1f
)
{
    /// <summary>
    /// Focus-visible (design-system.md §6): a flush 1px <c>BorderFocus</c> ring at the control bounds
    /// plus a <see cref="ThemeTokens.FocusHaloWidth"/> accent halo at <see cref="ThemeTokens.FocusHaloAlpha"/>
    /// alpha, drawn outside the bounds. The default recipe for every keyboard-focusable control.
    /// </summary>
    public static FocusRing Default(ThemeTokens tokens) =>
        // Offset 2 = InnerWidth/2 (0.5) + Width/2 (1.5): the halo's inner edge sits exactly flush
        // against the 1px ring's outer edge — no gap, no overlap.
        new(tokens.Primary.Base.WithAlpha((byte)(255 * tokens.FocusHaloAlpha)), tokens.FocusHaloWidth, 2f, tokens.BorderFocus);

    /// <summary>
    /// Tight 1-pixel primary ring drawn flush with the element's border —
    /// matches the web template's <c>focus-ring-input</c> utility used by
    /// inputs, selects, textareas, and any other "press-or-keyboard focused"
    /// control. Fires on plain focus (not just keyboard <c>:focus-visible</c>)
    /// so clicking into a text field reads as focused immediately.
    /// </summary>
    public static FocusRing Input(ThemeTokens tokens) => new(tokens.Primary.Base, 1f, 0f);
}
