using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.Vm;

[Trait("Category", "Webview")]
public sealed class ScriptEngineDocumentationTests
{
    [Fact]
    public void ReadmeSample_IsTheRunnableMethod()
    {
        string[] readme = File.ReadAllLines(RepositoryFiles.Path("src/Darkraise/Scripting/README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == "## Running a script");
        Assert.True(section >= 0, "the README has no '## Running a script' section");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];

        string[] source = File.ReadAllLines(
            RepositoryFiles.Path("tests/Darkraise.Core.Tests/Scripting/Vm/ScriptEngineDocumentationTests.cs")
        );
        int start = Array.FindIndex(source, line => line.Trim() == "// README:run");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        string[] method = [.. source[(start + 1)..end].Select(line => line.Trim())];

        Assert.Equal(method, sample);
    }

    [Fact]
    public void ReadmeRunSample()
    {
        // README:run
        var lines = new List<string>();
        var engine = new ScriptEngine(new ScriptEngineOptions { Console = (level, text) => lines.Add(text) });
        ScriptResult result = engine.Evaluate("const owners = [{ name: 'Mara' }]; console.log(owners[0].name); owners.length");
        double count = result.Value.AsNumber();
        ScriptError error = engine.Evaluate("owners[1].name").Error!;
        string report = $"{error.Name}: {error.Message} at {error.Line}:{error.Column}";
        // README:end

        Assert.Equal(["Mara"], lines);
        Assert.Equal(1, count);
        Assert.Equal("TypeError: Cannot read properties of undefined (reading 'name') at 1:11", report);
    }
}
