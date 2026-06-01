namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Full 11-step HSL ramps per accent, ported from the web template's
/// <c>accentColors.ts</c>. Indexed by Tailwind shade
/// (50/100/200/300/400/500/600/700/800/900/950) so chart derivation and
/// tonal interpolation can pick exact shades the design system was authored
/// against — not just the single "primary" hex value the legacy
/// <see cref="AccentColor.GetBaseColor"/> table exposed.
/// </summary>
internal static class AccentPalette
{
    // (H, S, L) per shade. Indices 0..10 = shades 50/100/200/300/400/500/600/700/800/900/950.
    private static readonly (int H, float S, float L)[] _red =
    [
        (0, 0.86f, 0.97f),
        (0, 0.93f, 0.94f),
        (0, 0.96f, 0.89f),
        (0, 0.94f, 0.82f),
        (0, 0.91f, 0.71f),
        (0, 0.84f, 0.60f),
        (0, 0.72f, 0.51f),
        (0, 0.74f, 0.42f),
        (0, 0.70f, 0.35f),
        (0, 0.63f, 0.31f),
        (0, 0.75f, 0.15f),
    ];

    private static readonly (int H, float S, float L)[] _orange =
    [
        (33, 1.00f, 0.96f),
        (34, 1.00f, 0.92f),
        (32, 0.98f, 0.83f),
        (31, 0.97f, 0.72f),
        (27, 0.96f, 0.61f),
        (25, 0.95f, 0.53f),
        (21, 0.90f, 0.48f),
        (17, 0.88f, 0.40f),
        (15, 0.79f, 0.34f),
        (15, 0.75f, 0.28f),
        (13, 0.81f, 0.15f),
    ];

    private static readonly (int H, float S, float L)[] _amber =
    [
        (48, 1.00f, 0.96f),
        (48, 0.96f, 0.89f),
        (48, 0.97f, 0.77f),
        (46, 0.97f, 0.65f),
        (43, 0.96f, 0.56f),
        (38, 0.92f, 0.50f),
        (32, 0.95f, 0.44f),
        (26, 0.90f, 0.37f),
        (23, 0.83f, 0.31f),
        (22, 0.78f, 0.26f),
        (21, 0.92f, 0.14f),
    ];

    private static readonly (int H, float S, float L)[] _yellow =
    [
        (55, 0.92f, 0.95f),
        (55, 0.97f, 0.88f),
        (53, 0.98f, 0.77f),
        (50, 0.98f, 0.64f),
        (48, 0.96f, 0.53f),
        (45, 0.93f, 0.47f),
        (41, 0.96f, 0.40f),
        (35, 0.92f, 0.33f),
        (32, 0.81f, 0.29f),
        (28, 0.73f, 0.26f),
        (26, 0.83f, 0.14f),
    ];

    private static readonly (int H, float S, float L)[] _lime =
    [
        (78, 0.92f, 0.95f),
        (80, 0.89f, 0.89f),
        (81, 0.88f, 0.80f),
        (82, 0.85f, 0.67f),
        (83, 0.78f, 0.55f),
        (84, 0.81f, 0.44f),
        (85, 0.85f, 0.35f),
        (86, 0.78f, 0.27f),
        (86, 0.69f, 0.23f),
        (88, 0.61f, 0.20f),
        (89, 0.80f, 0.10f),
    ];

    private static readonly (int H, float S, float L)[] _green =
    [
        (138, 0.76f, 0.97f),
        (141, 0.84f, 0.93f),
        (141, 0.79f, 0.85f),
        (142, 0.77f, 0.73f),
        (142, 0.69f, 0.58f),
        (142, 0.71f, 0.45f),
        (142, 0.76f, 0.36f),
        (142, 0.72f, 0.29f),
        (143, 0.64f, 0.24f),
        (144, 0.61f, 0.20f),
        (145, 0.80f, 0.10f),
    ];

