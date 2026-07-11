namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Builds the code.md eight-hue syntax palette (docs/win32ui/design/code.md "Syntax token palette").
/// Seven hues are fixed authored hexes per theme mode, deliberately offset from the §3.4 semantic
/// hues so diagnostics never blend into code — accent and surface-palette presets never alter them.
/// <see cref="SyntaxTokens.Variable"/> is the one live member: identifiers are the "body text" of
/// code, so it always tracks the caller-supplied Foreground (the active surface palette's own value).
/// </summary>
internal static class SyntaxColors
{
    public static SyntaxTokens Get(AppTheme mode, Color foreground) =>
        mode == AppTheme.Dark ? Dark(foreground) : Light(foreground);

    private static SyntaxTokens Dark(Color foreground) =>
        new(
            Comment: new(0x8B, 0x94, 0x9E),
            Keyword: new(0xC7, 0x92, 0xEA),
            String: new(0x9E, 0xCE, 0x6A),
            Number: new(0xE5, 0xC0, 0x7B),
            Type: new(0x4D, 0xD0, 0xE1),
            Function: new(0x82, 0xAA, 0xFF),
            Variable: foreground,
            Operator: new(0xB8, 0xC0, 0xCC)
        );

    private static SyntaxTokens Light(Color foreground) =>
        new(
            // §10 floor: #67707C cleared only 4.3947:1 against SurfaceSunken (#EEF0F3) — under the
            // 4.5:1 floor. Darkened minimally (same hue/saturation) to #646C78, which clears 4.6471:1.
            Comment: new(0x64, 0x6C, 0x78),
            Keyword: new(0x7C, 0x3A, 0xED),
            // §10 floor: #2E7D32 cleared only 4.4910:1 against SurfaceSunken — under the 4.5:1 floor.
            // Darkened minimally (same hue/saturation) to #2D7B31, which clears 4.6110:1.
            String: new(0x2D, 0x7B, 0x31),
            Number: new(0x8A, 0x5D, 0x00),
            Type: new(0x0E, 0x74, 0x90),
            Function: new(0x1D, 0x4E, 0xD8),
            Variable: foreground,
            Operator: new(0x57, 0x60, 0x6E)
        );
}
