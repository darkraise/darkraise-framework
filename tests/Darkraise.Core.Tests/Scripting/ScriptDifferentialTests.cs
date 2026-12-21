using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting;

// Every script of webview/scripts prints what Node prints for it (tools/webview/js_expected.mjs): `vm-*` for the
// language core, `lang-*` for the rest of the language, `builtin-*` for the built-ins. The prelude runs first, in the
// same engine.
[Trait("Category", "Webview")]
public sealed class ScriptDifferentialTests
{
    private const string Folder = "tests/assets/verification/webview/scripts";
    private const string Prelude = "prelude";

    public static TheoryData<string> Scripts =>
        [
            .. Directory
                .GetFiles(RepositoryFiles.Path(Folder), "*.js")
                .Select(path => Path.GetFileNameWithoutExtension(path))
                .Where(name => name != Prelude)
                .Order(StringComparer.Ordinal),
        ];

    [Theory]
    [MemberData(nameof(Scripts))]
    public void Prints_what_node_prints(string name)
    {
        string[] expected = File.ReadAllLines(RepositoryFiles.Path($"{Folder}/{name}.expected.txt"));

        var lines = new List<string>();
        var engine = new ScriptEngine(new ScriptEngineOptions { Console = (_, text) => lines.AddRange(text.Split('\n')) });
        foreach (string file in new[] { Prelude, name })
        {
            ScriptResult result = engine.Evaluate(File.ReadAllText(RepositoryFiles.Path($"{Folder}/{file}.js")));
            if (result.Error is { } error)
            {
                Assert.True(error.Kind == ScriptErrorKind.Exception, $"{file}.js: {error}");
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
