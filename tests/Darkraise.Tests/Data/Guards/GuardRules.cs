using System.Collections.ObjectModel;

namespace Darkraise.Tests.Data.Guards;

// What a scan enforces: the root namespace it reads, the two outside namespaces the layer table knows, and the allow
// lists, each mapping a name to the reason it is excused. The properties are the values another module changes, each
// defaulting to the data module's: the experimental diagnostic id a public type must carry (empty when nothing of the
// module, nor its assembly, may carry one), the names the scan
// reports its rules under (a rule id without an entry is reported as it is), the layer table, the namespaces below
// the root that hold no public type, and the framework types and namespaces the module may not reference, with the
// allow list that excuses one owner's reference to one of them ("<owner> -> <referenced type>").
internal sealed record GuardRules(
    string Root,
    string Logging,
    string DependencyInjection,
    IReadOnlyDictionary<string, string> CompileAllowed,
    IReadOnlyDictionary<string, string> InvokeAllowed,
    IReadOnlyDictionary<string, string> SuppressAllowed
)
{
    public string ExperimentalId { get; init; } = "DRDATA001";

    public IReadOnlyDictionary<string, string> RuleNames { get; init; } = ReadOnlyDictionary<string, string>.Empty;

    public ILayerTable Layers { get; init; } = LayerTable.Data;

    public IReadOnlyList<string> NoPublicTypeNamespaces { get; init; } = [];

    public IReadOnlyList<string> ForbiddenFrameworkTypes { get; init; } = [];

    public IReadOnlyList<string> ForbiddenFrameworkNamespaces { get; init; } = [];

    public IReadOnlyDictionary<string, string> FrameworkAllowed { get; init; } = ReadOnlyDictionary<string, string>.Empty;

    public static GuardRules Production { get; } =
        new(
            "Darkraise.Data",
            "Darkraise.Logging",
            "Darkraise.DependencyInjection",
            new Dictionary<string, string>
            {
                ["Darkraise.Data.Query.ParameterEvaluator"] = "evaluates query parameter values (spec §3.6)",
            },
            new Dictionary<string, string>
            {
                ["Darkraise.Data.SetDiscovery"] =
                    "reads each DbSet property once per model built (spec §3.5, entity model spec §3.7)",
                ["Darkraise.Data.Query.InvokerBinding"] =
                    "sets nested initializer properties and nullable enum properties of query projections (spec §3.7)",
                ["Darkraise.Data.Query.NewShaper`1"] =
                    "builds record, constructor, anonymous and initializer projections through the constructor the query tree names (spec §3.7)",
            },
            new Dictionary<string, string>()
        );
}
