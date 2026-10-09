namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls.Snippets;

/// <summary>Parsing of snippet bodies into literal text plus tab stops (placeholders, defaults, mirrors).</summary>
public class SnippetParserTests
{
    [Fact]
    public void PlainText_HasNoStops()
    {
        var p = SnippetParser.Parse("hello world");
        Assert.Equal("hello world", p.Text);
        Assert.Empty(p.Stops);
        Assert.False(p.HasStops);
    }

    [Fact]
    public void SingleStop_RendersEmptyAndTracksPosition()
    {
        var p = SnippetParser.Parse("if ($1)");
        Assert.Equal("if ()", p.Text);
        // $1 then an implicit final $0 at the end.
        Assert.Equal(2, p.Stops.Count);
        Assert.Equal(1, p.Stops[0].Index);
        Assert.Equal(new SnippetSpan(4, 0), p.Stops[0].Spans[0]);
        Assert.Equal(0, p.Stops[1].Index); // implicit exit
        Assert.Equal(new SnippetSpan(5, 0), p.Stops[1].Spans[0]);
    }

    [Fact]
    public void DefaultPlaceholder_RendersDefaultText()
    {
        var p = SnippetParser.Parse("${1:name}");
        Assert.Equal("name", p.Text);
        Assert.Equal(1, p.Stops[0].Index);
        Assert.Equal(new SnippetSpan(0, 4), p.Stops[0].Spans[0]);
    }

    [Fact]
    public void Stops_OrderedAscendingThenZeroLast()
    {
        var p = SnippetParser.Parse("$2 $1 $0");
        Assert.Equal([1, 2, 0], p.Stops.Select(s => s.Index).ToArray());
    }

    [Fact]
    public void MirroredIndex_ProducesMultipleSpans()
    {
        var p = SnippetParser.Parse("$1 = $1;");
        Assert.Equal(" = ;", p.Text);
        var stop1 = p.Stops.Single(s => s.Index == 1);
        Assert.Equal(2, stop1.Spans.Count);
        Assert.Equal(new SnippetSpan(0, 0), stop1.Spans[0]);
        Assert.Equal(new SnippetSpan(3, 0), stop1.Spans[1]);
    }

    [Fact]
    public void MirroredDefault_FillsEveryOccurrence()
    {
        var p = SnippetParser.Parse("${1:a}$1");
        Assert.Equal("aa", p.Text);
        var stop1 = p.Stops.Single(s => s.Index == 1);
        Assert.Equal(new SnippetSpan(0, 1), stop1.Spans[0]);
        Assert.Equal(new SnippetSpan(1, 1), stop1.Spans[1]);
    }

    [Fact]
    public void ExplicitZeroStop_IsNotDuplicated()
    {
        var p = SnippetParser.Parse("$1$0");
        Assert.Equal(2, p.Stops.Count);
        Assert.Equal(1, p.Stops[0].Index);
        Assert.Equal(0, p.Stops[1].Index);
    }

    [Fact]
    public void EscapedDollar_IsLiteral()
    {
        var p = SnippetParser.Parse(@"cost is \$5");
        Assert.Equal("cost is $5", p.Text);
        Assert.Empty(p.Stops);
    }

    [Fact]
    public void MultilineBody_KeepsNewlines()
    {
        var p = SnippetParser.Parse("for ($1) {\n    $0\n}");
        Assert.Equal("for () {\n    \n}", p.Text);
        Assert.Equal(2, p.Stops.Count);
    }

    [Theory]
    [InlineData("$1", true)]
    [InlineData("${2:x}", true)]
    [InlineData("plain", false)]
    [InlineData(@"\$1", false)]
    public void LooksLikeSnippet_DetectsStops(string body, bool expected) =>
        Assert.Equal(expected, SnippetParser.LooksLikeSnippet(body));
}
