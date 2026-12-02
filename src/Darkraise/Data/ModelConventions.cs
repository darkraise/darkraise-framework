using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Metadata.Builders;
using Darkraise.Data.Sql;

namespace Darkraise.Data;

/// <summary>
/// Resolves each facet of each entity type, fluent configuration beating annotation beating convention, and builds the
/// runtime model.
/// </summary>
[Experimental("DRDATA001")]
internal static class ModelConventions
{
    private sealed record Candidate(ScannedProperty Scanned, ScalarType Scalar, PropertyConfiguration? Configured);

    /// <exception cref="InvalidOperationException">The model has failures; the message lists every one.</exception>
    public static RuntimeModel Build(
        IEnumerable<EntityConfiguration> entities,
        ModelBuildFailures failures,
        Type contextType,
        StoreTypeMapping mapping,
        NullabilityReader nullability
    )
    {
        List<RuntimeEntityType> built = [];
        foreach (EntityConfiguration entity in entities.OrderBy(entity => entity.ClrType.FullName, StringComparer.Ordinal))
            if (BuildEntity(entity, failures, mapping, nullability) is { } entityType)
                built.Add(entityType);
        failures.ThrowIfAny(contextType);
        return new RuntimeModel(built);
    }

    private static RuntimeEntityType? BuildEntity(
        EntityConfiguration entity,
        ModelBuildFailures failures,
        StoreTypeMapping mapping,
        NullabilityReader nullability
    )
    {
        Type clrType = entity.ClrType;
        int before = failures.Count;

        TableAttribute? tableAnnotation = clrType.GetCustomAttribute<TableAttribute>();
        string table = entity.Table ?? tableAnnotation?.Name ?? (entity.SetNames.Count == 1 ? entity.SetNames[0] : clrType.Name);
        string? schema = entity.SchemaSet ? entity.Schema : tableAnnotation?.Schema;

        Dictionary<string, Candidate> candidates = new(StringComparer.Ordinal);
        foreach (ScannedProperty scanned in PropertyScanner.Scan(clrType, nullability))
        {
            if (scanned.Shape != PropertyShape.Settable)
                continue;
            PropertyConfiguration? configured = entity.FindProperty(scanned.Name);
            if (!ScalarTypes.TryClassify(scanned.PropertyType, out ScalarType scalar))
            {
                failures.Add(
                    clrType,
                    scanned.Name,
                    $"the type {scanned.PropertyType.Name} is not a supported column type.",
                    "map a supported type, or mark the property [NotMapped]."
                );
                continue;
            }
            if (scalar is { Nullable: true, EnumType: not null } && configured?.NamedBinder is null)
            {
                failures.Add(
                    clrType,
                    scanned.Name,
                    "a nullable enum property must be named in OnModelCreating.",
                    $"call modelBuilder.Entity<{clrType.Name}>().Property(e => e.{scanned.Name})."
                );
                continue;
            }
            candidates.Add(scanned.Name, new Candidate(scanned, scalar, configured));
        }

        foreach (PropertyConfiguration configured in entity.Properties)
            Unmapped(failures, clrType, candidates, configured.Name, "Property");

        IReadOnlyList<string>? keyNames = KeyNames(entity, clrType, candidates, failures);
        if (keyNames is not null)
            foreach (string name in keyNames)
                Unmapped(failures, clrType, candidates, name, "HasKey");
        foreach (IndexConfiguration index in entity.Indexes)
        foreach (string name in index.PropertyNames)
            Unmapped(failures, clrType, candidates, name, "HasIndex");

        if (failures.Count > before || keyNames is null)
            return null;

        List<Candidate> ordered = [.. keyNames.Select(name => candidates[name])];
        ordered.AddRange(
            candidates
                .Values.Where(candidate => !keyNames.Contains(candidate.Scanned.Name))
                .OrderBy(candidate => candidate.Scanned.Name, StringComparer.Ordinal)
        );

        RuntimeProperty[] properties = new RuntimeProperty[ordered.Count];
        BinderSource[] sources = new BinderSource[ordered.Count];
        Dictionary<string, RuntimeProperty> byName = new(StringComparer.Ordinal);
        for (int i = 0; i < ordered.Count; i++)
        {
            Candidate candidate = ordered[i];
            bool isKey = i < keyNames.Count;
            properties[i] = Property(candidate, i, isKey, isKey && keyNames.Count == 1, mapping);
            sources[i] = new BinderSource(
                clrType.Name,
                candidate.Scanned.Name,
                candidate.Scanned.Getter,
                candidate.Scanned.Setter!,
                candidate.Scanned.PropertyType,
                properties[i].EnumAsString
            );
            byName.Add(candidate.Scanned.Name, properties[i]);
        }

        RuntimeKey key = new(entity.Key?.Name ?? "PK_" + table, [.. keyNames.Select(name => byName[name])]);
        RuntimeIndex[] indexes =
        [
            .. entity.Indexes.Select(index =>
            {
                RuntimeProperty[] indexed = [.. index.PropertyNames.Select(name => byName[name])];
                return new RuntimeIndex(
                    index.Name ?? "IX_" + table + "_" + string.Join("_", indexed.Select(property => property.Column)),
                    indexed,
                    index.Unique ?? false
                );
            }),
        ];
        return entity.CreateEntityType(table, schema, properties, key, indexes, sources);
    }

