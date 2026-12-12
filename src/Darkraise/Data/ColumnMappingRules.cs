using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data;

/// <summary>
/// The column rules that need the whole model: the keyed store type of a column in a key, an index or a foreign key, and
/// the provider's refusals of store types and generated keys.
/// </summary>
[Experimental("DRDATA001")]
internal static class ColumnMappingRules
{
    public static void Apply(IReadOnlyList<RuntimeEntityType> types, StoreTypeMapping mapping, ModelBuildFailures failures)
    {
        foreach (RuntimeEntityType type in types)
        {
            HashSet<RuntimeProperty> keyed = new(ReferenceEqualityComparer.Instance);
            keyed.UnionWith(type.Key?.Properties ?? []);
            keyed.UnionWith(type.Indexes.SelectMany(index => index.Properties));
            keyed.UnionWith(type.ForeignKeys.SelectMany(foreignKey => foreignKey.Properties));
            foreach (RuntimeProperty property in keyed)
                if (!property.StoreTypeConfigured && !property.IsRowVersion)
                    property.StoreType = mapping.StoreType(property.Kind, property.MaxLength, keyed: true);

            foreach (RuntimeProperty property in type.Properties)
                if (property.StoreTypeConfigured && mapping.StoreTypeProblem(property.StoreType) is { } problem)
                    failures.Add(type.ClrType, property.Name, problem, "configure another store type with HasColumnType.");

            if (mapping.IdentityKeysOnly is { } rules)
                CheckGeneratedKeys(type, rules, failures);
        }
    }

    // The server generates a key only as an identity, on the primary key's only column, once per table, and the save reads
    // back no other generated key (spec §3.3).
    private static void CheckGeneratedKeys(RuntimeEntityType type, IdentityKeyRules rules, ModelBuildFailures failures)
    {
        RuntimeProperty? soleKey = type.Key is { Properties: [var only] } ? only : null;
        bool identitySeen = false;
        foreach (RuntimeProperty property in type.Properties)
        {
            if (property.IsRowVersion || property.Generated == ValueGeneration.Never)
                continue;
            bool isKey = type.Key?.Properties.Contains(property) == true;
            bool sole = ReferenceEquals(property, soleKey);
            if (IsIdentity(property))
            {
                if (!sole)
                    failures.Add(
                        type.ClrType,
                        property.Name,
                        rules.NotSoleKey,
                        "make it the only key column, or remove the generation."
                    );
                else if (identitySeen)
                    failures.Add(type.ClrType, property.Name, rules.SecondIdentity, "remove the generation of one of them.");
                identitySeen |= sole;
                continue;
            }
            // Saving generates a sole Guid key itself.
            if (sole && property.ClrType == typeof(Guid) && property.Generated == ValueGeneration.OnAdd)
                continue;
            if (isKey || property.DefaultValueSql is null)
                failures.Add(
                    type.ClrType,
                    property.Name,
                    isKey ? rules.GeneratedKey : rules.GeneratedWithoutDefault,
                    "use an integer key generated on add, generate the value in the application, or remove the generation."
                );
        }
    }

    private static bool IsIdentity(RuntimeProperty property)
    {
        Type type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
        return property.Generated == ValueGeneration.OnAdd
            && property.DefaultValueSql is null
            && (type == typeof(short) || type == typeof(int) || type == typeof(long));
    }
}
