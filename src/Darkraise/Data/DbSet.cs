using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Query;
using Darkraise.Data.Sql;

namespace Darkraise.Data;

/// <summary>
/// The entities of type <typeparamref name="TEntity"/> in a context, and the root of a query over them. Get one from
/// <c>DbContext.Set&lt;TEntity&gt;()</c>; execute a query with the asynchronous operators of
/// <see cref="DataQueryableExtensions"/>.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
[Experimental("DRDATA001")]
public sealed class DbSet<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TEntity
> : ISetRegistration, IQueryable<TEntity>
    where TEntity : class
{
    private readonly DbContext context;
    private readonly QueryRootExpression<TEntity> root;

    internal DbSet(DbContext context)
    {
        this.context = context;
        root = new() { Owner = new WeakReference<object>(context) };
    }

    void ISetRegistration.Register(ModelBuilder modelBuilder, string propertyName) => modelBuilder.AddSet<TEntity>(propertyName);

    Type IQueryable.ElementType => typeof(TEntity);

    Expression IQueryable.Expression => root;

    IQueryProvider IQueryable.Provider => context.QueryProvider;

    IEnumerator<TEntity> IEnumerable<TEntity>.GetEnumerator() => throw ContextQueryProvider.EnumerationRefused();

    IEnumerator IEnumerable.GetEnumerator() => throw ContextQueryProvider.EnumerationRefused();

    /// <summary>
    /// Starts tracking <paramref name="entity"/> as Added, so the next save inserts it; EF Core's <c>Add</c>. An untracked
    /// entity's graph is tracked with it: every untracked entity its navigations reach is Added too, a many-to-many pair
    /// gets an Added join row, and an entity already tracked keeps its state. When any of them fails, none is tracked.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The entity's entry.</returns>
    /// <exception cref="InvalidOperationException">Another instance with the same key is tracked.</exception>
    public EntityEntry<TEntity> Add(TEntity entity) => Track(entity, TrackOperation.Add);

    /// <summary>Adds each entity, as <see cref="Add"/>.</summary>
    /// <param name="entities">The entities.</param>
    public void AddRange(params TEntity[] entities) => TrackRange(entities, TrackOperation.Add);

    /// <summary>Adds each entity, as <see cref="Add"/>.</summary>
    /// <param name="entities">The entities.</param>
    public void AddRange(IEnumerable<TEntity> entities) => TrackRange(entities, TrackOperation.Add);

    /// <summary>
    /// Starts tracking <paramref name="entity"/> as Unchanged, or Added when its key is generated on add and not assigned;
    /// EF Core's <c>Attach</c>. An untracked entity's graph is tracked with it by the same rule, as <see cref="Add"/>
    /// describes; a many-to-many pair gets an Unchanged join row.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The entity's entry.</returns>
    /// <exception cref="InvalidOperationException">Another instance with the same key is tracked, or the key is not assigned.</exception>
    public EntityEntry<TEntity> Attach(TEntity entity) => Track(entity, TrackOperation.Attach);

    /// <summary>
    /// Tracks <paramref name="entity"/> as Modified with every written property marked, or Added when its key is generated
    /// on add and not assigned; EF Core's <c>Update</c>. An untracked entity's graph is tracked with it by the same rule, as
    /// <see cref="Add"/> describes; a many-to-many pair gets an Added join row, so a link that already exists fails the save.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The entity's entry.</returns>
    /// <exception cref="InvalidOperationException">Another instance with the same key is tracked.</exception>
    public EntityEntry<TEntity> Update(TEntity entity) => Track(entity, TrackOperation.Update);

    /// <summary>
    /// Marks <paramref name="entity"/> Deleted, or stops tracking it when it is Added; EF Core's <c>Remove</c>. An untracked
    /// entity's graph is first attached as <see cref="Attach"/> does, and then the entity alone is marked Deleted.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The entity's entry.</returns>
    /// <exception cref="InvalidOperationException">Another instance with the same key is tracked, or the key is not assigned.</exception>
    public EntityEntry<TEntity> Remove(TEntity entity) => Track(entity, TrackOperation.Remove);

    /// <summary>Removes each entity, as <see cref="Remove"/>.</summary>
    /// <param name="entities">The entities.</param>
    public void RemoveRange(params TEntity[] entities) => TrackRange(entities, TrackOperation.Remove);

    /// <summary>Removes each entity, as <see cref="Remove"/>.</summary>
    /// <param name="entities">The entities.</param>
    public void RemoveRange(IEnumerable<TEntity> entities) => TrackRange(entities, TrackOperation.Remove);

    /// <summary>
    /// Finds the entity with the given key: a tracked instance with that key is returned, whatever its state, with no I/O;
    /// otherwise the row is selected by key and tracked as Unchanged. EF Core's <c>FindAsync</c>.
    /// </summary>
    /// <param name="keyValues">The key's values in key order, each of its property's own type.</param>
    /// <returns>The entity, or null when no row has the key.</returns>
    /// <exception cref="ArgumentException">The values are not one of each key property's type, in key order.</exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    public ValueTask<TEntity?> FindAsync(params object?[] keyValues) => FindAsync(keyValues, CancellationToken.None);

    /// <summary>Finds the entity with the given key, as <see cref="FindAsync(object?[])"/>.</summary>
    /// <param name="keyValues">The key's values in key order, each of its property's own type.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The entity, or null when no row has the key.</returns>
    /// <exception cref="ArgumentException">The values are not one of each key property's type, in key order.</exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    public async ValueTask<TEntity?> FindAsync(object?[] keyValues, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keyValues);
        GetEntityType().ThrowIfKeyless();
        return await RunAsync(nameof(FindAsync), token => FindCoreAsync(keyValues, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The values of the row with <paramref name="entry"/>'s key, boxed in property order, or null when no row has it; read
    /// by <c>FindAsync</c>'s select by key and tracking nothing.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The context no longer tracks the entity, or another operation is in progress on the context.
    /// </exception>
    internal ValueTask<object?[]?> ReadValuesAsync(InternalEntry entry, string operation, CancellationToken cancellationToken) =>
        RunAsync(operation, token => ReadValuesCoreAsync(entry, operation, token), cancellationToken);

    // Under the concurrency detector and the context's retries, as every select by key runs.
    private async ValueTask<TResult> RunAsync<TResult>(
        string operation,
        Func<CancellationToken, ValueTask<TResult>> body,
        CancellationToken cancellationToken
    )
    {
        ConcurrencyDetector.Scope scope = context.StateManager.EnterAsyncOperation(operation);
        try
        {
            return context.OperationRetries is { } retrying
                ? await retrying.RetryOperationAsync(token => body(token).AsTask(), cancellationToken).ConfigureAwait(false)
                : await body(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            scope.Dispose();
            await context.LeaveAsync().ConfigureAwait(false);
        }
    }

    private async ValueTask<TEntity?> FindCoreAsync(object?[] keyValues, CancellationToken cancellationToken)
    {
        context.Connection.Transaction?.ThrowIfFailed();
        RuntimeEntityType<TEntity> type = GetEntityType();
        ScalarValue[] key = ConvertKey(type, keyValues);
        StateManager manager = context.StateManager;
        TEntity? tracked;
        bool found = type.HasCompositeKey
            ? manager.TryGetTracked(type, new CompositeKey(key), out tracked)
            : manager.TryGetTracked(type, key[0], out tracked);
        if (found)
            return tracked;

        (TEntity? entity, ScalarValue[]? shadow) = await SelectByKeyAsync(type, key, nameof(FindAsync), cancellationToken)
            .ConfigureAwait(false);
        if (entity is not null)
            manager.SetState(type, entity, EntityState.Unchanged, shadow);
        return entity;
    }

    private async ValueTask<object?[]?> ReadValuesCoreAsync(
        InternalEntry entry,
        string operation,
        CancellationToken cancellationToken
    )
    {
        context.Connection.Transaction?.ThrowIfFailed();
        RuntimeEntityType<TEntity> type = GetEntityType();
        StateManager manager = context.StateManager;
        InternalEntry current = manager.Tracked(type, entry.Entity, 0);
        EntityTracker tracker = manager.TrackerOf(type);
        ScalarValue[] key = new ScalarValue[type.RequiredKey.Properties.Count];
        for (int i = 0; i < key.Length; i++)
            key[i] = tracker.Get(current, i);

        (TEntity? row, ScalarValue[]? shadow) = await SelectByKeyAsync(type, key, operation, cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
            return null;
        ScalarValue[] values = type.Snapshot(row, shadow);
        object?[] boxed = new object?[values.Length];
        for (int i = 0; i < boxed.Length; i++)
            boxed[i] = ScalarBoxing.Box(values[i], type.Properties[i].ClrType);
        return boxed;
    }

    // The one select by key: the row with the key, materialized untracked, or nothing.
    private async ValueTask<(TEntity? Entity, ScalarValue[]? Shadow)> SelectByKeyAsync(
        RuntimeEntityType<TEntity> type,
        ScalarValue[] key,
        string operation,
        CancellationToken cancellationToken
    )
    {
        string sql = context.GetStatements().GetOrAdd(type, StatementForm.SelectByKey, [], () => SelectByKey(type));
        TEntity? entity = null;
        ScalarValue[]? shadow = null;
        try
        {
            DatabaseConnection connection = await context
                .Connection.RentAsync(operation, cancellationToken)
                .ConfigureAwait(false);
            try
            {
                DatabaseCommand command = connection.CreateCommand(sql);
                foreach (ScalarValue value in key)
                    value.WriteTo(command.Parameters);
                RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                        (entity, shadow) = EntityMaterializer<TEntity>
                            .For(type, reader)
                            .MaterializeRow(reader, context.Options.SensitiveDataLogging);
                }
            }
            finally
            {
                await context.Connection.ReturnAsync().ConfigureAwait(false);
            }
        }
        catch (DatabaseException error)
        {
            context.Connection.Log?.FailedOnce(error);
            // A select by key applies nothing, so a broken connection left nothing behind (spec §3.7).
            (bool transient, bool unknown) = SaveOutcome.Classify(SavePhase.Find, error);
            if (transient == error.IsTransient && unknown == error.OutcomeUnknown)
                throw;
            string message = $"{operation} of {type.DisplayName} failed: {error.Message}";
            throw error is DatabaseTimeoutException
                ? new DatabaseTimeoutException(message, transient, unknown, error)
                : new DatabaseConnectionException(message, transient, unknown, error);
        }
        return (entity, shadow);
    }

    private EntityEntry<TEntity> Track(TEntity entity, TrackOperation operation)
    {
        ArgumentNullException.ThrowIfNull(entity);
        RuntimeEntityType<TEntity> type = GetEntityType();
        using ConcurrencyDetector.Scope scope = context.StateManager.Enter(Name(operation, range: false));
        return context.StateManager.Track(type, entity, operation);
    }

    private void TrackRange(IEnumerable<TEntity> entities, TrackOperation operation)
    {
        ArgumentNullException.ThrowIfNull(entities);
        RuntimeEntityType<TEntity> type = GetEntityType();
        using ConcurrencyDetector.Scope scope = context.StateManager.Enter(Name(operation, range: true));
        foreach (TEntity entity in entities)
            context.StateManager.Track(type, entity, operation);
    }

    private static string Name(TrackOperation operation, bool range) =>
        (operation, range) switch
        {
            (TrackOperation.Add, false) => nameof(Add),
            (TrackOperation.Add, true) => nameof(AddRange),
            (TrackOperation.Attach, _) => nameof(Attach),
            (TrackOperation.Update, _) => nameof(Update),
            (_, false) => nameof(Remove),
            _ => nameof(RemoveRange),
        };

    // No message carries a key value.
    private static ScalarValue[] ConvertKey(RuntimeEntityType<TEntity> type, object?[] keyValues)
    {
        int count = type.RequiredKey.Properties.Count;
        ScalarValue[] key = new ScalarValue[count];
        bool valid = keyValues.Length == count;
        for (int i = 0; valid && i < count; i++)
            valid = type.Binders[i].TryConvertKey(keyValues[i], out key[i]);
        if (valid)
            return key;
        string properties = string.Join(", ", type.RequiredKey.Properties.Select(p => $"{p.Name}: {p.ClrType.Name}"));
        throw new ArgumentException(
            $"The key of {type.DisplayName} is ({properties}): FindAsync takes {count} value(s), each of its property's "
                + "own type, in key order.",
            nameof(keyValues)
        );
    }

    private string SelectByKey(RuntimeEntityType<TEntity> type)
    {
        SqlColumn[] columns =
        [
            .. type.Properties.Select(p => new SqlColumn(p.Column, p.StoreType, p.Kind) { Collation = p.Collation }),
        ];
        return context.Options.Provider!.Dialect.Generate(
            new SelectByKeyStatement(new SqlTable(type.Schema, type.Table), columns, columns[..type.RequiredKey.Properties.Count])
        );
    }

    internal RuntimeEntityType<TEntity> GetEntityType()
    {
        if (context.GetModel().FindEntityType(typeof(TEntity)) is RuntimeEntityType<TEntity> entityType)
            return entityType;
        string entity = typeof(TEntity).Name;
        string options = context.Options.ContextType.Name;
        throw new InvalidOperationException(
            $"The entity type {entity} is not in the model of {context.GetType().Name}, built from DbContextOptions<{options}>. "
                + $"Add a DbSet<{entity}> property to {options}, or call modelBuilder.Entity<{entity}>() in its OnModelCreating."
        );
    }
}
