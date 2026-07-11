namespace Darkraise.Tests.Win32UI.CodeHighlighting;

using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;
using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// code.md "Syntax token palette": the <see cref="ThemeTokens.SyntaxTokens"/> group is a fixed
/// per-mode reference table (docs/win32ui/design/code.md:13-39) — seven authored hexes untouched by
/// accent or surface-palette presets, plus the one live member <c>Variable</c>, which always tracks
/// <c>Foreground</c>. <see cref="SyntaxTheme.Dark"/>/<see cref="SyntaxTheme.Light"/> are a thin view
/// over this group, and <see cref="SyntaxTheme.Resolve"/> collapses every other <c>TokenKind</c> onto
/// the eight hues (code.md:32-35, the "hard cap").
/// </summary>
[Collection("ThemeManager")]
public class SyntaxTokensTests
{
    // ── Hex pins (code.md's own table, per mode) ──

    [Fact]
    public void SyntaxTokens_Dark_MatchesTheDocumentedHexes()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        var s = ThemeManager.Current.SyntaxTokens;
        Assert.Equal(Color.FromArgb(0x8B, 0x94, 0x9E), s.Comment);
        Assert.Equal(Color.FromArgb(0xC7, 0x92, 0xEA), s.Keyword);
        Assert.Equal(Color.FromArgb(0x9E, 0xCE, 0x6A), s.String);
        Assert.Equal(Color.FromArgb(0xE5, 0xC0, 0x7B), s.Number);
        Assert.Equal(Color.FromArgb(0x4D, 0xD0, 0xE1), s.Type);
        Assert.Equal(Color.FromArgb(0x82, 0xAA, 0xFF), s.Function);
        Assert.Equal(Color.FromArgb(0xB8, 0xC0, 0xCC), s.Operator);
    }

    [Fact]
    public void SyntaxTokens_Light_MatchesTheDocumentedHexes()
    {
        ThemeManager.Initialize(AppTheme.Light, AccentPreset.Blue, SurfacePalette.Neutral);
        var s = ThemeManager.Current.SyntaxTokens;
        Assert.Equal(Color.FromArgb(0x67, 0x70, 0x7C), s.Comment);
        Assert.Equal(Color.FromArgb(0x7C, 0x3A, 0xED), s.Keyword);
        Assert.Equal(Color.FromArgb(0x2E, 0x7D, 0x32), s.String);
        Assert.Equal(Color.FromArgb(0x8A, 0x5D, 0x00), s.Number);
        Assert.Equal(Color.FromArgb(0x0E, 0x74, 0x90), s.Type);
        Assert.Equal(Color.FromArgb(0x1D, 0x4E, 0xD8), s.Function);
        Assert.Equal(Color.FromArgb(0x57, 0x60, 0x6E), s.Operator);
    }

    [Fact]
    public void Variable_TracksLiveForeground_Dark()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        Assert.Equal(ThemeManager.Current.Foreground, ThemeManager.Current.SyntaxTokens.Variable);
    }

    [Fact]
    public void Variable_TracksLiveForeground_Light()
    {
        ThemeManager.Initialize(AppTheme.Light, AccentPreset.Blue, SurfacePalette.Neutral);
        Assert.Equal(ThemeManager.Current.Foreground, ThemeManager.Current.SyntaxTokens.Variable);
    }

    // ── Accent invariance: switching accent must not move the seven fixed hues ──

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void SevenFixedHues_AreByteIdentical_AcrossAccentPresets(AppTheme mode)
    {
        ThemeManager.Initialize(mode, AccentPreset.Teal, SurfacePalette.Neutral);
        var teal = ThemeManager.Current.SyntaxTokens;

        ThemeManager.SetAccent(AccentPreset.Rose);
        var rose = ThemeManager.Current.SyntaxTokens;

        Assert.Equal(teal.Comment, rose.Comment);
        Assert.Equal(teal.Keyword, rose.Keyword);
        Assert.Equal(teal.String, rose.String);
        Assert.Equal(teal.Number, rose.Number);
        Assert.Equal(teal.Type, rose.Type);
        Assert.Equal(teal.Function, rose.Function);
        Assert.Equal(teal.Operator, rose.Operator);
        // Variable is unaffected by accent too — it only tracks Foreground, which the accent never touches.
        Assert.Equal(teal.Variable, rose.Variable);
    }

    // ── Surface-palette invariance: switching palette must not move the seven fixed hues either ──

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void SevenFixedHues_AreByteIdentical_AcrossSurfacePalettes(AppTheme mode)
    {
        ThemeManager.Initialize(mode, AccentPreset.Blue, SurfacePalette.Neutral);
        var neutral = ThemeManager.Current.SyntaxTokens;

        ThemeManager.SetSurface(SurfacePalette.Ocean);
        var ocean = ThemeManager.Current.SyntaxTokens;

        Assert.Equal(neutral.Comment, ocean.Comment);
        Assert.Equal(neutral.Keyword, ocean.Keyword);
        Assert.Equal(neutral.String, ocean.String);
        Assert.Equal(neutral.Number, ocean.Number);
        Assert.Equal(neutral.Type, ocean.Type);
        Assert.Equal(neutral.Function, ocean.Function);
        Assert.Equal(neutral.Operator, ocean.Operator);
    }

    [Fact]
    public void Variable_ChangesAcrossSurfacePalettes_WhileTrackingForeground()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        var neutralVariable = ThemeManager.Current.SyntaxTokens.Variable;

        ThemeManager.SetSurface(SurfacePalette.Ocean);
        var oceanVariable = ThemeManager.Current.SyntaxTokens.Variable;

        // Different palettes author different Foreground values, so Variable — unlike the seven fixed
        // hues — is expected to move with it (code.md: "Variable = Foreground (live)").
        Assert.NotEqual(neutralVariable, oceanVariable);
        Assert.Equal(ThemeManager.Current.Foreground, oceanVariable);
    }

    // ── SyntaxTheme.Dark/Light: a thin view over the group, plus the doc's Variable/Invalid rules ──

    [Fact]
    public void SyntaxTheme_ForTheme_IsAThinViewOverTheLiveTokens()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        var tokens = ThemeManager.Current;
        var palette = SyntaxTheme.ForTheme(AppTheme.Dark);
        Assert.Equal(tokens.SyntaxTokens.Keyword, palette.Keyword);
        Assert.Equal(tokens.SyntaxTokens.Variable, palette.Variable);
        Assert.Equal(tokens.Foreground, palette.Variable);
    }

    [Fact]
    public void SyntaxTheme_Invalid_IsDestructiveBase()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        Assert.Equal(ThemeManager.Current.Destructive.Base, SyntaxTheme.Dark.Invalid);
    }

    // ── Eight hues, hard cap: every other TokenKind collapses onto one of the eight (code.md:32-35) ──

    public static TheoryData<TokenKind, string> CollapseMatrix =>
        new()
        {
            { TokenKind.ControlKeyword, nameof(SyntaxTheme.Keyword) },
            { TokenKind.Tag, nameof(SyntaxTheme.Keyword) },
            { TokenKind.Preprocessor, nameof(SyntaxTheme.Keyword) },
            { TokenKind.Annotation, nameof(SyntaxTheme.Keyword) },
            { TokenKind.DocComment, nameof(SyntaxTheme.Comment) },
            { TokenKind.StringEscape, nameof(SyntaxTheme.Number) },
            { TokenKind.Regex, nameof(SyntaxTheme.Number) },
            { TokenKind.Constant, nameof(SyntaxTheme.Number) },
            { TokenKind.Property, nameof(SyntaxTheme.Function) },
            { TokenKind.Punctuation, nameof(SyntaxTheme.Operator) },
            { TokenKind.Attribute, nameof(SyntaxTheme.Type) },
        };

    [Theory]
    [MemberData(nameof(CollapseMatrix))]
    public void Resolve_CollapsesEveryOtherKind_OntoItsDocumentedHue(TokenKind kind, string expectedHueMember)
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        var palette = SyntaxTheme.Dark;
        var expected = expectedHueMember switch
        {
            nameof(SyntaxTheme.Keyword) => palette.Keyword,
            nameof(SyntaxTheme.Comment) => palette.Comment,
            nameof(SyntaxTheme.Number) => palette.Number,
            nameof(SyntaxTheme.Function) => palette.Function,
            nameof(SyntaxTheme.Operator) => palette.Operator,
            nameof(SyntaxTheme.Type) => palette.Type,
            _ => throw new System.InvalidOperationException(expectedHueMember),
        };
        Assert.Equal(expected, palette.Resolve(kind));
    }

    [Fact]
    public void Resolve_InvalidKind_MapsToDestructiveBase()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        var palette = SyntaxTheme.Dark;
        Assert.Equal(ThemeManager.Current.Destructive.Base, palette.Resolve(TokenKind.Invalid));
    }

    [Fact]
    public void Resolve_UnclassifiedDefaultKind_MapsToDefault()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        var palette = SyntaxTheme.Dark;
        Assert.Equal(palette.Default, palette.Resolve(TokenKind.Default));
    }

    // ── Every one of the eight hues resolves to itself (the fixed points of the collapse) ──

    [Theory]
    [InlineData(TokenKind.Keyword, nameof(SyntaxTheme.Keyword))]
    [InlineData(TokenKind.Type, nameof(SyntaxTheme.Type))]
    [InlineData(TokenKind.Function, nameof(SyntaxTheme.Function))]
    [InlineData(TokenKind.Variable, nameof(SyntaxTheme.Variable))]
    [InlineData(TokenKind.Number, nameof(SyntaxTheme.Number))]
    [InlineData(TokenKind.String, nameof(SyntaxTheme.String))]
    [InlineData(TokenKind.Comment, nameof(SyntaxTheme.Comment))]
    [InlineData(TokenKind.Operator, nameof(SyntaxTheme.Operator))]
    public void Resolve_OneOfTheEightHues_ResolvesToItself(TokenKind kind, string hueMember)
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        var palette = SyntaxTheme.Dark;
        var expected = hueMember switch
        {
            nameof(SyntaxTheme.Keyword) => palette.Keyword,
            nameof(SyntaxTheme.Type) => palette.Type,
            nameof(SyntaxTheme.Function) => palette.Function,
            nameof(SyntaxTheme.Variable) => palette.Variable,
            nameof(SyntaxTheme.Number) => palette.Number,
            nameof(SyntaxTheme.String) => palette.String,
            nameof(SyntaxTheme.Comment) => palette.Comment,
            nameof(SyntaxTheme.Operator) => palette.Operator,
            _ => throw new System.InvalidOperationException(hueMember),
        };
        Assert.Equal(expected, palette.Resolve(kind));
    }
}
