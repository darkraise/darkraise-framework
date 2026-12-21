using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.Vm;

// Runs scripts in a fresh engine and reads what they printed through console.log, as the differential harness does:
// one line per call, and `uncaught: <name>` for an error that stopped the script.
internal static class Js
{
    public static string Output(string source, ScriptEngineOptions? options = null) => string.Join("\n", Lines(source, options));

    public static List<string> Lines(string source, ScriptEngineOptions? options = null)
    {
        var lines = new List<string>();
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Limits = options?.Limits ?? ScriptLimits.Default,
                Clock = options?.Clock,
                Console = (_, text) => lines.Add(text),
            }
        );
        ScriptResult result = engine.Evaluate(source);
        if (result.Error is { } error)
            lines.Add(error.Kind == ScriptErrorKind.Exception ? $"uncaught: {error.Name}" : $"{error.Kind}: {error}");
        return lines;
    }

    // The completion value of a script that must succeed, as String() shows a primitive.
    public static string Value(string source)
    {
        ScriptResult result = new ScriptEngine().Evaluate(source);
        Assert.True(result.Succeeded, $"{source}: {result.Error}");
        return result.Value.ToString();
    }

    public static ScriptError Error(string source, ScriptEngineOptions? options = null)
    {
        ScriptResult result = new ScriptEngine(options).Evaluate(source);
        Assert.True(result.Error is not null, $"{source} ran without an error");
        return result.Error!;
    }
}
