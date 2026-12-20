using Darkraise.Scripting;
using Darkraise.Scripting.Parsing;

namespace Darkraise.Tests.Scripting.Parser;

[Trait("Category", "Webview")]
public sealed class ScriptDocumentationTests
{
    [Fact]
    public void ReadmeSample_IsTheRunnableMethod()
    {
        string[] readme = File.ReadAllLines(RepositoryFiles.Path("src/Darkraise/Scripting/README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == "## Parsing a script");
        Assert.True(section >= 0, "the README has no '## Parsing a script' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(
            RepositoryFiles.Path("tests/Darkraise.Core.Tests/Scripting/Parser/ScriptDocumentationTests.cs")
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
        ParseResult result = ScriptParser.Parse("const total = items.reduce((sum, item) => sum + item.price, 0);");
        ScriptProgram program = result.Program!;
        ScriptError? error = ScriptParser.Parse("let a = ;").Error;
        string where = $"{error!.Message} at {error.Line}:{error.Column}";
        // README:end

        Assert.Single(program.Body);
        Assert.Equal("Unexpected token ';' at 1:9", where);
        Assert.Equal(ScriptErrorKind.Syntax, error.Kind);
    }
}
