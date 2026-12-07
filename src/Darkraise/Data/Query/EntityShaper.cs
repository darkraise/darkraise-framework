using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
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
            CollectionProjection collection => new CollectionShaper<T>(collection),
            _ => throw new ArgumentOutOfRangeException(nameof(plan), plan.GetType().Name, "No shaper builds this projection."),
        };
    }

    private static QueryShaper<T> CreateEntity<T>(EntityProjection plan)
    {
        EntityFactory<T> factory = new(
            plan.Ordinals,
            plan.Optional,
            plan.Includes.Count == 0 ? null : Children(plan.Includes),
            plan.Occurrence
        );
        plan.Type.Accept(factory);
        return factory.Created!;
    }

    internal static IncludeChild[] Children(IReadOnlyList<IncludePlan> includes) =>
        [
            .. includes.Select(include => new IncludeChild(
                include,
                RowShaper(include.Target),
                include.Row is { } row ? RowShaper(row) : null,
                Children(include.Target.Includes)
            )),
        ];

    internal static IEntityRowShaper RowShaper(EntityProjection plan)
    {
        RowFactory factory = new(plan.Ordinals, plan.Optional);
        plan.Type.Accept(factory);
        return factory.Created!;
    }

    private sealed class RowFactory(int[] ordinals, bool optional) : IEntityTypeVisitor
    {
        public IEntityRowShaper? Created { get; private set; }

        public void Visit<
            [DynamicallyAccessedMembers(
                DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
            )]
                TEntity
        >(RuntimeEntityType<TEntity> type)
            where TEntity : class => Created = new EntityShaper<TEntity>(type, ordinals, optional);
    }

    private sealed class EntityFactory<T>(int[] ordinals, bool optional, IncludeChild[]? includes, int occurrence)
        : IEntityTypeVisitor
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
            EntityShaper<TEntity> entity = new(type, ordinals, optional);
            QueryShaper<TEntity> shaper = includes is null ? entity : new IncludeShaper<TEntity>(entity, includes, occurrence);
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
    private sealed class UpcastShaper<TEntity, T>(QueryShaper<TEntity> inner) : QueryShaper<T>, IGroupingShaper<T>
        where TEntity : class
    {
        public bool Groups => inner is IGroupingShaper<TEntity> { Groups: true };

        public override T Shape(RowReader reader, ShapingContext context) => (T)(object)inner.Shape(reader, context);

        public object Begin(RowReader reader, ShapingContext context, out T result)
        {
            object state = ((IGroupingShaper<TEntity>)inner).Begin(reader, context, out TEntity entity);
            result = (T)(object)entity;
            return state;
        }

        public bool Continue(RowReader reader, ShapingContext context, object state) =>
            ((IGroupingShaper<TEntity>)inner).Continue(reader, context, state);

        public T Complete(object state) => (T)(object)((IGroupingShaper<TEntity>)inner).Complete(state);
    }
}

/// <summary>
/// A shaper one of whose results may span consecutive rows: an entity with a collection include, or a result that holds a
/// collection.
/// </summary>
/// <typeparam name="T">The result type.</typeparam>
[Experimental("DRDATA001")]
internal interface IGroupingShaper<T>
{
    /// <summary>Whether a result spans rows; when false, <see cref="QueryShaper{T}.Shape"/> builds each from one row.</summary>
    bool Groups { get; }

    /// <summary>Starts a result at the reader's row.</summary>
    /// <param name="reader">The reader, on the result's first row.</param>
    /// <param name="context">The execution's shaping context.</param>
    /// <param name="result">The result when it is built at once; <c>default</c> when the shaper builds it in <see cref="Complete"/>.</param>
    /// <returns>What the result's following rows add to, for <see cref="Continue"/> and <see cref="Complete"/>.</returns>
    object Begin(RowReader reader, ShapingContext context, out T result);

    /// <summary>Adds the reader's row to the result <paramref name="state"/> holds.</summary>
    /// <returns>False, having read nothing but the result's identity, when the row starts another result.</returns>
    bool Continue(RowReader reader, ShapingContext context, object state);

