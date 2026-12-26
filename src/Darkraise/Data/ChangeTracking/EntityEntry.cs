using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.ChangeTracking;

/// <summary>An entity and the state its context tracks it in; get one from <c>DbContext.Entry</c>.</summary>
[Experimental("DRDATA001")]
public abstract class EntityEntry
{
    private protected EntityEntry() { }

    /// <summary>The entity.</summary>
    public object Entity => EntityObject;

    /// <summary>
    /// The entity's state. Reading it detects the entity's changes first; setting it changes the state as EF Core's
    /// <c>EntityEntry.State</c> does, and starts tracking a detached entity unless the state set is
    /// <see cref="EntityState.Detached"/>. Setting <see cref="EntityState.Unchanged"/> on an Unchanged or Modified entity
    /// discards its edits: its properties and its references to its principals go back to their original values.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The key is generated on add and not assigned and the state is not Added or Detached, another instance with the
    /// same key is tracked, or another operation is in progress on the context.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    public EntityState State
    {
        get
        {
            using ConcurrencyDetector.Scope scope = Manager.Enter("EntityEntry.State");
            return GetState();
        }
        set
        {
            using ConcurrencyDetector.Scope scope = Manager.Enter("EntityEntry.State");
            SetState(value);
        }
    }

    /// <summary>The property named <paramref name="propertyName"/>, a shadow property included, to read or set its value.</summary>
    /// <param name="propertyName">The property's name.</param>
    /// <returns>The property's entry.</returns>
    /// <exception cref="InvalidOperationException">The entity type has no property of that name.</exception>
    public PropertyEntry Property(string propertyName)
    {
        ArgumentNullException.ThrowIfNull(propertyName);
        RuntimeEntityType type = EntityType;
        for (int i = 0; i < type.Properties.Count; i++)
        {
            if (string.Equals(type.Properties[i].Name, propertyName, StringComparison.Ordinal))
                return new PropertyEntry(Manager, type, EntityObject, i);
        }
        throw new InvalidOperationException($"The entity type {type.DisplayName} has no property {propertyName}.");
    }

    /// <summary>
    /// The entity's current values, a live view: a read shows the value the entity holds now, and a write changes the
    /// entity as setting <see cref="PropertyEntry.CurrentValue"/> does, except that a property the database generates on
    /// add and update (the row version) is left as it is, so copying every property never moves the value the next save
    /// checks.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// On a read or write: the context does not track the entity, a key property is offered another value, or another
    /// operation is in progress.
    /// </exception>
    public PropertyValues CurrentValues => new EntryPropertyValues(Manager, EntityType, EntityObject, original: false);

    /// <summary>
    /// The entity's original values, a live view of the values the context believes the database holds (the current
    /// values for an Added entity). A write replaces the value the next save's concurrency check sends, as setting
    /// <see cref="PropertyEntry.OriginalValue"/> does: <c>OriginalValues.SetValues(databaseValues)</c> makes the next
    /// save check the row as it is now.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// On a read or write: the context does not track the entity, a key property is offered another value, the entity is
    /// Added (on a write), or another operation is in progress.
    /// </exception>
    public PropertyValues OriginalValues => new EntryPropertyValues(Manager, EntityType, EntityObject, original: true);

    /// <summary>
    /// Reads the entity's row by its key, as <c>FindAsync</c> selects one, and returns its values detached: the entity, its
    /// original values and its state are left as they are. EF Core's <c>GetDatabaseValuesAsync</c>.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The row's values, or null when no row has the entity's key.</returns>
    /// <exception cref="InvalidOperationException">
    /// The context does not track the entity, another operation is in progress, or a stream holds the connection.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    public async Task<PropertyValues?> GetDatabaseValuesAsync(CancellationToken cancellationToken = default)
    {
        InternalEntry entry = TrackedEntry(nameof(GetDatabaseValuesAsync));
        object?[]? values = await Reader
            .ReadAsync(entry, nameof(GetDatabaseValuesAsync), cancellationToken)
            .ConfigureAwait(false);
        return values is null ? null : new ArrayPropertyValues(EntityType, values);
    }

    /// <summary>
    /// Reads the entity's row by its key, as <c>FindAsync</c> selects one, and takes it as the entity's current and
    /// original values: the entry becomes Unchanged whatever its state, and navigations follow a foreign key the row
    /// changed. When no row has the key, the entity is detached, unless it is Added, which stays as it is. EF Core's
    /// <c>ReloadAsync</c>.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>A task that completes when the entry holds the row.</returns>
    /// <exception cref="InvalidOperationException">
    /// The context does not track the entity, another operation is in progress, or a stream holds the connection.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    public async Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        InternalEntry entry = TrackedEntry(nameof(ReloadAsync));
        object?[]? values = await Reader.ReadAsync(entry, nameof(ReloadAsync), cancellationToken).ConfigureAwait(false);
        using ConcurrencyDetector.Scope scope = Manager.Enter(nameof(ReloadAsync));
        entry = Manager.Tracked(EntityType, EntityObject, 0);
        if (values is not null)
            Manager.Reload(entry, values);
        else if (entry.State != EntityState.Added)
            Manager.Forget(entry);
    }

    private InternalEntry TrackedEntry(string operation)
    {
        using ConcurrencyDetector.Scope scope = Manager.Enter(operation);
        return Manager.Tracked(EntityType, EntityObject, 0);
    }

    private IEntryReader Reader =>
        Manager.Reader ?? throw new InvalidOperationException("The entity's state manager belongs to no context.");

    private protected abstract object EntityObject { get; }

    private protected abstract RuntimeEntityType EntityType { get; }

    private protected abstract StateManager Manager { get; }

    private protected abstract EntityState GetState();

    private protected abstract void SetState(EntityState state);
}
