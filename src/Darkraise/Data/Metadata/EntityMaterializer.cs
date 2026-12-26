using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Metadata;

/// <summary>A materialized entity with the values of its shadow properties.</summary>
/// <param name="Entity">The entity.</param>
/// <param name="Shadow">One value per shadow property, at its shadow index; empty for a type with none.</param>
[Experimental("DRDATA001")]
internal readonly record struct MaterializedRow<TEntity>(TEntity Entity, ScalarValue[] Shadow)
    where TEntity : class;

/// <summary>Creates entities of one type from the rows of one result, each column's ordinal looked up once.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
[Experimental("DRDATA001")]
internal sealed class EntityMaterializer<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TEntity
>
    where TEntity : class
{
    private readonly RuntimeEntityType<TEntity> entityType;
    private readonly ColumnBinder<TEntity>[] binders;
    private readonly ShadowBinder<TEntity>?[] shadowBinders;
    private readonly bool[] required;
    private readonly int[] ordinals;

    private EntityMaterializer(RuntimeEntityType<TEntity> entityType, int[] ordinals)
    {
        this.entityType = entityType;
        this.ordinals = ordinals;
        binders = [.. entityType.Binders];
        shadowBinders = [.. binders.Select(binder => binder as ShadowBinder<TEntity>)];
        required = [.. entityType.Properties.Select(property => !property.IsNullable)];
    }

    /// <summary>Maps each property of <paramref name="entityType"/> to its column in the reader's current result.</summary>
    /// <param name="entityType">The entity type the rows hold.</param>
    /// <param name="reader">The reader, positioned on the result to read.</param>
    /// <returns>A materializer for the rows of that result.</returns>
    /// <exception cref="InvalidOperationException">The result has no column of a mapped property.</exception>
    public static EntityMaterializer<TEntity> For(RuntimeEntityType<TEntity> entityType, RowReader reader)
    {
        IReadOnlyList<RuntimeProperty> properties = entityType.Properties;
        int[] ordinals = new int[properties.Count];
        for (int i = 0; i < ordinals.Length; i++)
        {
            try
            {
                ordinals[i] = reader.GetOrdinal(properties[i].Column);
            }
            catch (IndexOutOfRangeException exception)
            {
                throw Fault(entityType, properties[i], "the result has no column of that name.", exception);
            }
        }
        return new EntityMaterializer<TEntity>(entityType, ordinals);
    }

    /// <summary>Reads each property of <paramref name="entityType"/> from the column at its ordinal, never by name.</summary>
    /// <param name="entityType">The entity type the rows hold.</param>
    /// <param name="ordinals">One column ordinal per mapped property, in model order.</param>
    /// <returns>A materializer for rows of that shape.</returns>
    /// <exception cref="ArgumentException">The ordinals do not number one per mapped property.</exception>
    public static EntityMaterializer<TEntity> ForOrdinals(RuntimeEntityType<TEntity> entityType, int[] ordinals)
    {
        ArgumentNullException.ThrowIfNull(entityType);
        ArgumentNullException.ThrowIfNull(ordinals);
        if (ordinals.Length != entityType.Properties.Count)
            throw new ArgumentException(
                $"{typeof(TEntity).Name} maps {entityType.Properties.Count} properties; {ordinals.Length} ordinals were given.",
                nameof(ordinals)
            );
        return new EntityMaterializer<TEntity>(entityType, ordinals);
    }

    /// <summary>Creates an entity from the reader's current row.</summary>
    /// <param name="reader">The reader the materializer was made for, on a row.</param>
    /// <returns>The entity.</returns>
    /// <exception cref="InvalidOperationException">
    /// A column holds NULL for a property the model holds as not nullable, or the reader cannot read a column as its
    /// property's type.
    /// </exception>
    /// <exception cref="DatabaseException">The reader's own failure, unchanged.</exception>
    /// <param name="sensitive">Whether a binder's failure may quote the column's value (sensitive data logging).</param>
    public TEntity Materialize(RowReader reader, bool sensitive = false)
    {
        TEntity entity = entityType.Create();
        Fill(reader, entity, null, sensitive);
        return entity;
    }

    /// <summary>Creates an entity from the reader's current row, with the values of its shadow columns.</summary>
    /// <param name="reader">The reader the materializer was made for, on a row.</param>
    /// <param name="sensitive">Whether a binder's failure may quote the column's value (sensitive data logging).</param>
    /// <returns>The entity and its shadow values.</returns>
    /// <exception cref="InvalidOperationException">
    /// A column holds NULL for a property the model holds as not nullable, or the reader cannot read a column as its
    /// property's type.
    /// </exception>
    /// <exception cref="DatabaseException">The reader's own failure, unchanged.</exception>
    public MaterializedRow<TEntity> MaterializeRow(RowReader reader, bool sensitive = false)
    {
        TEntity entity = entityType.Create();
        ScalarValue[] shadow = entityType.CreateShadow();
        Fill(reader, entity, shadow, sensitive);
        return new MaterializedRow<TEntity>(entity, shadow);
    }

    // A null shadow skips the shadow columns: Materialize has nowhere to keep their values.
    private void Fill(RowReader reader, TEntity entity, ScalarValue[]? shadow, bool sensitive)
    {
        for (int i = 0; i < ordinals.Length; i++)
        {
            ShadowBinder<TEntity>? shadowBinder = shadowBinders[i];
            if (shadowBinder is not null && shadow is null)
                continue;
            int ordinal = ordinals[i];
            try
            {
                CheckNull(reader, i, ordinal);
                if (shadowBinder is not null)
                    shadowBinder.Read(reader, ordinal, shadow!);
                else
                    binders[i].Read(reader, ordinal, entity);
            }
            catch (Exception exception) when (exception is InvalidCastException or IndexOutOfRangeException)
            {
                throw ReaderFault(i, exception, setterRan: true);
            }
            catch (InvalidOperationException exception) when (sensitive && TryReadText(reader, i, ordinal, out string? text))
            {
                throw new InvalidOperationException($"{exception.Message} The column holds {text}.", exception);
            }
        }
    }

    /// <summary>The single key of the reader's current row, equal to the key of an entity holding the same values.</summary>
    /// <param name="reader">The reader the materializer was made for, on a row.</param>
    /// <returns>The key.</returns>
    /// <exception cref="InvalidOperationException">
    /// The key is composite, a key column holds NULL, or the reader cannot read it as its property's type.
    /// </exception>
    /// <exception cref="DatabaseException">The reader's own failure, unchanged.</exception>
    public ScalarValue ReadKey(RowReader reader)
    {
        if (entityType.HasCompositeKey)
            throw RuntimeEntityType<TEntity>.CompositeMismatch(composite: true);
        return ReadValue(reader, entityType.KeyIndexes[0]);
    }

    /// <summary>The composite key of the reader's current row, in key order.</summary>
    /// <param name="reader">The reader the materializer was made for, on a row.</param>
    /// <returns>The key.</returns>
    /// <exception cref="InvalidOperationException">
    /// The key has one property, a key column holds NULL, or the reader cannot read it as its property's type.
    /// </exception>
    /// <exception cref="DatabaseException">The reader's own failure, unchanged.</exception>
    public CompositeKey ReadCompositeKey(RowReader reader)
    {
        if (!entityType.HasCompositeKey)
            throw RuntimeEntityType<TEntity>.CompositeMismatch(composite: false);
        ReadOnlySpan<int> keyIndexes = entityType.KeyIndexes;
        ScalarValue[] values = new ScalarValue[keyIndexes.Length];
        for (int i = 0; i < values.Length; i++)
            values[i] = ReadValue(reader, keyIndexes[i]);
        return new CompositeKey(values);
    }

    private ScalarValue ReadValue(RowReader reader, int index)
    {
        int ordinal = ordinals[index];
        try
        {
            CheckNull(reader, index, ordinal);
            return binders[index].ReadValue(reader, ordinal);
        }
        catch (Exception exception) when (exception is InvalidCastException or IndexOutOfRangeException)
        {
            throw ReaderFault(index, exception, setterRan: false);
        }
    }

    // The raw value a binder refused (an out-of-range or unnamed enum, an unknown name), read again by the property's kind.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A value that cannot be read again leaves the binder's own message unchanged."
    )]
    private bool TryReadText(RowReader reader, int index, int ordinal, [NotNullWhen(true)] out string? text)
    {
        try
        {
            text = reader.IsNull(ordinal)
                ? null
                : ScalarValue.Read(reader, ordinal, entityType.Properties[index].Kind).ToInvariantText();
        }
        catch (Exception)
        {
            text = null;
        }
        return text is not null;
    }

    private void CheckNull(RowReader reader, int index, int ordinal)
    {
        if (required[index] && reader.IsNull(ordinal))
            throw Fault(
                entityType,
                entityType.Properties[index],
                "the column holds NULL, and the property is not nullable.",
                null
            );
    }

    // A binder reads and sets in one call, so on the materializing path the exception may be the setter's own.
    private InvalidOperationException ReaderFault(int index, Exception exception, bool setterRan) =>
        Fault(
            entityType,
            entityType.Properties[index],
            (
                exception is InvalidCastException
                    ? "the reader cannot read the column's value as the property's type"
                    : "the reader has no such column"
            ) + (setterRan ? ", or the property's setter threw." : "."),
            exception
        );

    // Names the entity, the property, the column and its store type, never a value.
    private static InvalidOperationException Fault(
        RuntimeEntityType<TEntity> entityType,
        RuntimeProperty property,
        string fault,
        Exception? inner
    ) => new($"{entityType.DisplayName}.{property.Name} (column {property.Column}, {property.StoreType}): {fault}", inner);
}
