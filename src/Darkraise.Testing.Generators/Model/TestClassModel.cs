namespace Darkraise.Testing.Generators.Model;

internal enum Construction
{
    // The class cannot be constructed by the registry: only its static methods are cases.
    None,
    Parameterless,
    WithOutputHelper,
    Injected,
}

// FullName is the class's namespace, containing types and name joined by dots (the id prefix and the group);
// TypeName is the class as generated code names it, with global::. Traits holds the creation expressions of the
// class's ITraitAttribute attributes; Collection is its [Collection] name. Diagnostics are the shapes the class or
// its methods have that the registry cannot run; a method with one is not in Methods.
internal sealed record TestClassModel(
    string FullName,
    string TypeName,
    string ConstructorArguments,
    EquatableArray<FixtureRequirement> RequiredFixtures,
    EquatableArray<string> ClassFixtures,
    EquatableArray<string> AssemblyFixtures,
    EquatableArray<string> Resources,
    bool IsAsyncLifetime,
    bool IsAsyncDisposable,
    bool IsDisposable,
    EquatableArray<string> Traits,
    string? Collection,
    EquatableArray<TestMethodModel> Methods,
    EquatableArray<DiagnosticModel> Diagnostics,
    EquatableArray<string> Registrations = default
);

internal sealed record FixtureRequirement(string Type, DiagnosticModel Missing);

internal sealed record CollectionDefinitionModel(string Name, bool DisableParallelization, EquatableArray<string> Fixtures);