    /// <summary>The result <paramref name="state"/> holds, once its last row has been added.</summary>
    T Complete(object state);
}

/// <summary>
/// The results of a query's rows, in order: one per row, or for a grouping shaper one per run of consecutive rows. A
/// result is complete when the next row starts another or the rows end, so the rows stream.
/// </summary>
/// <typeparam name="T">The result type.</typeparam>
[Experimental("DRDATA001")]
internal sealed class ElementReader<T>(RowReader reader, QueryShaper<T> shaper, ShapingContext context)
{
    private readonly IGroupingShaper<T>? grouping = shaper is IGroupingShaper<T> { Groups: true } groups ? groups : null;

    // Whether the reader is on a row that starts the next result, read while completing the previous one.
    private bool onRow;
    private bool ended;

    /// <summary>The last result read.</summary>
    public T Current { get; private set; } = default!;

    /// <summary>Reads the next result.</summary>
    /// <returns>False once the rows have ended.</returns>
    public async ValueTask<bool> MoveNextAsync(CancellationToken cancellationToken)
    {
        if (ended)
            return false;
        if (!onRow && !await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            ended = true;
            return false;
        }
        onRow = false;
        if (grouping is null)
        {
            Current = shaper.Shape(reader, context);
            return true;
        }

        object state = grouping.Begin(reader, context, out _);
        while (true)
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                ended = true;
                break;
            }
            if (!grouping.Continue(reader, context, state))
            {
                onRow = true;
                break;
            }
        }
        Current = grouping.Complete(state);
        return true;
    }
}

/// <summary>An entity shaper seen without its type argument, as the includes of another type reach it.</summary>
[Experimental("DRDATA001")]
internal interface IEntityRowShaper
{
    /// <summary>Whether the row holds no entity: an optional entity whose key is NULL.</summary>
    bool IsAbsent(RowReader reader);

    /// <summary>The entity of the row, shaped as <see cref="QueryShaper{T}.Shape"/> shapes it; null when absent.</summary>
    object? ShapeEntity(RowReader reader, ShapingContext context);

    /// <summary>The key of the row's entity, boxed, for comparison with another row's.</summary>
    object KeyOf(RowReader reader);
}

/// <summary>An included navigation's shapers: its target, the join row a skip navigation crosses, and its own includes.</summary>
[Experimental("DRDATA001")]
internal sealed class IncludeChild(IncludePlan plan, IEntityRowShaper target, IEntityRowShaper? row, IncludeChild[] children)
{
    public IncludePlan Plan { get; } = plan;

    public IEntityRowShaper Target { get; } = target;

    public IEntityRowShaper? Row { get; } = row;

    public IncludeChild[] Children { get; } = children;

    // Connects a target shaped without tracking to its owner, and the owner to the target through the inverse.
    public void Attach(object owner, object target)
    {
        IncludeNode node = Plan.Node;
        if (node.SkipNavigation is { } skip)
        {
            skip.Accessor.Add(owner, target);
            skip.Inverse?.Accessor.Add(target, owner);
            return;
        }
        RuntimeNavigation navigation = node.Navigation!;
        if (navigation.Accessor is CollectionAccessor collection)
            collection.Add(owner, target);
        else
            navigation.Accessor.Set(owner, target);
        switch (navigation.Inverse?.Accessor)
        {
            case CollectionAccessor inverse:
                inverse.Add(target, owner);
                break;
            case { } reference:
                reference.Set(target, owner);
                break;
        }
    }
}

