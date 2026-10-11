namespace Darkraise.Win32UI.Controls.CodeHighlighting;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A colour palette mapping <see cref="TokenKind"/> to a <see cref="Color"/>, plus a handful of
/// editor colours (<see cref="Ruler"/>, bracket-pair colorization, diagnostics, diff gutter) that sit
/// outside code.md's nine-hue syntax-token contract. <see cref="Dark"/> and <see cref="Light"/> are a
/// thin view over the live <see cref="ThemeTokens.SyntaxTokens"/> group — resolved fresh on every
/// access, never cached — so they track theme/accent/palette switches; assign a custom instance to
/// <see cref="Darkraise.Win32UI.Controls.CodeDisplay.SyntaxTheme"/> to opt out entirely.
/// </summary>
public sealed class SyntaxTheme
{
    // ── Token colours (code.md "Syntax token palette" — nine hues, hard cap) ──
    public Color Default { get; init; }
    public Color Keyword { get; init; }

    /// <summary>Control-flow keyword hue (VS 2022's purple/magenta), distinct from ordinary keywords.</summary>
    public Color ControlKeyword { get; init; }
    public Color Type { get; init; }
    public Color Function { get; init; }

    /// <summary>Runtime-library builtin hue - a tenth colour outside code.md's nine-hue token group,
    /// carried by <see cref="SyntaxTheme"/> alone so <see cref="ThemeTokens.SyntaxTokens"/> stays the
    /// nine authored VS 2022 hexes.</summary>
    public Color Builtin { get; init; }
    public Color Variable { get; init; }
    public Color Number { get; init; }

    /// <summary>String and character literals.</summary>
    public Color StringLiteral { get; init; }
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
    /// Resolve the colour for a token category — code.md's "Nine hues, hard cap" collapse: every
    /// <see cref="TokenKind"/> not itself one of the nine syntax tokens maps onto the nearest hue
    /// (more hues makes snippets noisy, not clearer). Weight is 400 for every token; hierarchy comes
    /// from hue alone.
    /// </summary>
    public Color Resolve(TokenKind kind) =>
        kind switch
        {
            TokenKind.ControlKeyword => ControlKeyword,
            TokenKind.Keyword or TokenKind.Preprocessor or TokenKind.Annotation => Keyword,
            TokenKind.Tag => Keyword,
            TokenKind.Type or TokenKind.Attribute => Type,
            TokenKind.Builtin => Builtin,
            TokenKind.Function or TokenKind.Property => Function,
            TokenKind.Variable => Variable,
            TokenKind.Number or TokenKind.StringEscape or TokenKind.Constant or TokenKind.Regex => Number,
            TokenKind.StringLiteral => StringLiteral,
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
    // caching would go stale across theme/accent/palette switches. The eight fixed hues always
    // resolve exactly for the REQUESTED mode via SyntaxColors — the framework's only production call
    // site (CodeDisplay.Palette) always requests the live ThemeManager.Theme, so this is exact there.
    // Invalid, Ruler, diagnostics, and the diff gutter mirror the live ThemeManager.Current the way
    // every Tokens-derived color does; there is no live source for "the other theme mode" without a
    // second RebuildTokens, so querying the off-mode palette while themed the other way approximates.
    private static SyntaxTheme Build(AppTheme mode) => FromHues(mode, SyntaxColors.Get(mode, ThemeManager.Current.Foreground));

    /// <summary>
    /// Shared builder behind <see cref="Dark"/>/<see cref="Light"/> and every
    /// <see cref="Darkraise.Win32UI.Controls.CodeHighlighting.SyntaxThemes"/> registry preset: resolves
    /// every member EXCEPT the nine <paramref name="hues"/> from the live
    /// <see cref="ThemeManager.Current"/>, exactly as <see cref="Dark"/>/<see cref="Light"/> always have
    /// — so a caller-supplied hue set still tracks the active accent/surface theme for everything else
    /// (default text, ruler, diagnostics, diff gutter). <paramref name="flavor"/> selects the bracket-pair
    /// rainbow, independent of the live theme mode — it names the preset's OWN dark/light character (a
    /// named "Monokai" or "GitHub Light" preset keeps its own bracket flavor even if the app itself is
    /// themed the other way, the same off-mode approximation <see cref="Dark"/>/<see cref="Light"/> already
    /// accept when queried against a live theme in the other mode).
    /// </summary>
    internal static SyntaxTheme FromHues(AppTheme flavor, SyntaxTokens hues)
    {
        var tokens = ThemeManager.Current;
        return new SyntaxTheme
        {
            Default = tokens.Foreground,
            Keyword = hues.Keyword,
            ControlKeyword = hues.ControlKeyword,
            Type = hues.Type,
            Function = hues.Function,
            Builtin = flavor == AppTheme.Dark ? DarkBuiltin : LightBuiltin,
            Variable = hues.Variable,
            Number = hues.Number,
            StringLiteral = hues.StringLiteral,
            Comment = hues.Comment,
            Operator = hues.Operator,
            Invalid = tokens.Destructive.Base,
            Ruler = tokens.Border,
            BracketColors = flavor == AppTheme.Dark ? DarkBracketColors : LightBracketColors,
            DiagnosticError = tokens.Destructive.Base,
            DiagnosticWarning = tokens.Warning.Base,
            DiagnosticInfo = tokens.Info.Base,
            DiagnosticHint = tokens.ForegroundMuted,
            DiffAdded = tokens.Success.Base,
            DiffModified = tokens.Info.Base,
            DiffDeleted = tokens.Destructive.Base,
        };
    }

    // The bracket-pair rainbows are the one chrome group that stays literal: depth-cycled hues have
    // no token equivalent. Only the array REFERENCE is static — Build() resolves everything else
    // from the live tokens at call time, so nothing theme-dependent is snapshotted at type load.
    [ThemeExempt(
        "VS Code Dark bracket-pair rainbow (gold/orchid/blue) — irreducible fixed reference palette; "
            + "depth-cycled hues have no token equivalent"
    )]
    private static readonly Color[] DarkBracketColors = [new(255, 215, 0), new(218, 112, 214), new(23, 159, 255)];

    [ThemeExempt(
        "VS Code Light bracket-pair rainbow (blue/green/brown) — irreducible fixed reference palette; "
            + "depth-cycled hues have no token equivalent"
    )]
    private static readonly Color[] LightBracketColors = [new(4, 49, 250), new(49, 147, 49), new(123, 56, 20)];

    // The builtin hue is authored per mode like the nine syntax hues, but lives here rather than in
    // SyntaxTokens: VS 2022 has no builtin category, so there is no reference hex to add to that
    // group, and widening it would change every consumer of the code.md palette. Magenta is the one
    // family the VS scheme leaves free in both modes - dark #FF79C6 clears 8.04:1 against
    // SurfaceSunken and light #A01060 clears 6.72:1, both well over the §10 4.5:1 floor.
    [ThemeExempt("authored builtin hue, dark - outside the nine-hue SyntaxTokens group by design")]
    private static readonly Color DarkBuiltin = new(0xFF, 0x79, 0xC6);

    [ThemeExempt("authored builtin hue, light - outside the nine-hue SyntaxTokens group by design")]
    private static readonly Color LightBuiltin = new(0xA0, 0x10, 0x60);
}
