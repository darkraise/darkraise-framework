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

    private sealed record NavigationCandidate(Type DeclaringType, ScannedProperty Scanned, Type TargetType);

    // The collection types a collection navigation may be declared as (spec §3.2), each over the target entity type.
    private static readonly Type[] CollectionDefinitions =
    [
        typeof(ICollection<>),
        typeof(ISet<>),
        typeof(HashSet<>),
        typeof(IList<>),
        typeof(List<>),
        typeof(IEnumerable<>),
        typeof(IReadOnlyCollection<>),
    ];

    private enum KeyProblem
    {
        None,
        Several,
        Missing,
        Repeated,
    }

    /// <exception cref="InvalidOperationException">The model has failures; the message lists every one.</exception>
    public static RuntimeModel Build(
        IEnumerable<EntityConfiguration> entities,
        ModelBuildFailures failures,
        Type contextType,
        StoreTypeMapping mapping,
        NullabilityReader nullability,
        string? modelCollation = null
    )
    {
        EntityConfiguration[] ordered = [.. entities.OrderBy(entity => entity.ClrType.FullName, StringComparer.Ordinal)];
        HashSet<Type> modelTypes = [.. ordered.Select(entity => entity.ClrType)];
        Dictionary<(string?, string), Type> tables = [];
        List<RuntimeEntityType> built = [];
        List<NavigationCandidate> navigations = [];
        Dictionary<Type, IReadOnlyList<ScannedProperty>> scanned = [];
        HashSet<(Type, string)> fluentNames = [];
        foreach (EntityConfiguration entity in ordered)
        foreach (RelationshipConfiguration relationship in entity.Relationships)
        {
            if (relationship.NavigationName is { } name)
                fluentNames.Add((relationship.DeclaringType, name));
            if (relationship.InverseName is { } inverse)
                fluentNames.Add((relationship.InverseType, inverse));
        }
        foreach (EntityConfiguration entity in ordered)
            if (
                BuildEntity(entity, failures, mapping, nullability, modelTypes, tables, navigations, scanned, fluentNames) is
                { } entityType
            )
                built.Add(entityType);
        BuildNavigations(built, navigations);
        RelationshipConventions.Apply(built, ordered.ToDictionary(entity => entity.ClrType), scanned, failures, mapping);
        ColumnMappingRules.Apply(built, mapping, failures);
        ColumnCollations.Resolve(built, modelCollation, mapping, failures);
        failures.ThrowIfAny(contextType);
        // The relationship stage declares shadow foreign keys after the types exist; each joins its type's properties now.
        foreach (RuntimeEntityType entityType in built)
            entityType.AddShadowProperties([
                .. entityType
                    .ForeignKeys.SelectMany(foreignKey => foreignKey.Properties)
                    .Where(property => property.IsShadow && !entityType.Properties.Contains(property))
                    .Distinct(),
            ]);
        return new RuntimeModel(built);
    }

    private static RuntimeEntityType? BuildEntity(
        EntityConfiguration entity,
        ModelBuildFailures failures,
        StoreTypeMapping mapping,
        NullabilityReader nullability,
        HashSet<Type> modelTypes,
        Dictionary<(string?, string), Type> tables,
        List<NavigationCandidate> navigations,
        Dictionary<Type, IReadOnlyList<ScannedProperty>> scannedByType,
        HashSet<(Type, string)> fluentNames
    )
    {
        Type clrType = entity.ClrType;
        int before = failures.Count;

        TableAttribute? tableAnnotation = clrType.GetCustomAttribute<TableAttribute>();
        string table = entity.Table ?? tableAnnotation?.Name ?? (entity.SetNames.Count == 1 ? entity.SetNames[0] : clrType.Name);
        string? schema = entity.SchemaSet ? entity.Schema : tableAnnotation?.Schema;

        IReadOnlyList<ScannedProperty> scanned = PropertyScanner.Scan(clrType, nullability);
        scannedByType[clrType] = scanned;
        Dictionary<string, Candidate> candidates = new(StringComparer.Ordinal);
        foreach (ScannedProperty property in scanned)
        {
            PropertyConfiguration? configured = entity.FindProperty(property.Name);
            if (
                property.Shape == PropertyShape.Settable
                && IsRowVersion(property, configured)
                && mapping.TryRowVersion(property.PropertyType, out RowVersionColumn rowVersion)
            )
                candidates.Add(property.Name, new Candidate(property, new ScalarType(rowVersion.Kind, false, null), configured));
            else if (
                property.Shape == PropertyShape.Settable
                && ScalarTypes.TryClassify(property.PropertyType, out ScalarType scalar)
                && !(scalar is { Nullable: true, EnumType: not null } && configured?.NamedBinder is null)
            )
                candidates.Add(property.Name, new Candidate(property, scalar, configured));
        }
        (IReadOnlyList<string>? keyNames, KeyProblem keyProblem) = KeyNames(entity, clrType, candidates);
        // Property<T>(name) with a name the class has no property of declares a shadow property (spec §3.2).
        Dictionary<string, PropertyConfiguration> shadows = new(StringComparer.Ordinal);
        foreach (PropertyConfiguration configured in entity.Properties)
            if (configured.DeclaredType is not null && !scanned.Any(property => property.Name == configured.Name))
                shadows.Add(configured.Name, configured);

        HashSet<string> navigationNames = new(StringComparer.Ordinal);
        foreach (ScannedProperty property in scanned)
        {
            // A getter with a body is a navigation only when HasOne/HasMany names it (spec §3.2, R16).
            if (
                property.Shape == PropertyShape.NotMapped
                || (property.Shape == PropertyShape.Computed && !fluentNames.Contains((clrType, property.Name)))
            )
                continue;
            if (NavigationTarget(property.PropertyType, modelTypes) is not ({ } target, bool collection))
                continue;
            navigationNames.Add(property.Name);
            // A collection the class creates needs no setter; a reference does (spec §3.2).
            if (property.Shape is PropertyShape.GetOnlyAuto or PropertyShape.Computed && !collection)
                failures.Add(
                    clrType,
                    property.Name,
                    "the property is get-only, so a row read cannot set it.",
                    "add a setter (private set; is enough), or mark the property [NotMapped]."
                );
            else
                navigations.Add(new NavigationCandidate(clrType, property, target));
        }

        Dictionary<string, string> columns = new(StringComparer.Ordinal);
        HashSet<string> refusedRowVersions = new(StringComparer.Ordinal);
        List<string> rowVersions = [];
        HashSet<string> indexed = [.. entity.Indexes.SelectMany(index => index.PropertyNames)];
        foreach (ScannedProperty property in scanned)
            if (!navigationNames.Contains(property.Name))
                PropertyFailures(
                    clrType,
                    property,
                    entity.FindProperty(property.Name),
                    candidates,
                    keyNames,
                    indexed,
                    columns,
                    refusedRowVersions,
                    rowVersions,
                    mapping,
                    failures
                );
        foreach (PropertyConfiguration shadow in shadows.Values)
            ShadowFailures(clrType, shadow, columns, mapping, failures);

        foreach (PropertyConfiguration configured in entity.Properties)
            if (!shadows.ContainsKey(configured.Name) && !refusedRowVersions.Contains(configured.Name))
                Unmapped(failures, clrType, candidates, configured.Name, "Property");
        if (keyNames is not null)
            foreach (string name in keyNames)
                if (shadows.ContainsKey(name))
                    failures.Add(
                        clrType,
                        name,
                        "the key names a shadow property, and a key property must be a property of the class.",
                        "add the property to the class, or key the entity type by properties of the class."
                    );
                else
                    Unmapped(failures, clrType, candidates, name, "HasKey");
        foreach (IndexConfiguration index in entity.Indexes)
        foreach (string name in index.PropertyNames)
            if (!shadows.ContainsKey(name))
                Unmapped(failures, clrType, candidates, name, "HasIndex");

        EntityFailures(clrType, keyNames, keyProblem, candidates, failures);
        if (entity.Keyless)
            KeylessFailures(entity, clrType, candidates, shadows, failures);
        else if (entity.ViewSet)
            failures.Add(
                clrType,
                null,
                "ToView is called, but the entity type has a key.",
                "call HasNoKey() as well: only a keyless entity type maps to a view."
            );
        for (Type? ancestor = clrType.BaseType; ancestor is not null; ancestor = ancestor.BaseType)
            if (modelTypes.Contains(ancestor))
                failures.Add(
                    clrType,
                    null,
                    $"its base class {ancestor.Name} is also an entity type of the model, and inheritance mapping is not supported.",
                    $"remove {ancestor.Name} from the model; an unmapped base class is allowed."
                );
        if (!entity.ViewSet && !tables.TryAdd((schema, table), clrType))
            failures.Add(
                clrType,
                null,
                $"the table {table} is also mapped by entity type {tables[(schema, table)].Name}.",
                "map each entity type to its own table with ToTable or [Table]."
            );

        if (failures.Count > before || keyNames is null)
            return null;

        List<string> ordered = [.. keyNames];
        ordered.AddRange(
            candidates
                .Keys.Where(name => !keyNames.Contains(name))
                .Concat(shadows.Keys)
                .OrderBy(name => name, StringComparer.Ordinal)
        );

        RuntimeProperty[] properties = new RuntimeProperty[ordered.Count];
        BinderSource[] sources = new BinderSource[ordered.Count];
        Dictionary<string, RuntimeProperty> byName = new(StringComparer.Ordinal);
        for (int i = 0; i < ordered.Count; i++)
        {
            if (shadows.TryGetValue(ordered[i], out PropertyConfiguration? shadow))
            {
                properties[i] = ShadowProperty(shadow, i, mapping);
                byName.Add(shadow.Name, properties[i]);
                continue;
            }
            Candidate candidate = candidates[ordered[i]];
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

        RuntimeKey? key = entity.Keyless
            ? null
            : new(
                entity.Key?.Name
                    ?? IdentifierNames.Shorten("PK_" + table, mapping.MaxIdentifierLength, mapping.IdentifiersCountCharacters),
                [.. keyNames.Select(name => byName[name])]
            );
        RuntimeIndex[] indexes =
        [
            .. entity.Indexes.Select(index =>
            {
                RuntimeProperty[] indexed = [.. index.PropertyNames.Select(name => byName[name])];
                return new RuntimeIndex(
                    index.Name
                        ?? IdentifierNames.Shorten(
                            "IX_" + table + "_" + string.Join("_", indexed.Select(property => property.Column)),
                            mapping.MaxIdentifierLength,
                            mapping.IdentifiersCountCharacters
                        ),
                    indexed,
                    index.Unique ?? false
                );
            }),
        ];
        RuntimeEntityType built = entity.CreateEntityType(table, schema, properties, key, indexes, sources);
        built.HasTriggers = entity.Triggers.Count > 0;
        return built;
    }

    // The second stage: every entity type exists, so each navigation's accessor can be typed over both of its types.
    private static void BuildNavigations(List<RuntimeEntityType> built, List<NavigationCandidate> navigations)
    {
        Dictionary<Type, RuntimeEntityType> byType = built.ToDictionary(entity => entity.ClrType);
        foreach (IGrouping<Type, NavigationCandidate> declared in navigations.GroupBy(candidate => candidate.DeclaringType))
        {
            if (!byType.TryGetValue(declared.Key, out RuntimeEntityType? declaring))
                continue;
            List<RuntimeNavigation> found = [];
            foreach (
                NavigationCandidate candidate in declared.OrderBy(candidate => candidate.Scanned.Name, StringComparer.Ordinal)
            )
                if (byType.TryGetValue(candidate.TargetType, out RuntimeEntityType? target))
                    found.Add(
                        new RuntimeNavigation(
                            candidate.Scanned.Name,
                            declaring,
                            target,
                            declaring.CreateNavigationAccessor(candidate.Scanned.Property, target)
                        )
                    );
            declaring.Navigations = found;
        }
    }

    // The entity type a property navigates to, and whether it is a collection of it; null when it is no navigation.
    private static (Type Target, bool Collection)? NavigationTarget(Type type, HashSet<Type> modelTypes)
    {
        if (modelTypes.Contains(type))
            return (type, false);
        if (
            type.IsGenericType
            && Array.IndexOf(CollectionDefinitions, type.GetGenericTypeDefinition()) >= 0
            && modelTypes.Contains(type.GenericTypeArguments[0])
        )
            return (type.GenericTypeArguments[0], true);
        return null;
    }

    private static (IReadOnlyList<string>? Names, KeyProblem Problem) KeyNames(
        EntityConfiguration entity,
        Type clrType,
        Dictionary<string, Candidate> candidates
    )
    {
        // Fluent beats annotation: HasNoKey makes a [Key] type keyless; HasKey with it is a failure of its own.
        if (entity.Keyless)
            return ([], KeyProblem.None);
        if (entity.Key is { } configured)
        {
            bool repeated = configured.PropertyNames.Distinct(StringComparer.Ordinal).Count() != configured.PropertyNames.Count;
            return (configured.PropertyNames, repeated ? KeyProblem.Repeated : KeyProblem.None);
        }
        Candidate[] annotated = [.. candidates.Values.Where(candidate => Annotation<KeyAttribute>(candidate) is not null)];
        if (annotated.Length > 1)
            return (null, KeyProblem.Several);
        if (annotated.Length == 1)
            return ([annotated[0].Scanned.Name], KeyProblem.None);
        Candidate? byConvention =
            candidates.Values.FirstOrDefault(candidate =>
                string.Equals(candidate.Scanned.Name, "Id", StringComparison.OrdinalIgnoreCase)
            )
            ?? candidates.Values.FirstOrDefault(candidate =>
                string.Equals(candidate.Scanned.Name, clrType.Name + "Id", StringComparison.OrdinalIgnoreCase)
            );
        return byConvention is null ? (null, KeyProblem.Missing) : ([byConvention.Scanned.Name], KeyProblem.None);
    }

    // The failures of one scanned property, in the order the README's Startup failures list them.
    private static void PropertyFailures(
        Type clrType,
        ScannedProperty property,
        PropertyConfiguration? configuredProperty,
        Dictionary<string, Candidate> candidates,
        IReadOnlyList<string>? keyNames,
        HashSet<string> indexed,
        Dictionary<string, string> columns,
        HashSet<string> refusedRowVersions,
        List<string> rowVersions,
        StoreTypeMapping mapping,
        ModelBuildFailures failures
    )
    {
        string name = property.Name;
        if (property.Shape is PropertyShape.NotMapped or PropertyShape.Computed)
            return;
        if (IsRowVersion(property, configuredProperty))
        {
            if (!mapping.TryRowVersion(property.PropertyType, out RowVersionColumn rowVersion))
            {
                refusedRowVersions.Add(name);
                failures.Add(clrType, name, mapping.RowVersionRequirement, mapping.RowVersionFix);
            }
            else if (property.Shape == PropertyShape.GetOnlyAuto)
            {
                refusedRowVersions.Add(name);
                failures.Add(
                    clrType,
                    name,
                    "the property is get-only, so a row read cannot set it.",
                    "add a setter (private set; is enough), or mark the property [NotMapped]."
                );
            }
            else if (rowVersions.Count > 0)
                failures.Add(
                    clrType,
                    name,
                    "an entity type has at most one row version.",
                    "keep one [Timestamp] or IsRowVersion() property."
                );
            else
            {
                rowVersions.Add(name);
                RowVersionFailures(clrType, property, configuredProperty, keyNames, indexed, rowVersion, failures);
                string versionColumn = rowVersion.IsSystemColumn
                    ? rowVersion.Column
                    : ColumnRules.ColumnName(property.Property, configuredProperty?.Column);
                if (!columns.TryAdd(versionColumn, name))
                    failures.Add(
                        clrType,
                        name,
                        $"the column {versionColumn} is also mapped by property {columns[versionColumn]}.",
                        "give each property its own column with HasColumnName or [Column]."
                    );
            }
            return;
        }
        if (!ScalarTypes.TryClassify(property.PropertyType, out ScalarType scalar))
        {
            failures.Add(
                clrType,
                name,
                $"the type {TypeName(property.PropertyType)} is not a supported column type.",
                "map a supported type, or mark the property [NotMapped]; if it is a navigation, add a DbSet<T> property or call modelBuilder.Entity<T>()."
            );
            return;
        }
        if (property.Shape == PropertyShape.GetOnlyAuto)
        {
            failures.Add(
                clrType,
                name,
                "the property is get-only, so a row read cannot set it.",
                "add a setter (private set; is enough), or mark the property [NotMapped]."
            );
            return;
        }
        if (!candidates.TryGetValue(name, out Candidate? candidate))
        {
            failures.Add(
                clrType,
                name,
                "a nullable enum property must be named in OnModelCreating.",
                $"call modelBuilder.Entity<{clrType.Name}>().Property(e => e.{name})."
            );
            return;
        }

        PropertyConfiguration? configured = candidate.Configured;
        bool isKey = keyNames?.Contains(name) == true;

        bool enumAsString = false;
        if (configured?.Conversion is { } conversion)
        {
            if (conversion != typeof(string))
                failures.Add(
                    clrType,
                    name,
                    $"HasConversion<{conversion.Name}>() is not supported.",
                    "use HasConversion<string>() on an enum property, or remove the call."
                );
            else if (scalar.EnumType is null)
                failures.Add(
                    clrType,
                    name,
                    "HasConversion<string>() is set, but the property is not an enum.",
                    "remove HasConversion<string>()."
                );
            else if (EnumNames.IsFlags(scalar.EnumType))
                failures.Add(
                    clrType,
                    name,
                    "HasConversion<string>() is set on a [Flags] enum.",
                    "store the [Flags] enum as its integer: remove HasConversion<string>()."
                );
            else
                enumAsString = true;
        }

        ScalarKind stored = enumAsString ? ScalarKind.String : scalar.Kind;
        bool hasLength = ColumnRules.MaxLength(property.Property, configured?.MaxLength) is not null;
        if (hasLength && stored is not (ScalarKind.String or ScalarKind.Bytes))
            failures.Add(
                clrType,
                name,
                $"a maximum length is set, but the property is stored as {stored}.",
                "remove HasMaxLength or [MaxLength]: a length applies only to a string, a byte array or an enum stored as a string."
            );

        bool valueType = property.PropertyType.IsValueType;
        if (configured?.Required == false)
        {
            if (isKey)
                failures.Add(
                    clrType,
                    name,
                    "IsRequired(false) is set on a key property.",
                    "remove IsRequired(false): a key column is never null."
                );
            else if (valueType && !scalar.Nullable)
                failures.Add(
                    clrType,
                    name,
                    $"IsRequired(false) is set, but the type {property.PropertyType.Name} cannot hold null.",
                    "remove IsRequired(false), or make the property's type nullable."
                );
        }
        else if (
            !valueType
            && !isKey
            && configured?.Required is null
            && Annotation<RequiredAttribute>(candidate) is null
            && property.Nullability is null
        )
            failures.Add(
                clrType,
                name,
                "nullability information is unavailable (NullabilityInfoContextSupport is off), so whether the column accepts NULL cannot be read.",
                "turn NullabilityInfoContextSupport back on, or set [Required] or IsRequired(...) on the property."
            );

        if (!isKey && (configured?.ConcurrencyToken ?? Annotation<ConcurrencyCheckAttribute>(candidate) is not null))
        {
            string storeType =
                ColumnRules.ConfiguredStoreType(property.Property, configured?.StoreType)
                ?? mapping.StoreType(stored, ColumnRules.MaxLength(property.Property, configured?.MaxLength), keyed: false);
            TokenComparison(clrType, name, storeType, mapping, failures);
        }

        string column = ColumnRules.ColumnName(property.Property, configured?.Column);
        if (!columns.TryAdd(column, name))
            failures.Add(
                clrType,
                name,
                $"the column {column} is also mapped by property {columns[column]}.",
                "give each property its own column with HasColumnName or [Column]."
            );
    }

    // A row version's column is the provider's, so it is never keyed or indexed and takes no configuration but a name where
    // it is not a system column, and it is always a token. The fluent call wins as for every facet: an annotation is judged where no call set it.
    private static void RowVersionFailures(
        Type clrType,
        ScannedProperty property,
        PropertyConfiguration? configured,
        IReadOnlyList<string>? keyNames,
        HashSet<string> indexed,
        RowVersionColumn rowVersion,
        ModelBuildFailures failures
    )
    {
        string name = property.Name;
        if (keyNames?.Contains(name) == true || indexed.Contains(name))
            failures.Add(clrType, name, RowVersionInKey, "use another property there.");

        ColumnAttribute? annotated = Annotation<ColumnAttribute>(property);
        if (configured?.Column is { } column)
        {
            if (column != rowVersion.Column && rowVersion.IsSystemColumn)
                RowVersionCall(clrType, name, "HasColumnName", rowVersion, failures);
        }
        else if (annotated?.Name is { } named && named != rowVersion.Column && rowVersion.IsSystemColumn)
            RowVersionAnnotation(clrType, name, "[Column]", rowVersion, failures);
        if (configured?.StoreType is not null)
            RowVersionCall(clrType, name, "HasColumnType", rowVersion, failures);
        else if (annotated?.TypeName is not null)
            RowVersionAnnotation(clrType, name, "[Column(TypeName)]", rowVersion, failures);
        if (configured?.DefaultValueSql is not null)
            RowVersionCall(clrType, name, "HasDefaultValueSql", rowVersion, failures);
        if (configured?.MaxLength is not null)
            RowVersionCall(clrType, name, "HasMaxLength", rowVersion, failures);
        else if (ColumnRules.MaxLength(property.Property, null) is not null)
            RowVersionAnnotation(clrType, name, "[MaxLength]", rowVersion, failures);
        if (configured?.Generated == ValueGeneration.Never)
            RowVersionCall(clrType, name, "ValueGeneratedNever", rowVersion, failures);
        else if (configured?.Generated == ValueGeneration.OnAdd)
            RowVersionCall(clrType, name, "ValueGeneratedOnAdd", rowVersion, failures);
        else if (
            configured?.Generated is null
            && Annotation<DatabaseGeneratedAttribute>(property)
                is { DatabaseGeneratedOption: not DatabaseGeneratedOption.Computed }
        )
            RowVersionAnnotation(clrType, name, "[DatabaseGenerated]", rowVersion, failures);
        if (configured?.ConcurrencyToken == false)
            failures.Add(
                clrType,
                name,
                "a row version takes no IsConcurrencyToken(false).",
                "remove the call: a row version is always a token."
            );
    }

    /// <summary>The problem a row version in a key, a foreign key or an index fails with.</summary>
    internal const string RowVersionInKey = "a row version cannot be part of a key, a foreign key or an index.";

    private static string Described(RowVersionColumn rowVersion) =>
        rowVersion.IsSystemColumn ? rowVersion.Column : "of type " + rowVersion.StoreType;

    private static void RowVersionCall(
        Type clrType,
        string name,
        string call,
        RowVersionColumn rowVersion,
        ModelBuildFailures failures
    ) =>
        failures.Add(
            clrType,
            name,
            $"a row version takes no {call}.",
            $"remove the call: the column is {Described(rowVersion)}."
        );

    private static void RowVersionAnnotation(
        Type clrType,
        string name,
        string annotation,
        RowVersionColumn rowVersion,
        ModelBuildFailures failures
    ) =>
        failures.Add(
            clrType,
            name,
            $"a row version takes no {annotation}.",
            $"remove the attribute: the column is {Described(rowVersion)}."
        );

    // A token is compared with = in a save's WHERE clause, so its store type must have equality.
    private static void TokenComparison(
        Type clrType,
        string name,
        string storeType,
        StoreTypeMapping mapping,
        ModelBuildFailures failures
    )
    {
        if (!mapping.ComparesForEquality(storeType, out string alternative))
            failures.Add(
                clrType,
                name,
                $"a concurrency token is compared with =, which {storeType} does not have.",
                $"map the column as {alternative}."
            );
    }

    private static void EntityFailures(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type clrType,
        IReadOnlyList<string>? keyNames,
        KeyProblem keyProblem,
        Dictionary<string, Candidate> candidates,
        ModelBuildFailures failures
    )
    {
        if (clrType.IsAbstract)
            failures.Add(
                clrType,
                null,
                "the entity type is abstract.",
                "map a non-abstract class; an abstract base class may stay unmapped."
            );
        else if (clrType.GetConstructor(Type.EmptyTypes) is null)
            failures.Add(
                clrType,
                null,
                "the entity type has no public parameterless constructor.",
                "add a public parameterless constructor."
            );

        if (keyProblem == KeyProblem.Several)
            failures.Add(
                clrType,
                null,
                "[Key] marks several properties.",
                $"name a composite key with modelBuilder.Entity<{clrType.Name}>().HasKey(...)."
            );
        else if (keyProblem == KeyProblem.Repeated)
            failures.Add(
                clrType,
                null,
                $"HasKey({string.Join(", ", keyNames!)}) names a property more than once.",
                "name each key property once."
            );
        else if (keyProblem == KeyProblem.Missing)
            failures.Add(
                clrType,
                null,
                "the entity type has no key.",
                $"add a property named Id or {clrType.Name}Id, mark one with [Key], or call HasKey(...)."
            );
        else if (keyNames is not null)
            foreach (string name in keyNames)
                if (
                    candidates.TryGetValue(name, out Candidate? key)
                    && key.Scalar.Nullable
                    && key.Scanned.PropertyType.IsValueType
                )
                    failures.Add(
                        clrType,
                        name,
                        $"the key property is of the nullable type {TypeName(key.Scanned.PropertyType)}.",
                        "make the key property's type non-nullable."
                    );
    }

    private static void KeylessFailures(
        EntityConfiguration entity,
        Type clrType,
        Dictionary<string, Candidate> candidates,
        Dictionary<string, PropertyConfiguration> shadows,
        ModelBuildFailures failures
    )
    {
        if (entity.Key is not null)
            failures.Add(
                clrType,
                null,
                "HasKey and HasNoKey are both called.",
                "remove HasKey(...) to keep the type keyless, or remove HasNoKey() to give it a key."
            );
        foreach (Candidate candidate in candidates.Values.OrderBy(candidate => candidate.Scanned.Name, StringComparer.Ordinal))
            if (Generation(candidate, soleKey: false) != ValueGeneration.Never)
                failures.Add(
                    clrType,
                    candidate.Scanned.Name,
                    "the property is generated by the database, but the entity type is keyless, so it is never saved.",
                    "remove ValueGeneratedOnAdd(), ValueGeneratedOnAddOrUpdate() or [DatabaseGenerated], or remove HasNoKey()."
                );
        IEnumerable<string> tokens = candidates
            .Values.Where(candidate =>
                IsRowVersion(candidate.Scanned, candidate.Configured)
                || (candidate.Configured?.ConcurrencyToken ?? Annotation<ConcurrencyCheckAttribute>(candidate) is not null)
            )
            .Select(candidate => candidate.Scanned.Name)
            .Concat(shadows.Values.Where(shadow => shadow.ConcurrencyToken == true).Select(shadow => shadow.Name));
        foreach (string token in tokens.Order(StringComparer.Ordinal))
            failures.Add(
                clrType,
                token,
                "a keyless entity type is never saved, so it takes no concurrency token.",
                "remove the token, or give the type a key."
            );
    }

    private static void ShadowFailures(
        Type clrType,
        PropertyConfiguration shadow,
        Dictionary<string, string> columns,
        StoreTypeMapping mapping,
        ModelBuildFailures failures
    )
    {
        string name = shadow.Name;
        if (shadow.RowVersion)
        {
            failures.Add(
                clrType,
                name,
                "a shadow property cannot be a row version.",
                "declare the row version as a property of the class."
            );
            return;
        }
        if (!ScalarTypes.TryClassify(shadow.DeclaredType!, out ScalarType scalar))
        {
            failures.Add(
                clrType,
                name,
                $"the shadow property's type {TypeName(shadow.DeclaredType!)} is not a supported column type.",
                "declare the shadow property with a supported type."
            );
            return;
        }
        if (shadow.Conversion is { } conversion && (conversion != typeof(string) || scalar.EnumType is null))
            failures.Add(
                clrType,
                name,
                $"HasConversion<{conversion.Name}>() is not supported on this shadow property.",
                "use HasConversion<string>() on an enum property, or remove the call."
            );
        if (shadow.ConcurrencyToken == true)
        {
            ScalarKind kind =
                scalar.EnumType is not null && shadow.Conversion == typeof(string) ? ScalarKind.String : scalar.Kind;
            TokenComparison(
                clrType,
                name,
                shadow.StoreType ?? mapping.StoreType(kind, shadow.MaxLength, keyed: false),
                mapping,
                failures
            );
        }
        string column = shadow.Column ?? name;
        if (!columns.TryAdd(column, name))
            failures.Add(
                clrType,
                name,
                $"the column {column} is also mapped by property {columns[column]}.",
                "give each property its own column with HasColumnName or [Column]."
            );
    }

    private static RuntimeProperty ShadowProperty(PropertyConfiguration shadow, int index, StoreTypeMapping mapping)
    {
        Type type = shadow.DeclaredType!;
        ScalarTypes.TryClassify(type, out ScalarType scalar);
        bool enumAsString = scalar.EnumType is not null && shadow.Conversion == typeof(string);
        ScalarKind kind = enumAsString ? ScalarKind.String : scalar.Kind;
        return new RuntimeProperty(
            shadow.Name,
            index,
            type,
            shadow.Column ?? shadow.Name,
            shadow.StoreType ?? mapping.StoreType(kind, shadow.MaxLength, keyed: false),
            kind,
            shadow.Required is bool required ? !required : !type.IsValueType || scalar.Nullable,
            shadow.MaxLength,
            enumAsString,
            shadow.Generated ?? ValueGeneration.Never,
            shadow.DefaultValueSql,
            isShadow: true
        )
        {
            IsConcurrencyToken = shadow.ConcurrencyToken == true,
            Collation = shadow.Collation,
            StoreTypeConfigured = shadow.StoreType is not null,
        };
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

    private static string TypeName(Type type) =>
        Nullable.GetUnderlyingType(type) is { } underlying ? underlying.Name + "?" : type.Name;

    private static RuntimeProperty Property(Candidate candidate, int index, bool isKey, bool soleKey, StoreTypeMapping mapping)
    {
        ScannedProperty scanned = candidate.Scanned;
        PropertyConfiguration? configured = candidate.Configured;
        if (IsRowVersion(scanned, configured) && mapping.TryRowVersion(scanned.PropertyType, out RowVersionColumn rowVersion))
            return new RuntimeProperty(
                scanned.Name,
                index,
                scanned.PropertyType,
                rowVersion.IsSystemColumn ? rowVersion.Column : ColumnRules.ColumnName(scanned.Property, configured?.Column),
                rowVersion.StoreType,
                rowVersion.Kind,
                isNullable: false,
                maxLength: null,
                enumAsString: false,
                ValueGeneration.OnAddOrUpdate,
                defaultValueSql: null
            )
            {
                IsConcurrencyToken = true,
                IsRowVersion = true,
                IsClientBumped = rowVersion.ClientBumped,
                IsSystemColumn = rowVersion.IsSystemColumn,
                Collation = configured?.Collation,
            };

        bool enumAsString = candidate.Scalar.EnumType is not null && configured?.Conversion == typeof(string);
        ScalarKind kind = enumAsString ? ScalarKind.String : candidate.Scalar.Kind;
        int? maxLength = ColumnRules.MaxLength(scanned.Property, configured?.MaxLength);
        string? configuredStoreType = ColumnRules.ConfiguredStoreType(scanned.Property, configured?.StoreType);
        string storeType = configuredStoreType ?? mapping.StoreType(kind, maxLength, keyed: false);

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

        ValueGeneration generated = Generation(candidate, soleKey);

        return new RuntimeProperty(
            scanned.Name,
            index,
            scanned.PropertyType,
            ColumnRules.ColumnName(scanned.Property, configured?.Column),
            storeType,
            kind,
            nullable,
            maxLength,
            enumAsString,
            generated,
            configured?.DefaultValueSql
        )
        {
            IsConcurrencyToken = configured?.ConcurrencyToken ?? Annotation<ConcurrencyCheckAttribute>(candidate) is not null,
            Collation = configured?.Collation,
            StoreTypeConfigured = configuredStoreType is not null,
        };
    }

    // Fluent IsRowVersion() or [Timestamp]; the provider decides which property types it accepts.
    private static bool IsRowVersion(ScannedProperty property, PropertyConfiguration? configured) =>
        configured?.RowVersion == true
        || Attribute.GetCustomAttribute(property.Property, typeof(TimestampAttribute), inherit: true) is not null;

    private static ValueGeneration Generation(Candidate candidate, bool soleKey) =>
        candidate.Configured?.Generated
        ?? Annotation<DatabaseGeneratedAttribute>(candidate)?.DatabaseGeneratedOption switch
        {
            DatabaseGeneratedOption.None => ValueGeneration.Never,
            DatabaseGeneratedOption.Identity => ValueGeneration.OnAdd,
            DatabaseGeneratedOption.Computed => ValueGeneration.OnAddOrUpdate,
            _ => soleKey && GeneratedByConvention(candidate.Scanned.PropertyType) ? ValueGeneration.OnAdd : ValueGeneration.Never,
        };

    private static bool GeneratedByConvention(Type type) =>
        type == typeof(short) || type == typeof(int) || type == typeof(long) || type == typeof(Guid);

    private static TAttribute? Annotation<TAttribute>(Candidate candidate)
        where TAttribute : Attribute => Annotation<TAttribute>(candidate.Scanned);

    private static TAttribute? Annotation<TAttribute>(ScannedProperty property)
        where TAttribute : Attribute =>
        (TAttribute?)Attribute.GetCustomAttribute(property.Property, typeof(TAttribute), inherit: true);
}
