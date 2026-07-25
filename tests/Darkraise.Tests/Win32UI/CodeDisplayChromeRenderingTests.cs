namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// code.md's editor chrome recipe (docs/win32ui/design/code.md:37-39): gutter numbers, current line,
/// selection, indent guides, whitespace glyphs, occurrence highlight, and bracket-match all resolve
/// from existing system tokens — no <c>SyntaxTheme</c> chrome members remain (Task 3.8, Part B). Also
/// covers Part D's gutter separator (07-02 #32).
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayChromeRenderingTests
{
    private const int Right = 0x27;

    public CodeDisplayChromeRenderingTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    private static RecordingDrawingContext Render(CodeDisplay cd)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cd, ctx, cd.Width, cd.Height);
        return ctx;
    }

    // ── Gutter numbers: ForegroundSubtle; active line: Foreground ──

    [Fact]
    public void GutterNumbers_UseForegroundSubtle_WhenNotFocused()
    {
        var cd = Editor("a\nb\nc"); // not focused: no line reads as "active"
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Texts, t => t.Text == "1" && t.Color == tokens.ForegroundSubtle);
        Assert.Contains(ctx.Texts, t => t.Text == "2" && t.Color == tokens.ForegroundSubtle);
    }

    [Fact]
    public void GutterNumbers_ActiveLine_UsesForeground()
    {
        var cd = Editor("a\nb\nc");
        cd.IsFocused = true; // caret starts on line 0 -> gutter "1" is active
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Texts, t => t.Text == "1" && t.Color == tokens.Foreground);
        Assert.Contains(ctx.Texts, t => t.Text == "2" && t.Color == tokens.ForegroundSubtle);
    }

    // ── Current line: Surface1 ──

    [Fact]
    public void CurrentLine_UsesSurface1()
    {
        var cd = Editor("abc");
        cd.IsFocused = true;
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == tokens.Surface1);
    }

    // ── Selection: Primary @ 25% (α = 64), accent-reactive, translucent ──

    [Fact]
    public void Selection_UsesPrimaryAt25Percent()
    {
        var cd = Editor("abcdef");
        cd.HandleKey(Right, false, true); // shift+Right selects one character
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;
        var expected = tokens.Primary.Base.WithAlpha(64);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == expected);
    }

    [Fact]
    public void Selection_NeverPaintsTheOldOpaqueVsCodeBlue()
    {
        var cd = Editor("abcdef");
        cd.HandleKey(Right, false, true);
        var ctx = Render(cd);
        var oldOpaqueBlue = new Color(38, 79, 120); // former SyntaxTheme.Dark.Selection
        Assert.DoesNotContain(ctx.Rects, r => r.Color == oldOpaqueBlue);
    }

    [Fact]
    public void Selection_IsAccentReactive()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Rose, SurfacePalette.Neutral);
        var cd = Editor("abcdef");
        cd.HandleKey(Right, false, true);
        var ctx = Render(cd);
        var expected = ThemeManager.Current.Primary.Base.WithAlpha(64);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == expected);
    }

    // ── Indent guides: BorderSubtle ──

    [Fact]
    public void IndentGuides_UseBorderSubtle()
    {
        var cd = Editor("if (x)\n    y();"); // 4-space indent == one tab stop
        cd.ShowIndentGuides = true;
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.W == 1f && r.Color == tokens.BorderSubtle);
    }

    // ── Whitespace glyphs: ForegroundSubtle @ 50% (α = 128) ──

    [Fact]
    public void WhitespaceGlyphs_UseForegroundSubtleAt50Percent()
    {
        var cd = Editor("a b");
        cd.ShowWhitespace = true;
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;
        var expected = tokens.ForegroundSubtle.WithAlpha(128);
        Assert.Contains(ctx.Texts, t => t.Text == "·" && t.Color == expected);
    }

    // ── Occurrence highlight: Surface3 ──

    [Fact]
    public void OccurrenceHighlight_UsesSurface3()
    {
        var cd = Editor("foo\nfoo");
        cd.IsFocused = true; // occurrence painting is focus-gated
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == tokens.Surface3);
    }

    // ── Bracket-match: Primary @ 14% (α = 36) FILL behind the pair (not an outline) ──

    [Fact]
    public void BracketMatch_FillsPrimaryAt14Percent_BehindThePair()
    {
        var cd = Editor("(x)");
        cd.HandleKey(Right, false, false); // caret lands right after '(' -- adjacent to the opener
        cd.IsFocused = true;
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;
        var expectedFill = tokens.Primary.Base.WithAlpha(36);
        Assert.Equal(tokens.SelectionFill, expectedFill); // sanity: SelectionFill IS the 14% named rule
        Assert.Equal(2, ctx.Rects.Count(r => r.Op == "FillRectangle" && r.Color == tokens.SelectionFill));
    }

    [Fact]
    public void BracketMatch_NeverStrokesAnOutlineAnymore()
    {
        var cd = Editor("(x)");
        cd.HandleKey(Right, false, false);
        cd.IsFocused = true;
        var ctx = Render(cd);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRectangle");
    }

    // ── Part D: gutter separator (07-02 #32) ──

    [Fact]
    public void GutterSeparator_UsesBorder()
    {
        var cd = Editor("a\nb");
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.W == 1f && r.Color == tokens.Border);
    }

    // The sticky-scroll header band repaints its own copy of the gutter separator (Folding.cs); it must
    // track the same Border token as the always-visible one, not the BorderSubtle it missed in 78915b1.
    [Fact]
    public void StickyBandSeparator_UsesBorder_NotBorderSubtle()
    {
        var lines = new List<string> { "class C", "    def m" };
        for (int i = 0; i < 60; i++)
            lines.Add($"        stmt{i}");
        var cd = Editor(string.Join("\n", lines));
        cd.StickyScroll = true;
        cd.GoToLine(lines.Count); // scroll deep into the body so "class C" / "def m" pin as sticky headers
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;

        // Sanity: the pinned band's own gutter numbers ("1" for "class C", "2" for "def m") only appear
        // through PaintStickyHeaders here, since the visible (unpinned) rows are scrolled far past them.
        Assert.Contains(ctx.Texts, t => t.Text == "1");
        Assert.Contains(ctx.Texts, t => t.Text == "2");

        // Two vertical 1px gutter separators should read Border: the always-visible one (07-02 #32) and
        // the sticky-scroll band's own copy, which still repainted BorderSubtle before this fix.
        Assert.Equal(2, ctx.Rects.Count(r => r.Op == "FillRectangle" && r.W == 1f && r.Color == tokens.Border));
    }

    // ── C-14 (code.md): the bordered/embedded block rings on KEYBOARD focus; full-bleed never rings ──

    [Fact]
    public void BorderedBlock_KeyboardFocus_ShowsRing_MouseFocusDoesNot()
    {
        var cd = new CodeDisplay { Code = "x" };
        cd.IsFocused = true; // mouse focus
        Assert.Null(cd.CurrentBoxStyle.FocusRing);

        cd.IsFocusVisible = true; // keyboard focus
        Assert.NotNull(cd.CurrentBoxStyle.FocusRing);
    }

    [Fact]
    public void FullBleedBlock_NeverRings()
    {
        // A borderless editor's caret + current-line band are the focus signal, no ring.
        var cd = new CodeDisplay { Code = "x", ShowBorder = false };
        cd.IsFocused = true;
        cd.IsFocusVisible = true;
        Assert.Null(cd.CurrentBoxStyle.FocusRing);
    }

    // ── T-5.22: sealed chrome — CornerRadius/BorderThickness/BorderColor no longer reach CodeDisplay's
    // border; its box is theme-radius-owned (Tokens.RadiusMd) and not consumer-customisable. ShowBorder
    // (the on/off knob, C-14) still works — it is not a chrome override, it is CodeDisplay's own switch.

    [Fact]
    public void CornerRadiusOverride_IsIgnored_RadiusStaysThemeOwned()
    {
        var cd = new CodeDisplay { Code = "x", CornerRadius = 999 };
        var tokens = ThemeManager.Current;
        Assert.Equal(new CornerRadius(tokens.RadiusMd), cd.CurrentBoxStyle.Radius);
    }

    [Fact]
    public void BorderThicknessOverride_IsIgnored_BorderStaysDefault()
    {
        var cd = new CodeDisplay { Code = "x", BorderThickness = new BorderThickness(0, 0, 0, 3) };
        Assert.Null(cd.CurrentBoxStyle.BorderThickness);
        Assert.Equal(1f, cd.CurrentBoxStyle.BorderWidth); // ShowBorder defaults true -> BorderW
    }

    [Fact]
    public void BorderColorOverride_IsIgnored_ColorStaysThemeBorder()
    {
        var accent = ThemeManager.Current.Primary.Base;
        var cd = new CodeDisplay { Code = "x", BorderColor = accent };
        Assert.Equal(ThemeManager.Current.Border, cd.CurrentBoxStyle.BorderColor);
        Assert.NotEqual(accent, cd.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void ShowBorder_True_StillDrawsTheBorder()
    {
        var cd = new CodeDisplay { Code = "x", ShowBorder = true };
        Assert.Equal(ThemeManager.Current.Border, cd.CurrentBoxStyle.BorderColor);
        Assert.True(cd.CurrentBoxStyle.BorderWidth > 0f);
    }

    [Fact]
    public void ShowBorder_False_RemovesTheBorder()
    {
        var cd = new CodeDisplay { Code = "x", ShowBorder = false };
        Assert.Equal(0f, cd.CurrentBoxStyle.BorderWidth);
    }

    // ── T-5.24: SyntaxThemeName + the named-scheme registry, exercised end to end through the real
    // renderer — SyntaxThemesTests.cs covers the registry itself in isolation; these prove the whole
    // pipeline (registry -> CodeDisplay -> VisualTreeRenderer) paints a named scheme's own hue, while
    // the surrounding editor chrome (selection) keeps tracking the live accent, unaffected by the scheme.

    [Fact]
    public void SyntaxThemeName_RendersTheNamedSchemesOwnControlKeywordHue()
    {
        var cd = Editor("if (x) { }");
        cd.Language = CodeLanguage.CSharp;
        cd.SyntaxThemeName = "Monokai";
        var ctx = Render(cd);

        Assert.True(SyntaxThemes.TryGet("Monokai", out var monokai));
        Assert.Contains(ctx.Texts, t => t.Text == "if" && t.Color == monokai!.ControlKeyword);
    }

    [Fact]
    public void SyntaxThemeName_UnknownName_FallsBackToTheThemeTrackedDefault()
    {
        var cd = Editor("x");
        cd.SyntaxThemeName = "Not A Real Scheme";
        Assert.Null(cd.SyntaxTheme);
        Assert.Null(cd.SyntaxThemeName);
    }

    [Fact]
    public void SyntaxThemeName_Getter_ReturnsTheLastAppliedName()
    {
        var cd = Editor("x");
        cd.SyntaxThemeName = "GitHub Dark";
        Assert.Equal("GitHub Dark", cd.SyntaxThemeName);
    }

    [Fact]
    public void SyntaxThemeName_Selection_StaysAccentReactive_UnaffectedByTheNamedScheme()
    {
        var cd = Editor("abcdef");
        cd.SyntaxThemeName = "Monokai";
        cd.HandleKey(Right, false, true); // shift+Right selects one character
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;
        var expected = tokens.Primary.Base.WithAlpha(64);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == expected);
    }
}
