using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Metadata.Builders;

/// <summary>Configures an index of an entity type.</summary>
[Experimental("DRDATA001")]
public sealed class IndexBuilder
{
    private readonly IndexConfiguration configuration;

    internal IndexBuilder(IndexConfiguration configuration) => this.configuration = configuration;

    /// <summary>Sets whether the index is unique.</summary>
    /// <param name="unique">Whether no two rows may share the indexed values.</param>
    /// <returns>This builder.</returns>
    public IndexBuilder IsUnique(bool unique = true)
    {
        configuration.Unique = unique;
        return this;
    }

    /// <summary>Names the index; the default is <c>IX_&lt;table&gt;_&lt;column&gt;_…</c>.</summary>
    /// <param name="name">The index's name.</param>
    /// <returns>This builder.</returns>
    public IndexBuilder HasDatabaseName(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        configuration.Name = name;
        return this;
    }
}
