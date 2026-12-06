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
    /// <see cref="EntityState.Detached"/>.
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

    private protected abstract object EntityObject { get; }

    private protected abstract RuntimeEntityType EntityType { get; }

    private protected abstract StateManager Manager { get; }

    private protected abstract EntityState GetState();

    private protected abstract void SetState(EntityState state);
}
