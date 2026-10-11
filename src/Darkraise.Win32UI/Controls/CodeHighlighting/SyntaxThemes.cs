namespace Darkraise.Win32UI.Controls.CodeHighlighting;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Named <see cref="SyntaxTheme"/> presets, discoverable via <see cref="Names"/> and resolved
/// case-insensitively via <see cref="TryGet"/>. Every preset keeps <see cref="SyntaxTheme.FromHues"/>'s
/// discipline: the non-syntax chrome (default text, ruler, diagnostics, diff gutter, bracket rainbow)
/// resolves from the live <see cref="ThemeManager.Current"/> tokens, so a preset still tracks the
/// active accent/surface theme — only the nine syntax hues (docs/win32ui/design/code.md "Syntax token
/// palette") are literal, authored per palette. Assign the resolved instance to
/// <see cref="Darkraise.Win32UI.Controls.CodeDisplay.SyntaxTheme"/> (or set
/// <see cref="Darkraise.Win32UI.Controls.CodeDisplay.SyntaxThemeName"/> directly) to apply a preset.
/// </summary>
/// <remarks>
/// A scheme is a per-control property, not a persisted theme axis: nothing here reads or writes
/// <see cref="ThemeManager"/> state — <see cref="TryGet"/> only ever RESOLVES a fresh
/// <see cref="SyntaxTheme"/> against whatever theme is already active, the same way
/// <see cref="SyntaxTheme.Dark"/>/<see cref="SyntaxTheme.Light"/> do.
/// <para>
/// <b>VS Dark</b>/<b>VS Light</b> delegate straight to <see cref="SyntaxTheme.Dark"/>/
/// <see cref="SyntaxTheme.Light"/> — the framework default, unchanged. <b>Darkraise</b> preserves the
/// palette VS Dark/Light shipped with before the T-5.23 VS-2022 rewrite, and stays mode-adaptive the
/// same way. The remaining five (<b>Monokai</b>, <b>Solarized Dark/Light</b>, <b>GitHub Dark/Light</b>)
/// are faithful reproductions of real, widely-shipped editor palettes and are each single-mode —
/// picking "Monokai" always renders Monokai's hues, regardless of which light/dark mode the app itself
/// is in (only the chrome — default text, ruler, diagnostics — follows the live mode).
/// </para>
/// </remarks>
public static class SyntaxThemes
{
    // ── Darkraise: the pre-T-5.23 default, preserved by name. Mode-adaptive like VS Dark/Light —
    // Variable stays live (tracks Foreground) exactly as it did before the VS-2022 rewrite; only the
    // eight hues below are literal. ControlKeyword pre-dates the T-5.23 ninth hue, so it mirrors the old
    // SyntaxTheme.Resolve() collapse and reuses the Keyword hex, not an invented distinct one. ──

    private static SyntaxTheme BuildDarkraise()
    {
        var mode = ThemeManager.Theme;
        var foreground = ThemeManager.Current.Foreground;
        return SyntaxTheme.FromHues(mode, mode == AppTheme.Dark ? DarkraiseDarkHues(foreground) : DarkraiseLightHues(foreground));
    }

    [ThemeExempt("authentic Darkraise (pre-T-5.23) dark palette — the syntax hues this scheme preserves by name")]
    private static SyntaxTokens DarkraiseDarkHues(Color foreground) =>
        new(
            Comment: new(0x8B, 0x94, 0x9E),
            Keyword: new(0xC7, 0x92, 0xEA),
            ControlKeyword: new(0xC7, 0x92, 0xEA),
            StringLiteral: new(0x9E, 0xCE, 0x6A),
            Number: new(0xE5, 0xC0, 0x7B),
            Type: new(0x4D, 0xD0, 0xE1),
            Function: new(0x82, 0xAA, 0xFF),
            Variable: foreground,
            Operator: new(0xB8, 0xC0, 0xCC)
        );

