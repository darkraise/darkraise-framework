using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Metadata.Builders;

/// <summary>What the model's fluent calls record for one entity type; names are checked against the mapped properties at the build.</summary>
[Experimental("DRDATA001")]
internal abstract class EntityConfiguration(
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        Type clrType
)
{
    private readonly List<PropertyConfiguration> properties = [];
    private readonly List<IndexConfiguration> indexes = [];
    private readonly List<string> setNames = [];

    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
    public Type ClrType { get; } = clrType;

    public string? Table { get; set; }

    public string? Schema { get; set; }

    /// <summary>The configured key; a later <c>HasKey</c> replaces it.</summary>
    public KeyConfiguration? Key { get; set; }

    /// <summary>The configured properties, in the order first configured.</summary>
    public IReadOnlyList<PropertyConfiguration> Properties => properties;

    /// <summary>The configured indexes, in the order first configured.</summary>
    public IReadOnlyList<IndexConfiguration> Indexes => indexes;

    /// <summary>The names of the context's set properties of this type, in the order discovered.</summary>
    public IReadOnlyList<string> SetNames => setNames;

    public void AddSetName(string name) => setNames.Add(name);

    public PropertyConfiguration GetOrAddProperty(string name)
    {
        foreach (PropertyConfiguration property in properties)
            if (string.Equals(property.Name, name, StringComparison.Ordinal))
                return property;
        PropertyConfiguration added = new(name);
        properties.Add(added);
        return added;
    }

    /// <summary>The index over exactly these properties in this order, added when there is none.</summary>
    public IndexConfiguration GetOrAddIndex(IReadOnlyList<string> propertyNames)
    {
        foreach (IndexConfiguration index in indexes)
            if (index.PropertyNames.SequenceEqual(propertyNames, StringComparer.Ordinal))
                return index;
        IndexConfiguration added = new([.. propertyNames]);
        indexes.Add(added);
        return added;
    }
}

/// <summary>The configuration of entity type <typeparamref name="TEntity"/>.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
[Experimental("DRDATA001")]
internal sealed class EntityConfiguration<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TEntity
>() : EntityConfiguration(typeof(TEntity))
    where TEntity : class;
