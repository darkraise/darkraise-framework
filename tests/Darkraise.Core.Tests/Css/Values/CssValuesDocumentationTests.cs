using Darkraise.Css.Values;

namespace Darkraise.Tests.Css.Values;

[Trait("Category", "Webview")]
public sealed class CssValuesDocumentationTests
{
    [Fact]
    public void ReadmeSample_IsTheRunnableMethod()
    {
        string[] readme = File.ReadAllLines(RepositoryFiles.Path("src/Darkraise/Css/README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == "## Values");
        Assert.True(section >= 0, "the README has no '## Values' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(
            RepositoryFiles.Path("tests/Darkraise.Core.Tests/Css/Values/CssValuesDocumentationTests.cs")
        );
        int start = Array.FindIndex(source, line => line.Trim() == "// README:values");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        string[] method = [.. source[(start + 1)..end].Select(line => line.Trim())];

        Assert.Equal(method, sample);
    }

    [Fact]
    public void ReadmeValuesSample()
    {
        // README:values
        CssParsedDeclaration margin = CssDeclarationParser.Parse("margin", CssDeclarationParser.Components("4px auto"));
        CssValue right = margin.Values[1].Value;
        CssValue width = CssDeclarationParser.Parse("width", CssDeclarationParser.Components("calc(100% - 2em)")).Values[0].Value;
        double pixels = ((CssNumeric)width).Resolve(new CssLengthContext(16, 16, 8, 8, 1280, 800), percentBasis: 600);
        // README:end

        Assert.Equal("margin-right", margin.Values[1].Property.Name);
        Assert.Same(CssKeyword.Auto, right);
        Assert.Equal(568, pixels);
    }
}
