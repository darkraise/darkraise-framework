namespace Darkraise.Testing.Running;

/// <summary>Where a test is declared: the method a tool can find by name, and its place in the source.</summary>
/// <param name="Namespace">The namespace of the class that runs the test; empty for the global namespace.</param>
/// <param name="TypeName">The class's metadata name below its namespace, nested types joined with <c>+</c>.</param>
/// <param name="MethodName">The test method's name.</param>
/// <param name="ParameterTypes">The full names of the method's parameter types, in <see cref="System.Type.ToString"/> form.</param>
/// <param name="ReturnType">The full name of the method's return type, in <see cref="System.Type.ToString"/> form.</param>
/// <param name="FilePath">The path of the file that declares the method.</param>
/// <param name="Line">The 1-based line of the method's name.</param>
public sealed record TestSource(
    string Namespace,
    string TypeName,
    string MethodName,
    IReadOnlyList<string> ParameterTypes,
    string ReturnType,
    string FilePath,
    int Line
);
