using System.Diagnostics.CodeAnalysis;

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

    private protected abstract object EntityObject { get; }

    private protected abstract StateManager Manager { get; }

    private protected abstract EntityState GetState();

    private protected abstract void SetState(EntityState state);
}
