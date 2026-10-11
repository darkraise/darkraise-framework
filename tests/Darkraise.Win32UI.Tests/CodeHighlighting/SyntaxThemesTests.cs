namespace Darkraise.Win32UI.Tests.CodeHighlighting;

using System;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;
using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// <see cref="SyntaxThemes"/>: the named-scheme registry over the existing public
/// <see cref="SyntaxTheme"/> seam (T-5.24). Covers discovery (<see cref="SyntaxThemes.Names"/> /
/// <see cref="SyntaxThemes.TryGet"/>), that every preset's nine syntax hues are literal fixed points
/// (never move with accent or surface-palette presets), and that every preset's non-syntax chrome
/// (<see cref="SyntaxTheme.Default"/>, diagnostics, diff gutter) still resolves from the live
/// <see cref="ThemeManager.Current"/> tokens the way <see cref="SyntaxTheme.Dark"/>/
/// <see cref="SyntaxTheme.Light"/> always have.
/// </summary>
[Collection("ThemeManager")]
public class SyntaxThemesTests
{
    public SyntaxThemesTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    // ── Discovery: Names / TryGet ──

    [Fact]
    public void Names_ShipsAtLeastSevenSchemes() => Assert.True(SyntaxThemes.Names.Count >= 7);

    [Theory]
    [InlineData("VS Dark")]
    [InlineData("VS Light")]
    [InlineData("Darkraise")]
    [InlineData("Monokai")]
    [InlineData("Solarized Dark")]
    [InlineData("Solarized Light")]
    [InlineData("GitHub Dark")]
    [InlineData("GitHub Light")]
    public void Names_ContainsEveryShippedScheme(string name) => Assert.Contains(name, SyntaxThemes.Names);

    [Theory]
    [InlineData("VS Dark")]
    [InlineData("Monokai")]
    [InlineData("GitHub Light")]
    public void TryGet_KnownName_ReturnsTrueWithANonNullTheme(string name)
    {
        var found = SyntaxThemes.TryGet(name, out var theme);
        Assert.True(found);
        Assert.NotNull(theme);
    }

    [Theory]
    [InlineData("monokai")]
    [InlineData("MONOKAI")]
    [InlineData("MonoKai")]
    public void TryGet_IsCaseInsensitive(string name)
    {
        Assert.True(SyntaxThemes.TryGet(name, out var theme));
        Assert.True(SyntaxThemes.TryGet("Monokai", out var canonical));
        Assert.Equal(canonical!.Keyword, theme!.Keyword);
    }

    [Fact]
    public void TryGet_UnknownName_ReturnsFalseAndNullTheme()
    {
        var found = SyntaxThemes.TryGet("Not A Real Scheme", out var theme);
        Assert.False(found);
        Assert.Null(theme);
    }

    [Fact]
    public void TryGet_NullName_Throws() => Assert.Throws<ArgumentNullException>(() => SyntaxThemes.TryGet(null!, out _));

    // ── VS Dark/Light delegate to the existing default — no re-hardcoded hexes ──

    [Fact]
    public void VsDark_IsTheSameInstanceValueAs_SyntaxTheme_Dark()
    {
        Assert.True(SyntaxThemes.TryGet("VS Dark", out var registry));
        var direct = SyntaxTheme.Dark;
        Assert.Equal(direct.Keyword, registry!.Keyword);
        Assert.Equal(direct.ControlKeyword, registry.ControlKeyword);
        Assert.Equal(direct.Type, registry.Type);
        Assert.Equal(direct.Function, registry.Function);
        Assert.Equal(direct.Variable, registry.Variable);
        Assert.Equal(direct.Number, registry.Number);
        Assert.Equal(direct.StringLiteral, registry.StringLiteral);
        Assert.Equal(direct.Comment, registry.Comment);
        Assert.Equal(direct.Operator, registry.Operator);
    }

    [Fact]
    public void VsLight_IsTheSameInstanceValueAs_SyntaxTheme_Light()
    {
        ThemeManager.Initialize(AppTheme.Light, AccentPreset.Blue, SurfacePalette.Neutral);
        Assert.True(SyntaxThemes.TryGet("VS Light", out var registry));
        var direct = SyntaxTheme.Light;
        Assert.Equal(direct.Keyword, registry!.Keyword);
        Assert.Equal(direct.Comment, registry.Comment);
        Assert.Equal(direct.Variable, registry.Variable);
    }

    // ── Hex pins: each named scheme's nine hues, documented in SyntaxThemes.cs ──

