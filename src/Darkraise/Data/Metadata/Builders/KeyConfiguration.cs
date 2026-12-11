using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Metadata.Builders;

/// <summary>The primary key a <see cref="KeyBuilder"/> configures.</summary>
[Experimental("DRDATA001")]
internal sealed class KeyConfiguration(IReadOnlyList<string> propertyNames)
{
    /// <summary>The key's properties, in key order.</summary>
    public IReadOnlyList<string> PropertyNames { get; } = propertyNames;

    /// <summary>The key constraint's name; null for the default.</summary>
    public string? Name { get; set; }
}
