using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Darkraise.Data.Metadata;

/// <summary>The closed model of a context type, built once and shared by every instance.</summary>
[Experimental("DRDATA001")]
internal sealed class RuntimeModel
{
    private readonly Dictionary<Type, RuntimeEntityType> byType;

    public RuntimeModel(IEnumerable<RuntimeEntityType> entityTypes)
    {
        EntityTypes = [.. entityTypes.OrderBy(entity => entity.ClrType.FullName, StringComparer.Ordinal)];
        byType = EntityTypes.ToDictionary(entity => entity.ClrType);
    }

    /// <summary>The entity types, ordinally by <see cref="Type.FullName"/>.</summary>
    public IReadOnlyList<RuntimeEntityType> EntityTypes { get; }

    public RuntimeEntityType? FindEntityType(Type clrType) => byType.GetValueOrDefault(clrType);

    /// <summary>Every entity type with its facets, one per line, <c>\n</c> line ends and two-space indents.</summary>
    public string ToDebugString()
    {
        StringBuilder text = new();
        foreach (RuntimeEntityType entity in EntityTypes)
        {
            text.Append(CultureInfo.InvariantCulture, $"Entity {entity.ClrType.FullName} table ");
            if (entity.Schema is not null)
                text.Append(entity.Schema).Append('.');
            text.Append(entity.Table).Append('\n');
            foreach (RuntimeProperty property in entity.Properties)
            {
                text.Append(
                    CultureInfo.InvariantCulture,
                    $"  Property {property.Name} column {property.Column} {property.StoreType} {(property.IsNullable ? "null" : "not null")} kind {property.Kind}"
                );
                if (property.MaxLength is { } maxLength)
                    text.Append(CultureInfo.InvariantCulture, $" maxlength {maxLength}");
                if (property.EnumAsString)
                    text.Append(" enum-as-string");
                if (property.Generated != ValueGeneration.Never)
                    text.Append(CultureInfo.InvariantCulture, $" generated {property.Generated}");
                if (property.DefaultValueSql is { } sql)
                    text.Append(" default ").Append(sql);
                text.Append('\n');
            }
            text.Append(CultureInfo.InvariantCulture, $"  Key {entity.Key.Name} ({Names(entity.Key.Properties)})\n");
            foreach (RuntimeIndex index in entity.Indexes)
                text.Append(
                    CultureInfo.InvariantCulture,
                    $"  Index {index.Name} ({Names(index.Properties)}){(index.IsUnique ? " unique" : "")}\n"
                );
        }
        return text.ToString();
    }

    private static string Names(IReadOnlyList<RuntimeProperty> properties) =>
        string.Join(", ", properties.Select(property => property.Name));
}