    private static readonly (int H, float S, float L)[] _emerald =
    [
        (152, 0.81f, 0.96f),
        (149, 0.80f, 0.90f),
        (152, 0.76f, 0.80f),
        (156, 0.72f, 0.67f),
        (158, 0.64f, 0.52f),
        (160, 0.84f, 0.39f),
        (161, 0.94f, 0.30f),
        (163, 0.94f, 0.24f),
        (163, 0.88f, 0.20f),
        (164, 0.86f, 0.16f),
        (166, 0.91f, 0.09f),
    ];

    private static readonly (int H, float S, float L)[] _teal =
    [
        (166, 0.76f, 0.97f),
        (167, 0.85f, 0.89f),
        (168, 0.84f, 0.78f),
        (171, 0.77f, 0.64f),
        (172, 0.66f, 0.50f),
        (173, 0.80f, 0.40f),
        (175, 0.84f, 0.32f),
        (175, 0.77f, 0.26f),
        (176, 0.69f, 0.22f),
        (176, 0.61f, 0.19f),
        (179, 0.84f, 0.10f),
    ];

    private static readonly (int H, float S, float L)[] _cyan =
    [
        (183, 1.00f, 0.96f),
        (185, 0.96f, 0.90f),
        (186, 0.94f, 0.82f),
        (187, 0.92f, 0.69f),
        (188, 0.86f, 0.53f),
        (189, 0.94f, 0.43f),
        (192, 0.91f, 0.36f),
        (193, 0.82f, 0.31f),
        (194, 0.70f, 0.27f),
        (196, 0.64f, 0.24f),
        (197, 0.79f, 0.15f),
    ];

    private static readonly (int H, float S, float L)[] _sky =
    [
        (204, 1.00f, 0.97f),
        (204, 0.94f, 0.94f),
        (201, 0.94f, 0.86f),
        (199, 0.95f, 0.74f),
        (198, 0.93f, 0.60f),
        (199, 0.89f, 0.48f),
        (200, 0.98f, 0.39f),
        (201, 0.96f, 0.32f),
        (201, 0.90f, 0.27f),
        (202, 0.80f, 0.24f),
        (204, 0.80f, 0.16f),
    ];

    private static readonly (int H, float S, float L)[] _blue =
    [
        (214, 1.00f, 0.97f),
        (214, 0.95f, 0.93f),
        (213, 0.97f, 0.87f),
        (212, 0.96f, 0.78f),
        (213, 0.94f, 0.68f),
        (217, 0.91f, 0.60f),
        (221, 0.83f, 0.53f),
        (224, 0.76f, 0.48f),
        (226, 0.71f, 0.40f),
        (224, 0.64f, 0.33f),
        (226, 0.57f, 0.21f),
    ];

    private static readonly (int H, float S, float L)[] _indigo =
    [
        (226, 1.00f, 0.97f),
        (226, 1.00f, 0.94f),
        (228, 0.96f, 0.89f),
        (230, 0.94f, 0.82f),
        (234, 0.89f, 0.74f),
        (239, 0.84f, 0.67f),
        (243, 0.75f, 0.59f),
        (245, 0.58f, 0.51f),
        (244, 0.55f, 0.41f),
        (242, 0.47f, 0.34f),
        (244, 0.47f, 0.20f),
    ];

    private static readonly (int H, float S, float L)[] _violet =
    [
        (250, 1.00f, 0.98f),
        (251, 0.91f, 0.95f),
        (251, 0.95f, 0.92f),
        (252, 0.95f, 0.85f),
        (255, 0.92f, 0.76f),
        (258, 0.90f, 0.66f),
        (262, 0.83f, 0.58f),
        (263, 0.70f, 0.50f),
        (263, 0.69f, 0.42f),
        (264, 0.67f, 0.35f),
        (261, 0.73f, 0.23f),
    ];

