namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Builds the code.md nine-hue syntax palette (docs/win32ui/design/code.md "Syntax token palette").
/// Eight hues are fixed authored hexes per theme mode — the Visual Studio 2022 default C# scheme, so
/// snippets read the way a .NET developer expects — never altered by accent or surface-palette presets.
/// <see cref="SyntaxTokens.Variable"/> is the one live member: identifiers are the "body text" of
/// code, so it always tracks the caller-supplied Foreground (the active surface palette's own value).
/// </summary>
internal static class SyntaxColors
{
    public static SyntaxTokens Get(AppTheme mode, Color foreground) =>
        mode == AppTheme.Dark ? Dark(foreground) : Light(foreground);

    private static SyntaxTokens Dark(Color foreground) =>
        new(
            Comment: new(0x57, 0xA6, 0x4A),
            Keyword: new(0x56, 0x9C, 0xD6),
            ControlKeyword: new(0xC5, 0x86, 0xC0),
            StringLiteral: new(0xD6, 0x9D, 0x85),
            Number: new(0xB5, 0xCE, 0xA8),
            Type: new(0x4E, 0xC9, 0xB0),
            Function: new(0xDC, 0xDC, 0xAA),
            Variable: foreground,
            Operator: new(0xB4, 0xB4, 0xB4)
        );

    private static SyntaxTokens Light(Color foreground) =>
        new(
            // §10 floor: VS 2022 light comment #008000 cleared only 4.4998:1 against SurfaceSunken
            // (#EEF0F3) — under the 4.5:1 floor. Darkened minimally (same hue/saturation) to #007F00,
            // which clears 4.5577:1.
            Comment: new(0x00, 0x7F, 0x00),
            Keyword: new(0x00, 0x00, 0xFF),
            ControlKeyword: new(0x8F, 0x08, 0xC4),
            StringLiteral: new(0xA3, 0x15, 0x15),
            Number: new(0x00, 0x00, 0x00),
            // §10 floor: VS 2022 light type #2B91AF cleared only 3.1868:1 against SurfaceSunken — well
            // under the 4.5:1 floor. Darkened (same hue/saturation) to #23768E, which clears 4.5378:1.
            Type: new(0x23, 0x76, 0x8E),
            Function: new(0x79, 0x5E, 0x26),
            Variable: foreground,
            // VS 2022 light leaves operators at the default text colour; code.md keeps the designed
            // "between Foreground and ForegroundMuted" grey instead (the brief specifies no VS light operator hue).
            Operator: new(0x57, 0x60, 0x6E)
        );
}
