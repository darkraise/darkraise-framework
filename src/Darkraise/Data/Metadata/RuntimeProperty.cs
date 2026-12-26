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
    string? defaultValueSql,
    bool isShadow = false
)
{
    public string Name { get; } = name;

    /// <summary>The property's position in its entity type's properties, and its binder's.</summary>
    /// <remarks>Moving the relationship stage's shadow foreign keys into the properties renumbers them while the model is built.</remarks>
    public int Index { get; internal set; } = index;

    public Type ClrType { get; } = clrType;

    public string Column { get; } = column;

    /// <remarks>An unconfigured column in a key, an index or a foreign key takes its keyed store type while the model is built.</remarks>
    public string StoreType { get; internal set; } = storeType;

    /// <summary>Whether <c>HasColumnType</c> or <c>[Column(TypeName)]</c> set the store type.</summary>
    public bool StoreTypeConfigured { get; init; }

    /// <summary>The kind written, as the property's binder writes it.</summary>
    public ScalarKind Kind { get; } = kind;

    /// <remarks>A required relationship over a nullable foreign key sets it false while the model is built.</remarks>
    public bool IsNullable { get; internal set; } = isNullable;

    public int? MaxLength { get; } = maxLength;

    public bool EnumAsString { get; } = enumAsString;

    /// <remarks>A key property inside a foreign key loses its conventional generation while the model is built.</remarks>
    public ValueGeneration Generated { get; internal set; } = generated;

    public string? DefaultValueSql { get; } = defaultValueSql;

    /// <summary>Whether the column is the database's identity: an integer generated on add from no configured default.</summary>
    public bool IsIdentity
    {
        get
        {
            Type type = Nullable.GetUnderlyingType(ClrType) ?? ClrType;
            return Generated == ValueGeneration.OnAdd
                && DefaultValueSql is null
                && (type == typeof(short) || type == typeof(int) || type == typeof(long));
        }
    }

    /// <summary>The collation written after the column's type; null for the database's default.</summary>
    /// <remarks>The property's own while the model is built; the model build then sets the resolved one.</remarks>
    public string? Collation { get; internal set; }

    /// <summary>Whether the property has no CLR member: its value lives in the tracker, not in the entity.</summary>
    public bool IsShadow { get; } = isShadow;

    /// <summary>Whether a save checks the column's value read when it updates or deletes the row; true for the row version.</summary>
    public bool IsConcurrencyToken { get; internal set; }

    /// <summary>Whether the property is the row version: a token the database changes on every write.</summary>
    public bool IsRowVersion { get; internal set; }

    /// <summary>
    /// Whether the row version is a counter the save writes (MySQL), rather than a column the server changes: an insert
    /// writes its value and an update writes the next one.
    /// </summary>
    public bool IsClientBumped { get; internal set; }

    /// <summary>Whether the column is one every table of the server has, so it is never created.</summary>
    public bool IsSystemColumn { get; internal set; }

    /// <summary>The position of a shadow property's value in its entity's shadow values; -1 for a CLR property.</summary>
    public int ShadowIndex { get; internal set; } = -1;
}
