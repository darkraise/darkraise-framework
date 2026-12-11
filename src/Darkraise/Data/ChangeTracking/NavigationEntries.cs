using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.ChangeTracking;

/// <summary>
/// A navigation of a tracked entity: whether it has been loaded, and its explicit load. Get one from
/// <c>EntityEntry&lt;TEntity&gt;.Reference</c> or <c>Collection</c>.
/// </summary>
[Experimental("DRDATA001")]
public abstract class NavigationEntry
{
    private readonly StateManager manager;
    private readonly RuntimeEntityType type;
    private readonly int slot;

    private protected NavigationEntry(
        StateManager manager,
        RuntimeEntityType type,
        object entity,
        string name,
        NavigationAccessor accessor
    )
    {
        this.manager = manager;
        this.type = type;
        EntityObject = entity;
        Name = name;
        Accessor = accessor;
        slot = InternalEntry.LoadedSlot(type, name);
    }

    private protected string Name { get; }

    /// <summary>
    /// Whether the navigation holds every entity it refers to: set by a load, an <c>Include</c> or this setter. False for
    /// an entity the context does not track.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Set on an entity the context does not track, or another operation is in progress on the context.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    public bool IsLoaded
    {
        get
        {
            using ConcurrencyDetector.Scope scope = manager.Enter("NavigationEntry.IsLoaded");
            return manager.Find(EntityObject) is { } entry && entry.Loaded[slot];
        }
        set
        {
            using ConcurrencyDetector.Scope scope = manager.Enter("NavigationEntry.IsLoaded");
            Tracked().Loaded[slot] = value;
        }
    }

    private protected object EntityObject { get; }

    private protected NavigationAccessor Accessor { get; }

    /// <summary>
    /// Loads the entities the navigation refers to, unless <see cref="IsLoaded"/> is already true: they are tracked, the
    /// navigations of both sides are fixed up and <see cref="IsLoaded"/> is set. Sends nothing, and sets
    /// <see cref="IsLoaded"/>, when the value it loads by is unavailable: a null foreign key, or an added entity's key not
    /// generated yet. It runs as any query does: under the context's concurrency detector, its retries and its log.
    /// </summary>
    /// <param name="cancellationToken">Cancels the load.</param>
    /// <returns>A task that completes when the navigation is loaded.</returns>
    /// <exception cref="InvalidOperationException">
    /// The context does not track the entity, or another operation is in progress on the context.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    public Task LoadAsync(CancellationToken cancellationToken = default)
    {
        InternalEntry entry;
        using (manager.Enter(nameof(LoadAsync)))
        {
            entry = Tracked();
            if (entry.Loaded[slot])
                return Task.CompletedTask;
        }
        return Loader.LoadAsync(entry, Name, cancellationToken);
    }

    private protected IQueryable QueryCore()
    {
        InternalEntry entry;
        using (manager.Enter("Query"))
            entry = Tracked();
        return Loader.Query(entry, Name);
    }

    private INavigationLoader Loader =>
        manager.Loader ?? throw new InvalidOperationException("The entity's state manager belongs to no context.");

    private InternalEntry Tracked() =>
        manager.Find(EntityObject)
        ?? throw new InvalidOperationException(
            $"{type.DisplayName}.{Name} cannot be loaded: the context does not track the entity."
        );
}

/// <summary>A reference navigation of a tracked entity of type <typeparamref name="TEntity"/>.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TProperty">The navigation's target type.</typeparam>
[Experimental("DRDATA001")]
public sealed class ReferenceEntry<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TEntity,
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TProperty
> : NavigationEntry
    where TEntity : class
    where TProperty : class
{
    internal ReferenceEntry(StateManager manager, RuntimeEntityType type, TEntity entity, RuntimeNavigation navigation)
        : base(manager, type, entity, navigation.Name, navigation.Accessor) { }

    /// <summary>The entity the navigation holds; setting it sets the navigation, which the next change detection sees.</summary>
    public TProperty? CurrentValue
    {
        get => (TProperty?)Accessor.Get(EntityObject);
        set => Accessor.Set(EntityObject, value);
    }

    /// <summary>
    /// The query <see cref="NavigationEntry.LoadAsync"/> runs: the principal by the foreign key's value, or the dependent of
    /// a one-to-one through the navigation from the entity's key. It is not executed; it composes as any query.
    /// </summary>
    /// <returns>The query.</returns>
    /// <exception cref="InvalidOperationException">The context does not track the entity.</exception>
    public IQueryable<TProperty> Query() => (IQueryable<TProperty>)QueryCore();
}

/// <summary>A collection navigation of a tracked entity of type <typeparamref name="TEntity"/>.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TProperty">The type of the collection's entities.</typeparam>
[Experimental("DRDATA001")]
public sealed class CollectionEntry<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TEntity,
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TProperty
> : NavigationEntry
    where TEntity : class
    where TProperty : class
{
    internal CollectionEntry(
        StateManager manager,
        RuntimeEntityType type,
        TEntity entity,
        string name,
        CollectionAccessor accessor
    )
        : base(manager, type, entity, name, accessor) { }

    /// <summary>
    /// The collection object the navigation holds; setting it replaces the object, which the next change detection sees.
    /// </summary>
    public IEnumerable<TProperty>? CurrentValue
    {
        get => (IEnumerable<TProperty>?)Accessor.Get(EntityObject);
        set => Accessor.Set(EntityObject, value);
    }

    /// <summary>
    /// The query <see cref="NavigationEntry.LoadAsync"/> runs for the collection's entities: the navigation from the
    /// entity's key. It is not executed; it composes as any query.
    /// </summary>
    /// <returns>The query.</returns>
    /// <exception cref="InvalidOperationException">The context does not track the entity.</exception>
    public IQueryable<TProperty> Query() => (IQueryable<TProperty>)QueryCore();
}
