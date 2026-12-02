using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Metadata;

/// <summary>Reads one column into a property of an entity and writes the property as a parameter, boxing nothing.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
[Experimental("DRDATA001")]
internal abstract class ColumnBinder<TEntity>(string entityName, string propertyName, ScalarKind kind, bool acceptsNull)
    where TEntity : class
{
    public string EntityName { get; } = entityName;

    public string PropertyName { get; } = propertyName;

    /// <summary>The kind written: the widened integer kind for an enum, <see cref="ScalarKind.String"/> for an enum stored as text.</summary>
    public ScalarKind Kind { get; } = kind;

    /// <summary>Whether the property's type can hold null.</summary>
    public bool AcceptsNull { get; } = acceptsNull;

    /// <summary>Sets the property from a column of the current row; a NULL sets null, or throws when the type cannot hold it.</summary>
    public abstract void Read(RowReader reader, int ordinal, TEntity entity);

    /// <summary>Appends the property's value, or a NULL of <see cref="Kind"/>.</summary>
    public abstract void Write(TEntity entity, ParameterWriter writer);

    /// <summary>The property's value, a byte array copied so that a change made in place differs from it.</summary>
    public abstract ScalarValue Snapshot(TEntity entity);

    /// <summary>Whether the property's value equals <paramref name="value"/>; allocates nothing.</summary>
    public abstract bool Matches(TEntity entity, in ScalarValue value);

    /// <summary>The column of the current row as the value <see cref="Snapshot"/> gives for the property holding it.</summary>
    public abstract ScalarValue ReadValue(RowReader reader, int ordinal);

    // No message carries a value read from a row or an entity (R5).
    private protected InvalidOperationException NullIntoNonNullable(Type propertyType) =>
        new($"{EntityName}.{PropertyName}: the column holds NULL, but the property's type {propertyType.Name} cannot hold null.");

    private protected InvalidOperationException OutOfRange(Type enumType, Type underlying) =>
        new(
            $"{EntityName}.{PropertyName}: the column holds a value outside the range of {enumType.Name}'s underlying type {underlying.Name}."
        );

    private protected InvalidOperationException UnknownName(Type enumType) =>
        new($"{EntityName}.{PropertyName}: the column holds a text that names no member of {enumType.Name}.");

    private protected InvalidOperationException NoName(Type enumType) =>
        new($"{EntityName}.{PropertyName}: the value has no member name in {enumType.Name}, so it cannot be written as text.");
}
