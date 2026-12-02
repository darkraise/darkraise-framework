namespace Darkraise.Testing;

/// <summary>Puts a test class in a named collection; the tests of one collection never run at the same time.</summary>
/// <param name="name">The collection's name.</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class CollectionAttribute(string name) : Attribute
{
    /// <summary>The collection's name.</summary>
    public string Name { get; } = name;
}
