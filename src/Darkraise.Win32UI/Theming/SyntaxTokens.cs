namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// The code.md syntax-token palette (docs/win32ui/design/code.md "Syntax token palette"): nine
/// hues, fixed per theme mode — accent and surface-palette presets never alter the eight authored
/// hexes. <see cref="Variable"/> is the one live member, tracking the active
/// <see cref="ThemeTokens.Foreground"/> so identifiers read as the "body text" of code.
/// </summary>
public record SyntaxTokens(
    Color Comment,
    Color Keyword,
    Color ControlKeyword,
    Color StringLiteral,
    Color Number,
    Color Type,
    Color Function,
    Color Variable,
    Color Operator
);
