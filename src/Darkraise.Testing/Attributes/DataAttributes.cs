namespace Darkraise.Testing;

/// <summary>Read rows from a new parameterless instance of a data source.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class ClassDataAttribute(Type source) : Attribute
{
    /// <summary>The concrete source type.</summary>
    public Type Source { get; } = source;
}

/// <summary>Generate every combination of the parameters' values in declaration order.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class CombinatorialDataAttribute : Attribute;

/// <summary>Constant choices for a combinatorial parameter.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class ValuesAttribute(params object?[]? values) : Attribute
{
    /// <summary>The available choices.</summary>
    public IReadOnlyList<object?> Values { get; } = values ?? [null];
}

/// <summary>Reserve a process-local resource for the duration of each affected case.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class ResourceAttribute(string name) : Attribute
{
    /// <summary>Case-sensitive resource key.</summary>
    public string Name { get; } = name;
}
