using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Metadata;

/// <summary>An index of a built entity type.</summary>
[Experimental("DRDATA001")]
internal sealed class RuntimeIndex(string name, IReadOnlyList<RuntimeProperty> properties, bool isUnique)
{
    public string Name { get; } = name;

    /// <summary>The indexed properties, in index order.</summary>
    public IReadOnlyList<RuntimeProperty> Properties { get; } = properties;

    public bool IsUnique { get; } = isUnique;
}
