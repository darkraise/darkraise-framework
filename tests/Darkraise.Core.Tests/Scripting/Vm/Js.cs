using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.Vm;

// Runs scripts in a fresh engine and reads what they printed through console.log, as the differential harness does:
// one line per call, and `uncaught: <name>` for an error that stopped the script.
internal static class Js
{
    // On a busy machine a script that is quick by itself can take the default second.
    private static readonly ScriptLimits Patient = new() { TaskTimeout = TimeSpan.FromMinutes(1) };

    // A fresh engine whose console adds to the lines.
    public static ScriptEngine Engine(List<string>? lines = null) =>
        new(new ScriptEngineOptions { Limits = Patient, Console = (_, text) => lines?.Add(text) });

    public static string Output(string source, ScriptEngineOptions? options = null) => string.Join("\n", Lines(source, options));

    public static List<string> Lines(string source, ScriptEngineOptions? options = null)
    {
        var lines = new List<string>();
        var engine = new ScriptEngine(
            new ScriptEngineOptions
            {
                Limits = options?.Limits ?? Patient,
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
        ScriptResult result = Engine().Evaluate(source);
        Assert.True(result.Succeeded, $"{source}: {result.Error}");
        return result.Value.ToString();
    }

    public static ScriptError Error(string source, ScriptEngineOptions? options = null)
    {
        ScriptResult result = (options is null ? Engine() : new ScriptEngine(options)).Evaluate(source);
        Assert.True(result.Error is not null, $"{source} ran without an error");
        return result.Error!;
    }
}
