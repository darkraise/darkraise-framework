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

    /// <summary>Calls <paramref name="visitor"/> with this entity type as its typed <c>RuntimeEntityType&lt;TEntity&gt;</c>.</summary>
    public abstract void Accept(IEntityTypeVisitor visitor);
}

/// <summary>Code that needs an entity type's type argument, reached from a <see cref="RuntimeEntityType"/> by <c>Accept</c>.</summary>
[Experimental("DRDATA001")]
internal interface IEntityTypeVisitor
{
    void Visit<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(RuntimeEntityType<TEntity> type)
        where TEntity : class;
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
        binderArray = [.. binders];
        keyIndexes = [.. key.Properties.Select(property => property.Index)];
    }

    private readonly ColumnBinder<TEntity>[] binderArray;
    private readonly int[] keyIndexes;

    /// <summary>One binder per property, at the property's index.</summary>
    public IReadOnlyList<ColumnBinder<TEntity>> Binders { get; }

    /// <summary>A new entity, from its public parameterless constructor.</summary>
    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Callers hold the entity type, not its type argument; keeping it an instance member keeps every per-entity operation on the entity type."
    )]
    public TEntity Create() => Activator.CreateInstance<TEntity>();

    /// <summary>The number of <see cref="ulong"/> words <see cref="Compare"/> writes: one bit per property.</summary>
    public int ChangeWords => (binderArray.Length + 63) / 64;

    /// <summary>Whether the key has more than one property.</summary>
    public bool HasCompositeKey => keyIndexes.Length > 1;

    /// <summary>Every property's value in property order, each byte array copied.</summary>
    /// <exception cref="InvalidOperationException">An enum stored as text holds a value with no member name.</exception>
    public ScalarValue[] Snapshot(TEntity entity)
    {
        ScalarValue[] values = new ScalarValue[binderArray.Length];
        for (int i = 0; i < values.Length; i++)
            values[i] = binderArray[i].Snapshot(entity);
        return values;
    }

    /// <summary>
    /// Clears <paramref name="changed"/>, then sets bit <c>i % 64</c> of word <c>i / 64</c> for each property <c>i</c>
    /// whose value differs from <paramref name="snapshot"/>; allocates nothing.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="snapshot"/> is not one value per property, or <paramref name="changed"/> is shorter than
    /// <see cref="ChangeWords"/>.
    /// </exception>
    public void Compare(TEntity entity, ScalarValue[] snapshot, Span<ulong> changed)
    {
        if (snapshot.Length != binderArray.Length)
            throw new ArgumentException($"{typeof(TEntity).Name}: the snapshot holds one value per property.", nameof(snapshot));
        if (changed.Length < ChangeWords)
            throw new ArgumentException($"{typeof(TEntity).Name}: {ChangeWords} change words are required.", nameof(changed));
        changed.Clear();
        for (int i = 0; i < binderArray.Length; i++)
        {
            if (!binderArray[i].Matches(entity, in snapshot[i]))
                changed[i >> 6] |= 1UL << (i & 63);
        }
    }

    /// <summary>The value of the single key property, a byte array copied.</summary>
    /// <exception cref="InvalidOperationException">The key is composite.</exception>
    public ScalarValue GetKey(TEntity entity)
    {
        if (HasCompositeKey)
            throw CompositeMismatch(composite: true);
        return binderArray[keyIndexes[0]].Snapshot(entity);
    }

    /// <summary>The key's values in key order, each byte array copied.</summary>
    /// <exception cref="InvalidOperationException">The key has one property.</exception>
    public CompositeKey GetCompositeKey(TEntity entity)
    {
        if (!HasCompositeKey)
            throw CompositeMismatch(composite: false);
        ScalarValue[] values = new ScalarValue[keyIndexes.Length];
        for (int i = 0; i < values.Length; i++)
            values[i] = binderArray[keyIndexes[i]].Snapshot(entity);
        return new CompositeKey(values);
    }

    public override void Accept(IEntityTypeVisitor visitor) => visitor.Visit(this);

    /// <summary>The property indexes of the key, in key order.</summary>
    internal ReadOnlySpan<int> KeyIndexes => keyIndexes;

    internal static InvalidOperationException CompositeMismatch(bool composite) =>
        new(
            composite
                ? $"The key of {typeof(TEntity).Name} is composite: read it as a CompositeKey."
                : $"The key of {typeof(TEntity).Name} has one property: read it as a ScalarValue."
        );
}
