namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Drop-shadow ramps mirroring the web template's elevation values
/// (theme.css). There is no user-facing elevation dial — surfaces use a fixed
/// default elevation — so the ramp depends only on the theme mode. Dark mode
/// pushes shadow opacity 3-5× higher than light so the same geometry stays
/// legible against dark surfaces.
/// </summary>
internal readonly record struct ElevationRampValues(
    System.ReadOnlyMemory<BoxShadow> Flat,
    System.ReadOnlyMemory<BoxShadow> Low,
    System.ReadOnlyMemory<BoxShadow> Medium,
    System.ReadOnlyMemory<BoxShadow> High,
    System.ReadOnlyMemory<BoxShadow> CardLow,
    System.ReadOnlyMemory<BoxShadow> CardMedium,
    System.ReadOnlyMemory<BoxShadow> CardHigh
);

internal static class ElevationRamps
{
    private static readonly System.ReadOnlyMemory<BoxShadow> _flat = System.Array.Empty<BoxShadow>();

    // --- Light mode ramps (matches theme.css base elevation values) ---
    private static readonly BoxShadow[] _lightLow = [new(0, 2, 4, 0, new Color(0, 0, 0, 26))];
    private static readonly BoxShadow[] _lightMedium =
    [
        new(0, 8, 20, -2, new Color(0, 0, 0, 46)),
        new(0, 3, 8, -1, new Color(0, 0, 0, 26)),
    ];
    private static readonly BoxShadow[] _lightHigh =
    [
        new(0, 32, 48, -8, new Color(0, 0, 0, 82)),
        new(0, 12, 24, -4, new Color(0, 0, 0, 46)),
    ];

    private static readonly BoxShadow[] _lightCardLow = [new(0, 1, 2, 0, new Color(0, 0, 0, 18))];

    // Card default — a gentler lift than the overlay Medium ramp (cards sit on
    // the page, not floating above it like a popover/dialog).
    private static readonly BoxShadow[] _lightCardMedium =
    [
        new(0, 3, 8, -2, new Color(0, 0, 0, 28)),
        new(0, 1, 3, -1, new Color(0, 0, 0, 16)),
    ];
    private static readonly BoxShadow[] _lightCardHigh =
    [
        new(0, 48, 72, -10, new Color(0, 0, 0, 115)),
        new(0, 20, 36, -6, new Color(0, 0, 0, 71)),
    ];

    // --- Dark mode ramps (opacity boosted to register on dark surfaces) ---
    private static readonly BoxShadow[] _darkLow = [new(0, 2, 4, 0, new Color(0, 0, 0, 128))];
    private static readonly BoxShadow[] _darkMedium =
    [
        new(0, 8, 20, -2, new Color(0, 0, 0, 166)),
        new(0, 3, 8, -1, new Color(0, 0, 0, 128)),
    ];
    private static readonly BoxShadow[] _darkHigh =
    [
        new(0, 32, 48, -8, new Color(0, 0, 0, 204)),
        new(0, 12, 24, -4, new Color(0, 0, 0, 140)),
    ];

    private static readonly BoxShadow[] _darkCardLow = [new(0, 1, 2, 0, new Color(0, 0, 0, 102))];
    private static readonly BoxShadow[] _darkCardMedium =
    [
        new(0, 3, 8, -2, new Color(0, 0, 0, 120)),
        new(0, 1, 3, -1, new Color(0, 0, 0, 90)),
    ];
    private static readonly BoxShadow[] _darkCardHigh =
    [
        new(0, 48, 72, -10, new Color(0, 0, 0, 230)),
        new(0, 20, 36, -6, new Color(0, 0, 0, 153)),
    ];

    public static ElevationRampValues Get(AppTheme mode) =>
        mode == AppTheme.Dark
            ? new(_flat, _darkLow, _darkMedium, _darkHigh, _darkCardLow, _darkCardMedium, _darkCardHigh)
            : new(_flat, _lightLow, _lightMedium, _lightHigh, _lightCardLow, _lightCardMedium, _lightCardHigh);

    // --- Default button shadow — a subtle fixed lift (matches theme.css low) ---
    private static readonly BoxShadow[] _lightButton = [new(0, 1, 2, 0, new Color(0, 0, 0, 20))];
    private static readonly BoxShadow[] _darkButton = [new(0, 1, 2, 0, new Color(0, 0, 0, 128))];

    public static System.ReadOnlyMemory<BoxShadow> GetButtonShadow(AppTheme mode) =>
        mode == AppTheme.Dark ? _darkButton : _lightButton;
}
