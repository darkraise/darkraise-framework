namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Text.Matching;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class HighlightRangesTests
{
    public HighlightRangesTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Paint(Highlight highlight)
    {
        var ctx = new RecordingDrawingContext();
        highlight.OnPaintContent(ctx, new Rectangle(0, 0, 400, 24));
        return ctx;
    }

    [Fact]
    public void EachRangeGetsItsOwnPillAndAccentRun()
    {
        var highlight = new Highlight
        {
            Text = "goToDefinition",
            Ranges = [new MatchSpan(0, 1), new MatchSpan(2, 1), new MatchSpan(4, 1)],
        };

        var ctx = Paint(highlight);

        Assert.Equal(["g", "o", "T", "o", "D", "efinition"], ctx.Texts.Select(t => t.Text));
        var accent = ThemeManager.Current.Primary.Base;
        Assert.Equal(["g", "T", "D"], ctx.Texts.Where(t => t.Color == accent).Select(t => t.Text));
        Assert.Equal(3, ctx.Rects.Count(r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.HighlightFill));
    }

    [Fact]
    public void RangesOverrideQuery()
    {
        var highlight = new Highlight
        {
            Text = "Save As",
            Query = "As",
            Ranges = [new MatchSpan(0, 1)],
        };

        var ctx = Paint(highlight);

        Assert.Equal(["S", "ave As"], ctx.Texts.Select(t => t.Text));
    }

    [Fact]
    public void OutOfRangeSpansAreClamped()
    {
        var highlight = new Highlight { Text = "abc", Ranges = [new MatchSpan(1, 10)] };

        var ctx = Paint(highlight);

        Assert.Equal(["a", "bc"], ctx.Texts.Select(t => t.Text));
    }

    [Fact]
    public void QueryPathIsUnchanged()
    {
        var highlight = new Highlight { Text = "Quick Save", Query = "save" };

        var ctx = Paint(highlight);

        Assert.Equal(["Quick ", "Save"], ctx.Texts.Select(t => t.Text));
    }
}
