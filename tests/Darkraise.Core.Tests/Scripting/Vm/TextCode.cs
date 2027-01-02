using Darkraise.Scripting;

namespace Darkraise.Tests.Scripting.Vm;

// Engines whose scripts may make code from text.
internal static class TextCode
{
    public static ScriptEngine Engine(List<string>? lines = null, ScriptLimits? limits = null, Func<TimeSpan>? clock = null) =>
        new(
            new ScriptEngineOptions
            {
                Limits = limits ?? new ScriptLimits { TaskTimeout = TimeSpan.FromMinutes(1) },
                Clock = clock,
                Console = (_, text) => lines?.Add(text),
                CodeFromText = (_, _) => null,
            }
        );

    // What a sloppy function of this body gives: an object as JSON, anything else as String() writes it, or what it threw.
    public static string Result(string body)
    {
        ScriptResult result = Engine()
            .Evaluate(
                $$"""
                (function () {
                  var r;
                  try { r = (function () { {{body}} })() } catch (e) { r = e.name + ': ' + e.message }
                  return typeof r === 'object' && r ? JSON.stringify(r) : String(r);
                })()
                """
            );
        Assert.Null(result.Error);
        return result.Value.ToString();
    }
}
