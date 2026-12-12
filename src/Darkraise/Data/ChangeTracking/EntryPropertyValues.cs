using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.ChangeTracking;

/// <summary>
/// A live view of a tracked entity's current values (the entity and its shadow values) or original values (its snapshot,
/// the current values for an Added entity). Each read and write enters the context's concurrency detector.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class EntryPropertyValues(StateManager manager, RuntimeEntityType type, object entity, bool original)
    : PropertyValues(type)
{
    private string Operation => original ? "EntityEntry.OriginalValues" : "EntityEntry.CurrentValues";

    private protected override object? Read(int property)
    {
        using ConcurrencyDetector.Scope scope = manager.Enter(Operation);
        InternalEntry entry = manager.Tracked(EntityType, entity, property);
        ScalarValue value =
            original && entry.Snapshot is { } snapshot ? snapshot[property] : manager.TrackerOf(EntityType).Get(entry, property);
        return ScalarBoxing.Box(value, EntityType.Properties[property].ClrType);
    }

    private protected override void Validate(int property, object? value)
    {
        using ConcurrencyDetector.Scope scope = manager.Enter(Operation);
        InternalEntry entry = manager.Tracked(EntityType, entity, property);
        if (original)
            _ = manager.CheckOriginalValue(entry, property, value);
        else
            manager.CheckKeyValue(entry, property, ScalarBoxing.ToScalar(value, EntityType.Properties[property], EntityType));
    }

    // The current view skips a property generated on add or update (decision 15): code that copies every property runs,
    // and the value the next save checks does not move.
    private protected override void Write(int property, object? value)
    {
        using ConcurrencyDetector.Scope scope = manager.Enter(Operation);
        InternalEntry entry = manager.Tracked(EntityType, entity, property);
        RuntimeProperty mapped = EntityType.Properties[property];
        if (original)
            manager.SetOriginalValue(entry, property, value);
        else if (mapped.Generated != ValueGeneration.OnAddOrUpdate)
            manager.SetCurrentValue(entry, property, ScalarBoxing.ToScalar(value, mapped, EntityType));
    }
}