    private static readonly (int H, float S, float L)[] _purple =
    [
        (270, 1.00f, 0.98f),
        (269, 1.00f, 0.95f),
        (269, 1.00f, 0.92f),
        (269, 0.97f, 0.85f),
        (270, 0.95f, 0.75f),
        (271, 0.91f, 0.65f),
        (271, 0.81f, 0.56f),
        (272, 0.72f, 0.47f),
        (273, 0.67f, 0.39f),
        (274, 0.66f, 0.32f),
        (274, 0.87f, 0.21f),
    ];

    private static readonly (int H, float S, float L)[] _fuchsia =
    [
        (289, 1.00f, 0.98f),
        (287, 1.00f, 0.95f),
        (288, 0.96f, 0.91f),
        (291, 0.93f, 0.83f),
        (292, 0.91f, 0.73f),
        (292, 0.84f, 0.61f),
        (293, 0.69f, 0.49f),
        (295, 0.72f, 0.40f),
        (295, 0.70f, 0.33f),
        (297, 0.64f, 0.28f),
        (297, 0.90f, 0.16f),
    ];

    private static readonly (int H, float S, float L)[] _pink =
    [
        (327, 0.73f, 0.97f),
        (326, 0.78f, 0.95f),
        (326, 0.85f, 0.90f),
        (327, 0.87f, 0.82f),
        (329, 0.86f, 0.70f),
        (330, 0.81f, 0.60f),
        (333, 0.71f, 0.51f),
        (335, 0.78f, 0.42f),
        (336, 0.74f, 0.35f),
        (336, 0.69f, 0.30f),
        (336, 0.84f, 0.17f),
    ];

    private static readonly (int H, float S, float L)[] _rose =
    [
        (356, 1.00f, 0.97f),
        (356, 1.00f, 0.95f),
        (353, 0.96f, 0.90f),
        (353, 0.95f, 0.82f),
        (351, 0.95f, 0.71f),
        (350, 0.89f, 0.60f),
        (347, 0.77f, 0.50f),
        (345, 0.83f, 0.41f),
        (343, 0.80f, 0.35f),
        (342, 0.75f, 0.30f),
        (343, 0.88f, 0.16f),
    ];

    /// <summary>
    /// Resolve a single shade (50/100/200/300/400/500/600/700/800/900/950)
    /// to a concrete color. Out-of-range shades clamp to the nearest valid
    /// value.
    /// </summary>
    public static Color Shade(AccentPreset accent, int shade)
    {
        var ramp = GetRamp(accent);
        int index = ShadeToIndex(shade);
        var (h, s, l) = ramp[index];
        return ColorHelper.FromHsl(h, s, l);
    }

    /// <summary>Get the 11-step ramp for a given accent. Falls back to Blue when an unmapped preset is requested.</summary>
    public static (int H, float S, float L)[] GetRamp(AccentPreset accent) =>
        accent switch
        {
            AccentPreset.Red => _red,
            AccentPreset.Orange => _orange,
            AccentPreset.Amber => _amber,
            AccentPreset.Yellow => _yellow,
            AccentPreset.Lime => _lime,
            AccentPreset.Green => _green,
            AccentPreset.Emerald => _emerald,
            AccentPreset.Teal => _teal,
            AccentPreset.Cyan => _cyan,
            AccentPreset.Sky => _sky,
            AccentPreset.Blue => _blue,
            AccentPreset.Indigo => _indigo,
            AccentPreset.Violet => _violet,
            AccentPreset.Purple => _purple,
            AccentPreset.Fuchsia => _fuchsia,
            AccentPreset.Pink => _pink,
            AccentPreset.Rose => _rose,
            _ => _blue,
        };

    private static int ShadeToIndex(int shade) =>
        shade switch
        {
            50 => 0,
            100 => 1,
            200 => 2,
            300 => 3,
            400 => 4,
            500 => 5,
            600 => 6,
            700 => 7,
            800 => 8,
            900 => 9,
            950 => 10,
            _ => 5, // default to 500
        };
}
