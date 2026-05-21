namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Three independent shadow ramps mirroring the web template's elevation
/// system (theme.css:535-696):
/// <list type="bullet">
///   <item>The theme-tracking ramp — <c>ElevationFlat/Low/Medium/High</c> —
///   rebinds based on the global <see cref="Elevation"/> axis, so utilities
///   like <c>glass-strong</c> and the auto-mode card pick up the active dial.</item>
///   <item>The card-immune ramp — <c>CardElevationLow/Medium/High</c> — keeps
///   an explicit <c>Card.Elevation = Medium</c> at the same intensity
///   regardless of the global axis.</item>
///   <item>The button ramp — <c>ShadowButton</c> — runs on its own
///   <see cref="ButtonElevation"/> axis so buttons can hold their shadow even
///   when the global axis is flat.</item>
/// </list>
/// Dark mode pushes shadow opacity 3-5× higher than light so the same
/// geometry remains legible against dark surfaces.
/// </summary>
internal readonly record struct ElevationRampValues(
    System.ReadOnlyMemory<BoxShadow> Flat,
    System.ReadOnlyMemory<BoxShadow> Low,
    System.ReadOnlyMemory<BoxShadow> Medium,
    System.ReadOnlyMemory<BoxShadow> High,
    System.ReadOnlyMemory<BoxShadow> CardLow,
    System.ReadOnlyMemory<BoxShadow> CardMedium,
    System.ReadOnlyMemory<BoxShadow> CardHigh);

internal static class ElevationRamps
{
    // Light-mode opacity coefficients. Web template uses 0.10/0.18/0.32 base
    // alphas (255 * 0.10 = 25.5, rounded to 26). Dark mode multiplies these
    // by ~3.6× to stay legible on dark surfaces.
    private static readonly BoxShadow[] _emptyShadow = [];
    private static readonly System.ReadOnlyMemory<BoxShadow> _flat = _emptyShadow;

    // --- Light mode ramps (matches theme.css:535-545 + 590-618) ---

    private static readonly BoxShadow[] _lightLow      = [new(0, 2,  4, 0,  new Color(0, 0, 0, (byte)26))];
    private static readonly BoxShadow[] _lightMedium   = [new(0, 8, 20, -2, new Color(0, 0, 0, (byte)46)), new(0, 3, 8, -1, new Color(0, 0, 0, (byte)26))];
    private static readonly BoxShadow[] _lightHigh     = [new(0, 32, 48, -8, new Color(0, 0, 0, (byte)82)), new(0, 12, 24, -4, new Color(0, 0, 0, (byte)46))];

    // Theme=Low light ramp (scaled down)
    private static readonly BoxShadow[] _lightLow_Low      = [new(0, 1,  2, 0,  new Color(0, 0, 0, (byte)18))];
    private static readonly BoxShadow[] _lightLow_Medium   = [new(0, 4, 10, -1, new Color(0, 0, 0, (byte)33))];
    private static readonly BoxShadow[] _lightLow_High     = [new(0, 12, 24, -4, new Color(0, 0, 0, (byte)51))];

    // Theme=High light ramp (scaled up)
    private static readonly BoxShadow[] _lightHigh_Low     = [new(0, 4,  8, 0,  new Color(0, 0, 0, (byte)46))];
    private static readonly BoxShadow[] _lightHigh_Medium  = [new(0, 14, 32, -3, new Color(0, 0, 0, (byte)71)), new(0, 5, 12, -2, new Color(0, 0, 0, (byte)41))];
    private static readonly BoxShadow[] _lightHigh_High    = [new(0, 48, 72, -10, new Color(0, 0, 0, (byte)115)), new(0, 20, 36, -6, new Color(0, 0, 0, (byte)71))];

    // Card-immune ramps (independent of theme axis)
    private static readonly BoxShadow[] _lightCardLow      = [new(0, 1,  2, 0,  new Color(0, 0, 0, (byte)18))];
    private static readonly BoxShadow[] _lightCardMedium   = _lightMedium;
    private static readonly BoxShadow[] _lightCardHigh     = [new(0, 48, 72, -10, new Color(0, 0, 0, (byte)115)), new(0, 20, 36, -6, new Color(0, 0, 0, (byte)71))];

    // --- Dark mode ramps (matches theme.css:626-665) ---
    // Dark drops shadows tinted pure black, which barely register against
    // dark surfaces — opacity is roughly 3-5× the light values.

    private static readonly BoxShadow[] _darkLow       = [new(0, 2,  4, 0,  new Color(0, 0, 0, (byte)128))];
    private static readonly BoxShadow[] _darkMedium    = [new(0, 8, 20, -2, new Color(0, 0, 0, (byte)166)), new(0, 3, 8, -1, new Color(0, 0, 0, (byte)128))];
    private static readonly BoxShadow[] _darkHigh      = [new(0, 32, 48, -8, new Color(0, 0, 0, (byte)204)), new(0, 12, 24, -4, new Color(0, 0, 0, (byte)140))];

    private static readonly BoxShadow[] _darkLow_Low       = [new(0, 1,  2, 0,  new Color(0, 0, 0, (byte)102))];
    private static readonly BoxShadow[] _darkLow_Medium    = [new(0, 4, 10, -1, new Color(0, 0, 0, (byte)140))];
    private static readonly BoxShadow[] _darkLow_High      = [new(0, 12, 24, -4, new Color(0, 0, 0, (byte)166))];