    [ThemeExempt("authentic Darkraise (pre-T-5.23) light palette — the syntax hues this scheme preserves by name")]
    private static SyntaxTokens DarkraiseLightHues(Color foreground) =>
        new(
            Comment: new(0x64, 0x6C, 0x78),
            Keyword: new(0x7C, 0x3A, 0xED),
            ControlKeyword: new(0x7C, 0x3A, 0xED),
            StringLiteral: new(0x2D, 0x7B, 0x31),
            Number: new(0x8A, 0x5D, 0x00),
            Type: new(0x0E, 0x74, 0x90),
            Function: new(0x1D, 0x4E, 0xD8),
            Variable: foreground,
            Operator: new(0x57, 0x60, 0x6E)
        );

    // ── Monokai — Wimer Hazenberg's original Sublime Text / TextMate scheme, the palette most
    // developers mean by "Monokai". Operator renders as plain foreground (Monokai leaves punctuation
    // undecorated); Monokai does not distinguish control-flow keywords from other keywords, so
    // ControlKeyword reuses Keyword's hex rather than inventing a split the original never had. ──

    [ThemeExempt("authentic Monokai palette (Wimer Hazenberg's original Sublime Text / TextMate scheme)")]
    private static readonly SyntaxTokens MonokaiHues = new(
        Comment: new(0x75, 0x71, 0x5E),
        Keyword: new(0xF9, 0x26, 0x72),
        ControlKeyword: new(0xF9, 0x26, 0x72),
        StringLiteral: new(0xE6, 0xDB, 0x74),
        Number: new(0xAE, 0x81, 0xFF),
        Type: new(0x66, 0xD9, 0xEF),
        Function: new(0xA6, 0xE2, 0x2E),
        Variable: new(0xFD, 0x97, 0x1F),
        Operator: new(0xF8, 0xF8, 0xF2)
    );

    // ── Solarized (Ethan Schoonover) — hues sourced from the reference vim-colors-solarized mapping:
    // Comment=base01/base1, Keyword/Conditional/Operator=green (Solarized doesn't split control-flow
    // keywords from other keywords, or operators from statements — both faithfully duplicate green),
    // Type=yellow, Function=blue (Identifier), Number/String=cyan (both live under the Constant group).
    // Variable uses the plain body-tone (base0/base00) rather than an accent, matching Solarized's own
    // "body text" role for ordinary identifiers, distinct from accented Function. Dark and Light share
    // every accent hue byte-for-byte — only the base tone (Comment/Variable) swaps, Solarized's whole
    // point being one accent set calibrated to work on both. ──

    [ThemeExempt("authentic Solarized Dark palette (Ethan Schoonover's reference vim-colors-solarized mapping)")]
    private static readonly SyntaxTokens SolarizedDarkHues = new(
        Comment: new(0x58, 0x6E, 0x75), // base01
        Keyword: new(0x85, 0x99, 0x00), // green
        ControlKeyword: new(0x85, 0x99, 0x00), // green
        StringLiteral: new(0x2A, 0xA1, 0x98), // cyan
        Number: new(0x2A, 0xA1, 0x98), // cyan
        Type: new(0xB5, 0x89, 0x00), // yellow
        Function: new(0x26, 0x8B, 0xD2), // blue
        Variable: new(0x83, 0x94, 0x96), // base0
        Operator: new(0x85, 0x99, 0x00) // green
    );

    [ThemeExempt("authentic Solarized Light palette (Ethan Schoonover's reference vim-colors-solarized mapping)")]
    private static readonly SyntaxTokens SolarizedLightHues = new(
        Comment: new(0x93, 0xA1, 0xA1), // base1
        Keyword: new(0x85, 0x99, 0x00), // green
        ControlKeyword: new(0x85, 0x99, 0x00), // green
        StringLiteral: new(0x2A, 0xA1, 0x98), // cyan
        Number: new(0x2A, 0xA1, 0x98), // cyan
        Type: new(0xB5, 0x89, 0x00), // yellow
        Function: new(0x26, 0x8B, 0xD2), // blue
        Variable: new(0x65, 0x7B, 0x83), // base00
        Operator: new(0x85, 0x99, 0x00) // green
    );

