using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Metadata;

/// <summary>An entity type of a built model.</summary>
[Experimental("DRDATA001")]
internal abstract class RuntimeEntityType
{
    private protected RuntimeEntityType(
        Type clrType,
        string table,
        string? schema,
        IReadOnlyList<RuntimeProperty> properties,
        RuntimeKey key,
        IReadOnlyList<RuntimeIndex> indexes
    )
    {
        ClrType = clrType;
        Table = table;
        Schema = schema;
        Properties = properties;
        Key = key;
        Indexes = indexes;
    }

    public Type ClrType { get; }

    public string Table { get; }

    public string? Schema { get; }

    /// <summary>The mapped properties: the key's in key order, then the rest ordinally by name.</summary>
    public IReadOnlyList<RuntimeProperty> Properties { get; }

    public RuntimeKey Key { get; }

    public IReadOnlyList<RuntimeIndex> Indexes { get; }
}

/// <summary>A built entity type with its typed binders.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
[Experimental("DRDATA001")]
internal sealed class RuntimeEntityType<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TEntity
> : RuntimeEntityType
    where TEntity : class
{
    /// <exception cref="ArgumentException">The binders do not match the properties one to one.</exception>
    public RuntimeEntityType(
        string table,
        string? schema,
        IReadOnlyList<RuntimeProperty> properties,
        RuntimeKey key,
        IReadOnlyList<RuntimeIndex> indexes,
        IReadOnlyList<ColumnBinder<TEntity>> binders
    )
        : base(typeof(TEntity), table, schema, properties, key, indexes)
    {
        if (binders.Count != properties.Count)
            throw new ArgumentException($"{typeof(TEntity).Name}: one binder per property is required.", nameof(binders));
        Binders = binders;
    }

    /// <summary>One binder per property, at the property's index.</summary>
    public IReadOnlyList<ColumnBinder<TEntity>> Binders { get; }

    /// <summary>A new entity, from its public parameterless constructor.</summary>
    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Callers hold the entity type, not its type argument; C7 makes it an instance member."
    )]
    public TEntity Create() => Activator.CreateInstance<TEntity>();
}
