namespace Darkraise.Win32UI.Theming;

/// <summary>
/// Pixel border radii resolved from the active <see cref="Radius"/>. Win32UI
/// uses an <em>increasing</em> Sm/Md/Lg/Xl series where Md is the
/// canonical "base" radius (e.g. the card corner). At <see cref="Radius.Pill"/>
/// the button radius alone jumps to 9999 so buttons render fully capsule-shaped
/// without forcing every card into a circle.
/// </summary>
internal readonly record struct RadiusValues(int Sm, int Md, int Lg, int Xl, int Button);

internal static class RadiusTokens
{
    /// <summary>
    /// The full-capsule / full-circle radius sentinel, written once here and re-exposed to controls
    /// as <see cref="ThemeTokens.RadiusPill"/>.
    /// </summary>
    public const int Pill = 9999;

    // The Rounded axis row is the design-system.md §5 default (Sm=4, Md=6, Lg=8, Xl=12; Button follows
    // Md). Sharp zeroes the whole series; Subtle scales down; Pill scales up for cards while letting
    // buttons go to a full capsule (9999).
    public static RadiusValues Get(Radius radius) =>
        radius switch
        {
            Radius.Sharp => new(Sm: 0, Md: 0, Lg: 0, Xl: 0, Button: 0),
            Radius.Subtle => new(Sm: 3, Md: 4, Lg: 5, Xl: 7, Button: 4),
            Radius.Rounded => new(Sm: 4, Md: 6, Lg: 8, Xl: 12, Button: 6),
            Radius.Pill => new(Sm: 10, Md: 12, Lg: 14, Xl: 18, Button: Pill),
            _ => Get(Radius.Rounded),
        };
}
