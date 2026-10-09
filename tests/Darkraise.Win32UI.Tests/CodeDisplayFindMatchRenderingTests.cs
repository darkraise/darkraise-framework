namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Find-match painting per code.md's find/replace recipe: every match shares the <c>HighlightFill</c>
/// mark (Primary @ 14%) used elsewhere for search highlighting; the active match instead gets a
/// stronger Primary fill (25%) plus a 1px Primary outline so it reads as "current" among the rest.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayFindMatchRenderingTests
{
    public CodeDisplayFindMatchRenderingTests() =>
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
        };

    private static RecordingDrawingContext Render(CodeDisplay cd)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cd, ctx, cd.Width, cd.Height);
        return ctx;
    }

    [Fact]
    public void NonCurrentMatch_FillsWithHighlightFillToken()
    {
        var cd = Editor("foo bar foo");
        cd.Find("foo"); // current = index 0 (first "foo"); index 1 is the non-current match
        var ctx = Render(cd);
        var highlightFill = ThemeManager.Current.HighlightFill;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == highlightFill);
    }

    [Fact]
    public void CurrentMatch_FillsWithPrimaryAt25Percent()
    {
        var cd = Editor("foo bar foo");
        cd.Find("foo");
        var ctx = Render(cd);
        var currentFill = ThemeManager.Current.Primary.Base.WithAlpha(64); // 25% named rule
        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == currentFill);
    }

    [Fact]
    public void CurrentMatch_HasOnePixelPrimaryOutline()
    {
        var cd = Editor("foo bar foo");
        cd.Find("foo");
        var ctx = Render(cd);
        var primary = ThemeManager.Current.Primary.Base;
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRectangle" && r.Color == primary && r.Thickness == 1f);
    }

    [Fact]
    public void Matches_NeverPaintTheRemovedAmberLiterals()
    {
        var cd = Editor("foo bar foo");
        cd.Find("foo");
        var ctx = Render(cd);
        var oldMatchHighlight = new Color(95, 79, 38); // former SyntaxTheme.Dark.MatchHighlight
        var oldMatchCurrent = new Color(156, 122, 48); // former SyntaxTheme.Dark.MatchCurrent
        Assert.DoesNotContain(ctx.Rects, r => r.Color == oldMatchHighlight);
        Assert.DoesNotContain(ctx.Rects, r => r.Color == oldMatchCurrent);
    }
}