    private static readonly BoxShadow[] _darkHigh_Low      = [new(0, 4,  8, 0,  new Color(0, 0, 0, (byte)153))];
    private static readonly BoxShadow[] _darkHigh_Medium   = [new(0, 14, 32, -3, new Color(0, 0, 0, (byte)191)), new(0, 5, 12, -2, new Color(0, 0, 0, (byte)140))];
    private static readonly BoxShadow[] _darkHigh_High     = [new(0, 48, 72, -10, new Color(0, 0, 0, (byte)230)), new(0, 20, 36, -6, new Color(0, 0, 0, (byte)153))];

    private static readonly BoxShadow[] _darkCardLow       = [new(0, 1,  2, 0,  new Color(0, 0, 0, (byte)102))];
    private static readonly BoxShadow[] _darkCardMedium    = _darkMedium;
    private static readonly BoxShadow[] _darkCardHigh      = [new(0, 48, 72, -10, new Color(0, 0, 0, (byte)230)), new(0, 20, 36, -6, new Color(0, 0, 0, (byte)153))];

    public static ElevationRampValues Get(Elevation elevation, AppTheme mode)
    {
        // Card-immune ramp is independent of the elevation axis but still
        // mode-dependent (dark needs the opacity boost).
        var (cardLow, cardMedium, cardHigh) = mode == AppTheme.Dark
            ? (_darkCardLow.AsMemory(), _darkCardMedium.AsMemory(), _darkCardHigh.AsMemory())
            : (_lightCardLow.AsMemory(), _lightCardMedium.AsMemory(), _lightCardHigh.AsMemory());

        if (elevation == Elevation.Flat)
            return new(_flat, _flat, _flat, _flat, cardLow, cardMedium, cardHigh);

        var (low, medium, high) = (elevation, mode) switch
        {
            (Elevation.Low, AppTheme.Light)    => (_lightLow_Low.AsMemory(),    _lightLow_Medium.AsMemory(),    _lightLow_High.AsMemory()),
            (Elevation.Medium, AppTheme.Light) => (_lightLow.AsMemory(),        _lightMedium.AsMemory(),        _lightHigh.AsMemory()),
            (Elevation.High, AppTheme.Light)   => (_lightHigh_Low.AsMemory(),   _lightHigh_Medium.AsMemory(),   _lightHigh_High.AsMemory()),
            (Elevation.Low, AppTheme.Dark)     => (_darkLow_Low.AsMemory(),     _darkLow_Medium.AsMemory(),     _darkLow_High.AsMemory()),
            (Elevation.Medium, AppTheme.Dark)  => (_darkLow.AsMemory(),         _darkMedium.AsMemory(),         _darkHigh.AsMemory()),
            (Elevation.High, AppTheme.Dark)    => (_darkHigh_Low.AsMemory(),    _darkHigh_Medium.AsMemory(),    _darkHigh_High.AsMemory()),
            _                                  => (_lightLow.AsMemory(),        _lightMedium.AsMemory(),        _lightHigh.AsMemory()),
        };

        return new(_flat, low, medium, high, cardLow, cardMedium, cardHigh);
    }

    // --- Button-shadow ramp (independent of global Elevation; matches theme.css:673-696) ---

    private static readonly BoxShadow[] _lightBtnLow    = [new(0, 1, 2, 0, new Color(0, 0, 0, (byte)20))];
    private static readonly BoxShadow[] _lightBtnMedium = [new(0, 2, 4, 0, new Color(0, 0, 0, (byte)31)), new(0, 1, 2, 0, new Color(0, 0, 0, (byte)20))];
    private static readonly BoxShadow[] _lightBtnHigh   = [new(0, 6, 12, -2, new Color(0, 0, 0, (byte)51)), new(0, 2, 4, 0, new Color(0, 0, 0, (byte)31))];

    private static readonly BoxShadow[] _darkBtnLow     = [new(0, 1, 2, 0, new Color(0, 0, 0, (byte)128))];
    private static readonly BoxShadow[] _darkBtnMedium  = [new(0, 2, 4, 0, new Color(0, 0, 0, (byte)153)), new(0, 1, 2, 0, new Color(0, 0, 0, (byte)115))];
    private static readonly BoxShadow[] _darkBtnHigh    = [new(0, 6, 12, -2, new Color(0, 0, 0, (byte)191)), new(0, 2, 4, 0, new Color(0, 0, 0, (byte)140))];

    public static System.ReadOnlyMemory<BoxShadow> GetButtonShadow(Elevation buttonElevation, AppTheme mode)
    {
        if (buttonElevation == Elevation.Flat) return _flat;
        return (buttonElevation, mode) switch
        {
            (Elevation.Low, AppTheme.Light)    => _lightBtnLow,
            (Elevation.Medium, AppTheme.Light) => _lightBtnMedium,
            (Elevation.High, AppTheme.Light)   => _lightBtnHigh,
            (Elevation.Low, AppTheme.Dark)     => _darkBtnLow,
            (Elevation.Medium, AppTheme.Dark)  => _darkBtnMedium,
            (Elevation.High, AppTheme.Dark)    => _darkBtnHigh,
            _                                  => _flat,
        };
    }
}