    public static TheoryData<string, Color, Color, Color, Color, Color, Color, Color, Color, Color> HuePins =>
        new()
        {
            {
                "Darkraise",
                Color.FromArgb(0x8B, 0x94, 0x9E), // Comment
                Color.FromArgb(0xC7, 0x92, 0xEA), // Keyword
                Color.FromArgb(0xC7, 0x92, 0xEA), // ControlKeyword
                Color.FromArgb(0x4D, 0xD0, 0xE1), // Type
                Color.FromArgb(0x82, 0xAA, 0xFF), // Function
                default, // Variable — live (Foreground), checked separately
                Color.FromArgb(0xE5, 0xC0, 0x7B), // Number
                Color.FromArgb(0x9E, 0xCE, 0x6A), // String
                Color.FromArgb(0xB8, 0xC0, 0xCC) // Operator
            },
            {
                "Monokai",
                Color.FromArgb(0x75, 0x71, 0x5E),
                Color.FromArgb(0xF9, 0x26, 0x72),
                Color.FromArgb(0xF9, 0x26, 0x72),
                Color.FromArgb(0x66, 0xD9, 0xEF),
                Color.FromArgb(0xA6, 0xE2, 0x2E),
                Color.FromArgb(0xFD, 0x97, 0x1F),
                Color.FromArgb(0xAE, 0x81, 0xFF),
                Color.FromArgb(0xE6, 0xDB, 0x74),
                Color.FromArgb(0xF8, 0xF8, 0xF2)
            },
            {
                "Solarized Dark",
                Color.FromArgb(0x58, 0x6E, 0x75),
                Color.FromArgb(0x85, 0x99, 0x00),
                Color.FromArgb(0x85, 0x99, 0x00),
                Color.FromArgb(0xB5, 0x89, 0x00),
                Color.FromArgb(0x26, 0x8B, 0xD2),
                Color.FromArgb(0x83, 0x94, 0x96),
                Color.FromArgb(0x2A, 0xA1, 0x98),
                Color.FromArgb(0x2A, 0xA1, 0x98),
                Color.FromArgb(0x85, 0x99, 0x00)
            },
            {
                "Solarized Light",
                Color.FromArgb(0x93, 0xA1, 0xA1),
                Color.FromArgb(0x85, 0x99, 0x00),
                Color.FromArgb(0x85, 0x99, 0x00),
                Color.FromArgb(0xB5, 0x89, 0x00),
                Color.FromArgb(0x26, 0x8B, 0xD2),
                Color.FromArgb(0x65, 0x7B, 0x83),
                Color.FromArgb(0x2A, 0xA1, 0x98),
                Color.FromArgb(0x2A, 0xA1, 0x98),
                Color.FromArgb(0x85, 0x99, 0x00)
            },
            {
                "GitHub Dark",
                Color.FromArgb(0x8B, 0x94, 0x9E),
                Color.FromArgb(0xFF, 0x7B, 0x72),
                Color.FromArgb(0xFF, 0x7B, 0x72),
                Color.FromArgb(0xFF, 0xA6, 0x57),
                Color.FromArgb(0xD2, 0xA8, 0xFF),
                Color.FromArgb(0xC9, 0xD1, 0xD9),
                Color.FromArgb(0x79, 0xC0, 0xFF),
                Color.FromArgb(0xA5, 0xD6, 0xFF),
                Color.FromArgb(0x79, 0xC0, 0xFF)
            },
            {
                "GitHub Light",
                Color.FromArgb(0x6A, 0x73, 0x7D),
                Color.FromArgb(0xD7, 0x3A, 0x49),
                Color.FromArgb(0xD7, 0x3A, 0x49),
                Color.FromArgb(0xE3, 0x62, 0x09),
                Color.FromArgb(0x6F, 0x42, 0xC1),
                Color.FromArgb(0x00, 0x5C, 0xC5),
                Color.FromArgb(0x00, 0x5C, 0xC5),
                Color.FromArgb(0x03, 0x2F, 0x62),
                Color.FromArgb(0x00, 0x5C, 0xC5)
            },
        };

    [Theory]
    [MemberData(nameof(HuePins))]
    public void NamedScheme_MatchesItsDocumentedHexes(
        string name,
        Color comment,
        Color keyword,
        Color controlKeyword,
        Color type,
        Color function,
        Color variable,
        Color number,
        Color str,
        Color op
    )
    {
        Assert.True(SyntaxThemes.TryGet(name, out var theme));
        Assert.Equal(comment, theme!.Comment);
        Assert.Equal(keyword, theme.Keyword);
        Assert.Equal(controlKeyword, theme.ControlKeyword);
        Assert.Equal(type, theme.Type);
        Assert.Equal(function, theme.Function);
        if (name != "Darkraise") // Darkraise's Variable is live — checked by Darkraise_Variable_TracksLiveForeground
            Assert.Equal(variable, theme.Variable);
        Assert.Equal(number, theme.Number);
        Assert.Equal(str, theme.StringLiteral);
        Assert.Equal(op, theme.Operator);
    }

    // ── Darkraise/VS keep Variable live (tracks Foreground); the third-party palettes are fully literal ──

