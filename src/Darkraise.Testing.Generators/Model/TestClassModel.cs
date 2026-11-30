namespace Darkraise.Testing.Generators.Model;

internal enum Construction
{
    // The class cannot be constructed by the registry: only its static methods are cases.
    None,
    Parameterless,
    WithOutputHelper,
}

// FullName is the class's namespace, containing types and name joined by dots (the id prefix and the group);
// TypeName is the class as generated code names it, with global::.
internal sealed record TestClassModel(
    string FullName,
    string TypeName,
    Construction Construction,
    bool IsAsyncLifetime,
    bool IsAsyncDisposable,
    bool IsDisposable,
    EquatableArray<TestMethodModel> Methods
);
