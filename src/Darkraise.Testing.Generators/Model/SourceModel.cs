namespace Darkraise.Testing.Generators.Model;

// The values of a case's TestSource: type names are in System.Type.ToString() form, Line is 1-based.
internal sealed record SourceModel(
    string Namespace,
    string TypeName,
    string ReturnType,
    EquatableArray<string> ParameterTypes,
    string Path,
    int Line
);
