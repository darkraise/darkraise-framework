using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;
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
}
