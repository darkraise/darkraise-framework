namespace Darkraise.Tests.Scripting.Vm;

// The language core's differential scripts (webview/scripts/vm-*.js) print what Node prints for them
// (tools/webview/js_expected.mjs): the prelude runs first, in the same engine.
[Trait("Category", "Webview")]
public sealed class VmScriptTests
{
    private const string Folder = "tests/assets/verification/webview/scripts";

    public static TheoryData<string> Scripts =>
        [
            .. Directory
                .GetFiles(RepositoryFiles.Path(Folder), "vm-*.js")
                .Select(path => Path.GetFileNameWithoutExtension(path))
                .Order(StringComparer.Ordinal),
        ];

    [Theory]
    [MemberData(nameof(Scripts))]
    public void Prints_what_node_prints(string name)
    {
        string prelude = File.ReadAllText(RepositoryFiles.Path($"{Folder}/prelude.js"));
        string script = File.ReadAllText(RepositoryFiles.Path($"{Folder}/{name}.js"));
        string[] expected = File.ReadAllLines(RepositoryFiles.Path($"{Folder}/{name}.expected.txt"));

        var lines = new List<string>();
        var engine = new Darkraise.Scripting.ScriptEngine(
            new Darkraise.Scripting.ScriptEngineOptions { Console = (_, text) => lines.Add(text) }
        );
        foreach (string source in new[] { prelude, script })
        {
            Darkraise.Scripting.ScriptResult result = engine.Evaluate(source);
            if (result.Error is { } error)
            {
                Assert.Equal(Darkraise.Scripting.ScriptErrorKind.Exception, error.Kind);
                lines.Add($"uncaught: {error.Name}");
                break;
            }
        }

        for (int i = 0; i < Math.Max(expected.Length, lines.Count); i++)
        {
            string want = i < expected.Length ? expected[i] : "<nothing>";
            string got = i < lines.Count ? lines[i] : "<nothing>";
            Assert.True(want == got, $"{name}.js line {i + 1}:\n  node:   {want}\n  engine: {got}");
        }
    }
}
