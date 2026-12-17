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
    private readonly List<RelationshipConfiguration> relationships = [];

    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
    public Type ClrType { get; } = clrType;

    public string? Table { get; set; }

    public string? Schema { get; set; }

    /// <summary>Whether a fluent call set <see cref="Schema"/>, null included.</summary>
    public bool SchemaSet { get; set; }

    /// <summary>The triggers <c>HasTrigger</c> declared on the table.</summary>
    public HashSet<string> Triggers { get; } = new(StringComparer.Ordinal);

    /// <summary>The configured key; a later <c>HasKey</c> replaces it.</summary>
    public KeyConfiguration? Key { get; set; }

    /// <summary>Whether <c>HasNoKey</c> was called.</summary>
    public bool Keyless { get; set; }

    /// <summary>Whether <c>ToView</c> was called, a null name included.</summary>
    public bool ViewSet { get; set; }

    public string? View { get; set; }

    public string? ViewSchema { get; set; }

    /// <summary>The configured properties, in the order first configured.</summary>
    public IReadOnlyList<PropertyConfiguration> Properties => properties;

    /// <summary>The configured indexes, in the order first configured.</summary>
    public IReadOnlyList<IndexConfiguration> Indexes => indexes;

    /// <summary>The relationships this type's builder started, in the order first configured.</summary>
    public IReadOnlyList<RelationshipConfiguration> Relationships => relationships;

    /// <summary>The names of the context's set properties of this type, in the order discovered.</summary>
    public IReadOnlyList<string> SetNames => setNames;

    public void AddSetName(string name) => setNames.Add(name);

    public PropertyConfiguration? FindProperty(string name)
    {
        foreach (PropertyConfiguration property in properties)
            if (string.Equals(property.Name, name, StringComparison.Ordinal))
                return property;
        return null;
    }

    public PropertyConfiguration GetOrAddProperty(string name)
    {
        if (FindProperty(name) is { } found)
            return found;
        PropertyConfiguration added = new(name);
        properties.Add(added);
        return added;
    }

    /// <summary>
    /// The relationship over this named navigation, added when there is none; a chain that names no navigation always
    /// adds one.
    /// </summary>
    public RelationshipConfiguration GetOrAddRelationship(string? navigationName, bool isCollection, Type inverseType)
    {
        if (navigationName is not null)
        {
            foreach (RelationshipConfiguration relationship in relationships)
                if (
                    string.Equals(relationship.NavigationName, navigationName, StringComparison.Ordinal)
                    && relationship.IsCollection == isCollection
                    && relationship.InverseType == inverseType
                )
                    return relationship;
        }
        RelationshipConfiguration added = new(ClrType, navigationName, isCollection, inverseType);
        relationships.Add(added);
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

    /// <summary>
    /// Creates the built entity type with one binder per source: a shadow binder for a shadow property (whose source is
    /// not read), the property's named binder when <c>Property</c> set one, else <see cref="ColumnBinders.Create{TEntity}"/>.
    /// </summary>
    public abstract RuntimeEntityType CreateEntityType(
        string table,
        string? schema,
        IReadOnlyList<RuntimeProperty> properties,
        RuntimeKey? key,
        IReadOnlyList<RuntimeIndex> indexes,
        IReadOnlyList<BinderSource> sources
    );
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
    where TEntity : class
{
    /// <inheritdoc/>
    public override RuntimeEntityType CreateEntityType(
        string table,
        string? schema,
        IReadOnlyList<RuntimeProperty> properties,
        RuntimeKey? key,
        IReadOnlyList<RuntimeIndex> indexes,
        IReadOnlyList<BinderSource> sources
    )
    {
        ColumnBinder<TEntity>[] binders = new ColumnBinder<TEntity>[sources.Count];
        for (int i = 0; i < binders.Length; i++)
        {
            if (properties[i].IsShadow)
            {
                binders[i] = ColumnBinders.Shadow<TEntity>(typeof(TEntity).Name, properties[i]);
                continue;
            }
            BinderSource source = sources[i];
            binders[i] =
                properties[i].IsRowVersion && source.PropertyType == typeof(uint) ? ColumnBinders.RowVersion<TEntity>(source)
                : FindProperty(source.PropertyName)?.NamedBinder is Func<BinderSource, ColumnBinder<TEntity>> named
                    ? named(source)
                : ColumnBinders.Create<TEntity>(source)
                    ?? throw new InvalidOperationException(
                        $"{source.EntityName}.{source.PropertyName}: the type {source.PropertyType.Name} has no binder."
                    );
        }
        return new RuntimeEntityType<TEntity>(table, schema, properties, key, indexes, binders, ViewSet, View, ViewSchema);
    }
}

/// <summary>The model's entity configurations, as the builders below <c>Darkraise.Data</c> reach them (G5).</summary>
[Experimental("DRDATA001")]
internal interface IModelConfiguration
{
    /// <summary>The configuration of <typeparamref name="TEntity"/>, added to the model when it has none.</summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    EntityConfiguration<TEntity> GetOrAdd<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >()
        where TEntity : class;
}