    // ── GitHub Dark/Light — hues sourced from highlight.js's github-dark.css / github.css, the same
    // palette GitHub's own code views render with. Type reuses each mode's "built-in symbol" hue rather
    // than the title/class bucket, so it reads distinctly from Function; GitHub doesn't split
    // control-flow keywords from other keywords, so ControlKeyword duplicates Keyword. GitHub Light's
    // source stylesheet genuinely groups Variable, Number, and Operator under one rule (.hljs-attr,
    // .hljs-number, .hljs-operator, .hljs-variable, ...) — that three-way duplication is the real
    // stylesheet, not an oversight here. ──

    [ThemeExempt("authentic GitHub Dark palette (highlight.js github-dark.css, GitHub's own code-view theme)")]
    private static readonly SyntaxTokens GitHubDarkHues = new(
        Comment: new(0x8B, 0x94, 0x9E),
        Keyword: new(0xFF, 0x7B, 0x72),
        ControlKeyword: new(0xFF, 0x7B, 0x72),
        StringLiteral: new(0xA5, 0xD6, 0xFF),
        Number: new(0x79, 0xC0, 0xFF),
        Type: new(0xFF, 0xA6, 0x57),
        Function: new(0xD2, 0xA8, 0xFF),
        Variable: new(0xC9, 0xD1, 0xD9),
        Operator: new(0x79, 0xC0, 0xFF)
    );

    [ThemeExempt("authentic GitHub Light palette (highlight.js github.css, GitHub's own code-view theme)")]
    private static readonly SyntaxTokens GitHubLightHues = new(
        Comment: new(0x6A, 0x73, 0x7D),
        Keyword: new(0xD7, 0x3A, 0x49),
        ControlKeyword: new(0xD7, 0x3A, 0x49),
        StringLiteral: new(0x03, 0x2F, 0x62),
        Number: new(0x00, 0x5C, 0xC5),
        Type: new(0xE3, 0x62, 0x09),
        Function: new(0x6F, 0x42, 0xC1),
        Variable: new(0x00, 0x5C, 0xC5),
        Operator: new(0x00, 0x5C, 0xC5)
    );

    // ── Discovery API. Declared after the hue tables above so the compiler's static-field-initializer
    // flow analysis sees them as definitely assigned by the time Registry's own initializer references
    // them (a textual-order concern only — the lambdas below don't run until Build() is invoked). ──

    private static readonly (string Name, Func<SyntaxTheme> Build)[] Registry =
    [
        ("VS Dark", static () => SyntaxTheme.Dark),
        ("VS Light", static () => SyntaxTheme.Light),
        ("Darkraise", BuildDarkraise),
        ("Monokai", static () => SyntaxTheme.FromHues(AppTheme.Dark, MonokaiHues)),
        ("Solarized Dark", static () => SyntaxTheme.FromHues(AppTheme.Dark, SolarizedDarkHues)),
        ("Solarized Light", static () => SyntaxTheme.FromHues(AppTheme.Light, SolarizedLightHues)),
        ("GitHub Dark", static () => SyntaxTheme.FromHues(AppTheme.Dark, GitHubDarkHues)),
        ("GitHub Light", static () => SyntaxTheme.FromHues(AppTheme.Light, GitHubLightHues)),
    ];

    /// <summary>The registry's scheme names, in registration order (8 shipped today).</summary>
    public static IReadOnlyList<string> Names { get; } = Array.ConvertAll(Registry, e => e.Name);

    /// <summary>
    /// Resolves a scheme by name, case-insensitively. Returns <see langword="false"/> for a name not in
    /// <see cref="Names"/> — <paramref name="theme"/> is then <see langword="null"/>. On success,
    /// <paramref name="theme"/> is built fresh against the live theme (never cached), matching
    /// <see cref="SyntaxTheme.Dark"/>/<see cref="SyntaxTheme.Light"/>'s own contract.
    /// </summary>
    public static bool TryGet(string name, [NotNullWhen(true)] out SyntaxTheme? theme)
    {
        ArgumentNullException.ThrowIfNull(name);
        foreach (var (candidate, build) in Registry)
        {
            if (string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
            {
                theme = build();
                return true;
            }
        }
        theme = null;
        return false;
    }
}
