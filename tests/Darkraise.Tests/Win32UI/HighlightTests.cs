namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class HighlightTests
{
    public HighlightTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Render(string text, string query)
    {
        var h = new Highlight
        {
            Text = text,
            Query = query,
            IsVisualNode = true,
        };
        var size = h.MeasureOverride(new Size(400, 40));
        h.ArrangeOverride(new Rectangle(0, 0, System.Math.Max(size.Width, 200), System.Math.Max(size.Height, 20)));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(h, ctx, h.Width, h.Height);
        return ctx;
    }

    private static bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

    // Root cause: the match must be painted once (in accent), not as an accent overlay on
    // top of a full-text foreground draw — the offset double-draw is what reads as a
    // "different font".
    [Fact]
    public void Match_IsNotDrawnAsForegroundUnderlay()
    {
        var ctx = Render("Hello", "ell");
        var fg = ThemeManager.Current.Foreground;
        Assert.DoesNotContain(ctx.Texts, t => SameRgb(t.Color, fg) && t.Text.Contains("ell"));
    }

    [Fact]
    public void Match_IsDrawnOnceInAccent()
    {
        var ctx = Render("Hello", "ell");
        var accent = ThemeManager.Current.Primary.Base;
        Assert.Single(ctx.Texts, t => t.Text == "ell" && SameRgb(t.Color, accent));
    }

    // The user's report: highlighted text renders in the SAME font as the rest.
    [Fact]
    public void AllRuns_ShareTheSameFontFamilySizeAndStyle()
    {
        var ctx = Render("Hello World", "lo W");
        Assert.NotEmpty(ctx.Texts);
        var family = ThemeManager.Current.FontFamily;
        var size = ThemeManager.Current.FontSizeMd;
        Assert.All(
            ctx.Texts,
            t =>
            {
                Assert.Equal(family, t.FontFamily);
                Assert.Equal(size, t.FontSize);
                Assert.Equal(0, t.FontStyle);
            }
        );
    }

    [Fact]
    public void NonMatchRuns_PaintInForeground()
    {
        var ctx = Render("Hello", "ell"); // before "H", after "o"
        var fg = ThemeManager.Current.Foreground;
        Assert.Contains(ctx.Texts, t => t.Text == "H" && SameRgb(t.Color, fg));
        Assert.Contains(ctx.Texts, t => t.Text == "o" && SameRgb(t.Color, fg));
    }

    [Fact]
    public void NoQuery_DrawsWholeTextOnceInForeground()
    {
        var ctx = Render("Hello", "");
        var fg = ThemeManager.Current.Foreground;
        Assert.Single(ctx.Texts, t => t.Text == "Hello" && SameRgb(t.Color, fg));
    }

    [Fact]
    public void QueryNotFound_DrawsWholeTextOnce_NoAccent()
    {
        var ctx = Render("Hello", "xyz");
        var fg = ThemeManager.Current.Foreground;
        var accent = ThemeManager.Current.Primary.Base;
        Assert.Single(ctx.Texts, t => t.Text == "Hello" && SameRgb(t.Color, fg));
        Assert.DoesNotContain(ctx.Texts, t => SameRgb(t.Color, accent));
    }

    // §3.6: the match pill shares the HighlightFill recipe (Primary @ 14%) with the code editor's
    // find-matches, not a locally-chosen alpha.
    [Fact]
    public void MatchPill_UsesHighlightFillToken()
    {
        var ctx = Render("Hello", "ell");
        var highlightFill = ThemeManager.Current.HighlightFill;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == highlightFill);
    }
}
