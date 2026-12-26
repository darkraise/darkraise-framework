using Darkraise.Css;

namespace Darkraise.Tests.Css.Syntax;

[Trait("Category", "Webview")]
public sealed class CssDocumentationTests
{
    [Fact]
    public void ReadmeSample_IsTheRunnableMethod()
    {
        string[] readme = File.ReadAllLines(RepositoryFiles.Path("src/Darkraise/Css/README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == "## Parsing a style sheet");
        Assert.True(section >= 0, "the README has no '## Parsing a style sheet' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(
            RepositoryFiles.Path("tests/Darkraise.Core.Tests/Css/Syntax/CssDocumentationTests.cs")
        );
        int start = Array.FindIndex(source, line => line.Trim() == "// README:parse");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        string[] method = [.. source[(start + 1)..end].Select(line => line.Trim())];

        Assert.Equal(method, sample);
    }

    [Fact]
    public void ReadmeParseSample()
    {
        // README:parse
        StyleSheet sheet = StyleSheet.Parse(".card { color: red; &:hover { color: blue !important; } }");
        var card = (CssStyleRule)sheet.Rules[0];
        CssDeclaration color = card.Declarations[0];
        var hover = (CssStyleRule)card.Rules[0];
        bool important = hover.Declarations[0].Important;
        // README:end

        Assert.Equal("color", color.Name);
        Assert.Equal("red", Assert.IsType<CssToken>(Assert.Single(color.Value)).Value);
        Assert.True(important);
        Assert.Equal(CssLimitHits.None, sheet.LimitHits);
    }
}
