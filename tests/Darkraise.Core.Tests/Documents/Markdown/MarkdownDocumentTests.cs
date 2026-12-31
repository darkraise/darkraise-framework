using System.Diagnostics;
using Darkraise.Documents.Markdown;

namespace Darkraise.Tests.Documents.Markdown;

public sealed class MarkdownDocumentTests
{
    [Fact]
    public void A_document_of_nothing_is_one_empty_line()
    {
        MarkdownNode root = MarkdownDocument.Parse("").Root;

        Assert.Equal((1, 1), (root.Line, root.EndLine));
        Assert.Empty(root.Children);
    }

    [Fact]
    public void A_document_is_a_tree_that_knows_its_lines()
    {
        MarkdownDocument document = MarkdownDocument.Parse(
            "# One *two*\n\n- [x] a\n- b\n\n```cs run\nint a;\n```\n\n| k | v |\n|:-:|--:|\n| 1 | [l](u \"t\") |\n"
        );

        MarkdownNode[] blocks = [.. document.Root.Children];
        Assert.Equal(
            [MarkdownNodeKind.Heading, MarkdownNodeKind.List, MarkdownNodeKind.CodeBlock, MarkdownNodeKind.Table],
            blocks.Select(block => block.Kind)
        );
        Assert.Equal([(1, 1), (3, 4), (6, 8), (10, 12)], blocks.Select(block => (block.Line, block.EndLine)));
        Assert.Equal((1, "One two"), (blocks[0].Level, blocks[0].GetText()));
        Assert.Equal([true, null], blocks[1].Children.Select(item => item.IsChecked));
        Assert.True(blocks[1].IsTight);
        Assert.Equal(("cs run", "int a;\n"), (blocks[2].Info, blocks[2].Text));
        MarkdownNode[] cells = [.. blocks[3].LastChild!.Children];
        Assert.Equal([MarkdownAlignment.Center, MarkdownAlignment.Right], cells.Select(cell => cell.Alignment));
        Assert.Equal(("u", "t"), (cells[1].FirstChild!.Target, cells[1].FirstChild!.Title));
    }

    [Theory]
    [InlineData("a <b onclick=x()>c</b><script>d</script>", "<p>a <b>c</b>&lt;script&gt;d&lt;/script&gt;</p>\n", "<p>a cd</p>\n")]
    [InlineData("[a](javascript:x)", "<p><a>a</a></p>\n", "<p><a>a</a></p>\n")]
    [InlineData("[a](#b)", "<p><a href=\"#user-content-b\">a</a></p>\n", "<p><a href=\"#b\">a</a></p>\n")]
    [InlineData("![a](x.png)", "<p><img src=\"x.png\" alt=\"a\" /></p>\n", "<p><img src=\"x.png\" alt=\"a\" /></p>\n")]
    public void Html_and_links_are_made_harmless(string markdown, string cleaned, string omitted)
    {
        MarkdownDocument document = MarkdownDocument.Parse(markdown);
        Assert.Equal(cleaned, document.ToHtml());
        Assert.Equal(omitted, document.ToHtml(new MarkdownHtmlOptions { RawHtml = MarkdownRawHtml.Omit }));
    }

    [Fact]
    public void Html_is_kept_when_that_is_asked_for()
    {
        const string Html = "<script>x()</script>\n";
        Assert.Equal(Html, MarkdownDocument.Parse(Html).ToHtml(new MarkdownHtmlOptions { RawHtml = MarkdownRawHtml.Keep }));
    }

    [Fact]
    public void Options_choose_the_language()
    {
        const string Text = "~~a~~ \"b\" -- www.example.com\nc";
        Assert.Equal(
            "<p><del>a</del> &quot;b&quot; -- <a href=\"http://www.example.com\">www.example.com</a>\nc</p>\n",
            MarkdownDocument.Parse(Text).ToHtml()
        );
        Assert.Equal(
            "<p>~~a~~ “b” – www.example.com<br />\nc</p>\n",
            MarkdownDocument
                .Parse(Text, new MarkdownOptions { UseGitHubExtensions = false, UseSmartPunctuation = true })
                .ToHtml(new MarkdownHtmlOptions { BreakLines = true })
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n\n")]
    [InlineData("\0")]
    [InlineData("\uD800")]
    [InlineData("[")]
    [InlineData("\\")]
    [InlineData("```")]
    [InlineData("|")]
    public void Any_text_is_a_document(string text) => Assert.NotNull(MarkdownDocument.Parse(text).ToHtml());

    [Fact]
    public void Rows_that_lack_cells_do_not_fill_the_memory()
    {
        string table =
            $"{string.Join('|', Enumerable.Repeat("a", 512))}\n{string.Join('|', Enumerable.Repeat("-", 512))}\n{string.Concat(Enumerable.Repeat("a\n", 1_024))}\n";
        string html = MarkdownDocument.Parse(string.Concat(Enumerable.Repeat(table, 20))).ToHtml();
        Assert.InRange(html.Length, 100_000, 10_000_000);
    }

    // Each of these makes a careless reader look at the rest of the text again for every mark.
    [Theory]
    [InlineData("*a **a ")]
    [InlineData("[a](b")]
    [InlineData("[")]
    [InlineData("![[]()")]
    [InlineData("> ")]
    [InlineData("`a``b```c````d")]
    [InlineData("<a href=\"")]
    [InlineData("<!-- a <? <![CDATA[ ")]
    [InlineData("a | ")]
    [InlineData("~a ~~b ")]
    [InlineData("www.a@")]
    [InlineData("[a]: b\n")]
    [InlineData("- ")]
    public void Repeated_marks_take_time_by_their_length(string marks)
    {
        var watch = Stopwatch.StartNew();
        MarkdownDocument.Parse(string.Concat(Enumerable.Repeat(marks, 50_000))).ToHtml();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"{marks} took {watch.Elapsed}");
    }
}
