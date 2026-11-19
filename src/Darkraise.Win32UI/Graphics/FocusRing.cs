namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Theming;

/// <summary>
/// CSS focus-visible ring — rendered as outer box-shadow, no layout impact.
/// shadcn v4: focus-visible:ring-[3px] ring-ring/50
///
/// A recipe is either a single stroke (<see cref="Color"/>/<see cref="Width"/>/<see cref="Offset"/>
/// only — <see cref="Halo"/>, per-field error rings) or the design-system.md §6 two-part treatment
/// (<see cref="Default"/>): the same stroke becomes the outer accent halo, and
/// <see cref="InnerColor"/>/<see cref="InnerWidth"/> paint a second, flush ring at the control bounds
/// when <see cref="InnerColor"/> is set. <see cref="Inset"/> moves the whole ring in from the control bounds; the
/// box painter (<c>VisualTreeRenderer.PaintFocusRing</c>) honours it for a uniform border.
/// </summary>
public readonly record struct FocusRing(
    Color Color,
    float Width = 3f,
    float Offset = 2f,
    Color? InnerColor = null,
    float InnerWidth = 1f,
    float Inset = 0f
)
{
    /// <summary>
    /// Focus-visible (design-system.md §6): a flush 1px <c>BorderFocus</c> ring at the control bounds
    /// plus a <see cref="ThemeTokens.FocusHaloWidth"/> accent halo at <see cref="ThemeTokens.FocusHaloAlpha"/>
    /// alpha, drawn outside the bounds. The default recipe for every keyboard-focusable control.
    /// </summary>
    public static FocusRing Default(ThemeTokens tokens) =>
        // Offset 2 = InnerWidth/2 (0.5) + Width/2 (1.5) — the flush-abutment figure for strokes CENTRED
        // on their geometry. Rasterisation insets each stroke by half its own width instead (the D2D
        // backend for the rect primitives, IDrawingContext.DrawRoundedRect for the per-corner ones), so
        // what ships is a 1px overlap rather than an abutment: measured from the control bounds the ring
        // occupies [0,1] and the halo [-2,1], and the translucent halo tints the ring's outermost pixel.
        // That holds for every radius shape; revisit Offset only if the half-width inset rule changes.
        new(
            tokens.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)),
            ThemeTokens.FocusHaloWidth,
            2f,
            tokens.BorderFocus
        );

    /// <summary>
    /// The same two-part <see cref="Default"/> recipe, but in <paramref name="set"/>'s
    /// <see cref="ColorSet.Base"/> instead of the default accent — modals.md's AlertDialog confirm
    /// button: "1px BorderFocus swapped to Destructive base + 3px destructive halo at 25% alpha (the
    /// invalid-state halo rule generalizes: danger context turns the halo red)". Any solid-fill
    /// semantic verb button rings in its own ColorSet this way.
    /// </summary>
    public static FocusRing ForColorSet(ThemeTokens tokens, ColorSet set) =>
        new(set.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)), ThemeTokens.FocusHaloWidth, 2f, set.Base);

    /// <summary>
    /// The §6 keyboard-only halo WITHOUT the flush inner ring — the text-input recipe (text-input
    /// intro rule 1): the shell's own 1px border already turns <c>BorderFocus</c> on any focus, so
    /// focus-visible adds only the outside halo. Pass a <see cref="ColorSet"/> to tint it — the
    /// halo turns destructive while the field is invalid.
    /// </summary>
    public static FocusRing Halo(ThemeTokens tokens, ColorSet? set = null) =>
        new((set ?? tokens.Primary).Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)), ThemeTokens.FocusHaloWidth, 2f);
}
