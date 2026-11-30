namespace Darkraise.Tests.Data.Guards;

// What a scan enforces: the root namespace it reads, the two outside namespaces the layer table knows, and the allow
// lists, each mapping a name to the reason it is excused.
internal sealed record GuardRules(
    string Root,
    string Logging,
    string DependencyInjection,
    IReadOnlyDictionary<string, string> CompileAllowed,
    IReadOnlyDictionary<string, string> InvokeAllowed,
    IReadOnlyDictionary<string, string> SuppressAllowed
)
{
    public static GuardRules Production { get; } =
        new(
            "Darkraise.Data",
            "Darkraise.Logging",
            "Darkraise.DependencyInjection",
            new Dictionary<string, string>
            {
                ["Darkraise.Data.Query.ParameterEvaluator"] = "evaluates query parameter values (spec §3.6)",
            },
            new Dictionary<string, string>(),
            new Dictionary<string, string>()
        );
}
