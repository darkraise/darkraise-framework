using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Sql;

namespace Darkraise.Data;

/// <summary>
/// Resolves each string column's collation once the relationships exist: its own, else (where the provider shares
/// collations across foreign keys) its principal key column's, else the model's.
/// </summary>
[Experimental("DRDATA001")]
internal static class ColumnCollations
{
    public static void Resolve(
        IReadOnlyList<RuntimeEntityType> types,
        string? modelCollation,
        StoreTypeMapping mapping,
        ModelBuildFailures failures
    )
    {
        List<(RuntimeEntityType Type, RuntimeProperty Property)> columns = Columns(types);
        foreach ((RuntimeEntityType type, RuntimeProperty property) in columns)
        {
            if (property.Collation is not { } own)
                continue;
            if (property.Kind != ScalarKind.String)
                failures.Add(
                    type.ClrType,
                    property.Name,
                    $"UseCollation(\"{own}\") is set on a {property.Kind} column, and only a string column has a collation.",
                    "remove the UseCollation call."
                );
            else if (mapping.CollationProblem(own) is { } problem)
                failures.Add(
                    type.ClrType,
                    property.Name,
                    problem,
                    $"name a collation the server has, such as {mapping.CollationExample}."
                );
        }
        if (modelCollation is not null && types.Count > 0 && mapping.CollationProblem(modelCollation) is { } modelProblem)
            failures.Add(
                types[0].ClrType,
                null,
                "ModelBuilder.UseCollation: " + modelProblem,
                $"name a collation the server has, such as {mapping.CollationExample}."
            );

        Dictionary<RuntimeProperty, string> inherited = new(ReferenceEqualityComparer.Instance);
        if (mapping.ForeignKeysShareCollation)
            Inherit(types, inherited, columns.Count);

        string? Effective(RuntimeProperty property) =>
            property.Kind != ScalarKind.String
                ? null
                : property.Collation ?? (inherited.TryGetValue(property, out string? taken) ? taken : modelCollation);

        if (mapping.ForeignKeysShareCollation)
        {
            HashSet<(RuntimeProperty, RuntimeProperty)> reported = [];
            foreach ((RuntimeForeignKey foreignKey, RuntimeProperty dependent, RuntimeProperty principal) in Pairs(types))
            {
                if (
                    Effective(dependent) is { } dependentCollation
                    && Effective(principal) is { } principalCollation
                    && dependentCollation != principalCollation
                    && reported.Add((dependent, principal))
                )
                    failures.Add(
                        foreignKey.Dependent.ClrType,
                        dependent.Name,
                        $"its collation {dependentCollation} differs from the collation {principalCollation} of "
                            + $"{foreignKey.Principal.ClrType.Name}.{principal.Name}, its principal key column, and the "
                            + "server refuses a foreign key between differing collations.",
                        "give both columns the same collation, or remove the foreign key column's UseCollation call."
                    );
            }
        }

        foreach ((_, RuntimeProperty property) in columns)
            property.Collation = Effective(property);
    }

    // A column with no collation of its own takes its principal key column's, through chains of foreign keys; the pass
    // bound ends the loop when one column is the dependent of keys with differing collations, which the check reports.
    private static void Inherit(IReadOnlyList<RuntimeEntityType> types, Dictionary<RuntimeProperty, string> inherited, int bound)
    {
        bool changed = true;
        for (int pass = 0; changed && pass <= bound; pass++)
        {
            changed = false;
            foreach ((_, RuntimeProperty dependent, RuntimeProperty principal) in Pairs(types))
            {
                if (dependent.Kind != ScalarKind.String || dependent.Collation is not null)
                    continue;
                string? from = principal.Collation ?? (inherited.TryGetValue(principal, out string? taken) ? taken : null);
                if (from is not null && (!inherited.TryGetValue(dependent, out string? had) || had != from))
                {
                    inherited[dependent] = from;
                    changed = true;
                }
            }
        }
    }

    private static IEnumerable<(RuntimeForeignKey ForeignKey, RuntimeProperty Dependent, RuntimeProperty Principal)> Pairs(
        IReadOnlyList<RuntimeEntityType> types
    )
    {
        foreach (RuntimeEntityType type in types)
        foreach (RuntimeForeignKey foreignKey in type.ForeignKeys)
            for (int i = 0; i < foreignKey.Properties.Count; i++)
                yield return (foreignKey, foreignKey.Properties[i], foreignKey.PrincipalKey.Properties[i]);
    }

    // Every mapped column, the shadow foreign keys the relationship stage declared (not yet in Properties) included.
    private static List<(RuntimeEntityType, RuntimeProperty)> Columns(IReadOnlyList<RuntimeEntityType> types)
    {
        List<(RuntimeEntityType, RuntimeProperty)> columns = [];
        HashSet<RuntimeProperty> seen = new(ReferenceEqualityComparer.Instance);
        foreach (RuntimeEntityType type in types)
        foreach (
            RuntimeProperty property in type.Properties.Concat(type.ForeignKeys.SelectMany(foreignKey => foreignKey.Properties))
        )
            if (seen.Add(property))
                columns.Add((type, property));
        return columns;
    }
}
