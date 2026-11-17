namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Diagnostics;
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

    /// <summary>Colour alone separates the active number from the rest only as far as the theme's
    /// Foreground/ForegroundSubtle gap, which is narrow — bit 0 of the font style carries the rest.</summary>
    [Fact]
    public void GutterNumbers_ActiveLine_IsBold()
    {
        var cd = Editor("a\nb\nc");
        cd.IsFocused = true;
        var ctx = Render(cd);
        Assert.Contains(ctx.Texts, t => t.Text == "1" && (t.FontStyle & 1) == 1);
        Assert.Contains(ctx.Texts, t => t.Text == "2" && (t.FontStyle & 1) == 0);
    }

    // ── Current line: Surface1, bounded top and bottom by BorderHover ──

    [Fact]
    public void CurrentLine_UsesSurface1()
    {
        var cd = Editor("abc");
        cd.IsFocused = true;
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == tokens.Surface1);
    }

    [Fact]
    public void CurrentLine_DrawsAnEdgeAboveAndBelowTheBand()
    {
        var cd = Editor("abc");
        cd.IsFocused = true;
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;
        var band = ctx.Rects.First(r => r.Op == "FillRectangle" && r.Color == tokens.Surface1);
        var edges = ctx.Rects.Where(r => r.Op == "FillRectangle" && r.Color == tokens.BorderHover && r.H == 1).ToList();
        Assert.Equal(2, edges.Count);
        // Inside the band's own height, so the rows above and below keep their full leading.
        Assert.Contains(edges, e => e.Y == band.Y);
        Assert.Contains(edges, e => e.Y == band.Y + band.H - 1);
        Assert.All(edges, e => Assert.Equal(band.X, e.X));
        Assert.All(edges, e => Assert.Equal(band.W, e.W));
    }

    [Fact]
    public void CurrentLine_DrawsNoEdges_WhenTheHighlightIsOff()
    {
        var cd = Editor("abc");
        cd.IsFocused = true;
        cd.HighlightCurrentLine = false;
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == tokens.BorderHover && r.H == 1);
    }

    // ── Selection: TextSelectionFill (Primary @ 60%, adapted per accent), accent-reactive, translucent ──

    [Fact]
    public void Selection_UsesTheTextSelectionToken()
    {
        var cd = Editor("abcdef");
        cd.IsFocused = true;
        cd.HandleKey(Right, false, true); // shift+Right selects one character
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;

        // Was a hardcoded Primary @ 25%. Text selection is the same job here as in a TextBox, so it
        // is the same token, and raising it raises both together instead of leaving them to drift.
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == tokens.TextSelectionFill);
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
        cd.IsFocused = true;
        cd.HandleKey(Right, false, true);
        var ctx = Render(cd);

        // The point is that the selection follows the accent, not the literal alpha it happens to
        // carry: TextSelectionFill is derived from Primary.Base, so a Rose accent moves it.
        var expected = ThemeManager.Current.TextSelectionFill;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == expected);
        Assert.Equal(ThemeManager.Current.Primary.Base.R, expected.R);
    }

    [Fact]
    public void Selection_DropsToSurface3_WhenTheEditorLosesFocus()
    {
        var cd = Editor("abcdef");
        cd.IsFocused = true;
        cd.HandleKey(Right, false, true);
        cd.IsFocused = false;
        var tokens = ThemeManager.Current;
        int surface3Fills(RecordingDrawingContext c) => c.Rects.Count(r => r.Op == "FillRectangle" && r.Color == tokens.Surface3);

        var unfocused = Render(cd);
        var noSelection = Render(Editor("abcdef"));

        // code.md: neutral but still visible, so the band no longer claims the accent once focus is elsewhere.
        Assert.DoesNotContain(unfocused.Rects, r => r.Op == "FillRectangle" && r.Color == tokens.TextSelectionFill);
        Assert.Equal(surface3Fills(noSelection) + 1, surface3Fills(unfocused));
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

    // ── Review fix (MINOR 1): the getter must return the CANONICAL registry name, not whatever
    // casing the caller passed — TryGet is case-insensitive, but SyntaxThemes.Names.Contains(...)
    // must still find it afterward. ──

    [Fact]
    public void SyntaxThemeName_Getter_ReturnsCanonicalCasing_RegardlessOfCallerCasing()
    {
        var cd = Editor("x");
        cd.SyntaxThemeName = "monokai";
        Assert.Equal("Monokai", cd.SyntaxThemeName);
        Assert.Contains(cd.SyntaxThemeName, SyntaxThemes.Names);
    }

    // ── Review fix (MINOR 2): an unknown name must be a no-op, not clobber a directly-assigned
    // custom SyntaxTheme. ──

    [Fact]
    public void SyntaxThemeName_UnknownName_DoesNotClobberADirectlyAssignedCustomTheme()
    {
        var cd = Editor("x");
        var custom = new SyntaxTheme { Keyword = new Color(1, 2, 3) };
        cd.SyntaxTheme = custom;

        cd.SyntaxThemeName = "Not A Real Scheme";

        Assert.Same(custom, cd.SyntaxTheme);
        Assert.Null(cd.SyntaxThemeName);
    }

    // ── Review fix (assigning SyntaxTheme directly wins over a previously-set named scheme — "most
    // recently set" semantics, and the getter reflects the clear). ──

    [Fact]
    public void SyntaxTheme_DirectAssignment_ClearsAnActiveNamedScheme()
    {
        var cd = Editor("x");
        cd.SyntaxThemeName = "Monokai";
        var custom = new SyntaxTheme { Keyword = new Color(4, 5, 6) };

        cd.SyntaxTheme = custom;

        Assert.Null(cd.SyntaxThemeName);
        Assert.Same(custom, cd.SyntaxTheme);
    }

    // ── Review fix (CRITICAL): a named scheme must NOT be a construction-time snapshot. Before the
    // fix, SyntaxThemeName resolved once into _customTheme, so Default (built from
    // ThemeManager.Current.Foreground at assignment time) went stale after a later live theme
    // switch — worst case Dark->Light left old dark-mode body text painted on the new light
    // background. This renders the control BEFORE and AFTER a live switch and asserts the painted
    // Default color follows the NEW live Foreground both times; the unit-level registry tests alone
    // (which only re-call TryGet) cannot catch this because they never exercise a live CodeDisplay's
    // own per-render resolution path. ──

    [Fact]
    public void SyntaxThemeName_Default_TracksALiveSurfacePaletteSwitch_WhenRendered()
    {
        var cd = Editor("hello");
        cd.Language = CodeLanguage.PlainText; // PlainTextTokenizer emits one TokenKind.Default run per line
        cd.SyntaxThemeName = "Monokai";

        var neutralForeground = ThemeManager.Current.Foreground;
        var before = Render(cd);
        Assert.Contains(before.Texts, t => t.Text == "hello" && t.Color == neutralForeground);

        ThemeManager.SetSurface(SurfacePalette.Ocean); // live switch AFTER the scheme was assigned
        var oceanForeground = ThemeManager.Current.Foreground;
        Assert.NotEqual(neutralForeground, oceanForeground); // sanity: the switch really moves Foreground

        var after = Render(cd);
        Assert.Contains(after.Texts, t => t.Text == "hello" && t.Color == oceanForeground);
        Assert.DoesNotContain(after.Texts, t => t.Text == "hello" && t.Color == neutralForeground);
    }

    [Fact]
    public void SyntaxThemeName_Default_TracksALiveThemeModeSwitch_WhenRendered()
    {
        var cd = Editor("hello");
        cd.Language = CodeLanguage.PlainText;
        cd.SyntaxThemeName = "Monokai";

        var darkForeground = ThemeManager.Current.Foreground;
        var before = Render(cd);
        Assert.Contains(before.Texts, t => t.Text == "hello" && t.Color == darkForeground);

        ThemeManager.Initialize(AppTheme.Light, AccentPreset.Blue, SurfacePalette.Neutral); // Dark -> Light
        var lightForeground = ThemeManager.Current.Foreground;
        Assert.NotEqual(darkForeground, lightForeground);

        var after = Render(cd);
        Assert.Contains(after.Texts, t => t.Text == "hello" && t.Color == lightForeground);
        Assert.DoesNotContain(after.Texts, t => t.Text == "hello" && t.Color == darkForeground);
    }

    [Fact]
    public void SyntaxThemeName_Selection_StaysAccentReactive_UnaffectedByTheNamedScheme()
    {
        var cd = Editor("abcdef");
        cd.SyntaxThemeName = "Monokai";
        cd.IsFocused = true;
        cd.HandleKey(Right, false, true); // shift+Right selects one character
        var ctx = Render(cd);
        var tokens = ThemeManager.Current;

        // A named syntax scheme colours the code, never the selection band behind it.
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == tokens.TextSelectionFill);
    }

    [Fact]
    public void DiagnosticHover_WrapsALongMessage_InsteadOfClippingIt()
    {
        var words = Enumerable.Range(0, 40).Select(i => "word" + i).ToArray();
        var cd = Editor("abc");
        cd.SetDiagnostics(
            [
                new Diagnostic
                {
                    Line = 0,
                    StartColumn = 0,
                    EndColumn = 3,
                    Severity = DiagnosticSeverity.Error,
                    Message = string.Join(' ', words),
                },
            ]
        );
        cd.DebugShowHover(0, 1);

        var rows = Render(cd).Texts.Where(t => t.Text.Contains("word")).ToList();

        Assert.True(rows.Select(t => t.Y).Distinct().Count() > 1, "The message was drawn on one line.");
        Assert.All(rows, row => Assert.True(row.W <= 480, $"A row is {row.W} wide."));
        var drawn = string.Join(' ', rows.OrderBy(t => t.Y).ThenBy(t => t.X).Select(t => t.Text.Trim()));
        Assert.Equal(string.Join(' ', words), drawn);
    }
}
