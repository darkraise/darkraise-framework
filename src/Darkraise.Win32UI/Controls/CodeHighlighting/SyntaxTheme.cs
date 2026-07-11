namespace Darkraise.Win32UI.Controls.CodeHighlighting;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A colour palette mapping <see cref="TokenKind"/> to a <see cref="Color"/>, plus a handful of
/// editor colours (<see cref="Ruler"/>, bracket-pair colorization, diagnostics, diff gutter) that sit
/// outside code.md's eight-hue syntax-token contract. <see cref="Dark"/> and <see cref="Light"/> are a
/// thin view over the live <see cref="ThemeTokens.SyntaxTokens"/> group — resolved fresh on every
/// access, never cached — so they track theme/accent/palette switches; assign a custom instance to
/// <see cref="Darkraise.Win32UI.Controls.CodeDisplay.SyntaxTheme"/> to opt out entirely.
/// </summary>
public sealed class SyntaxTheme
{
    // ── Token colours (code.md "Syntax token palette" — eight hues, hard cap) ──
    public Color Default { get; init; }
    public Color Keyword { get; init; }
    public Color Type { get; init; }
    public Color Function { get; init; }
    public Color Variable { get; init; }
    public Color Number { get; init; }
    public Color String { get; init; }
    public Color Comment { get; init; }
    public Color Operator { get; init; }
    public Color Invalid { get; init; }

    /// <summary>Vertical guide lines drawn at configured ruler columns.</summary>
    public Color Ruler { get; init; }

    /// <summary>Cycled colours for bracket-pair colorization, indexed by nesting depth.</summary>
    public Color[] BracketColors { get; init; } = [];

    /// <summary>Squiggle / gutter colours for diagnostics by severity.</summary>
    public Color DiagnosticError { get; init; }

    public Color DiagnosticWarning { get; init; }

    public Color DiagnosticInfo { get; init; }

    public Color DiagnosticHint { get; init; }

    /// <summary>Change-gutter bar colours: added / modified lines and the deleted-lines marker.</summary>
    public Color DiffAdded { get; init; }

    public Color DiffModified { get; init; }

    public Color DiffDeleted { get; init; }

    /// <summary>
    /// Resolve the colour for a token category — code.md's "Eight hues, hard cap" collapse: every
    /// <see cref="TokenKind"/> not itself one of the eight syntax tokens maps onto the nearest hue
    /// (more hues makes snippets noisy, not clearer). Weight is 400 for every token; hierarchy comes
    /// from hue alone.
    /// </summary>
    public Color Resolve(TokenKind kind) =>
        kind switch
        {
            TokenKind.Keyword or TokenKind.ControlKeyword or TokenKind.Preprocessor or TokenKind.Annotation => Keyword,
            TokenKind.Tag => Keyword,
            TokenKind.Type or TokenKind.Attribute => Type,
            TokenKind.Function or TokenKind.Property => Function,
            TokenKind.Variable => Variable,
            TokenKind.Number or TokenKind.StringEscape or TokenKind.Constant or TokenKind.Regex => Number,
            TokenKind.String => String,
            TokenKind.Comment or TokenKind.DocComment => Comment,
            TokenKind.Operator or TokenKind.Punctuation => Operator,
            TokenKind.Invalid => Invalid,
            _ => Default,
        };

    /// <summary>The built-in palette appropriate for the supplied theme.</summary>
    public static SyntaxTheme ForTheme(AppTheme theme) => theme == AppTheme.Light ? Light : Dark;

    /// <summary>Dark palette — a thin view over the live <see cref="ThemeManager.Current"/>.</summary>
    public static SyntaxTheme Dark => Build(AppTheme.Dark);

    /// <summary>Light palette — a thin view over the live <see cref="ThemeManager.Current"/>.</summary>
    public static SyntaxTheme Light => Build(AppTheme.Light);

    // Resolved lazily (never in a field initializer): ThemeManager.Current throws pre-Initialize, and
    // caching would go stale across theme/accent/palette switches. The seven fixed hues always
    // resolve exactly for the REQUESTED mode via SyntaxColors — the framework's only production call
    // site (CodeDisplay.Palette) always requests the live ThemeManager.Theme, so this is exact there.
    // Invalid and the mode-only chrome literals below mirror the live ThemeManager.Current the way
    // every Tokens-derived color does; there is no live source for "the other theme mode" without a
    // second RebuildTokens, so querying the off-mode palette while themed the other way approximates.
    private static SyntaxTheme Build(AppTheme mode)
    {
        var tokens = ThemeManager.Current;
        var syntax = SyntaxColors.Get(mode, tokens.Foreground);
        var chrome = mode == AppTheme.Dark ? DarkChrome : LightChrome;
        return new SyntaxTheme
        {
            Default = tokens.Foreground,
            Keyword = syntax.Keyword,
            Type = syntax.Type,
            Function = syntax.Function,
            Variable = syntax.Variable,
            Number = syntax.Number,
            String = syntax.String,
            Comment = syntax.Comment,
            Operator = syntax.Operator,
            Invalid = tokens.Destructive.Base,
            Ruler = chrome.Ruler,
            BracketColors = chrome.BracketColors,
            DiagnosticError = chrome.DiagnosticError,
            DiagnosticWarning = chrome.DiagnosticWarning,
            DiagnosticInfo = chrome.DiagnosticInfo,
            DiagnosticHint = chrome.DiagnosticHint,
            DiffAdded = chrome.DiffAdded,
            DiffModified = chrome.DiffModified,
            DiffDeleted = chrome.DiffDeleted,
        };
    }

    // The handful of editor colours code.md leaves untouched (Ruler, bracket-pair rainbow,
    // diagnostics, diff gutter) — out of the syntax-token/chrome migration scope, so they keep their
    // original per-mode literals, just grouped for Build() to pick between.
    private readonly record struct ChromeLiterals(
        Color Ruler,
        Color[] BracketColors,
        Color DiagnosticError,
        Color DiagnosticWarning,
        Color DiagnosticInfo,
        Color DiagnosticHint,
        Color DiffAdded,
        Color DiffModified,
        Color DiffDeleted
    );

    private static readonly ChromeLiterals DarkChrome = new(
        Ruler: new(94, 94, 94),
        BracketColors: [new(255, 215, 0), new(218, 112, 214), new(23, 159, 255)], // gold / orchid / blue (VS Code Dark)
        DiagnosticError: new(241, 76, 76),
        DiagnosticWarning: new(204, 167, 0),
        DiagnosticInfo: new(58, 150, 221),
        DiagnosticHint: new(140, 140, 140),
        DiffAdded: new(70, 156, 96),
        DiffModified: new(58, 130, 200),
        DiffDeleted: new(201, 70, 70)
    );

    private static readonly ChromeLiterals LightChrome = new(
        Ruler: new(211, 211, 211),
        BracketColors: [new(4, 49, 250), new(49, 147, 49), new(123, 56, 20)], // blue / green / brown (VS Code Light)
        DiagnosticError: new(229, 36, 43),
        DiagnosticWarning: new(191, 138, 0),
        DiagnosticInfo: new(22, 118, 192),
        DiagnosticHint: new(110, 110, 110),
        DiffAdded: new(103, 174, 110),
        DiffModified: new(70, 142, 209),
        DiffDeleted: new(216, 80, 80)
    );
}
