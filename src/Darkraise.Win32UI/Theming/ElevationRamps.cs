namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// The §5 three-level Raise shadow ramp — the only shadows in the system (cards, popovers/menus/
/// tooltips, dialogs/drawers/toasts; buttons and everything else stay flat per §1.2). There is no
/// user-facing elevation dial, so the ramp depends only on the theme mode: dark relies on surface
/// steps + border for depth, so its shadows stay soft and low-contrast; light shadows carry more of
/// the depth and are tinted toward cool gray (rgb 16,24,40) rather than pure black.
/// </summary>
internal readonly record struct ElevationRampValues(
    System.ReadOnlyMemory<BoxShadow> Raise1,
    System.ReadOnlyMemory<BoxShadow> Raise2,
    System.ReadOnlyMemory<BoxShadow> Raise3
);

internal static class ElevationRamps
{
    // --- Dark: 0 1px 2px rgba(0,0,0,.28) / 0 4px 12px rgba(0,0,0,.35) / 0 12px 32px rgba(0,0,0,.45) ---
    private static readonly BoxShadow[] _darkRaise1 = [new(0, 1, 2, 0, new Color(0, 0, 0, 71))];
    private static readonly BoxShadow[] _darkRaise2 = [new(0, 4, 12, 0, new Color(0, 0, 0, 89))];
    private static readonly BoxShadow[] _darkRaise3 = [new(0, 12, 32, 0, new Color(0, 0, 0, 115))];

    // --- Light: 0 1px 2px rgba(16,24,40,.06) / 0 4px 12px rgba(16,24,40,.10) / 0 12px 32px rgba(16,24,40,.16) ---
    private static readonly BoxShadow[] _lightRaise1 = [new(0, 1, 2, 0, new Color(16, 24, 40, 15))];
    private static readonly BoxShadow[] _lightRaise2 = [new(0, 4, 12, 0, new Color(16, 24, 40, 26))];
    private static readonly BoxShadow[] _lightRaise3 = [new(0, 12, 32, 0, new Color(16, 24, 40, 41))];

    public static ElevationRampValues Get(AppTheme mode) =>
        mode == AppTheme.Dark ? new(_darkRaise1, _darkRaise2, _darkRaise3) : new(_lightRaise1, _lightRaise2, _lightRaise3);
}
