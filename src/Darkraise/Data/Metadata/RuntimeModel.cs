using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Darkraise.Data.Metadata;

/// <summary>The closed model of a context type, built once and shared by every instance.</summary>
[Experimental("DRDATA001")]
internal sealed class RuntimeModel
{
    private readonly Dictionary<Type, RuntimeEntityType> byType;
    private readonly Dictionary<string, RuntimeEntityType> byName;

    public RuntimeModel(IEnumerable<RuntimeEntityType> entityTypes)
    {
        EntityTypes = [.. entityTypes.OrderBy(entity => entity.Name, StringComparer.Ordinal)];
        // Every implicit join type shares the class JoinRow, so only application types are found by CLR type.
        byType = EntityTypes.Where(entity => entity.ClrType != typeof(JoinRow)).ToDictionary(entity => entity.ClrType);
        byName = EntityTypes.ToDictionary(entity => entity.Name, StringComparer.Ordinal);
    }

    /// <summary>The entity types, ordinally by <see cref="RuntimeEntityType.Name"/>.</summary>
    public IReadOnlyList<RuntimeEntityType> EntityTypes { get; }

    /// <summary>The application entity type of <paramref name="clrType"/>; null when the model has none.</summary>
    public RuntimeEntityType? FindEntityType(Type clrType) => byType.GetValueOrDefault(clrType);

    /// <summary>The entity type of <see cref="RuntimeEntityType.Name"/> <paramref name="name"/>; null when there is none.</summary>
    public RuntimeEntityType? FindEntityType(string name) => byName.GetValueOrDefault(name);

    /// <summary>Every entity type with its facets, one per line, <c>\n</c> line ends and two-space indents.</summary>
    public string ToDebugString()
    {
        StringBuilder text = new();
        foreach (RuntimeEntityType entity in EntityTypes)
        {
            if (entity.HasView)
            {
                text.Append(CultureInfo.InvariantCulture, $"Entity {entity.Name} view ");
                if (entity.ViewSchema is not null)
                    text.Append(entity.ViewSchema).Append('.');
                text.Append(entity.View ?? "(none)").Append('\n');
            }
            else
            {
                text.Append(CultureInfo.InvariantCulture, $"Entity {entity.Name} table ");
                if (entity.Schema is not null)
                    text.Append(entity.Schema).Append('.');
                text.Append(entity.Table).Append('\n');
            }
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
            if (entity.Key is { } key)
                text.Append(CultureInfo.InvariantCulture, $"  Key {key.Name} ({Names(key.Properties)})\n");
            else
                text.Append("  Keyless\n");
            foreach (RuntimeIndex index in entity.Indexes)
                text.Append(
                    CultureInfo.InvariantCulture,
                    $"  Index {index.Name} ({Names(index.Properties)}){(index.IsUnique ? " unique" : "")}\n"
                );
            foreach (RuntimeForeignKey foreignKey in entity.ForeignKeys)
                text.Append(
                    CultureInfo.InvariantCulture,
                    $"  ForeignKey {foreignKey.ConstraintName} ({Columns(foreignKey.Properties)}) principal {foreignKey.Principal.Name} ({Names(foreignKey.PrincipalKey.Properties)}){(foreignKey.IsUnique ? " unique" : "")} {(foreignKey.IsRequired ? "required" : "optional")} delete {foreignKey.DeleteBehavior} origin {foreignKey.Origin}\n"
                );
            foreach (RuntimeNavigation navigation in entity.Navigations)
                text.Append(
                    CultureInfo.InvariantCulture,
                    $"  Navigation {navigation.Name} {(navigation.IsCollection ? "collection" : "reference")} {navigation.TargetType.Name} inverse {navigation.Inverse?.Name ?? "-"} foreign key {navigation.ForeignKey?.ConstraintName ?? "-"}\n"
                );
            foreach (RuntimeSkipNavigation navigation in entity.SkipNavigations)
                text.Append(
                    CultureInfo.InvariantCulture,
                    $"  SkipNavigation {navigation.Name} {navigation.TargetType.Name} join {navigation.JoinType.Name} inverse {navigation.Inverse?.Name ?? "-"}\n"
                );
        }
        return text.ToString();
    }

    // Foreign-key columns, each shadow one marked.
    private static string Columns(IReadOnlyList<RuntimeProperty> properties) =>
        string.Join(", ", properties.Select(property => property.IsShadow ? property.Column + " shadow" : property.Column));

    private static string Names(IReadOnlyList<RuntimeProperty> properties) =>
        string.Join(", ", properties.Select(property => property.Name));
}
