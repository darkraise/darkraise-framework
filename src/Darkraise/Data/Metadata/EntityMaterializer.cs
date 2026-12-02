using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Metadata;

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
    private readonly bool[] required;
    private readonly int[] ordinals;

    private EntityMaterializer(RuntimeEntityType<TEntity> entityType, int[] ordinals)
    {
        this.entityType = entityType;
        this.ordinals = ordinals;
        binders = [.. entityType.Binders];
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
                throw Fault(properties[i], "the result has no column of that name.", exception);
            }
        }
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
    public TEntity Materialize(RowReader reader)
    {
        TEntity entity = entityType.Create();
        for (int i = 0; i < ordinals.Length; i++)
        {
            int ordinal = ordinals[i];
            try
            {
                if (required[i] && reader.IsNull(ordinal))
                    throw Fault(entityType.Properties[i], "the column holds NULL, and the property is not nullable.", null);
                binders[i].Read(reader, ordinal, entity);
            }
            catch (InvalidCastException exception)
            {
                throw Fault(
                    entityType.Properties[i],
                    "the reader cannot read the column's value as the property's type.",
                    exception
                );
            }
            catch (IndexOutOfRangeException exception)
            {
                throw Fault(entityType.Properties[i], "the reader has no such column.", exception);
            }
        }
        return entity;
    }

    // Names the entity, the property, the column and its store type, never a value (R5).
    private static InvalidOperationException Fault(RuntimeProperty property, string fault, Exception? inner) =>
        new($"{typeof(TEntity).Name}.{property.Name} (column {property.Column}, {property.StoreType}): {fault}", inner);
}