    private static IReadOnlyList<string>? KeyNames(
        EntityConfiguration entity,
        Type clrType,
        Dictionary<string, Candidate> candidates,
        ModelBuildFailures failures
    )
    {
        if (entity.Key is { } configured)
            return configured.PropertyNames;
        Candidate[] annotated = [.. candidates.Values.Where(candidate => Annotation<KeyAttribute>(candidate) is not null)];
        if (annotated.Length > 1)
        {
            failures.Add(
                clrType,
                null,
                "[Key] marks several properties.",
                $"name a composite key with modelBuilder.Entity<{clrType.Name}>().HasKey(...)."
            );
            return null;
        }
        if (annotated.Length == 1)
            return [annotated[0].Scanned.Name];
        Candidate? byConvention =
            candidates.Values.FirstOrDefault(candidate =>
                string.Equals(candidate.Scanned.Name, "Id", StringComparison.OrdinalIgnoreCase)
            )
            ?? candidates.Values.FirstOrDefault(candidate =>
                string.Equals(candidate.Scanned.Name, clrType.Name + "Id", StringComparison.OrdinalIgnoreCase)
            );
        if (byConvention is not null)
            return [byConvention.Scanned.Name];
        failures.Add(
            clrType,
            null,
            "the entity type has no key.",
            $"add a property named Id or {clrType.Name}Id, mark one with [Key], or call HasKey(...)."
        );
        return null;
    }

    private static void Unmapped(
        ModelBuildFailures failures,
        Type clrType,
        Dictionary<string, Candidate> candidates,
        string name,
        string call
    )
    {
        if (!candidates.ContainsKey(name))
            failures.Add(
                clrType,
                name,
                $"{call} names a property that is not mapped.",
                "name a mapped property: a public property with a getter and a setter, not [NotMapped]."
            );
    }

    private static RuntimeProperty Property(Candidate candidate, int index, bool isKey, bool soleKey, StoreTypeMapping mapping)
    {
        ScannedProperty scanned = candidate.Scanned;
        PropertyConfiguration? configured = candidate.Configured;
        ColumnAttribute? column = Annotation<ColumnAttribute>(candidate);

        bool enumAsString = candidate.Scalar.EnumType is not null && configured?.Conversion == typeof(string);
        ScalarKind kind = enumAsString ? ScalarKind.String : candidate.Scalar.Kind;
        int? maxLength =
            configured?.MaxLength
            ?? (Annotation<MaxLengthAttribute>(candidate) is { Length: > 0 } annotated ? annotated.Length : null);
        string storeType = configured?.StoreType ?? column?.TypeName ?? mapping.StoreType(kind, maxLength);

        bool nullable;
        if (isKey)
            nullable = false;
        else if (configured?.Required is bool required)
            nullable = !required;
        else if (Annotation<RequiredAttribute>(candidate) is not null)
            nullable = false;
        else if (scanned.PropertyType.IsValueType)
            nullable = candidate.Scalar.Nullable;
        else
            nullable = scanned.Nullability != NullabilityState.NotNull;

        ValueGeneration generated =
            configured?.Generated
            ?? Annotation<DatabaseGeneratedAttribute>(candidate)?.DatabaseGeneratedOption switch
            {
                DatabaseGeneratedOption.None => ValueGeneration.Never,
                DatabaseGeneratedOption.Identity => ValueGeneration.OnAdd,
                DatabaseGeneratedOption.Computed => ValueGeneration.OnAddOrUpdate,
                _ => soleKey && GeneratedByConvention(scanned.PropertyType) ? ValueGeneration.OnAdd : ValueGeneration.Never,
            };

        return new RuntimeProperty(
            scanned.Name,
            index,
            scanned.PropertyType,
            configured?.Column ?? column?.Name ?? scanned.Name,
            storeType,
            kind,
            nullable,
            maxLength,
            enumAsString,
            generated,
            configured?.DefaultValueSql
        );
    }

    private static bool GeneratedByConvention(Type type) =>
        type == typeof(short) || type == typeof(int) || type == typeof(long) || type == typeof(Guid);

    private static TAttribute? Annotation<TAttribute>(Candidate candidate)
        where TAttribute : Attribute =>
        (TAttribute?)Attribute.GetCustomAttribute(candidate.Scanned.Property, typeof(TAttribute), inherit: true);
}
