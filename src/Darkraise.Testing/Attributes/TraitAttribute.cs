namespace Darkraise.Testing;

/// <summary>A name and value pair a run can select tests by.</summary>
/// <param name="name">The trait's name.</param>
/// <param name="value">The trait's value.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class TraitAttribute(string name, string value) : Attribute, ITraitAttribute
{
    /// <summary>The trait's name.</summary>
    public string Name { get; } = name;

    /// <summary>The trait's value.</summary>
    public string Value { get; } = value;

    /// <inheritdoc />
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new(Name, Value)];
}
