namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Builds the 5-color chart palette (design-system.md §3.5). Slot 0 is the
/// live accent (<c>Primary.Base</c>, passed in by <see cref="ThemeManager"/>)
/// so charts restyle with every accent preset and custom accent color; slots
/// 1-4 are fixed authored hexes — offset off <c>Info</c> (indigo) and
/// <c>Warning</c> (gold) so no chart slot ever equals a semantic hue — and
/// stay identical in both theme modes. Replaces a prior accent-ring walk that
/// could land a slot on a semantic color and mis-anchored
/// <see cref="AccentPreset.Default"/> to Red.
/// </summary>
internal static class ChartColors
{
    private static readonly Color _indigo = Color.FromArgb(0x5B, 0x6E, 0xF0);
    private static readonly Color _violet = Color.FromArgb(0x8B, 0x7C, 0xF6);

    // §10 floor: the original #D2A828 cleared only 2.24:1 against a light SurfaceRaised (#FFFFFF) —
    // under the §3.5/§10 3:1 UI-glyph floor. Darkened in place (same hue ~45°/saturation ~68%,
    // lightness 49%->40%) to #AB8921, which clears 3.3:1 light / 5.1:1 dark.
    private static readonly Color _gold = Color.FromArgb(0xAB, 0x89, 0x21);
    private static readonly Color _rose = Color.FromArgb(0xF0, 0x62, 0x92);

    public static Color[] Get(Color primaryBase) => [primaryBase, _indigo, _violet, _gold, _rose];
}