/// <summary>
/// Shapes an entity with its included navigations (spec §3.7). Tracking, each entity is resolved by identity and tracked,
/// fix-up connects them, and each owner's loaded navigations are marked. Without tracking, the shaper connects the graph
/// itself: within one result an owner's collection holds each key once and a reference is one object, the inverse of an
/// included navigation is set, and a later result builds its own objects.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
[Experimental("DRDATA001")]
internal sealed class IncludeShaper<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TEntity
>(EntityShaper<TEntity> root, IncludeChild[] includes, int occurrence = -1) : QueryShaper<TEntity>, IGroupingShaper<TEntity>
    where TEntity : class
{
    /// <inheritdoc />
    public bool Groups { get; } = includes.Any(Collects);

    /// <inheritdoc />
    public override TEntity Shape(RowReader reader, ShapingContext context)
    {
        Begin(reader, context, out TEntity result);
        return result;
    }

    /// <inheritdoc />
    public object Begin(RowReader reader, ShapingContext context, out TEntity result)
    {
        result = root.Shape(reader, context);
        var graph = new Graph(result, result is null || !Groups ? null : KeyOf(reader));
        if (result is not null)
            Add(reader, context, graph, result, includes);
        return graph;
    }

    /// <inheritdoc />
    public bool Continue(RowReader reader, ShapingContext context, object state)
    {
        var graph = (Graph)state;
        if (graph.Root is null || root.IsAbsent(reader) || !graph.Key!.Equals(KeyOf(reader)))
            return false;
        Add(reader, context, graph, graph.Root, includes);
        return true;
    }

    /// <inheritdoc />
    public TEntity Complete(object state) => ((Graph)state).Root!;

    private static bool Collects(IncludeChild child) => child.Plan.Node.IsCollection || child.Children.Any(Collects);

    // The rows of one result: the root's key, and the occurrence's number when the query's joins repeat the root.
    private object KeyOf(RowReader reader) =>
        occurrence < 0 ? root.KeyOf(reader) : (root.KeyOf(reader), reader.GetInt64(occurrence));

    private static void Add(RowReader reader, ShapingContext context, Graph graph, object owner, IncludeChild[] children)
    {
        foreach (IncludeChild child in children)
        {
            if (context.Tracking)
            {
                if (context.Manager.Find(owner) is { } entry)
                    entry.Loaded[child.Plan.Slot] = true;
                if (child.Target.IsAbsent(reader))
                    continue;
                // The target is tracked before the join row that connects it to its owner.
                object tracked = child.Target.ShapeEntity(reader, context)!;
                child.Row?.ShapeEntity(reader, context);
                Add(reader, context, graph, tracked, child.Children);
                continue;
            }

            if (child.Target.IsAbsent(reader))
                continue;
            var seen = new Seen(owner, child, child.Target.KeyOf(reader));
            if (!graph.Shaped.TryGetValue(seen, out object? target))
            {
                target = child.Target.ShapeEntity(reader, context)!;
                graph.Shaped.Add(seen, target);
                child.Attach(owner, target);
            }
            Add(reader, context, graph, target, child.Children);
        }
    }

    // One result's root, its key when the result spans rows, and the entities shaped without tracking so far.
    private sealed class Graph(TEntity? root, object? key)
    {
        public TEntity? Root { get; } = root;

        public object? Key { get; } = key;

        private Dictionary<Seen, object>? shaped;

        public Dictionary<Seen, object> Shaped => shaped ??= [];
    }

    // An included entity by its owner instance (never the owner's own Equals), the navigation and the target's key.
    private readonly struct Seen(object owner, IncludeChild child, object key) : IEquatable<Seen>
    {
        private readonly object owner = owner;
        private readonly IncludeChild child = child;
        private readonly object key = key;

        public bool Equals(Seen other) =>
            ReferenceEquals(owner, other.owner) && ReferenceEquals(child, other.child) && key.Equals(other.key);

        public override bool Equals(object? obj) => obj is Seen other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(owner), child, key);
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
> : QueryShaper<TEntity>, IEntityRowShaper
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

    /// <inheritdoc />
    public bool IsAbsent(RowReader reader) => absentOrdinal >= 0 && reader.IsNull(absentOrdinal);

    /// <inheritdoc />
    public object? ShapeEntity(RowReader reader, ShapingContext context) => Shape(reader, context);

    /// <inheritdoc />
    public object KeyOf(RowReader reader) =>
        type.HasCompositeKey ? materializer.ReadCompositeKey(reader) : materializer.ReadKey(reader);
}
