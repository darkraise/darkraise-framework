using Darkraise.Css;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Selectors;

[Trait("Category", "Webview")]
public sealed class CssSelectorsDocumentationTests
{
    [Fact]
    public void ReadmeSample_IsTheRunnableMethod()
    {
        string[] readme = File.ReadAllLines(RepositoryFiles.Path("src/Darkraise/Css/README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == "## Selectors");
        Assert.True(section >= 0, "the README has no '## Selectors' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(
            RepositoryFiles.Path("tests/Darkraise.Core.Tests/Css/Selectors/CssSelectorsDocumentationTests.cs")
        );
        int start = Array.FindIndex(source, line => line.Trim() == "// README:selectors");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        string[] method = [.. source[(start + 1)..end].Select(line => line.Trim())];

        Assert.Equal(method, sample);
    }

    [Fact]
    public void ReadmeSelectorsSample()
    {
        // README:selectors
        HtmlDocument document = HtmlDocument.Parse("<ul><li>a</li><li class=done>b</li><li>c</li></ul>");
        HtmlElement done = document.QuerySelector("ul > li.done")!;
        IReadOnlyList<HtmlElement> odd = document.QuerySelectorAll("li:nth-child(odd)");
        bool matches = done.Matches(":is(.done, .todo):nth-child(2)");
        HtmlElement? list = done.Closest("ul:has(> li.done)");
        CssSelector open = CssSelector.Parse("li:not(.done)");
        // README:end

        Assert.Equal("b", done.InnerText);
        Assert.Equal(["a", "c"], odd.Select(e => e.InnerText));
        Assert.True(matches);
        Assert.Equal("ul", list!.LocalName);
        Assert.Equal(2, document.DescendantElements().Count(open.Matches));
    }
}
