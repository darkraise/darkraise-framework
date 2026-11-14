namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Text.Matching;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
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

    private static int Pills(RecordingDrawingContext ctx) =>
        ctx.Rects.Count(r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.HighlightFill);

    [Theory]
    [InlineData(0, 2, 2, 2)]
    [InlineData(0, 3, 1, 3)]
    public void AdjacentOrOverlappingRangesShareOnePill(int start1, int length1, int start2, int length2)
    {
        var highlight = new Highlight
        {
            Text = "abcdefgh",
            Ranges = [new MatchSpan(start1, length1), new MatchSpan(start2, length2)],
        };

        var ctx = Paint(highlight);

        Assert.Equal(1, Pills(ctx));
    }

    [Fact]
    public void NoPillIsPaintedPastTheRightEdge()
    {
        var highlight = new Highlight
        {
            Text = "abcdefghijklmnopqrstuvwxyz",
            Ranges = [new MatchSpan(1, 1), new MatchSpan(24, 1)],
        };
        var ctx = new RecordingDrawingContext();

        highlight.OnPaintContent(ctx, new Rectangle(0, 0, 30, 24));

        var pills = ctx.Rects.Where(r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.HighlightFill).ToList();
        Assert.Single(pills);
        Assert.True(pills[0].X + pills[0].W <= 30);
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

    [Theory]
    [InlineData(new[] { 1, 0 }, new[] { "abcdef" }, 0)] // a zero-length span paints nothing
    [InlineData(new[] { 4, 1, 0, 1 }, new[] { "a", "bcd", "e", "f" }, 2)] // unsorted spans paint in text order
    [InlineData(new[] { -2, 3 }, new[] { "a", "bcdef" }, 1)] // a span starting before the text keeps its visible part
    [InlineData(new[] { 2, -1 }, new[] { "abcdef" }, 0)] // a negative-length span paints nothing
    [InlineData(new[] { 9, 2 }, new[] { "abcdef" }, 0)] // a span starting past the end paints nothing
    [InlineData(new[] { -5, 2 }, new[] { "abcdef" }, 0)] // a span wholly before the text paints nothing
    public void DegenerateSpansPaintOnlyTheirVisibleText(int[] spans, string[] runs, int pills)
    {
        var ranges = new MatchSpan[spans.Length / 2];
        for (int i = 0; i < ranges.Length; i++)
            ranges[i] = new MatchSpan(spans[2 * i], spans[2 * i + 1]);
        var highlight = new Highlight { Text = "abcdef", Ranges = ranges };

        var ctx = Paint(highlight);

        Assert.Equal(runs, ctx.Texts.Select(t => t.Text));
        Assert.Equal(pills, Pills(ctx));
    }

    [Fact]
    public void MatchColours_ReplaceTheAccentRunAndItsPill()
    {
        var ink = new Color(0x10, 0x20, 0x30);
        var fill = new Color(0xFF, 0xE5, 0x8A);
        var highlight = new Highlight
        {
            Text = "abcdef",
            Ranges = [new MatchSpan(1, 2)],
            MatchColor = ink,
            MatchFill = fill,
        };

        var ctx = Paint(highlight);

        Assert.Equal(["bc"], ctx.Texts.Where(t => t.Color == ink).Select(t => t.Text));
        Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == fill);
        Assert.Equal(0, Pills(ctx));
    }

    [Fact]
    public void QueryPathIsUnchanged()
    {
        var highlight = new Highlight { Text = "Quick Save", Query = "save" };

        var ctx = Paint(highlight);

        Assert.Equal(["Quick ", "Save"], ctx.Texts.Select(t => t.Text));
    }
}
