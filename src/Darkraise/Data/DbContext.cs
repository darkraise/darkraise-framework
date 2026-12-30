using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Query;
using Darkraise.Logging;

namespace Darkraise.Data;

/// <summary>
/// A session with one database: derive from it, expose the entity sets as properties and configure the model in
/// <see cref="OnModelCreating(ModelBuilder)"/>. Build the options it takes with <see cref="DbContextOptionsBuilder{TContext}"/>.
/// The model is built once per context type, on the first operation that needs it, and shared by every instance.
/// </summary>
[Experimental("DRDATA001")]
public class DbContext : IDisposable, IAsyncDisposable
{
    private readonly Dictionary<Type, object> sets = [];
    private BuiltModel? built;
    private int disposedFlag;
    private int released;
    private DatabaseFacade? database;
    private ContextConnection? connection;
    private ContextQueryProvider? queryProvider;
    private IExecutionStrategy? executionStrategy;

    /// <summary>Creates a context from its options. Nothing is read or built here.</summary>
    /// <param name="options">The options, built by <see cref="DbContextOptionsBuilder{TContext}"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    public DbContext(DbContextOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        StateManager.AfterSynchronousLeave = ReleaseIfLeftToUs;
        StateManager.SensitiveDataLogging = options.SensitiveDataLogging;
        StateManager.Loader = new NavigationLoader(this);
        StateManager.Reader = new EntryReader(this);
    }

    internal DbContextOptions Options { get; }

    internal StateManager StateManager { get; } = new();

    internal ContextConnection Connection => connection ??= new ContextConnection(this);

    /// <summary>The provider of every query over this context's sets.</summary>
    internal ContextQueryProvider QueryProvider => queryProvider ??= new ContextQueryProvider(this);

    /// <summary>The connection hold an open stream takes; an operation that needs I/O is refused while it is held.</summary>
    internal ConnectionHold Hold { get; } = new();

    /// <summary>The disposal <see cref="Dispose()"/> started without waiting, or null; tests await it.</summary>
    internal Task? BackgroundDisposal { get; private set; }

    internal bool IsDisposed => Volatile.Read(ref disposedFlag) != 0;

    // An operation or an open stream is in progress: disposal leaves the transaction to it (spec §3.4).
    private bool Busy => StateManager.Detector.IsHeld || Hold.IsHeld;

    /// <summary>The strategy of <see cref="DatabaseFacade.CreateExecutionStrategy"/>, built from the options on first use.</summary>
    internal IExecutionStrategy ExecutionStrategy =>
        executionStrategy ??= Options.Retry is { } retry
            ? new RetryingExecutionStrategy(
                this,
                retry,
                Options.RetryRandom ?? Random.Shared.NextDouble,
                Options.RetryDelay ?? Task.Delay
            )
            : NonRetryingExecutionStrategy.Instance;

    /// <summary>
    /// The strategy that retries a save or a find on its own: the retrying one outside a user transaction and outside a
    /// delegate of the strategy, where the transaction or the delegate is what runs again; otherwise null.
    /// </summary>
    internal RetryingExecutionStrategy? OperationRetries =>
        ExecutionStrategy is RetryingExecutionStrategy retrying && Connection.Transaction is null && !ExecutionAttempt.IsInside
            ? retrying
            : null;

    /// <summary>The context's database side: its user transactions and its execution strategy.</summary>
    public DatabaseFacade Database => database ??= new DatabaseFacade(this);

    internal void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(IsDisposed, this);

    /// <summary>
    /// Called by every asynchronous operation after it leaves the detector, and by a stream after it releases the hold:
    /// when the context was disposed meanwhile, the last holder disposes the transaction and returns its connection.
    /// </summary>
    internal ValueTask LeaveAsync() => IsDisposed && !Busy ? new ValueTask(ReleaseAsync()) : default;

    // A synchronous member does no I/O, so it starts the release without waiting, as Dispose() does.
    private void ReleaseIfLeftToUs()
    {
        if (IsDisposed && !Busy)
            BackgroundDisposal ??= ReleaseAsync();
    }

    /// <summary>
    /// The entry of <paramref name="entity"/>: its state, which can be read and set. An untracked entity's entry is
    /// <see cref="EntityState.Detached"/> and does not start tracking it.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The entity.</param>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="InvalidOperationException">The entity type is not in the model.</exception>
    public EntityEntry<TEntity> Entry<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(TEntity entity)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(entity);
        RuntimeEntityType<TEntity> type = Set<TEntity>().GetEntityType();
        using ConcurrencyDetector.Scope scope = StateManager.Enter(nameof(Entry));
        return StateManager.Entry(type, entity);
    }

    /// <summary>Tracks <paramref name="entity"/> and its graph as Added, as <see cref="DbSet{TEntity}.Add"/>.</summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The entity.</param>
    /// <returns>The entity's entry.</returns>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="InvalidOperationException">The entity type is not in the model, or another instance with the same key is tracked.</exception>
    public EntityEntry<TEntity> Add<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(TEntity entity)
        where TEntity : class => Set<TEntity>().Add(entity);

    /// <summary>Tracks <paramref name="entity"/> and its graph as Unchanged, as <see cref="DbSet{TEntity}.Attach"/>.</summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The entity.</param>
    /// <returns>The entity's entry.</returns>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="InvalidOperationException">The entity type is not in the model, another instance with the same key is tracked, or the key is not assigned.</exception>
    public EntityEntry<TEntity> Attach<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(TEntity entity)
        where TEntity : class => Set<TEntity>().Attach(entity);

    /// <summary>Tracks <paramref name="entity"/> and its graph as Modified, as <see cref="DbSet{TEntity}.Update"/>.</summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The entity.</param>
    /// <returns>The entity's entry.</returns>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="InvalidOperationException">The entity type is not in the model, or another instance with the same key is tracked.</exception>
    public EntityEntry<TEntity> Update<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(TEntity entity)
        where TEntity : class => Set<TEntity>().Update(entity);

    /// <summary>
    /// Marks <paramref name="entity"/> Deleted, attaching an untracked entity's graph first, as
    /// <see cref="DbSet{TEntity}.Remove"/>.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="entity">The entity.</param>
    /// <returns>The entity's entry.</returns>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="InvalidOperationException">The entity type is not in the model, another instance with the same key is tracked, or the key is not assigned.</exception>
    public EntityEntry<TEntity> Remove<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(TEntity entity)
        where TEntity : class => Set<TEntity>().Remove(entity);

    /// <summary>Finds the entity with the given key, as <see cref="DbSet{TEntity}.FindAsync(object?[])"/>.</summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="keyValues">The key's values in key order, each of its property's own type.</param>
    /// <returns>The entity, or null when no row has the key.</returns>
    /// <exception cref="ArgumentException">The values are not one of each key property's type, in key order.</exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="InvalidOperationException">The entity type is not in the model.</exception>
    public ValueTask<TEntity?> FindAsync<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(params object?[] keyValues)
        where TEntity : class => Set<TEntity>().FindAsync(keyValues);

    /// <summary>Finds the entity with the given key, as <see cref="DbSet{TEntity}.FindAsync(object?[], CancellationToken)"/>.</summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="keyValues">The key's values in key order, each of its property's own type.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The entity, or null when no row has the key.</returns>
    /// <exception cref="ArgumentException">The values are not one of each key property's type, in key order.</exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="InvalidOperationException">The entity type is not in the model.</exception>
    public ValueTask<TEntity?> FindAsync<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(object?[] keyValues, CancellationToken cancellationToken)
        where TEntity : class => Set<TEntity>().FindAsync(keyValues, cancellationToken);

    /// <summary>
    /// Adds each entity under the model's entity type of its runtime type, as <see cref="DbSet{TEntity}.Add"/>. Every
    /// entity's type is checked before any is tracked.
    /// </summary>
    /// <param name="entities">The entities.</param>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="InvalidOperationException">An entity's runtime type is not an entity type of the model.</exception>
    public void AddRange(params object[] entities) => TrackRange(entities, TrackOperation.Add);

    /// <summary>Adds each entity, as <see cref="AddRange(object[])"/>.</summary>
    /// <param name="entities">The entities.</param>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="InvalidOperationException">An entity's runtime type is not an entity type of the model.</exception>
    public void AddRange(IEnumerable<object> entities) => TrackRange(entities, TrackOperation.Add);

    /// <summary>
    /// Removes each entity under the model's entity type of its runtime type, as <see cref="DbSet{TEntity}.Remove"/>.
    /// Every entity's type is checked before any is tracked.
    /// </summary>
    /// <param name="entities">The entities.</param>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="InvalidOperationException">An entity's runtime type is not an entity type of the model.</exception>
    public void RemoveRange(params object[] entities) => TrackRange(entities, TrackOperation.Remove);

    /// <summary>Removes each entity, as <see cref="RemoveRange(object[])"/>.</summary>
    /// <param name="entities">The entities.</param>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="InvalidOperationException">An entity's runtime type is not an entity type of the model.</exception>
    public void RemoveRange(IEnumerable<object> entities) => TrackRange(entities, TrackOperation.Remove);

    /// <summary>
    /// Writes every tracked change to the database atomically: inserts, updates and deletes, in one command or in one
    /// transaction. Values the database generates are read back and set on the entities after the commit.
    /// </summary>
    /// <param name="cancellationToken">Cancels the save.</param>
    /// <returns>The number of rows written.</returns>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    /// <exception cref="InvalidOperationException">
    /// A key or generated property changed, two tracked instances share a key, another operation is in progress, or the
    /// open transaction is marked failed.
    /// </exception>
    /// <exception cref="DbUpdateConcurrencyException">
    /// A statement affected a row count other than one. Nothing was written, unless the message says the save committed:
    /// a one-statement save that affected more than one row, whose entry is detached.
    /// </exception>
    /// <exception cref="DbUpdateException">
    /// The save failed. Nothing was written and every entry keeps its state, unless
    /// <see cref="DatabaseException.OutcomeUnknown"/> is true, or the message says the save committed (inside a user
    /// transaction: that its statements were applied in the open transaction) and the entry at fault was detached.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// The token was cancelled; never wrapped. Nothing of the save is on the server unless its inner
    /// <see cref="DatabaseException"/> has <see cref="DatabaseException.OutcomeUnknown"/> true.
    /// </exception>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        return SaveAsync(cancellationToken);
    }

    private async Task<int> SaveAsync(CancellationToken cancellationToken)
    {
        ConcurrencyDetector.Scope scope = StateManager.EnterAsyncOperation(nameof(SaveChangesAsync));
        try
        {
            return OperationRetries is { } retrying
                ? await retrying
                    .RetryOperationAsync(token => SaveExecutor.SaveAsync(this, token), cancellationToken)
                    .ConfigureAwait(false)
                : await SaveExecutor.SaveAsync(this, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            scope.Dispose();
            await LeaveAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Returns the context's set of <typeparamref name="TEntity"/>, creating it on the first call.</summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <returns>The same set on every call.</returns>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    public DbSet<TEntity> Set<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >()
        where TEntity : class
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (sets.TryGetValue(typeof(TEntity), out object? set))
            return (DbSet<TEntity>)set;
        DbSet<TEntity> created = new(this);
        sets.Add(typeof(TEntity), created);
        return created;
    }

    /// <summary>
    /// Marks the context disposed and starts disposing an open transaction (a rollback) and returning its connection,
    /// without waiting: it does no I/O itself, and a failure there is logged at Warning through the context's logger, or
    /// not reported without one. While an operation or an open stream is in progress, that holder disposes them when it
    /// ends. Calling it again does nothing.
    /// </summary>
    public void Dispose()
    {
        if (MarkDisposed() && !Busy)
            BackgroundDisposal = ReleaseAsync();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Marks the context disposed, disposes an open transaction (a rollback) and returns its connection; a failure there
    /// is logged at Warning through the context's logger, or not reported without one, and never thrown. While an
    /// operation or an open stream is in progress, that holder disposes them when it ends. Calling it again does nothing.
    /// </summary>
    /// <returns>A task that completes when the transaction is disposed.</returns>
    public async ValueTask DisposeAsync()
    {
        if (MarkDisposed() && !Busy)
            await ReleaseAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    // Disposal enters neither guard (spec §3.4); the release runs once, whether the disposer or the last holder starts it.
    private bool MarkDisposed()
    {
        if (Interlocked.Exchange(ref disposedFlag, 1) != 0)
            return false;
        StateManager.MarkDisposed(this);
        if (Hold.IsHeld)
            Options.Logger?.Warning(StreamHoldsConnection(GetType().Name));
        return true;
    }

    /// <summary>The Warning W2 of a disposal that an open stream defers (plan C9): <paramref name="disposed"/> names what was disposed.</summary>
    internal static string StreamHoldsConnection(string disposed) =>
        $"{disposed} was disposed while a stream started by 'AsAsyncEnumerable' holds its connection; the connection "
        + "returns when the stream is disposed or reaches its end.";

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Disposal never throws; the transaction's own disposal returned its connection either way."
    )]
    private async Task ReleaseAsync()
    {
        if (Interlocked.Exchange(ref released, 1) != 0 || connection?.Transaction is not { } transaction)
            return;
        try
        {
            await transaction.DisposeOrThrowAsync().ConfigureAwait(false);
        }
        catch (Exception error)
        {
            Options.Logger?.Warning(
                $"Disposing {GetType().Name} rolled back its open transaction, and the rollback failed ({error.GetType().Name}); "
                    + "the connection was returned, and the database rolls back a transaction whose connection ends.",
                error
            );
        }
    }

    /// <summary>
    /// Configures the model beyond what the sets, annotations and conventions say. It runs once per context type and
    /// provider, on the context whose first operation builds the model.
    /// </summary>
    /// <param name="modelBuilder">The builder of the model.</param>
    protected virtual void OnModelCreating(ModelBuilder modelBuilder) { }

    /// <summary>
    /// What makes this instance's model differ from another instance's of the same context type and provider; null when
    /// nothing does. Instances whose variants are equal share one model, so a variant has value equality (a string, a
    /// tuple of strings) and never changes during the instance's life.
    /// </summary>
    // Internal: the job store, in this assembly, is the only context whose model depends on its instance, and a public
    // hook would add a type to the public surface that no outside consumer asks for.
    internal virtual object? ModelVariant => null;

    internal RuntimeModel GetModel()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        return (built ??= ModelTable.GetOrBuild(this, Options)).Model;
    }

    internal StatementCache GetStatements()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        return (built ??= ModelTable.GetOrBuild(this, Options)).Statements;
    }

    internal QueryCache GetQueries()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        return (built ??= ModelTable.GetOrBuild(this, Options)).Queries;
    }

    internal RowTypes GetRowTypes()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        return (built ??= ModelTable.GetOrBuild(this, Options)).RowTypes;
    }

    internal void CreateModel(ModelBuilder modelBuilder) => OnModelCreating(modelBuilder);

    // The types are found through the model's own per-type objects, never by generic code over a runtime Type (G1).
    private void TrackRange(IEnumerable<object> entities, TrackOperation operation)
    {
        ArgumentNullException.ThrowIfNull(entities);
        RuntimeModel model = GetModel();
        using ConcurrencyDetector.Scope scope = StateManager.Enter(
            operation == TrackOperation.Add ? nameof(AddRange) : nameof(RemoveRange)
        );
        List<(RuntimeEntityType Type, object Entity)> items = [];
        foreach (object entity in entities)
        {
            ArgumentNullException.ThrowIfNull(entity, nameof(entities));
            RuntimeEntityType type =
                model.FindEntityType(entity.GetType())
                ?? throw new InvalidOperationException(
                    $"{entity.GetType().FullName} is not an entity type of the model of {GetType().Name}, so no entity of "
                        + "the range was tracked. Track only instances of the model's entity types."
                );
            items.Add((type, entity));
        }

        foreach ((RuntimeEntityType type, object entity) in items)
            StateManager.Track(type, entity, operation);
    }
}
