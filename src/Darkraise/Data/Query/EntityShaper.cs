using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.Query;

/// <summary>Builds one result of a query from the reader's current row.</summary>
/// <typeparam name="T">The result type.</typeparam>
[Experimental("DRDATA001")]
internal abstract class QueryShaper<T>
{
    /// <summary>Shapes the reader's current row.</summary>
    /// <param name="reader">The reader, on a row of the query's outermost select list.</param>
    /// <param name="context">The context's state manager and the execution's tracking and sensitivity.</param>
    /// <returns>The result.</returns>
    public abstract T Shape(RowReader reader, ShapingContext context);
}

/// <summary>What one execution's shapers share.</summary>
/// <param name="Manager">The context's state manager, which tracking shapers read and write.</param>
/// <param name="Tracking">Whether entities are tracked and resolved by identity (false under <c>AsNoTracking</c>).</param>
/// <param name="Sensitive">Whether a failure may quote a column's value (sensitive data logging).</param>
[Experimental("DRDATA001")]
internal readonly record struct ShapingContext(StateManager Manager, bool Tracking, bool Sensitive);

/// <summary>Creates the shaper of a projection plan.</summary>
[Experimental("DRDATA001")]
internal static class ShaperFactory
{
    /// <summary>The shaper that builds results of type <typeparamref name="T"/> as <paramref name="plan"/> says.</summary>
    /// <exception cref="InvalidOperationException">The plan's results are not assignable to <typeparamref name="T"/>.</exception>
    public static QueryShaper<T> Create<T>(ProjectionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan switch
        {
            EntityProjection entity => CreateEntity<T>(entity),
            ScalarProjection scalar => new ScalarShaper<T>(scalar, "the result"),
            NewProjection creation => new NewShaper<T>(
                creation,
                typedSetters: typeof(T) == creation.ResultType && !typeof(T).IsValueType
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(plan), plan.GetType().Name, "No shaper builds this projection."),
        };
    }

    private static QueryShaper<T> CreateEntity<T>(EntityProjection plan)
    {
        EntityFactory<T> factory = new(plan.Ordinals, plan.Optional);
        plan.Type.Accept(factory);
        return factory.Created!;
    }

    private sealed class EntityFactory<T>(int[] ordinals, bool optional) : IEntityTypeVisitor
    {
        public QueryShaper<T>? Created { get; private set; }

        public void Visit<
            [DynamicallyAccessedMembers(
                DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
            )]
                TEntity
        >(RuntimeEntityType<TEntity> type)
            where TEntity : class
        {
            EntityShaper<TEntity> shaper = new(type, ordinals, optional);
            if (shaper is QueryShaper<T> typed)
            {
                Created = typed;
                return;
            }
            if (!typeof(T).IsAssignableFrom(typeof(TEntity)))
                throw new InvalidOperationException($"A {typeof(TEntity).Name} cannot be shaped as a {typeof(T).Name}.");
            Created = new UpcastShaper<TEntity, T>(shaper);
        }
    }

    // An entity shaped where a base type is expected, an object-typed argument of a projection among them.
    private sealed class UpcastShaper<TEntity, T>(QueryShaper<TEntity> inner) : QueryShaper<T>
        where TEntity : class
    {
        public override T Shape(RowReader reader, ShapingContext context) => (T)(object)inner.Shape(reader, context);
    }
}

/// <summary>
/// Shapes an entity of type <typeparamref name="TEntity"/> from the columns at its projection's ordinals: when tracking,
/// a row whose key is already tracked returns that instance unchanged, and any other row is materialized and tracked as
/// Unchanged. A keyless type is never tracked. An optional entity, read through a LEFT JOIN, is null when its key is.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
[Experimental("DRDATA001")]
internal sealed class EntityShaper<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TEntity
> : QueryShaper<TEntity>
    where TEntity : class
{
    private readonly RuntimeEntityType<TEntity> type;
    private readonly EntityMaterializer<TEntity> materializer;
    private readonly bool tracks;
    private readonly int absentOrdinal = -1;

    /// <summary>A shaper reading the properties of <paramref name="type"/> from <paramref name="ordinals"/>, in model order.</summary>
    /// <param name="type">The entity type.</param>
    /// <param name="ordinals">The ordinal of each property, in model order.</param>
    /// <param name="optional">Whether a row whose first key column is NULL holds no entity.</param>
    public EntityShaper(RuntimeEntityType<TEntity> type, int[] ordinals, bool optional = false)
    {
        this.type = type;
        materializer = EntityMaterializer<TEntity>.ForOrdinals(type, ordinals);
        tracks = !type.IsKeyless;
        if (optional)
            absentOrdinal = ordinals[type.RequiredKey.Properties[0].Index];
    }

    /// <inheritdoc />
    public override TEntity Shape(RowReader reader, ShapingContext context)
    {
        if (absentOrdinal >= 0 && reader.IsNull(absentOrdinal))
            return null!;
        if (!context.Tracking || !tracks)
            return materializer.Materialize(reader, context.Sensitive);

        StateManager manager = context.Manager;
        TEntity? tracked;
        bool found = type.HasCompositeKey
            ? manager.TryGetTracked(type, materializer.ReadCompositeKey(reader), out tracked)
            : manager.TryGetTracked(type, materializer.ReadKey(reader), out tracked);
        if (found)
            return tracked!;

        MaterializedRow<TEntity> row = materializer.MaterializeRow(reader, context.Sensitive);
        manager.SetState(type, row.Entity, EntityState.Unchanged, row.Shadow);
        return row.Entity;
    }
}
