using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Metadata.Builders;

/// <summary>Configures an entity type's primary key.</summary>
[Experimental("DRDATA001")]
public sealed class KeyBuilder
{
    private readonly KeyConfiguration configuration;

    internal KeyBuilder(KeyConfiguration configuration) => this.configuration = configuration;

    /// <summary>Names the key constraint; the default is <c>PK_&lt;table&gt;</c>.</summary>
    /// <param name="name">The constraint's name.</param>
    /// <returns>This builder.</returns>
    public KeyBuilder HasName(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        configuration.Name = name;
        return this;
    }
}
