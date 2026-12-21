using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting;

// The engine's differential scripts (webview/scripts/<name>.js) print what Node prints for them
// (tools/webview/js_expected.mjs): the prelude runs first, in the same engine.
internal static class DifferentialScript
{
    private const string Folder = "tests/assets/verification/webview/scripts";

    public static TheoryData<string> Named(string pattern) =>
        [
            .. Directory
                .GetFiles(RepositoryFiles.Path(Folder), pattern)
                .Select(path => Path.GetFileNameWithoutExtension(path))
                .Order(StringComparer.Ordinal),
        ];

    public static void PrintsWhatNodePrints(string name)
    {
        string prelude = File.ReadAllText(RepositoryFiles.Path($"{Folder}/prelude.js"));
        string script = File.ReadAllText(RepositoryFiles.Path($"{Folder}/{name}.js"));
        string[] expected = File.ReadAllLines(RepositoryFiles.Path($"{Folder}/{name}.expected.txt"));

        var lines = new List<string>();
        var engine = new ScriptEngine(new ScriptEngineOptions { Console = (_, text) => lines.Add(text) });
        foreach (string source in new[] { prelude, script })
        {
            ScriptResult result = engine.Evaluate(source);
            if (result.Error is { } error)
            {
                Assert.True(error.Kind == ScriptErrorKind.Exception, $"{name}.js: {error}");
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