    [Fact]
    public void Darkraise_Variable_TracksLiveForeground()
    {
        Assert.True(SyntaxThemes.TryGet("Darkraise", out var theme));
        Assert.Equal(ThemeManager.Current.Foreground, theme!.Variable);
    }

    [Theory]
    [InlineData("Monokai")]
    [InlineData("Solarized Dark")]
    [InlineData("GitHub Dark")]
    public void ThirdPartyScheme_Variable_DoesNotTrackLiveForeground(string name)
    {
        Assert.True(SyntaxThemes.TryGet(name, out var theme));
        Assert.NotEqual(ThemeManager.Current.Foreground, theme!.Variable);
    }

    // ── Syntax hues are fixed points: switching accent or surface palette must not move them ──

    [Theory]
    [InlineData("Monokai")]
    [InlineData("Solarized Dark")]
    [InlineData("GitHub Light")]
    [InlineData("Darkraise")]
    public void NamedSchemeHues_AreByteIdentical_AcrossAccentPresets(string name)
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Teal, SurfacePalette.Neutral);
        Assert.True(SyntaxThemes.TryGet(name, out var teal));

        ThemeManager.SetAccent(AccentPreset.Rose);
        Assert.True(SyntaxThemes.TryGet(name, out var rose));

        Assert.Equal(teal!.Keyword, rose!.Keyword);
        Assert.Equal(teal.ControlKeyword, rose.ControlKeyword);
        Assert.Equal(teal.Type, rose.Type);
        Assert.Equal(teal.Function, rose.Function);
        Assert.Equal(teal.Number, rose.Number);
        Assert.Equal(teal.StringLiteral, rose.StringLiteral);
        Assert.Equal(teal.Comment, rose.Comment);
        Assert.Equal(teal.Operator, rose.Operator);
    }

    [Theory]
    [InlineData("Monokai")]
    [InlineData("Solarized Dark")]
    [InlineData("GitHub Light")]
    [InlineData("Darkraise")]
    public void NamedSchemeHues_AreByteIdentical_AcrossSurfacePalettes(string name)
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        Assert.True(SyntaxThemes.TryGet(name, out var neutral));

        ThemeManager.SetSurface(SurfacePalette.Ocean);
        Assert.True(SyntaxThemes.TryGet(name, out var ocean));

        Assert.Equal(neutral!.Keyword, ocean!.Keyword);
        Assert.Equal(neutral.ControlKeyword, ocean.ControlKeyword);
        Assert.Equal(neutral.Type, ocean.Type);
        Assert.Equal(neutral.Function, ocean.Function);
        Assert.Equal(neutral.Number, ocean.Number);
        Assert.Equal(neutral.StringLiteral, ocean.StringLiteral);
        Assert.Equal(neutral.Comment, ocean.Comment);
        Assert.Equal(neutral.Operator, ocean.Operator);
    }

    // ── Chrome (non-hue members) resolves from the LIVE theme — it tracks accent/surface even
    // though the nine hues above never move. ──

    [Theory]
    [InlineData("Monokai")]
    [InlineData("Solarized Light")]
    [InlineData("GitHub Dark")]
    [InlineData("Darkraise")]
    [InlineData("VS Dark")]
    public void NamedSchemeChrome_Default_TracksLiveForeground_AcrossSurfacePalettes(string name)
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        Assert.True(SyntaxThemes.TryGet(name, out var neutral));

        ThemeManager.SetSurface(SurfacePalette.Ocean);
        Assert.True(SyntaxThemes.TryGet(name, out var ocean));

        // Foreground itself moves across surface palettes (SyntaxTokensTests already pins this fact) —
        // so if Default is really wired to the live token, it must move the same way, matching exactly.
        Assert.NotEqual(neutral!.Default, ocean!.Default);
        Assert.Equal(ThemeManager.Current.Foreground, ocean.Default);
    }

    [Theory]
    [InlineData("Monokai")]
    [InlineData("Solarized Light")]
    [InlineData("GitHub Dark")]
    [InlineData("Darkraise")]
    public void NamedSchemeChrome_Diagnostics_ResolveFromLiveTokens(string name)
    {
        Assert.True(SyntaxThemes.TryGet(name, out var theme));
        var tokens = ThemeManager.Current;
        Assert.Equal(tokens.Destructive.Base, theme!.Invalid);
        Assert.Equal(tokens.Destructive.Base, theme.DiagnosticError);
        Assert.Equal(tokens.Warning.Base, theme.DiagnosticWarning);
        Assert.Equal(tokens.Info.Base, theme.DiagnosticInfo);
        Assert.Equal(tokens.ForegroundMuted, theme.DiagnosticHint);
        Assert.Equal(tokens.Success.Base, theme.DiffAdded);
        Assert.Equal(tokens.Info.Base, theme.DiffModified);
        Assert.Equal(tokens.Destructive.Base, theme.DiffDeleted);
    }
}
