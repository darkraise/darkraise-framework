namespace Darkraise.Testing;

/// <summary>Defines a named collection's options.</summary>
/// <param name="name">The collection's name.</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class CollectionDefinitionAttribute(string name) : Attribute
{
    /// <summary>The collection's name.</summary>
    public string Name { get; } = name;

    /// <summary>Whether the collection's tests run alone, with no other test at the same time.</summary>
    public bool DisableParallelization { get; set; }
}
