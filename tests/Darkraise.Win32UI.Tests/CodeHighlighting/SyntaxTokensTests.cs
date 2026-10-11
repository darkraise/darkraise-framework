namespace Darkraise.Win32UI.Tests.CodeHighlighting;

using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;
using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// code.md "Syntax token palette": the <see cref="ThemeTokens.SyntaxTokens"/> group is a fixed
/// per-mode reference table (docs/win32ui/design/code.md "Syntax token palette") — the VS 2022
/// default scheme's eight authored hexes untouched by accent or surface-palette presets, plus the
/// one live member <c>Variable</c>, which always tracks <c>Foreground</c>. <see cref="SyntaxTheme.Dark"/>/
/// <see cref="SyntaxTheme.Light"/> are a thin view over this group, and <see cref="SyntaxTheme.Resolve"/>
/// collapses every other <c>TokenKind</c> onto the nine hues (the "hard cap").
/// </summary>
[Collection("ThemeManager")]
public class SyntaxTokensTests
{
    // ── Hex pins (code.md's own table, per mode — VS 2022 defaults, two light hues nudged for the §10 floor) ──

    [Fact]
    public void SyntaxTokens_Dark_MatchesTheDocumentedHexes()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        var s = ThemeManager.Current.SyntaxTokens;
        Assert.Equal(Color.FromArgb(0x57, 0xA6, 0x4A), s.Comment);
        Assert.Equal(Color.FromArgb(0x56, 0x9C, 0xD6), s.Keyword);
        Assert.Equal(Color.FromArgb(0xC5, 0x86, 0xC0), s.ControlKeyword);
        Assert.Equal(Color.FromArgb(0xD6, 0x9D, 0x85), s.StringLiteral);
        Assert.Equal(Color.FromArgb(0xB5, 0xCE, 0xA8), s.Number);
        Assert.Equal(Color.FromArgb(0x4E, 0xC9, 0xB0), s.Type);
        Assert.Equal(Color.FromArgb(0xDC, 0xDC, 0xAA), s.Function);
        Assert.Equal(Color.FromArgb(0xB4, 0xB4, 0xB4), s.Operator);
    }

    [Fact]
    public void SyntaxTokens_Light_MatchesTheDocumentedHexes()
    {
        ThemeManager.Initialize(AppTheme.Light, AccentPreset.Blue, SurfacePalette.Neutral);
        var s = ThemeManager.Current.SyntaxTokens;
        Assert.Equal(Color.FromArgb(0x00, 0x7F, 0x00), s.Comment); // nudged from VS #008000 for §10 contrast
        Assert.Equal(Color.FromArgb(0x00, 0x00, 0xFF), s.Keyword);
        Assert.Equal(Color.FromArgb(0x8F, 0x08, 0xC4), s.ControlKeyword);
        Assert.Equal(Color.FromArgb(0xA3, 0x15, 0x15), s.StringLiteral);
        Assert.Equal(Color.FromArgb(0x00, 0x00, 0x00), s.Number);
        Assert.Equal(Color.FromArgb(0x23, 0x76, 0x8E), s.Type); // nudged from VS #2B91AF for §10 contrast
        Assert.Equal(Color.FromArgb(0x79, 0x5E, 0x26), s.Function);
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

    // ── Accent invariance: switching accent must not move the eight fixed hues ──

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void EightFixedHues_AreByteIdentical_AcrossAccentPresets(AppTheme mode)
    {
        ThemeManager.Initialize(mode, AccentPreset.Teal, SurfacePalette.Neutral);
        var teal = ThemeManager.Current.SyntaxTokens;

        ThemeManager.SetAccent(AccentPreset.Rose);
        var rose = ThemeManager.Current.SyntaxTokens;

        Assert.Equal(teal.Comment, rose.Comment);
        Assert.Equal(teal.Keyword, rose.Keyword);
        Assert.Equal(teal.ControlKeyword, rose.ControlKeyword);
        Assert.Equal(teal.StringLiteral, rose.StringLiteral);
        Assert.Equal(teal.Number, rose.Number);
        Assert.Equal(teal.Type, rose.Type);
        Assert.Equal(teal.Function, rose.Function);
        Assert.Equal(teal.Operator, rose.Operator);
        // Variable is unaffected by accent too — it only tracks Foreground, which the accent never touches.
        Assert.Equal(teal.Variable, rose.Variable);
    }

    // ── Surface-palette invariance: switching palette must not move the eight fixed hues either ──

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void EightFixedHues_AreByteIdentical_AcrossSurfacePalettes(AppTheme mode)
    {
        ThemeManager.Initialize(mode, AccentPreset.Blue, SurfacePalette.Neutral);
        var neutral = ThemeManager.Current.SyntaxTokens;

        ThemeManager.SetSurface(SurfacePalette.Ocean);
        var ocean = ThemeManager.Current.SyntaxTokens;

        Assert.Equal(neutral.Comment, ocean.Comment);
        Assert.Equal(neutral.Keyword, ocean.Keyword);
        Assert.Equal(neutral.ControlKeyword, ocean.ControlKeyword);
        Assert.Equal(neutral.StringLiteral, ocean.StringLiteral);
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

        // Different palettes author different Foreground values, so Variable — unlike the eight fixed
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
        Assert.Equal(tokens.SyntaxTokens.ControlKeyword, palette.ControlKeyword);
        Assert.Equal(tokens.SyntaxTokens.Variable, palette.Variable);
        Assert.Equal(tokens.Foreground, palette.Variable);
    }

    [Fact]
    public void SyntaxTheme_Invalid_IsDestructiveBase()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        Assert.Equal(ThemeManager.Current.Destructive.Base, SyntaxTheme.Dark.Invalid);
    }

    // ── ControlKeyword is its own hue now (the ninth), NOT collapsed into Keyword ──

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void Resolve_ControlKeyword_MapsToItsOwnHue_DistinctFromKeyword(AppTheme mode)
    {
        ThemeManager.Initialize(mode, AccentPreset.Blue, SurfacePalette.Neutral);
        var palette = SyntaxTheme.ForTheme(mode);
        Assert.Equal(palette.ControlKeyword, palette.Resolve(TokenKind.ControlKeyword));
        Assert.NotEqual(palette.Keyword, palette.Resolve(TokenKind.ControlKeyword));
    }

    // ── Nine hues, hard cap: every other TokenKind collapses onto one of the nine ──

    public static TheoryData<TokenKind, string> CollapseMatrix =>
        new()
        {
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

    // ── Every one of the nine hues resolves to itself (the fixed points of the collapse) ──

    [Theory]
    [InlineData(TokenKind.Keyword, nameof(SyntaxTheme.Keyword))]
    [InlineData(TokenKind.ControlKeyword, nameof(SyntaxTheme.ControlKeyword))]
    [InlineData(TokenKind.Type, nameof(SyntaxTheme.Type))]
    [InlineData(TokenKind.Function, nameof(SyntaxTheme.Function))]
    [InlineData(TokenKind.Variable, nameof(SyntaxTheme.Variable))]
    [InlineData(TokenKind.Number, nameof(SyntaxTheme.Number))]
    [InlineData(TokenKind.StringLiteral, nameof(SyntaxTheme.StringLiteral))]
    [InlineData(TokenKind.Comment, nameof(SyntaxTheme.Comment))]
    [InlineData(TokenKind.Operator, nameof(SyntaxTheme.Operator))]
    public void Resolve_OneOfTheNineHues_ResolvesToItself(TokenKind kind, string hueMember)
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        var palette = SyntaxTheme.Dark;
        var expected = hueMember switch
        {
            nameof(SyntaxTheme.Keyword) => palette.Keyword,
            nameof(SyntaxTheme.ControlKeyword) => palette.ControlKeyword,
            nameof(SyntaxTheme.Type) => palette.Type,
            nameof(SyntaxTheme.Function) => palette.Function,
            nameof(SyntaxTheme.Variable) => palette.Variable,
            nameof(SyntaxTheme.Number) => palette.Number,
            nameof(SyntaxTheme.StringLiteral) => palette.StringLiteral,
            nameof(SyntaxTheme.Comment) => palette.Comment,
            nameof(SyntaxTheme.Operator) => palette.Operator,
            _ => throw new System.InvalidOperationException(hueMember),
        };
        Assert.Equal(expected, palette.Resolve(kind));
    }

    // -- Builtin is a tenth hue on SyntaxTheme only: ThemeTokens.SyntaxTokens still holds nine --

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void Resolve_Builtin_MapsToItsOwnHue_DistinctFromFunctionAndKeyword(AppTheme mode)
    {
        ThemeManager.Initialize(mode, AccentPreset.Blue, SurfacePalette.Neutral);
        var palette = SyntaxTheme.ForTheme(mode);

        Assert.Equal(palette.Builtin, palette.Resolve(TokenKind.Builtin));
        Assert.NotEqual(palette.Function, palette.Resolve(TokenKind.Builtin));
        Assert.NotEqual(palette.Keyword, palette.Resolve(TokenKind.Builtin));
        Assert.NotEqual(palette.ControlKeyword, palette.Resolve(TokenKind.Builtin));
    }

    [Fact]
    public void SyntaxTheme_BuiltinHexes_ArePinnedPerMode()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

        Assert.Equal(new Color(0xFF, 0x79, 0xC6), SyntaxTheme.Dark.Builtin);
        Assert.Equal(new Color(0xA0, 0x10, 0x60), SyntaxTheme.Light.Builtin);
    }
}
