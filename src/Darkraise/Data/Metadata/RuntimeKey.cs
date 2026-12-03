using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Metadata;

/// <summary>The primary key of a built entity type.</summary>
[Experimental("DRDATA001")]
internal sealed class RuntimeKey(string name, IReadOnlyList<RuntimeProperty> properties)
{
    /// <summary>The key constraint's name.</summary>
    public string Name { get; } = name;

    /// <summary>The key's properties, in key order.</summary>
    public IReadOnlyList<RuntimeProperty> Properties { get; } = properties;
}
