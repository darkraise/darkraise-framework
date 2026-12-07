using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.ChangeTracking;

/// <summary>
/// A property of a tracked entity, a shadow property included: its current and original values and whether it is marked
/// to write. Get one from <c>EntityEntry.Property</c>.
/// </summary>
[Experimental("DRDATA001")]
public sealed class PropertyEntry
{
    private readonly StateManager manager;
    private readonly RuntimeEntityType type;
    private readonly object entity;
    private readonly int index;

    internal PropertyEntry(StateManager manager, RuntimeEntityType type, object entity, int index)
    {
        this.manager = manager;
        this.type = type;
        this.entity = entity;
        this.index = index;
    }

    /// <summary>
    /// The property's value. Setting it detects the entity's changes, so a changed value is marked to write and a changed
    /// foreign key fixes up the navigations.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The context does not track the entity, the property is part of the key, or another operation is in progress.
    /// </exception>
    /// <exception cref="ArgumentException">The value set is not of the property's type, or is null for a property that cannot hold it.</exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    public object? CurrentValue
    {
        get
        {
            using ConcurrencyDetector.Scope scope = manager.Enter("PropertyEntry.CurrentValue");
            return ScalarBoxing.Box(manager.TrackerOf(type).Get(Tracked(), index), Property.ClrType);
        }
        set
        {
            using ConcurrencyDetector.Scope scope = manager.Enter("PropertyEntry.CurrentValue");
            InternalEntry entry = Tracked();
            manager.SetCurrentValue(entry, index, ScalarBoxing.ToScalar(value, Property, type));
        }
    }

    /// <summary>
    /// The value the context believes the database holds: the current value for an added entity. Setting it replaces the
    /// value the next save's concurrency check sends, and an Unchanged entity whose current value now differs is Modified
    /// at the next change detection; for a property the database generates on add and update it sets the current value
    /// too.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The context does not track the entity, the entity is Added (on set), the property is part of the key and the value
    /// set differs, or another operation is in progress.
    /// </exception>
    /// <exception cref="ArgumentException">The value set is not of the property's type, or is null for a property that cannot hold it.</exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    public object? OriginalValue
    {
        get
        {
            using ConcurrencyDetector.Scope scope = manager.Enter("PropertyEntry.OriginalValue");
            InternalEntry entry = Tracked();
            ScalarValue value = entry.Snapshot is { } snapshot ? snapshot[index] : manager.TrackerOf(type).Get(entry, index);
            return ScalarBoxing.Box(value, Property.ClrType);
        }
        set
        {
            using ConcurrencyDetector.Scope scope = manager.Enter("PropertyEntry.OriginalValue");
            manager.SetOriginalValue(Tracked(), index, value);
        }
    }

    /// <summary>Whether the next save writes the property: true only for a Modified entity. Reading it detects the entity's changes.</summary>
    /// <exception cref="InvalidOperationException">The context does not track the entity, or another operation is in progress.</exception>
    /// <exception cref="ObjectDisposedException">The context is disposed.</exception>
    public bool IsModified
    {
        get
        {
            using ConcurrencyDetector.Scope scope = manager.Enter("PropertyEntry.IsModified");
            InternalEntry entry = Tracked();
            manager.DetectChanges(entry);
            return entry.State == EntityState.Modified && (entry.ToWrite[index >> 6] & (1UL << (index & 63))) != 0;
        }
    }

    private RuntimeProperty Property => type.Properties[index];

    private InternalEntry Tracked() => manager.Tracked(type, entity, index);
}

