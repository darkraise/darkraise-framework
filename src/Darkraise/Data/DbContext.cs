using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;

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
    private bool disposed;
    private DatabaseFacade? database;
    private ContextConnection? connection;

    /// <summary>Creates a context from its options. Nothing is read or built here.</summary>
    /// <param name="options">The options, built by <see cref="DbContextOptionsBuilder{TContext}"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    public DbContext(DbContextOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
    }

    internal DbContextOptions Options { get; }

    internal StateManager StateManager { get; } = new();

    internal ContextConnection Connection => connection ??= new ContextConnection(Options);

    /// <summary>The context's database side: its user transactions.</summary>
    public DatabaseFacade Database => database ??= new DatabaseFacade(this);

    internal void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(disposed, this);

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
        return StateManager.Entry(Set<TEntity>().GetEntityType(), entity);
    }

    /// <summary>Tracks <paramref name="entity"/> as Added, as <see cref="DbSet{TEntity}.Add"/>.</summary>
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

    /// <summary>Tracks <paramref name="entity"/> as Unchanged, as <see cref="DbSet{TEntity}.Attach"/>.</summary>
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

    /// <summary>Tracks <paramref name="entity"/> as Modified, as <see cref="DbSet{TEntity}.Update"/>.</summary>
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

    /// <summary>Marks <paramref name="entity"/> Deleted, as <see cref="DbSet{TEntity}.Remove"/>.</summary>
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
    /// <exception cref="InvalidOperationException">A key or generated property changed, or two tracked instances share a key.</exception>
    /// <exception cref="DatabaseException">The database refused the save; nothing of it was written.</exception>
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return SaveExecutor.SaveAsync(this, cancellationToken);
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
        ObjectDisposedException.ThrowIf(disposed, this);
        if (sets.TryGetValue(typeof(TEntity), out object? set))
            return (DbSet<TEntity>)set;
        DbSet<TEntity> created = new(this);
        sets.Add(typeof(TEntity), created);
        return created;
    }

    /// <summary>Marks the context disposed.</summary>
    public void Dispose()
    {
        disposed = true;
        GC.SuppressFinalize(this);
    }

    /// <summary>Marks the context disposed.</summary>
    /// <returns>A completed task.</returns>
    public ValueTask DisposeAsync()
    {
        disposed = true;
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Configures the model beyond what the sets, annotations and conventions say. It runs once per context type and
    /// provider, on the context whose first operation builds the model.
    /// </summary>
    /// <param name="modelBuilder">The builder of the model.</param>
    protected virtual void OnModelCreating(ModelBuilder modelBuilder) { }

    internal RuntimeModel GetModel()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return (built ??= ModelTable.GetOrBuild(this, Options)).Model;
    }

    internal StatementCache GetStatements()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return (built ??= ModelTable.GetOrBuild(this, Options)).Statements;
    }

    internal void CreateModel(ModelBuilder modelBuilder) => OnModelCreating(modelBuilder);

    // The types are found through the model's own per-type objects, never by generic code over a runtime Type (G1).
    private void TrackRange(IEnumerable<object> entities, TrackOperation operation)
    {
        ArgumentNullException.ThrowIfNull(entities);
        RuntimeModel model = GetModel();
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
