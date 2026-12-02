using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Metadata;

namespace Darkraise.Data;

/// <summary>The entities of type <typeparamref name="TEntity"/> in a context. Get one from <c>DbContext.Set&lt;TEntity&gt;()</c>.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
[Experimental("DRDATA001")]
public sealed class DbSet<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TEntity
> : ISetRegistration
    where TEntity : class
{
    private readonly DbContext context;

    internal DbSet(DbContext context) => this.context = context;

    void ISetRegistration.Register(ModelBuilder modelBuilder, string propertyName) => modelBuilder.AddSet<TEntity>(propertyName);

    /// <summary>Starts tracking <paramref name="entity"/> as Added, so the next save inserts it; EF Core's <c>Add</c>.</summary>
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
    /// EF Core's <c>Attach</c>.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The entity's entry.</returns>
    /// <exception cref="InvalidOperationException">Another instance with the same key is tracked, or the key is not assigned.</exception>
    public EntityEntry<TEntity> Attach(TEntity entity) => Track(entity, TrackOperation.Attach);

    /// <summary>
    /// Tracks <paramref name="entity"/> as Modified with every written property marked, or Added when its key is generated
    /// on add and not assigned; EF Core's <c>Update</c>.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The entity's entry.</returns>
    /// <exception cref="InvalidOperationException">Another instance with the same key is tracked.</exception>
    public EntityEntry<TEntity> Update(TEntity entity) => Track(entity, TrackOperation.Update);

    /// <summary>Marks <paramref name="entity"/> Deleted, or stops tracking it when it is Added; EF Core's <c>Remove</c>.</summary>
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

    private EntityEntry<TEntity> Track(TEntity entity, TrackOperation operation)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return context.StateManager.Track(GetEntityType(), entity, operation);
    }

    private void TrackRange(IEnumerable<TEntity> entities, TrackOperation operation)
    {
        ArgumentNullException.ThrowIfNull(entities);
        RuntimeEntityType<TEntity> type = GetEntityType();
        foreach (TEntity entity in entities)
            context.StateManager.Track(type, entity, operation);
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