/// <summary>Converts between a property's CLR values and the scalar values the tracker holds.</summary>
[Experimental("DRDATA001")]
internal static class ScalarBoxing
{
    /// <summary>The value as <paramref name="clrType"/> boxes it: an enum as the enum, a narrower integer as its own type.</summary>
    public static object? Box(in ScalarValue value, Type clrType)
    {
        if (value.IsNull)
            return null;
        Type target = Nullable.GetUnderlyingType(clrType) ?? clrType;
        if (target.IsEnum)
        {
            long wide = value.Kind switch
            {
                ScalarKind.Int16 => value.AsInt16(),
                ScalarKind.Int32 => value.AsInt32(),
                ScalarKind.Int64 => value.AsInt64(),
                _ => EnumNames.For(target).TryGetValue(value.AsString(), out long named)
                    ? named
                    : throw new InvalidOperationException($"The text names no member of {target.Name}."),
            };
            return Enum.ToObject(target, wide);
        }
        object boxed = value.Kind switch
        {
            ScalarKind.Boolean => value.AsBoolean(),
            ScalarKind.Int16 => value.AsInt16(),
            ScalarKind.Int32 => value.AsInt32(),
            ScalarKind.Int64 => value.AsInt64(),
            ScalarKind.Single => value.AsSingle(),
            ScalarKind.Double => value.AsDouble(),
            ScalarKind.Decimal => value.AsDecimal(),
            ScalarKind.String => value.AsString(),
            ScalarKind.Bytes => value.AsBytes(),
            ScalarKind.Guid => value.AsGuid(),
            ScalarKind.DateOnly => value.AsDateOnly(),
            ScalarKind.TimeOnly => value.AsTimeOnly(),
            ScalarKind.DateTime => value.AsDateTime(),
            ScalarKind.DateTimeOffset => value.AsDateTimeOffset(),
            ScalarKind.TimeSpan => value.AsTimeSpan(),
            _ => throw new NotSupportedException($"No CLR value reads a {value.Kind} value."),
        };
        return boxed.GetType() == target ? boxed : Convert.ChangeType(boxed, target, CultureInfo.InvariantCulture);
    }

    /// <summary>The scalar value of <paramref name="value"/> for <paramref name="property"/>; never carries the value in a message.</summary>
    /// <exception cref="ArgumentException">The value is not of the property's type, or is null for a property that cannot hold it.</exception>
    public static ScalarValue ToScalar(object? value, RuntimeProperty property, RuntimeEntityType type)
    {
        Type? underlying = Nullable.GetUnderlyingType(property.ClrType);
        Type target = underlying ?? property.ClrType;
        if (value is null)
        {
            // A shadow foreign key has its principal key's type and holds null when its relationship is optional.
            return property.ClrType.IsValueType && underlying is null && !(property.IsShadow && property.IsNullable)
                ? throw new ArgumentException($"{type.DisplayName}.{property.Name} cannot hold null.", nameof(value))
                : ScalarValue.Null(property.Kind);
        }
        if (value.GetType() != target)
        {
            throw new ArgumentException(
                $"{type.DisplayName}.{property.Name} holds {target.Name} values, not {value.GetType().Name}.",
                nameof(value)
            );
        }
        IFormatProvider invariant = CultureInfo.InvariantCulture;
        return property.Kind switch
        {
            ScalarKind.Boolean => ScalarValue.From((bool)value),
            ScalarKind.Int16 => ScalarValue.From(Convert.ToInt16(value, invariant)),
            ScalarKind.Int32 => ScalarValue.From(Convert.ToInt32(value, invariant)),
            ScalarKind.Int64 => ScalarValue.From(Convert.ToInt64(value, invariant)),
            ScalarKind.Single => ScalarValue.From(Convert.ToSingle(value, invariant)),
            ScalarKind.Double => ScalarValue.From(Convert.ToDouble(value, invariant)),
            ScalarKind.Decimal => ScalarValue.From((decimal)value),
            ScalarKind.String => ScalarValue.From(value as string ?? value.ToString()),
            ScalarKind.Bytes => ScalarValue.From((byte[])value),
            ScalarKind.Guid => ScalarValue.From((Guid)value),
            ScalarKind.DateOnly => ScalarValue.From((DateOnly)value),
            ScalarKind.TimeOnly => ScalarValue.From((TimeOnly)value),
            ScalarKind.DateTime => ScalarValue.From((DateTime)value),
            ScalarKind.DateTimeOffset => ScalarValue.From((DateTimeOffset)value),
            ScalarKind.TimeSpan => ScalarValue.From((TimeSpan)value),
            _ => throw new NotSupportedException($"{type.DisplayName}.{property.Name} holds {property.Kind} values."),
        };
    }
}
