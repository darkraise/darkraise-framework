using Darkraise.Css;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Cascade;

[Trait("Category", "Webview")]
public sealed class CssCascadeDocumentationTests
{
    [Fact]
    public void ReadmeSample_IsTheRunnableMethod()
    {
        string[] readme = File.ReadAllLines(RepositoryFiles.Path("src/Darkraise/Css/README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == "## Cascade");
        Assert.True(section >= 0, "the README has no '## Cascade' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(
            RepositoryFiles.Path("tests/Darkraise.Core.Tests/Css/Cascade/CssCascadeDocumentationTests.cs")
        );
        int start = Array.FindIndex(source, line => line.Trim() == "// README:cascade");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        string[] method = [.. source[(start + 1)..end].Select(line => line.Trim())];

        Assert.Equal(method, sample);
    }

    [Fact]
    public void ReadmeCascadeSample()
    {
        // README:cascade
        string html = "<style>p { color: var(--c); font-size: 1.5em } :root { --c: teal }</style><p>Hi</p>";
        HtmlDocument document = HtmlDocument.Parse(html);
        using var engine = new StyleEngine(document, new CssMedia { ViewportWidth = 800, ViewportHeight = 600 });
        ComputedStyle style = engine.GetComputedStyle(document.QuerySelector("p")!);
        string color = style.GetPropertyValue("color");
        string size = style.GetPropertyValue("font-size");
        // README:end

        Assert.Equal("rgb(0, 128, 128)", color);
        Assert.Equal("24px", size);
    }
}
