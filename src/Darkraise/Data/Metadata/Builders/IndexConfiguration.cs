using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Metadata.Builders;

/// <summary>An index an <see cref="IndexBuilder"/> configures.</summary>
[Experimental("DRDATA001")]
internal sealed class IndexConfiguration(IReadOnlyList<string> propertyNames)
{
    /// <summary>The indexed properties, in index order.</summary>
    public IReadOnlyList<string> PropertyNames { get; } = propertyNames;

    /// <summary>Whether the index is unique; null when not configured.</summary>
    public bool? Unique { get; set; }

    /// <summary>The index's name; null for the default.</summary>
    public string? Name { get; set; }
}
