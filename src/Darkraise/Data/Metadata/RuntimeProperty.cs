using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Metadata;

/// <summary>A mapped property of a built model, with every facet resolved.</summary>
[Experimental("DRDATA001")]
internal sealed class RuntimeProperty(
    string name,
    int index,
    Type clrType,
    string column,
    string storeType,
    ScalarKind kind,
    bool isNullable,
    int? maxLength,
    bool enumAsString,
    ValueGeneration generated,
    string? defaultValueSql
)
{
    public string Name { get; } = name;

    /// <summary>The property's position in its entity type's properties, and its binder's.</summary>
    public int Index { get; } = index;

    public Type ClrType { get; } = clrType;

    public string Column { get; } = column;

    public string StoreType { get; } = storeType;

    /// <summary>The kind written, as the property's binder writes it.</summary>
    public ScalarKind Kind { get; } = kind;

    public bool IsNullable { get; } = isNullable;

    public int? MaxLength { get; } = maxLength;

    public bool EnumAsString { get; } = enumAsString;

    public ValueGeneration Generated { get; } = generated;

    public string? DefaultValueSql { get; } = defaultValueSql;
}
