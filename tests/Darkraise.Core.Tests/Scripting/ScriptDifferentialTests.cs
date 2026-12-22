using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting;

// Every script of webview/scripts prints what Node prints for it (tools/webview/js_expected.mjs): `vm-*` for the
// language core, `lang-*` for the rest of the language, `builtin-*` for the built-ins. The prelude runs first, in the
// same engine; then the promise jobs, and a line for each rejection no handler took.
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
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Console = (_, text) => lines.AddRange(text.Split('\n')),
                UnhandledRejection = error => lines.Add($"uncaught: {Describe(error)}"),
                // Node runs the scripts with TZ=UTC.
                TimeZone = TimeZoneInfo.Utc,
                // What a script prints is compared here, not how long a busy machine takes to run it.
                Limits = new ScriptLimits { TaskTimeout = TimeSpan.FromSeconds(30) },
            }
        );
        foreach (string file in new[] { Prelude, name })
        {
            ScriptResult result = engine.Evaluate(File.ReadAllText(RepositoryFiles.Path($"{Folder}/{file}.js")));
            if (result.Error is { } error)
            {
                Assert.True(error.Kind == ScriptErrorKind.Exception, $"{file}.js: {error}");
                lines.Add($"uncaught: {Describe(error)}");
                break;
            }
        }
        Assert.True(engine.RunMicrotasks() is null, $"{name}.js: a promise job failed");

        var differences = new List<string>();
        for (int i = 0; i < Math.Max(expected.Length, lines.Count) && differences.Count < 10; i++)
        {
            string want = i < expected.Length ? expected[i] : "<nothing>";
            string got = i < lines.Count ? lines[i] : "<nothing>";
            if (want != got)
                differences.Add($"{name}.js line {i + 1}:\n  node:   {want}\n  engine: {got}");
        }
        Assert.True(differences.Count == 0, string.Join("\n", differences));
    }

    // As the harness in Node: an error's name, else the thrown value as a string.
    private static string Describe(ScriptError error) => error.Name.Length > 0 ? error.Name : error.Message;
}
